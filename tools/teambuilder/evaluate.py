"""
How well real teams' hidden fields are predicted: usage statistics, a conditional counter and the model, on
exactly the same questions.

    python evaluate.py --ckpt runs/base/best.pt               # October, to make choices with
    python evaluate.py --ckpt runs/base/best.pt --split test  # November and December: once, at the end
    python evaluate.py                                        # the baselines alone
    python evaluate.py --synergy                              # the baseline's synergy exponent, on October

- Every distinct set of six counts once, by its most revealed team. Teams are put together from the
  period's battles only (splits.py), and usage is the month before the one a team was first seen in,
  with what was legal then.
- "names": the other Pokemon and the rest of the set are hidden, only species are given, which is what the
  baseline knows. "all": everything revealed but the hidden field.
- Only revealed fields are scored, and some values get revealed more than others. Values the rules force
  (Gholdengo's ability) are left out.
- 95% intervals: bootstrap over teams. A difference is paired: same teams, same questions.
"""

from __future__ import annotations

import argparse
import json
import math
import random
from pathlib import Path
from typing import Callable, Dict, List, Optional, Sequence, Tuple

import numpy as np

from baseline import SYNERGY, TeamBuilder
from counts import Counts, UsagePrior, team_weights
from model import count_params, load_checkpoint
from predictors import ModelPredictor, Question, counter_predictor, prepare, torch_network, usage_predictor
from showdown import DEFAULT_FORMAT, Dex, load_dex
from splits import distinct_sixes, load_split, month_of, six_of
from stats import DEFAULT_CUTOFF, Usage, load_usage
from tokens import (ABILITY, FIELDS, FIRST_MOVE, ITEM, MOVE, N_POKEMON, N_SLOTS, SPECIES, TERA, Legality, Vocab)

SYNERGIES = (0.0, 0.2, 0.4, 0.6, 0.8, 1.0, 1.2)
TOPS = (1, 5, 10)
MAX_TEAMS = 1500  # per half: plenty for +-1 point, and keeps the run under a minute
RESAMPLES = 2000
QUESTION_SEED = 7
METRICS = {"top1": lambda ranks: ranks <= 1, "top5": lambda ranks: ranks <= 5, "top10": lambda ranks: ranks <= 10,
           "mrr": lambda ranks: 1 / ranks}
SHOWN_METRICS = {"species": ("top1", "top5", "top10", "mrr"), "species_from_3": ("top10", "mrr"),
                 "four_moves": ("top4",)}
METRICS["top4"] = lambda ranks: ranks <= 4


def species_ranks(builder: TeamBuilder, teams: Sequence[Sequence[str]]) -> List[float]:
    """The rank of each hidden species; one the statistics don't know is ranked last."""
    ranks: List[float] = []
    for team in teams:
        for hidden in team:
            scores = builder.log_scores([species for species in team if species != hidden])
            score = scores.get(hidden)
            ranks.append(math.inf if score is None else 1 + sum(other > score for other in scores.values()))
    return ranks


def summary(ranks: Sequence[float]) -> Dict[str, float]:
    result = {f"top{top}": sum(rank <= top for rank in ranks) / len(ranks) for top in TOPS}
    result["mrr"] = sum(1 / rank for rank in ranks) / len(ranks)
    return result


def set_hits(usage: Usage, teams: Sequence[dict]) -> Dict[str, List[bool]]:
    hits: Dict[str, List[bool]] = {"items": [], "teras": [], "moves": []}
    for team in teams:
        for slot in team["team"]:
            details = usage.details.get(slot["species"])
            if details is None:
                continue
            best = {kind: sorted(details[kind], key=details[kind].get, reverse=True) for kind in hits}
            if slot["item"]:
                hits["items"].append(slot["item"] in best["items"][:1])
            if slot["tera"]:
                hits["teras"].append(slot["tera"] in best["teras"][:1])
            hits["moves"] += [move in best["moves"][:4] for move in slot["moves"]]
    return hits


def split_by_time(teams: Sequence[dict]) -> List[List[List[str]]]:
    """Every distinct six species once, at its first appearance: the older half, then the newer."""
    distinct = {}
    for team in sorted(teams, key=lambda team: team["first"]):
        distinct.setdefault(tuple(slot["species"] for slot in team["team"]), team)
    ordered = [list(species) for species in distinct]
    middle = len(ordered) // 2
    rng = random.Random(0)
    return [half if len(half) <= MAX_TEAMS else rng.sample(half, MAX_TEAMS)
            for half in (ordered[:middle], ordered[middle:])]


def show(label: str, values: Dict[str, float]) -> None:
    print(f"  {label:<22}" + "  ".join(f"{name} {value:.3f}" for name, value in values.items()))


# ---- the same questions for everyone
def without_bans(dex: Dex) -> Dex:
    """The dex for scoring past months: what is banned today was legal, and played, then."""
    tables = {name: {key: {**entry, "banned": False} for key, entry in getattr(dex, name).items()}
              for name in ("species", "moves", "items", "abilities")}
    return Dex({**tables, "natures": dex.natures})


def previous_month(month: str) -> str:
    year, number = map(int, month.split("-"))
    return f"{year - 1}-12" if number == 1 else f"{year}-{number - 1:02d}"


def ask(teams: Sequence[dict], legality: Legality) -> Dict[str, Dict[str, List[Question]]]:
    """task -> what is given ("names" or "all") -> questions. Both hide the same fields."""
    rng = random.Random(QUESTION_SEED)
    tasks: Dict[str, Dict[str, List[Question]]] = {
        name: {"names": [], "all": []}
        for name in ("species", "species_from_3", "item", "ability", "tera", "four_moves", "one_move")}

    def add(task: str, team: int, pokemon: int, field: int, hidden: np.ndarray, targets: List[str]) -> None:
        names = np.ones((N_POKEMON, N_SLOTS), bool)
        names[:, SPECIES] = hidden[:, SPECIES]
        tasks[task]["names"].append(Question(team, pokemon, field, names, targets))
        tasks[task]["all"].append(Question(team, pokemon, field, hidden, targets))

    for index, team in enumerate(teams):
        values = team["values"]
        three = sorted(rng.sample(range(N_POKEMON), 3))
        hidden = np.zeros((N_POKEMON, N_SLOTS), bool)
        hidden[three] = True
        add("species_from_3", index, three[0], SPECIES, hidden, [values[row][SPECIES] for row in three])
        for row in range(N_POKEMON):
            hidden = np.zeros((N_POKEMON, N_SLOTS), bool)
            hidden[row] = True
            add("species", index, row, SPECIES, hidden, [values[row][SPECIES]])
            for field in (ITEM, ABILITY, TERA):
                if values[row][field] and not legality.forced(values[row][SPECIES], field):
                    hidden = np.zeros((N_POKEMON, N_SLOTS), bool)
                    hidden[row][field] = True
                    add(FIELDS[field], index, row, field, hidden, [values[row][field]])
            moves = [slot for slot in range(FIRST_MOVE, N_SLOTS) if values[row][slot]]
            if moves:
                hidden = np.zeros((N_POKEMON, N_SLOTS), bool)
                hidden[row][FIRST_MOVE:] = True
                add("four_moves", index, row, MOVE, hidden, [values[row][slot] for slot in moves])
            if len(moves) > 1:
                hidden = np.zeros((N_POKEMON, N_SLOTS), bool)
                hidden[row][rng.choice(moves)] = True
                slot = int(np.argmax(hidden[row]))
                add("one_move", index, row, MOVE, hidden, [values[row][slot]])
    return tasks


class Scores:
    """One predictor's ranks on one task, summed per team so that teams, not Pokemon, are resampled."""

    def __init__(self, questions: Sequence[Question], ranks: Sequence[Sequence[float]], n_teams: int) -> None:
        self.owner = np.array([question.team for question, own in zip(questions, ranks) for _ in own], dtype=int)
        self.ranks = np.array([rank for own in ranks for rank in own], dtype=float)
        self.n_teams = n_teams

    def per_team(self, metric: str) -> Tuple[np.ndarray, np.ndarray]:
        hits = METRICS[metric](self.ranks).astype(float)
        return (np.bincount(self.owner, hits, self.n_teams), np.bincount(self.owner, minlength=self.n_teams))


def bootstrap(n_teams: int, chosen: np.ndarray, seed: int = 0) -> np.ndarray:
    """[RESAMPLES, teams]: how many times each resample holds each of the chosen teams."""
    rng = np.random.default_rng(seed)
    rows = np.flatnonzero(chosen)
    weights = np.zeros((RESAMPLES, n_teams), np.float32)
    weights[:, rows] = rng.multinomial(len(rows), np.full(len(rows), 1 / len(rows)), RESAMPLES)
    return weights


def interval(values: np.ndarray) -> Tuple[float, float]:
    return tuple(np.quantile(values, (0.025, 0.975)))


def measure(scores: Scores, metric: str, chosen: np.ndarray, resamples: np.ndarray,
            other: Optional[Scores] = None) -> dict:
    """A metric over the chosen teams, or its difference with `other`'s, with its 95% interval."""
    hits, count = scores.per_team(metric)
    if other is not None:
        hits = hits - other.per_team(metric)[0]
    value = hits[chosen].sum() / max(count[chosen].sum(), 1)
    low, high = interval((resamples @ hits) / np.maximum(resamples @ count, 1))
    return {"value": float(value), "low": float(low), "high": float(high), "n": int(count[chosen].sum())}


class ByMonth:
    """Sends each question to the predictor of its team's month (usage is the month before)."""

    def __init__(self, months: Sequence[str], predictors: Dict[str, object]) -> None:
        self.months, self.predictors = months, predictors

    def ranks(self, teams: Sequence[dict], questions: Sequence[Question]) -> List[List[float]]:
        results: List = [None] * len(questions)
        for month, predictor in self.predictors.items():
            rows = [row for row, question in enumerate(questions) if self.months[question.team] == month]
            for row, ranks in zip(rows, predictor.ranks(teams, [questions[row] for row in rows])):
                results[row] = ranks
        return results


SPECIES_TASKS = ("species", "species_from_3")


def evaluate(period: str, checkpoint: Optional[Path], strengths: Tuple[float, float],
             limit: Optional[int] = None) -> dict:
    past, train = without_bans(load_dex()), load_split("train")
    raw = distinct_sixes(load_split(period))
    if limit and len(raw) > limit:
        raw = random.Random(0).sample(raw, limit)
    counts = Counts.of(train, team_weights(train))
    network = None
    if checkpoint:
        model, vocab, own_counts, state = load_checkpoint(checkpoint)
        network = torch_network(model)
        print(f"{checkpoint}: {count_params(model):,} parameters, epoch {state['epoch']}")
    else:
        vocab, own_counts = Vocab.build(train), counts
    legality = Legality(vocab, past, bans=False)
    teams, months = prepare(raw, vocab, past, month_of), [month_of(team["first"]) for team in raw]
    usages = {month: load_usage(past, month=previous_month(month)) for month in sorted(set(months))}
    builders = {synergy: {month: TeamBuilder(usage, {}, past, synergy) for month, usage in usages.items()}
                for synergy in (0.0, SYNERGY)}
    usage = lambda synergy: ByMonth(months, {month: usage_predictor(builders[synergy], month) for month in usages})
    tasks = ask(teams, legality)

    # name -> (predictor, what it is given, on which tasks)
    predictors: Dict[str, Callable] = {
        "popularity": (usage(0.0), "names", lambda task: task in SPECIES_TASKS),
        "usage baseline": (usage(SYNERGY), "all", lambda task: True),
        "counter": (counter_predictor(counts), "all", lambda task: task not in SPECIES_TASKS),
    }
    if network:
        plain = ModelPredictor(network, vocab, legality)
        blended = ByMonth(months, {month: ModelPredictor(network, vocab, legality,
                                                         UsagePrior(vocab, own_counts, usages[month], *strengths))
                                   for month in usages})
        predictors["model, names"] = (plain, "names", lambda task: task != "one_move")
        predictors["model, all"] = (plain, "all", lambda task: True)
        predictors["model + usage, all"] = (blended, "all", lambda task: True)
    train_sixes, train_players = {six_of(team) for team in train}, {team["player"] for team in train}
    subsets = {"all": np.ones(len(raw), bool),
               "new sixes": np.array([six_of(team) not in train_sixes for team in raw]),
               "new players": np.array([team["player"] not in train_players for team in raw])}
    report = {"period": period, "teams": {name: int(chosen.sum()) for name, chosen in subsets.items()}, "tasks": {}}
    for task, given in tasks.items():
        scored = {name: Scores(given[info], predictor.ranks(teams, given[info]), len(raw))
                  for name, (predictor, info, covers) in predictors.items() if covers(task)}
        report["tasks"][task] = rows = {}
        for subset, chosen in subsets.items():
            if not chosen.any():
                continue
            resamples = bootstrap(len(raw), chosen)
            for metric in SHOWN_METRICS.get(task, ("top1", "mrr")):
                rows[f"{subset}/{metric}"] = {
                    name: {**measure(own, metric, chosen, resamples),
                           "vs_baseline": measure(own, metric, chosen, resamples, scored["usage baseline"]),
                           **({"vs_counter": measure(own, metric, chosen, resamples, scored["counter"])}
                              if "counter" in scored else {})}
                    for name, own in scored.items()}
    return report


def print_report(report: dict) -> None:
    print(f"{report['period']}: " + ", ".join(f"{count} {name}" for name, count in report["teams"].items()))
    spread = lambda entry: f"{entry['low']:+.3f}..{entry['high']:+.3f}"
    for task, rows in report["tasks"].items():
        for label, predictors in rows.items():
            print(f"{task}, {label} (n {next(iter(predictors.values()))['n']})")
            for name, entry in predictors.items():
                versus = "" if name == "usage baseline" else f"  vs baseline {spread(entry['vs_baseline'])}"
                if "vs_counter" in entry and name not in ("counter", "usage baseline"):
                    versus += f"  vs counter {spread(entry['vs_counter'])}"
                print(f"    {name:<20}{entry['value']:.3f} [{entry['low']:.3f}, {entry['high']:.3f}]{versus}")


def compare_synergies(period: str) -> None:
    past, teams = without_bans(load_dex()), distinct_sixes(load_split(period))
    sample = random.Random(0).sample(teams, min(MAX_TEAMS, len(teams)))
    usage = load_usage(past, month=previous_month(month_of(teams[0]["first"])))
    for synergy in SYNERGIES:
        show(f"synergy {synergy}", summary(species_ranks(TeamBuilder(usage, {}, past, synergy),
                                                         [list(six_of(team)) for team in sample])))


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--split", choices=("val", "test"), default="val", help="test: once, at the end")
    parser.add_argument("--ckpt", type=Path)
    parser.add_argument("--usage-strength", type=float, nargs=2, default=(0.5, 0.0), metavar=("SPECIES", "DETAILS"),
                        help="how much last month's usage corrects the model")
    parser.add_argument("--teams", type=int, help="only this many teams, drawn at random")
    parser.add_argument("--synergy", action="store_true")
    parser.add_argument("--json", type=Path, help="also save the report")
    args = parser.parse_args()
    if args.synergy:
        return compare_synergies("val")
    report = evaluate(args.split, args.ckpt, tuple(args.usage_strength), args.teams)
    print_report(report)
    if args.json:
        args.json.parent.mkdir(parents=True, exist_ok=True)
        args.json.write_text(json.dumps(report, indent=1))


if __name__ == "__main__":
    main()
