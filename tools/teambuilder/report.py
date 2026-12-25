"""
What generated teams look like, next to the baseline's and to real ones.

    python report.py --ckpt runs/base/best.pt -n 300              # October's teams as the reference
    python report.py --ckpt runs/base/best.pt -n 300 --samples 10 # and ten of them, unpicked, to read
    python report.py --ckpt runs/base/best.pt --onnx export/base/teambuilder.onnx --speed   # time and memory

Real teams are the period's with all 24 moves revealed: long battles, or teams played a lot.
"Distance to usage" is the total variation between a field's values and Smogon's, over the same species.
"""

from __future__ import annotations

import argparse
import random
import resource
import sys
import time
from collections import Counter
from itertools import combinations
from pathlib import Path
from typing import Dict, List, Sequence

import numpy as np

from baseline import export_team
from counts import USAGE_TABLES
from generate import DETAIL_STRENGTH, SPECIES_STRENGTH, Generator
from showdown import to_id, validate
from splits import distinct_sixes, load_split
from stats import Usage
from tokens import FIELDS

REMOVAL = {"defog", "rapidspin", "mortalspin", "tidyup"}


def as_ids(sets: Sequence[dict]) -> List[dict]:
    """A finished team, as in teams.jsonl."""
    return [{"species": one["species"], "item": to_id(one["item"]) or None, "ability": to_id(one["ability"]),
             "tera": to_id(one["teraType"]), "moves": [to_id(move) for move in one["moves"]]} for one in sets]


def six(team: Sequence[dict]) -> tuple:
    return tuple(sorted(slot["species"] for slot in team))


def distance_to_usage(teams: Sequence[Sequence[dict]], usage: Usage) -> Dict[str, float]:
    distances = {}
    for field, table in USAGE_TABLES.items():
        ours, theirs = Counter(), Counter()
        for slot in (slot for team in teams for slot in team if slot["species"] in usage.details):
            values = slot["moves"] if FIELDS[field] == "move" else [slot[FIELDS[field]]]
            values = [value for value in values if value]
            used = usage.details[slot["species"]][table]
            total = sum(used.values())
            if not values or not total:
                continue
            for value in values:
                ours[value] += 1
            for value, count in used.items():
                theirs[value] += len(values) * count / total
        size = max(sum(ours.values()), 1)
        distances[FIELDS[field]] = sum(abs(ours[value] - theirs[value]) for value in set(ours) | set(theirs)) / (2 * size)
    share, played = usage.share, Counter(slot["species"] for team in teams for slot in team)
    total = sum(share.values())
    distances["species"] = 0.5 * sum(abs(played[name] / (6 * len(teams)) - share.get(name, 0) / total)
                                     for name in set(played) | set(share))
    return distances


def describe(teams: Sequence[Sequence[dict]], train_sixes: set, generator: Generator) -> Dict[str, float]:
    sixes = [six(team) for team in teams]
    moves = [{move for slot in team for move in slot["moves"]} for team in teams]
    slots = [slot for team in teams for slot in team if slot["item"]]
    pairs = random.Random(0).sample(list(combinations(sixes, 2)), min(20000, len(sixes) * (len(sixes) - 1) // 2))
    return {
        "teams": len(teams),
        "distinct sixes": len(set(sixes)) / len(sixes),
        "different species": len({species for team in sixes for species in team}),
        "species two teams share": sum(len(set(one) & set(other)) for one, other in pairs) / len(pairs),
        "sixes copied from training": sum(team in train_sixes for team in sixes) / len(sixes),
        "without Stealth Rock": sum("stealthrock" not in own for own in moves) / len(teams),
        "without hazard removal": sum(not own & REMOVAL for own in moves) / len(teams),
        "two Stealth Rock or more": sum(sum("stealthrock" in slot["moves"] for slot in team) > 1 for team in teams) / len(teams),
        "sets whose moves clash with the item": sum(
            not all(generator.builder._fits_item(move, slot["item"]) for move in slot["moves"]) for slot in slots) / len(slots),
        **{f"distance to usage, {name}": value for name, value in distance_to_usage(teams, generator.builder.usage).items()},
    }


def legality(drawn: Sequence[Sequence[dict]]) -> tuple:
    problems = validate(list(drawn))
    reasons = Counter(problem for own in problems for problem in own)
    return sum(not own for own in problems) / len(drawn), reasons


def speed(args: argparse.Namespace) -> None:
    from export_onnx import onnx_logits, session
    peak = lambda: resource.getrusage(resource.RUSAGE_SELF).ru_maxrss / (2**20 if sys.platform == "darwin" else 2**10)
    generator = Generator(args.ckpt, network=onnx_logits(session(args.onnx)))
    print(f"loaded: peak {peak():.0f} MiB (Python, PyTorch and Showdown's tables included)")
    for count, per_step in ((1, 1), (1, 4), (64, 1), (64, 4)):
        started = time.perf_counter()
        generator.filler.fill([[]] * count, np.random.default_rng(0), per_step=per_step)
        seconds = time.perf_counter() - started
        print(f"{count} teams, {per_step} fields per pass: {1000 * seconds / count:.0f} ms a team, peak {peak():.0f} MiB")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--ckpt", type=Path, required=True)
    parser.add_argument("-n", "--count", type=int, default=300)
    parser.add_argument("--split", choices=("val", "test"), default="val", help="where the real teams come from")
    parser.add_argument("--seed", type=int, default=0)
    parser.add_argument("--temperature", type=float, default=1.0)
    parser.add_argument("--per-step", type=int, default=1)
    parser.add_argument("--samples", type=int, default=0)
    parser.add_argument("--onnx", type=Path)
    parser.add_argument("--speed", action="store_true")
    args = parser.parse_args()
    if args.speed:
        return speed(args)
    generator = Generator(args.ckpt)
    rng = lambda: np.random.default_rng(args.seed)
    options = {"temperature": args.temperature, "per_step": args.per_step}
    drawn = generator.draw([], args.count, rng(), **options)
    unprimed = Generator(args.ckpt, strengths=(0.0, 0.0)).draw([], args.count, rng(), **options)
    baseline_rng = random.Random(args.seed)
    groups = {"model": [sets for _, sets in drawn], "no usage prior": [sets for _, sets in unprimed],
              "baseline": [generator.builder._draw([], baseline_rng, 1.0) for _ in range(args.count)]}
    train_sixes = {six(team["team"]) for team in load_split("train")}
    real = [team["team"] for team in distinct_sixes(load_split(args.split))
            if all(len(slot["moves"]) == 4 for slot in team["team"])]
    columns = {name: describe([as_ids(sets) for sets in teams], train_sixes, generator) for name, teams in groups.items()}
    columns["real"] = describe(real, train_sixes, generator)
    for name, teams in groups.items():
        columns[name]["legal before any redraw"], reasons = legality(teams)
        for reason, count in reasons.most_common(3):
            print(f"{name}, refused {count} times: {reason}")
    print(f"{'':<38}" + "".join(f"{name:>16}" for name in columns))
    for row in columns["model"]:
        print(f"{row:<38}" + "".join(f"{columns[name].get(row, float('nan')):>16.3g}" for name in columns))
    scores = np.array([team.log_likelihood for team, _ in drawn])
    print(f"log-likelihood: median {np.median(scores):.1f}, 5% to 95% {np.quantile(scores, .05):.1f} to {np.quantile(scores, .95):.1f}")
    for index, (team, sets) in enumerate(drawn[:args.samples], 1):
        print(f"\n=== {index}: log-likelihood {team.log_likelihood:.1f} ===\n\n{export_team(sets)}")


if __name__ == "__main__":
    main()
