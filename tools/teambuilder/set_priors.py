"""
Set priors for tools/gladion: what an opponent's Pokemon probably has, given what it has shown.

    python set_priors.py                          # -> data/gen9ou/set_priors.json
    python set_priors.py --check 2026-12-01       # how well they predict the battles from that day on

Gladion's encoder reads priors as the roles of Showdown's random battle sets, all equally likely
(tools/gladion/setpriors.py, SetPriors.cs). Player-built formats have no such file: here a species' roles
are whole sets, as many of each as players use, so that the share of the sets left once a move has shown is
the chance of what remains.

Smogon's usage says how often each move, item, ability and Tera type is played, not which ones go together.
Ladder teams (complete.py) show that, but battles don't reveal everything as often as it is played. So the
sets come from the teams, weighted until their frequencies are Smogon's (`fit`). A species with few teams
also gets sets built from its usage and analyses (baseline.py).

The file has the format of Showdown's own sets files: human_data.py --set-priors reads it.
"""

from __future__ import annotations

import argparse
import json
import random
import sys
from collections import defaultdict
from datetime import datetime, timezone
from pathlib import Path
from typing import Dict, Iterable, List, NamedTuple, Optional, Sequence

import numpy as np

from baseline import TeamBuilder
from showdown import DATA, DEFAULT_FORMAT, GLADION, Dex, load_dex, to_id
from stats import DEFAULT_CUTOFF, Usage, load_analysis_sets, load_usage

SETS = ((0.01, 200), (0.001, 80), (0.0, 20))    # sets kept for a species, by its share of the teams
NEWEST = 1500           # ladder sets read per species, the latest ones
ENOUGH = 30             # ladder sets a species needs to do without built ones
UNLISTED = 5            # ladder sets a species Smogon does not list (banned since) needs to be kept
ROUNDS = 40


class Set(NamedTuple):
    moves: tuple
    item: str
    ability: str
    tera: str


def ladder_sets(teams: Iterable[dict], before: float = float("inf")) -> Dict[str, List[Set]]:
    """The latest sets of each species, from complete.py's teams (oldest first)."""
    sets: Dict[str, List[Set]] = defaultdict(list)
    for team in teams:
        if team["first"] < before:
            for one in team["team"]:
                sets[one["species"]].append(Set(tuple(sorted(one["moves"])), one["item"], one["ability"], one["tera"]))
    return {species: own[-NEWEST:] for species, own in sets.items()}


def built_sets(species: str, builder: TeamBuilder, count: int, rng: random.Random) -> List[Set]:
    built = (builder.build_set(species, rng, set()) for _ in range(count))
    return [Set(tuple(sorted(map(to_id, one["moves"]))), to_id(one["item"]), to_id(one["ability"]), to_id(one["teraType"]))
            for one in built]


def fit(sets: Sequence[Set], details: Dict[str, Dict[str, float]], total: float) -> np.ndarray:
    """A weight per set, so that each move, item, ability and Tera type is as frequent as in `details`
    (iterative proportional fitting). What no set has cannot be fitted."""
    rows = []
    for name, holds in (("moves", lambda one: one.moves), ("items", lambda one: (one.item,)),
                        ("abilities", lambda one: (one.ability,)), ("teras", lambda one: (one.tera,))):
        held: Dict[str, np.ndarray] = {}
        for index, one in enumerate(sets):
            for value in holds(one):
                held.setdefault(value, np.zeros(len(sets), bool))[index] = True
        out_of = total if name == "moves" else sum(details[name].values())
        for value, has in held.items():
            if out_of and not has.all():
                rows.append((has, min(max(details[name].get(value, 0.0) / out_of, 1e-4), 0.999)))
    weights = np.full(len(sets), 1 / len(sets))
    for _ in range(ROUNDS):
        for has, wanted in rows:
            share = weights[has].sum()
            if 0 < share < 1:       # half a step each time: the wishes of the four fields may conflict
                weights = np.where(has, weights * (wanted / share) ** 0.5, weights * ((1 - wanted) / (1 - share)) ** 0.5)
                weights /= weights.sum()
    return weights


def pick(sets: Sequence[Set], weights: np.ndarray, count: int, rng: random.Random) -> List[Set]:
    """`count` sets, each as many times as its weight asks (evenly spaced draws over the sorted sets)."""
    order = sorted(range(len(sets)), key=lambda index: sets[index])
    ends = np.cumsum(weights[order]) / np.sum(weights)
    places = np.searchsorted(ends, (np.arange(count) + rng.random()) / count)
    return [sets[order[min(place, len(order) - 1)]] for place in places]


def build(ladder: Dict[str, List[Set]], usage: Usage, builder: TeamBuilder, seed: int = 0) -> Dict[str, List[Set]]:
    rng, priors = random.Random(seed), {}
    for species, details in sorted(usage.details.items()):
        sets = list(ladder.get(species, ()))
        if len(sets) < ENOUGH:
            sets += built_sets(species, builder, 2 * ENOUGH, rng)
        count = next(count for share, count in SETS if usage.share[species] >= share)
        priors[species] = pick(sets, fit(sets, details, usage.weight[species]), count, rng)
    for species, sets in sorted(ladder.items()):
        if species not in priors and len(sets) >= UNLISTED:
            priors[species] = pick(sets, np.ones(len(sets)), SETS[-1][1], rng)
    return priors


def as_sets_file(priors: Dict[str, List[Set]]) -> str:
    """The format of Showdown's data/random-battles/gen9/sets.json."""
    held = lambda value: [value] if value else []
    return json.dumps({to_id(species): {"sets": [
        {"role": "", "movepool": list(one.moves), "abilities": held(one.ability), "items": held(one.item),
         "teraTypes": held(one.tera)} for one in sets]} for species, sets in priors.items()}, separators=(",", ":"))


# ---- how good they are
def questions(teams: Iterable[dict], rng: random.Random) -> List[tuple]:
    """(what, species, the moves seen so far, what it was): each revealed move after some of the others, and the
    revealed items and Tera types after some moves."""
    asked = []
    for team in teams:
        for slot in team["team"]:
            moves = list(slot["moves"])
            rng.shuffle(moves)
            asked += [("move", slot["species"], moves[:seen], move) for seen, move in enumerate(moves)]
            seen = moves[:rng.randrange(len(moves) + 1)]
            asked += [(name, slot["species"], seen, slot[name]) for name in ("item", "tera") if slot[name]]
    return asked


def measure(priors, asked: Sequence[tuple]) -> Dict[str, float]:
    """`priors`: a setpriors.SetPriors. The encoder shows 8 moves and 4 items of each opposing Pokemon."""
    scores = defaultdict(list)
    for what, species, seen, truth in asked:
        known = priors.infer(species, seen, k=100)
        options = {"move": known.candidates, "item": known.items, "tera": sorted(known.tera_types.items())}[what]
        chances = dict(options)
        chance = chances.get(truth, 0.0) / ((sum(chances.values()) if what == "move" else 1.0) or 1.0)
        scores[f"{what} log loss"].append(-np.log(0.97 * chance + 0.0005))
        if what != "tera":
            shown = {"move": 8, "item": 4}[what]
            scores[f"{what} in the {shown} shown"].append(truth in [name for name, _ in options[:shown]])
        scores["species unknown"].append(not known.found)
        scores["no set fits"].append(known.fallback)
    return {name: float(np.mean(values)) for name, values in scores.items()}


def check(day: str, teams: Sequence[dict], usage: Usage, builder: TeamBuilder, dex: Dex, args: argparse.Namespace) -> None:
    """Priors made of the teams from before `day`, against what the battles after it revealed."""
    from extract import merge_teams
    sys.path.append(str(GLADION))
    from setpriors import SetPriors

    start = datetime.fromisoformat(day).replace(tzinfo=timezone.utc).timestamp()
    with open(DATA / args.format / "sides.jsonl", encoding="utf-8") as file:
        later = merge_teams(side for side in map(json.loads, file) if side["time"] >= start)
    asked = questions(later, random.Random(args.seed))
    released = GLADION.parents[1] / "src/ElsaMina.Battles/Models/GladionV1_1_22M/set_priors.json"
    compared = {
        "random battle sets": SetPriors.from_dict(json.loads(released.read_text())),
        "usage and analyses only": SetPriors.from_sets_file_bytes(as_sets_file(build({}, usage, builder)).encode()),
        "teams fitted to usage": SetPriors.from_sets_file_bytes(as_sets_file(build(ladder_sets(teams, start), usage, builder)).encode())}
    print(f"{len(later)} teams from {day} on, {len(asked)} questions, usage of {usage.month}")
    for name, priors in compared.items():
        print(f"{name}: " + ", ".join(f"{key} {value:.3f}" if "loss" in key else f"{key} {value:.1%}"
                                      for key, value in measure(priors, asked).items()))


def main(argv: Optional[Sequence[str]] = None) -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--format", default=DEFAULT_FORMAT)
    parser.add_argument("--teams", type=Path, help="default: complete.py's data/<format>/complete.jsonl")
    parser.add_argument("--month", help="the usage's (YYYY-MM), default: the last one published")
    parser.add_argument("--cutoff", type=int, default=DEFAULT_CUTOFF, help="the usage's rating cutoff")
    parser.add_argument("--out", type=Path, help="default: data/<format>/set_priors.json")
    parser.add_argument("--check", metavar="YYYY-MM-DD", help="measure instead of writing the file")
    parser.add_argument("--seed", type=int, default=0)
    args = parser.parse_args(argv)
    dex = load_dex(args.format)
    usage = load_usage(dex, args.format, args.month, args.cutoff)
    builder = TeamBuilder(usage, load_analysis_sets(args.format), dex, fmt=args.format)
    with open(args.teams or DATA / args.format / "complete.jsonl", encoding="utf-8") as file:
        teams = [{"first": team["first"], "team": team["team"]} for team in map(json.loads, file)]
    if args.check:
        check(args.check, teams, usage, builder, dex, args)
        return
    priors = build(ladder_sets(teams), usage, builder, args.seed)
    out = args.out or DATA / args.format / "set_priors.json"
    out.write_text(as_sets_file(priors), encoding="utf-8")
    print(f"{out}: {sum(map(len, priors.values()))} sets of {len(priors)} species, usage of {usage.month}")


if __name__ == "__main__":
    main()
