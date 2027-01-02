"""
Teams from the masked-completion model.

    python generate.py --ckpt runs/base/best.pt                               # one team
    python generate.py "Gholdengo, Great Tusk" -n 3 --ckpt runs/base/best.pt  # three teams around a core
    python generate.py --team partial.txt --ckpt runs/base/best.pt            # finish a team, or fix a set

`--team` reads Showdown's export format, with anything missing: what is there is kept, the rest is filled.

The network only gives logits. The loop around it (`TeamGenerator.fill`) is plain array code:
1. every hidden field gets its logits, plus the usage prior (counts.py), minus what the rules forbid;
2. the field the model is most sure of is drawn, at the given temperature, and becomes known;
3. again, until nothing is hidden. A set is only filled once its species is known.
Spreads and abilities are not the model's: they come from the closest Smogon analysis set, or from usage.
Battles never show the first, and are misleading on the second: they name Dragonite's Inner Focus, never its
Multiscale. An ability that was asked for is kept, and the network sees it.

A team's `log_likelihood` is the sum of the log probabilities of what was drawn, at temperature 1. It is
that of the order drawn, one of many, so it is a proxy: compare teams made from the same core.
"""

from __future__ import annotations

import argparse
import random
import re
from dataclasses import dataclass
from pathlib import Path
from typing import Callable, Dict, List, Optional, Sequence, Set

import numpy as np
import torch

from baseline import ATTEMPTS, STATS, TeamBuilder, as_list, export_team, fits_item, weighted_choice
from counts import UsagePrior
from model import load_checkpoint
from showdown import DEFAULT_FORMAT, Dex, load_dex, to_id, validate
from stats import DEFAULT_CUTOFF, load_analysis_sets, load_usage
from tokens import (ABILITY, FIELDS, ITEM, MASK, MOVE, N_MOVES, N_POKEMON, N_SLOTS, SPECIES, UNKNOWN,
                    Legality, Vocab)

DEFAULT_RATING = 1800
# usage does not correct the species: on October it predicted no better and made teams more alike
SPECIES_STRENGTH, DETAIL_STRENGTH = 0.0, 1.0
MOVES_FOR_ANALYSIS = 2      # moves an analysis set must share with ours to lend its spread


@dataclass
class Team:
    slots: List[dict]           # species, item, ability, tera, moves: as in teams.jsonl
    log_likelihood: float
    species_log_likelihood: float


def torch_logits(model) -> Callable:
    device = next(model.parameters()).device

    @torch.no_grad()
    def run(tokens: np.ndarray, months: np.ndarray, ratings: np.ndarray) -> np.ndarray:
        inputs = (torch.from_numpy(array).to(device) for array in (tokens, months, ratings))
        return model(*inputs).float().cpu().numpy()
    return run


def log_softmax(scores: np.ndarray) -> np.ndarray:
    """Over the last axis; -inf where nothing is allowed."""
    top = scores.max(-1, keepdims=True)
    shifted = scores - np.where(np.isfinite(top), top, 0.0)
    with np.errstate(divide="ignore"):
        return shifted - np.log(np.exp(shifted).sum(-1, keepdims=True).clip(1e-300))


class TeamGenerator:
    def __init__(self, network: Callable, vocab: Vocab, legality: Legality, prior: Optional[UsagePrior] = None) -> None:
        self.network, self.vocab, self.legality, self.prior = network, vocab, legality, prior
        self._tables: Dict[str, List[np.ndarray]] = {}
        dex, values = legality.dex, vocab.values
        # [item, move]: the baseline's rule (no Recover on a Choice item, no status move on Assault Vest)
        self.fits = np.array([[move not in dex.moves or item not in dex.items or fits_item(dex, move, item)
                               for move in values["move"]] for item in values["item"]], bool).reshape(
                                   len(values["item"]), len(values["move"]))

    def _scores(self, species: str) -> List[np.ndarray]:
        """What is added to each field's logits for a species: the prior, and -inf for what it can't have."""
        if species not in self._tables:
            allowed = self.legality.details(species)
            prior = self.prior.details(species) if self.prior else [0.0] * len(FIELDS)
            self._tables[species] = [np.where(mask, np.float32(0) + extra, -np.inf).astype(np.float32)
                                     for mask, extra in zip(allowed, prior)]
        return self._tables[species]

    def _keep_what_fits(self, scores: np.ndarray, field: int, item: Optional[str], moves: set) -> None:
        """Moves that clash with the known item, or items that clash with a known move, are ruled out."""
        items, known = self.vocab.ids[ITEM], self.vocab.ids[MOVE]
        if field == MOVE and item in items:
            scores[~self.fits[items[item] - self.vocab.ranges[ITEM][0]]] = -np.inf
        elif field == ITEM:
            for move in moves:
                if move in known:
                    scores[~self.fits[:, known[move] - self.vocab.ranges[MOVE][0]]] = -np.inf

    def fill(self, partials: Sequence[Sequence[dict]], rng: np.random.Generator, temperature: float = 1.0,
             month: Optional[str] = None, rating: Optional[int] = DEFAULT_RATING, per_step: int = 1,
             refused: Optional[Sequence[Sequence[Set[str]]]] = None) -> List[Team]:
        """One team per partial team (dicts as in teams.jsonl, fewer than six is fine). `per_step` fields, of
        different Pokemon and at most one species, are drawn from each pass of the network: faster, less exact.
        `refused`: per team and Pokemon, items it is known not to hold (complete.py; the bot has no such need)."""
        count, vocab = len(partials), self.vocab
        rows = np.arange(count)
        names = [[slot["species"] for slot in partial] + [None] * (N_POKEMON - len(partial)) for partial in partials]
        kept = [[set(slot["moves"]) for slot in partial] + [set() for _ in range(N_POKEMON - len(partial))]
                for partial in partials]
        tokens = np.full((count, N_POKEMON, N_SLOTS), MASK, dtype=np.int64)
        for row, partial in enumerate(partials):
            encoded = vocab.encode(list(partial))
            tokens[row, :len(partial)] = np.where(encoded == UNKNOWN, MASK, encoded)[:len(partial)]
        values = [[{field: slot.get(field) for field in ("item", "ability", "tera")} for slot in partial]
                  + [{} for _ in range(N_POKEMON - len(partial))] for partial in partials]
        # Abilities are not drawn but stay MASK, as training hides them. UNKNOWN would tell the network that the ability
        # never showed in battle, which rules out the Pokemon that announce theirs (Zamazenta, Kyurem, Kingambit)
        to_draw = np.arange(N_SLOTS) != ABILITY
        months = np.full(count, vocab.month_id(month), np.int64)
        ratings = np.full(count, vocab.rating_id(rating), np.int64)
        total, of_species = np.zeros(count), np.zeros(count)
        prior = self.prior.species if self.prior else 0.0
        free_species = np.where(self.legality.species, np.float32(0) + prior, -np.inf)

        while (tokens[:, :, to_draw] == MASK).any():
            logits = self.network(tokens.reshape(count, -1), months, ratings).reshape(count, N_POKEMON, N_SLOTS, -1)
            confidence = np.full((count, N_POKEMON, len(FIELDS)), -np.inf)
            drawn = np.zeros((count, N_POKEMON, len(FIELDS)), np.int64)
            chosen_log = np.zeros((count, N_POKEMON, len(FIELDS)))
            slots = np.zeros((count, N_POKEMON, len(FIELDS)), np.int64)
            for field in range(len(FIELDS)):
                start, end = vocab.ranges[field]
                last = N_SLOTS if field == MOVE else field + 1
                hidden = tokens[:, :, field:last] == MASK
                left, slot = hidden.sum(-1), field + hidden.argmax(-1)
                if field == ABILITY:
                    left[:] = 0
                scores = logits[rows[:, None], np.arange(N_POKEMON), slot, start:end].astype(np.float64)
                for row in rows:
                    if field == SPECIES:
                        taken = {self.legality.dex.species[to_id(name)]["num"] for name in names[row] if name}
                        scores[row] += np.where(np.isin(self.legality.numbers, list(taken)), -np.inf, free_species)
                        continue
                    for pokemon, name in enumerate(names[row]):
                        if name is None:
                            left[row, pokemon] = 0          # its species first
                            continue
                        scores[row, pokemon] += self._scores(name)[field]
                        self._keep_what_fits(scores[row, pokemon], field, values[row][pokemon].get("item"), kept[row][pokemon])
                        if field == ITEM and refused and pokemon < len(refused[row]):
                            known = [vocab.ids[ITEM][item] - start for item in refused[row][pokemon] if item in vocab.ids[ITEM]]
                            scores[row, pokemon, known] = -np.inf
                        if field == MOVE:
                            used = [vocab.ids[MOVE][move] - start for move in kept[row][pokemon] if move in vocab.ids[MOVE]]
                            scores[row, pokemon, used] = -np.inf
                log_p = log_softmax(scores)
                # hidden moves share one distribution: a sure move among four hidden ones has 1/4 of it
                sure = np.minimum(np.exp(log_p.max(-1)) * np.maximum(left, 1), 1.0)
                confidence[:, :, field] = np.where(left > 0, sure, -np.inf)
                noise = rng.gumbel(size=log_p.shape)
                pick = (log_p / max(temperature, 1e-6) + (noise if temperature > 0 else 0.0)).argmax(-1)
                drawn[:, :, field], slots[:, :, field] = pick + start, slot
                chosen_log[:, :, field] = np.take_along_axis(log_p, pick[..., None], -1)[..., 0]

            best_field = confidence.argmax(-1)
            best = confidence.max(-1)
            for row in rows:
                species_drawn = False
                for pokemon in np.argsort(-best[row], kind="stable")[:per_step]:
                    field = best_field[row, pokemon]
                    if best[row, pokemon] == -np.inf or (field == SPECIES and species_drawn):
                        continue
                    slot, log_p = slots[row, pokemon, field], chosen_log[row, pokemon, field]
                    if log_p == -np.inf:    # nothing is legal: Ditto has no second move
                        tokens[row, pokemon, slot] = UNKNOWN
                        continue
                    token = drawn[row, pokemon, field]
                    value = vocab.value(field, token)
                    tokens[row, pokemon, slot] = token
                    total[row] += log_p
                    if field == SPECIES:
                        names[row][pokemon], species_drawn = value, True
                        of_species[row] += log_p
                    elif field == MOVE:
                        kept[row][pokemon].add(value)
                    else:
                        values[row][pokemon][FIELDS[field]] = value
        return [Team([{"species": name, **{key: own.get(key) for key in ("item", "ability", "tera")},
                       "moves": sorted(moves)} for name, own, moves in zip(names[row], values[row], kept[row])],
                     float(total[row]), float(of_species[row])) for row in rows]


class SpreadFinder:
    """What battles never show (EVs, nature, IVs) or misreport (the ability): the closest analysis set's, else usage's."""

    def __init__(self, builder: TeamBuilder) -> None:
        self.builder = builder

    def finish(self, slot: dict, rng) -> dict:
        builder, species = self.builder, slot["species"]
        spread = self._from_analysis(slot) or self._from_usage(slot, rng)
        options = spread.pop("abilities", []) or builder.dex.species[to_id(species)]["abilities"]
        used = builder.usage.details.get(species, {}).get("abilities", {})
        ability = slot["ability"] or weighted_choice(rng, builder._by_usage(
            [option for option in dict.fromkeys(options) if not builder.dex.abilities[option]["banned"]] or options, used))
        # what the rules force (Ogerpon's masks) may never have been revealed: the vocabulary can lack it
        entry = builder.dex.species[to_id(species)]
        item = slot["item"] or next(iter(entry["requiredItems"]), None)
        return builder.finish_set(species, {"moves": slot["moves"], "item": item, "tera": slot["tera"] or entry["requiredTera"],
                                            "ability": ability, **spread})

    def _from_analysis(self, slot: dict) -> Optional[dict]:
        best, best_score = None, 0.0
        for analysis in self.builder._usable_analyses(slot["species"]).values():
            shared = sum(any(move in options for options in analysis["moves"]) for move in slot["moves"])
            if shared < min(MOVES_FOR_ANALYSIS, len(slot["moves"])):
                continue
            teras = [to_id(tera) for tera in as_list(analysis.get("teratypes", []))]
            score = shared + 1.5 * (slot["item"] in analysis["item"]) + 0.5 * (slot["tera"] in teras)
            if score <= best_score:
                continue
            for nature in as_list(analysis["nature"]):
                for evs in as_list(analysis["evs"]):
                    values = {stat: evs.get(stat, 0) for stat in STATS}
                    spread = f"{nature}:{'/'.join(map(str, values.values()))}"
                    if score > best_score and self.builder._fits_moves(spread, slot["moves"]):
                        ivs = as_list(analysis["ivs"])[0] if analysis.get("ivs") else None
                        abilities = [to_id(ability) for ability in as_list(analysis.get("ability", []))]
                        best = {"nature": nature, "evs": values, "ivs": ivs, "abilities": abilities}
                        best_score = score
        return best

    def _from_usage(self, slot: dict, rng) -> dict:
        details = self.builder.usage.details.get(slot["species"])
        spreads = details["spreads"] if details else {}
        fitting = {spread: weight for spread, weight in spreads.items() if self.builder._fits_moves(spread, slot["moves"])}
        spread = weighted_choice(rng, fitting)
        if spread is None:
            special = any(self.builder.dex.moves[move]["attackStat"] == "spa" for move in slot["moves"])
            spread = "Timid:0/0/4/252/0/252" if special else "Jolly:0/252/4/0/0/252"
        nature, evs = spread.split(":")
        return {"nature": nature, "evs": dict(zip(STATS, map(int, evs.split("/"))))}


def parse_team(text: str, dex: Dex) -> List[dict]:
    """A partial team in Showdown's export format, or species separated by commas."""
    ids = {name: {to_id(entry["name"]): key for key, entry in getattr(dex, name).items()} for name in ("items", "abilities", "moves")}

    def known(table: str, name: str) -> str:
        if to_id(name) not in ids[table]:
            raise ValueError(f"{name}: not in {table}")
        return ids[table][to_id(name)]

    blocks = [block for block in re.split(r"\n\s*\n", text.strip()) if block.strip()]
    if len(blocks) == 1 and "\n" not in blocks[0]:
        blocks = [name for name in blocks[0].split(",") if name.strip()]
    team = []
    for block in blocks:
        lines = [line.strip() for line in block.strip().split("\n")]
        head, _, item = lines[0].partition(" @ ")
        head = re.sub(r"\s*\((M|F)\)\s*$", "", head)
        named = re.search(r"\(([^)]+)\)\s*$", head)
        species = named[1] if named else head
        if to_id(species) not in dex.species:
            raise ValueError(f"{species.strip()}: no such Pokemon")
        slot = {"species": dex.canonical(species), "item": known("items", item) if item else None,
                "ability": None, "tera": None, "moves": []}
        for line in lines[1:]:
            if line.startswith("Ability:"):
                slot["ability"] = known("abilities", line[8:])
            elif line.startswith("Tera Type:"):
                slot["tera"] = to_id(line[10:])
            elif line.startswith("-"):
                slot["moves"].append(known("moves", line[1:]))
        team.append(slot)
    return team


def check_partial(team: Sequence[dict], dex: Dex) -> None:
    if len(team) > N_POKEMON:
        raise ValueError(f"more than {N_POKEMON} Pokemon")
    entries = [dex.species[to_id(slot["species"])] for slot in team]
    if len({entry["num"] for entry in entries}) < len(entries):
        raise ValueError("the same species twice")
    for slot, entry in zip(team, entries):
        if entry["banned"]:
            raise ValueError(f"{slot['species']}: banned or not in {DEFAULT_FORMAT}")
        if len(slot["moves"]) > N_MOVES:
            raise ValueError(f"{slot['species']}: more than {N_MOVES} moves")
        wrong = [move for move in slot["moves"] if move not in entry["moves"]]
        if wrong or (slot["ability"] and slot["ability"] not in entry["abilities"]):
            raise ValueError(f"{slot['species']} cannot have {', '.join(wrong) or slot['ability']}")


class Generator:
    """The model, today's rules and usage, and the spreads: legal teams ready to import."""

    def __init__(self, checkpoint: Path, month: Optional[str] = None, strengths=(SPECIES_STRENGTH, DETAIL_STRENGTH),
                 network: Optional[Callable] = None) -> None:
        model, vocab, counts, _ = load_checkpoint(checkpoint)
        self.dex = load_dex()
        usage = load_usage(self.dex, month=month, cutoff=DEFAULT_CUTOFF)
        self.month = usage.month
        self.builder = TeamBuilder(usage, load_analysis_sets(), self.dex)
        self.spreads = SpreadFinder(self.builder)
        self.filler = TeamGenerator(network or torch_logits(model), vocab, Legality(vocab, self.dex),
                                    UsagePrior(vocab, counts, usage, *strengths))
        self.random = random.Random()

    def draw(self, partial: Sequence[dict], count: int, rng: np.random.Generator, temperature: float = 1.0,
             rating: Optional[int] = DEFAULT_RATING, per_step: int = 1) -> List[tuple]:
        """(team, its sets with spreads), before Showdown's validator."""
        self.random.seed(int(rng.integers(2 ** 32)))
        filled = self.filler.fill([partial] * count, rng, temperature, self.month, rating, per_step)
        return [(team, [self.spreads.finish(slot, self.random) for slot in team.slots]) for team in filled]

    def build(self, partial: Sequence[dict], count: int, seed: Optional[int] = None, **options) -> List[tuple]:
        """`count` legal teams: the ones Showdown refuses are drawn again, a few times."""
        rng = np.random.default_rng(seed)
        legal: List[tuple] = []
        for _ in range(ATTEMPTS):
            drawn = self.draw(partial, count - len(legal), rng, **options)
            legal += [one for one, problems in zip(drawn, validate([sets for _, sets in drawn])) if not problems]
            if len(legal) == count:
                return legal
        raise RuntimeError(f"only {len(legal)} legal teams out of {count} after {ATTEMPTS} attempts")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("core", nargs="?", default="", help="species to build around, separated by commas")
    parser.add_argument("--team", type=Path, help="a partial team in Showdown's export format instead")
    parser.add_argument("--ckpt", type=Path, required=True)
    parser.add_argument("-n", "--count", type=int, default=1)
    parser.add_argument("--seed", type=int)
    parser.add_argument("--temperature", type=float, default=1.0, help="below 1: more standard, above: more original")
    parser.add_argument("--rating", type=int, default=DEFAULT_RATING, help="players whose teams to imitate")
    parser.add_argument("--per-step", type=int, default=1, help="fields drawn per pass of the network")
    parser.add_argument("--month", help="usage month, YYYY-MM (default: the last one published)")
    args = parser.parse_args()
    generator = Generator(args.ckpt, args.month)
    try:
        text = args.team.read_text() if args.team else args.core
        partial = parse_team(text, generator.dex) if text.strip() else []
        check_partial(partial, generator.dex)
    except ValueError as error:
        parser.error(str(error))
    teams = generator.build(partial, args.count, args.seed, temperature=args.temperature, rating=args.rating,
                            per_step=args.per_step)
    print("\n\n\n".join(f"=== log-likelihood {team.log_likelihood:.1f} ===\n\n{export_team(sets)}" for team, sets in teams))


if __name__ == "__main__":
    main()
