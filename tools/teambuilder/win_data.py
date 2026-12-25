"""
Battles for the win predictor: both teams as known BEFORE the battle, both ratings, who won.

What a battle reveals depends on how it went (the winner's last Pokemon stays unseen, the loser's sets come
out), so a team never holds what its own battle showed: only its six species (team preview), and what the same
player's earlier battles with that team had revealed.
"""

from __future__ import annotations

import json
from collections import defaultdict
from pathlib import Path
from typing import Dict, List

import numpy as np

from extract import merge_sets
from splits import PERIODS, period_of
from tokens import N_TOKENS, Vocab


def known_before(sides: List[dict]) -> List[List[dict]]:
    """One player's sides, oldest first -> what each one's team was known to hold when its battle began."""
    current: Dict[tuple, List[dict]] = {}
    before = []
    for side in sides:
        key = tuple(slot["species"] for slot in side["team"])
        blank = [{"species": name, "item": None, "ability": None, "tera": None, "moves": []} for name in key]
        before.append(current.get(key, blank))
        merged = merge_sets(current[key], side["team"]) if key in current else None
        current[key] = merged or side["team"]
    return before


def load_battles(path: Path, vocab: Vocab, dex) -> Dict[str, Dict[str, np.ndarray]]:
    """period -> teams [n, 2, 48], ratings [n, 2], won by the first [n], weight [n],
    players [n, 2], cluster [n] (the more active of the two)."""
    by_player: Dict[str, List[str]] = defaultdict(list)
    with open(path, encoding="utf-8") as file:
        for line in file:
            by_player[json.loads(line[:line.index(',"team":[')] + "}")["player"]].append(line)
    sides: Dict[str, dict] = defaultdict(dict)
    for number, own in enumerate(by_player.values()):
        parsed = sorted(map(json.loads, own), key=lambda side: (side["time"], side["replay"]))
        times: Dict[tuple, int] = defaultdict(int)
        for side, team in zip(parsed, known_before(parsed)):
            six = tuple(slot["species"] for slot in side["team"])
            times[six] += 1
            sides[side["replay"]][side["side"]] = (vocab.encode(team, dex).reshape(-1).astype(np.int16), side["rating"],
                                                   side["won"], side["time"], number, times[six], len(parsed))
    rows: Dict[str, list] = {period: [] for period in PERIODS}
    for pair in sides.values():
        if len(pair) < 2:
            continue
        one, two = pair["p1"], pair["p2"]
        if one[1] is None or two[1] is None or one[2] is None or one[2] == two[2]:
            continue
        # a player's n-th battle with a team counts 1 / sqrt(n): the team is measured, not its owner
        weight = (one[5] * two[5]) ** -0.25
        cluster = one[4] if one[6] >= two[6] else two[4]
        rows[period_of(one[3])].append((np.stack([one[0], two[0]]), (one[1], two[1]), one[2], weight, cluster, one[3],
                                        (one[4], two[4])))
    battles = {}
    for period, own in rows.items():
        own.sort(key=lambda row: row[5])
        battles[period] = {"teams": np.stack([row[0] for row in own]) if own else np.zeros((0, 2, N_TOKENS), np.int16),
                           "ratings": np.array([row[1] for row in own], np.float32).reshape(-1, 2),
                           "won": np.array([row[2] for row in own], np.float32),
                           "weight": np.array([row[3] for row in own], np.float32),
                           "cluster": np.array([row[4] for row in own], np.int64),
                           "players": np.array([row[6] for row in own], np.int64).reshape(-1, 2)}
    return battles
