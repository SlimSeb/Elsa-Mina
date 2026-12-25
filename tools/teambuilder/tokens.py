"""
A team as 48 tokens: 6 Pokemon x (species, item, ability, Tera type, 4 moves), and what each may hold.

Everything here is outside the network and to be ported to C#. The vocabulary, special tokens and layout
are written next to the weights (`Vocab.spec`), so a port reads them instead of copying constants.

- UNKNOWN: not revealed, nothing is asked. MASK: to fill in. OTHER_<field>: a value too rare for the
  vocabulary, which can be read but never predicted.
- The four move slots are a set, and so are the six Pokemon: the network gives the same logits to the
  masked slots of a Pokemon (model.py), so writing the moves in any order changes nothing.
"""

from __future__ import annotations

from collections import Counter
from typing import Dict, List, Optional, Sequence

import numpy as np

from showdown import Dex, to_id
from splits import month_of

SPEC_VERSION = 1
FIELDS = ("species", "item", "ability", "tera", "move")
SPECIES, ITEM, ABILITY, TERA, MOVE = range(5)
SLOT_FIELDS = (SPECIES, ITEM, ABILITY, TERA, MOVE, MOVE, MOVE, MOVE)
N_POKEMON, N_SLOTS, N_MOVES, FIRST_MOVE = 6, len(SLOT_FIELDS), 4, 4
N_TOKENS = N_POKEMON * N_SLOTS
UNKNOWN, MASK, FIRST_OTHER = 0, 1, 2
FIRST_VALUE = FIRST_OTHER + len(FIELDS)
MIN_COUNT = 3                                   # teams a value must appear in to get its own token
RATING_EDGES = (1500, 1600, 1700, 1800, 1900)   # bucket 0 is "unknown", 1 is below 1500


def slot_values(slot: dict) -> List[tuple]:
    pairs = [(SPECIES, slot["species"]), (ITEM, slot["item"]), (ABILITY, slot["ability"]), (TERA, slot["tera"])]
    return [(field, value) for field, value in pairs if value] + [(MOVE, move) for move in slot["moves"]]


class Vocab:
    def __init__(self, values: Dict[str, List[str]], months: Sequence[str]) -> None:
        self.values = {field: list(values[field]) for field in FIELDS}
        self.months = list(months)
        self.ranges: List[tuple] = []           # field -> [first id, end)
        self.ids: List[Dict[str, int]] = []
        start = FIRST_VALUE
        for field in FIELDS:
            self.ids.append({value: start + index for index, value in enumerate(self.values[field])})
            self.ranges.append((start, start + len(self.values[field])))
            start = self.ranges[-1][1]
        self.size = start

    @classmethod
    def build(cls, teams: Sequence[dict], min_count: int = MIN_COUNT) -> "Vocab":
        counts = [Counter() for _ in FIELDS]
        for team in teams:
            for field, value in {pair for slot in team["team"] for pair in slot_values(slot)}:
                counts[field][value] += 1
        values = {name: sorted(value for value, count in counts[field].items() if count >= min_count)
                  for field, name in enumerate(FIELDS)}
        months = sorted({month_of(team[key]) for team in teams for key in ("first", "last")})
        return cls(values, months)

    # ---- tokens
    def id(self, field: int, value: Optional[str]) -> int:
        return UNKNOWN if not value else self.ids[field].get(value, FIRST_OTHER + field)

    def value(self, field: int, token: int) -> Optional[str]:
        start, end = self.ranges[field]
        return self.values[FIELDS[field]][token - start] if start <= token < end else None

    def encode(self, team: Sequence[dict], dex: Optional[Dex] = None) -> np.ndarray:
        """[6, 8]. With `dex`, moves the species cannot have (an Illusion that never broke) are unknown."""
        tokens = np.full((N_POKEMON, N_SLOTS), UNKNOWN, dtype=np.int64)
        for row, slot in zip(tokens, team):
            row[SPECIES] = self.id(SPECIES, slot["species"])
            for field, key in ((ITEM, "item"), (ABILITY, "ability"), (TERA, "tera")):
                row[field] = self.id(field, slot[key])
            entry = dex.species.get(to_id(slot["species"])) if dex else None
            moves = [move for move in slot["moves"] if entry is None or move in entry["moves"]]
            row[FIRST_MOVE:FIRST_MOVE + len(moves)] = [self.id(MOVE, move) for move in moves]
        return tokens

    # ---- conditioning
    def month_id(self, month: Optional[str]) -> int:
        """0 is unknown. A month after the training data counts as its last one."""
        if month is None:
            return 0
        return 1 + max(0, sum(known <= month for known in self.months) - 1)

    @staticmethod
    def rating_id(rating: Optional[int]) -> int:
        return 0 if rating is None else 1 + sum(rating >= edge for edge in RATING_EDGES)

    # ---- the file next to the weights
    def spec(self) -> dict:
        return {
            "spec_version": SPEC_VERSION,
            "layout": {"pokemon": N_POKEMON, "slots": [FIELDS[field] for field in SLOT_FIELDS],
                       "token_index": "pokemon * 8 + slot"},
            "special_tokens": {"unknown": UNKNOWN, "mask": MASK,
                               "other": {field: FIRST_OTHER + index for index, field in enumerate(FIELDS)}},
            "vocab_size": self.size,
            "vocab": {field: {"first_id": self.ranges[index][0], "values": self.values[field]}
                      for index, field in enumerate(FIELDS)},
            "months": {"unknown": 0, "first_id": 1, "values": self.months, "later": "use the last one"},
            "ratings": {"unknown": 0, "first_id": 1, "edges": list(RATING_EDGES)},
        }

    @classmethod
    def from_spec(cls, spec: dict) -> "Vocab":
        if spec["spec_version"] != SPEC_VERSION:
            raise ValueError(f"spec version {spec['spec_version']}, this code reads {SPEC_VERSION}")
        return cls({field: spec["vocab"][field]["values"] for field in FIELDS}, spec["months"]["values"])


class Legality:
    """Which tokens each species' fields may take, from Showdown's dex. The weights know nothing of
    it: after a ban, only this changes. Without `bans` (scoring past months) only impossible sets are refused."""

    def __init__(self, vocab: Vocab, dex: Dex, bans: bool = True) -> None:
        self.vocab, self.dex, self.bans = vocab, dex, bans
        self.numbers = np.array([self._number(name) for name in vocab.values["species"]])
        self.species = np.array([to_id(name) in dex.species and not (bans and dex.species[to_id(name)]["banned"])
                                 for name in vocab.values["species"]])
        self._usable = [np.zeros(0, bool)] + [
            np.array([value in table and not (bans and table[value]["banned"]) for value in vocab.values[name]], bool)
            for name, table in (("item", dex.items), ("ability", dex.abilities))]
        self._usable += [np.ones(len(vocab.values["tera"]), bool),
                         np.array([move in dex.moves and not (bans and dex.moves[move]["banned"])
                                   for move in vocab.values["move"]], bool)]
        self._details: Dict[str, List[np.ndarray]] = {}

    def _number(self, name: str) -> int:
        entry = self.dex.species.get(to_id(name))
        return entry["num"] if entry else -1

    def details(self, name: str) -> List[np.ndarray]:
        """Allowed values of each field for a species, whether or not the vocabulary has it."""
        if name not in self._details:
            entry = self.dex.species.get(to_id(name))
            allowed = [mask.copy() for mask in self._usable]
            if entry:
                self._keep(allowed, ABILITY, entry["abilities"])
                self._keep(allowed, MOVE, entry["moves"])
                if entry["requiredItems"]:
                    self._keep(allowed, ITEM, entry["requiredItems"])
                if entry["requiredTera"]:
                    self._keep(allowed, TERA, [entry["requiredTera"]])
            self._details[name] = allowed
        return self._details[name]

    def _keep(self, allowed: List[np.ndarray], field: int, values: Sequence[str]) -> None:
        kept = np.zeros_like(allowed[field])
        start = self.vocab.ranges[field][0]
        kept[[self.vocab.ids[field][value] - start for value in values if value in self.vocab.ids[field]]] = True
        allowed[field] &= kept

    def forced(self, name: str, field: int) -> bool:
        """Only one value is possible by the rules (Gholdengo's ability, Ogerpon-Wellspring's mask)."""
        entry = self.dex.species.get(to_id(name))
        if not entry:
            return False
        return {ITEM: len(entry["requiredItems"]) == 1, ABILITY: len(set(entry["abilities"])) == 1,
                TERA: entry["requiredTera"] is not None}.get(field, False)
