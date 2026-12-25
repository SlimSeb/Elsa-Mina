"""
The time split every model of this folder trains and is measured on.

    python splits.py        # data/gen9ou/sides.jsonl -> data/gen9ou/splits/{train,val,test}.jsonl

- train: battles before October 2026; val: October; test: from November 2026 on.
- The battles are put together again inside each period. teams.jsonl merges all of a player's battles, so
  a team first seen in September can hold what only a November battle revealed: never train on it.
- The win predictor (phase 3) must cut sides.jsonl with the same `period_of`, or what one model
  learned leaks into the measure of the other.
"""

from __future__ import annotations

import argparse
import json
from collections import defaultdict
from datetime import datetime, timezone
from pathlib import Path
from typing import Dict, List, Sequence, Tuple

from extract import merge_teams, write_lines
from showdown import DATA, DEFAULT_FORMAT

VAL_FROM = "2026-10"
TEST_FROM = "2026-11"
PERIODS = ("train", "val", "test")


def month_of(time: float) -> str:
    return datetime.fromtimestamp(time, timezone.utc).strftime("%Y-%m")


def period_of(time: float) -> str:
    month = month_of(time)
    return "train" if month < VAL_FROM else "val" if month < TEST_FROM else "test"


def six_of(team: dict) -> Tuple[str, ...]:
    return tuple(sorted(slot["species"] for slot in team["team"]))


def known_fields(team: dict) -> int:
    return sum(len(slot["moves"]) + sum(slot[key] is not None for key in ("item", "ability", "tera"))
               for slot in team["team"])


def distinct_sixes(teams: Sequence[dict]) -> List[dict]:
    """Each set of six species once, by its most revealed team (the first of them on a tie)."""
    best: Dict[tuple, dict] = {}
    for team in teams:
        six = six_of(team)
        if six not in best or known_fields(team) > known_fields(best[six]):
            best[six] = team
    return sorted(best.values(), key=lambda team: team["first"])


def split_sides(path: Path) -> Dict[str, List[dict]]:
    """Teams merged within each period. Lines stay text until their player's turn: parsed all at
    once, 300,000 sides take gigabytes."""
    lines: Dict[Tuple[str, str], List[str]] = defaultdict(list)
    with open(path, encoding="utf-8") as file:
        for line in file:
            head = json.loads(line[:line.index(',"team":[')] + "}")
            lines[(period_of(head["time"]), head["player"])].append(line)
    teams: Dict[str, List[dict]] = {period: [] for period in PERIODS}
    for (period, _), own in lines.items():
        teams[period] += merge_teams(map(json.loads, own))
    return {period: sorted(merged, key=lambda team: (team["first"], team["player"]))
            for period, merged in teams.items()}


def load_split(period: str, fmt: str = DEFAULT_FORMAT) -> List[dict]:
    path = DATA / fmt / "splits" / f"{period}.jsonl"
    if not path.exists():
        raise SystemExit(f"{path} is missing: run `python splits.py`")
    with open(path, encoding="utf-8") as file:
        return [json.loads(line) for line in file]


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--format", default=DEFAULT_FORMAT)
    args = parser.parse_args()
    folder = DATA / args.format
    (folder / "splits").mkdir(exist_ok=True)
    seen_sixes: set = set()
    seen_players: set = set()
    for period, teams in split_sides(folder / "sides.jsonl").items():
        write_lines(folder / "splits" / f"{period}.jsonl", teams)
        sixes, players = {six_of(team) for team in teams}, {team["player"] for team in teams}
        print(f"{period:<6} {len(teams)} teams, {len(sixes)} sixes ({len(sixes - seen_sixes)} new), "
              f"{len(players)} players ({len(players - seen_players)} new)")
        if period == "train":
            seen_sixes, seen_players = sixes, players


if __name__ == "__main__":
    main()
