"""
What counting the training teams already gives, without a network.

- `Counts`: how often each species has each value, and which values of a set are revealed together.
  Its `scores` is the conditional counter the model must beat: naive Bayes on the species and the moves.
- `UsagePrior`: how much more (or less) Smogon's last month uses a value than the training teams showed it.
  Added to the logits, it corrects what battles reveal too often or too rarely, and follows the metagame
  after the training data ends.
"""

from __future__ import annotations

from collections import Counter, defaultdict
from typing import Dict, List, Optional, Sequence

import numpy as np

from splits import six_of
from stats import Usage
from tokens import ABILITY, FIELDS, ITEM, MOVE, SPECIES, TERA, Vocab, slot_values

EVIDENCE_SMOOTHING = 5.0    # teams' worth of "this move says nothing about the item"
PRIOR_SMOOTHING = 20.0      # reveals' worth of "this species is like the others" / "usage is right"
FLOOR = 1e-3
MAX_CORRECTION = 4.0
USAGE_TABLES = {ITEM: "items", ABILITY: "abilities", TERA: "teras", MOVE: "moves"}


def team_weights(teams: Sequence[dict]) -> np.ndarray:
    """A set of six played by n teams counts sqrt(n) times, not n."""
    copies = Counter(six_of(team) for team in teams)
    return np.array([copies[six_of(team)] ** -0.5 for team in teams])


class Counts:
    def __init__(self) -> None:
        self.teams = 0.0
        self.species: Dict[str, float] = defaultdict(float)
        self.values: List[Dict[str, Dict[str, float]]] = [defaultdict(lambda: defaultdict(float)) for _ in FIELDS]
        self.overall: List[Dict[str, float]] = [defaultdict(float) for _ in FIELDS]
        # species -> field -> move -> value -> sets that revealed both
        self.together: Dict[tuple, Dict[str, Dict[str, float]]] = defaultdict(lambda: defaultdict(lambda: defaultdict(float)))

    @classmethod
    def of(cls, teams: Sequence[dict], weights: Optional[Sequence[float]] = None) -> "Counts":
        counts = cls()
        for team, weight in zip(teams, weights if weights is not None else np.ones(len(teams))):
            weight = float(weight)
            counts.teams += weight
            for slot in team["team"]:
                counts.species[slot["species"]] += weight
                for field, value in slot_values(slot)[1:]:
                    counts.values[field][slot["species"]][value] += weight
                    counts.overall[field][value] += weight
                    for move in slot["moves"]:
                        if value != move:
                            counts.together[slot["species"], field][move][value] += weight
        return counts

    def scores(self, species: str, field: int, moves: Sequence[str] = ()) -> Dict[str, float]:
        """log P(value | species) plus, for each known move, how much more often it comes with the value."""
        own = self.values[field].get(species)
        if not own:
            return {value: np.log(count) for value, count in self.overall[field].items()}
        scores = {value: np.log(count) for value, count in own.items() if value not in moves}
        total = sum(own.values())
        for move in moves:
            pairs = self.together[species, field].get(move)
            if not pairs:
                continue
            share = sum(pairs.values()) / total
            for value in scores:
                scores[value] += np.log((pairs.get(value, 0.0) + EVIDENCE_SMOOTHING * share)
                                        / (own[value] + EVIDENCE_SMOOTHING))
        return scores

    # ---- kept with the weights: what the usage prior divides by
    def shares(self) -> dict:
        return {"teams": self.teams, "species": dict(self.species),
                "values": {FIELDS[field]: {species: dict(values) for species, values in self.values[field].items()}
                           for field in USAGE_TABLES}}

    @classmethod
    def from_shares(cls, shares: dict) -> "Counts":
        counts = cls()
        counts.teams = shares["teams"]
        counts.species.update(shares["species"])
        for field in USAGE_TABLES:
            for species, values in shares["values"][FIELDS[field]].items():
                for value, count in values.items():
                    counts.values[field][species][value] = count
                    counts.overall[field][value] += count
        return counts


class UsagePrior:
    """Added to the logits: strength x log(usage share / training share), 0 without usage."""

    def __init__(self, vocab: Vocab, counts: Counts, usage: Usage, species_strength: float = 1.0,
                 detail_strength: float = 1.0) -> None:
        self.vocab, self.counts, self.usage = vocab, counts, usage
        self.detail_strength = detail_strength
        names = vocab.values["species"]
        # shares of teams: a species absent from the usage gets the floor, not zero
        usage_share = np.array([usage.share.get(name, 0.0) for name in names]) + FLOOR / 10
        train_share = np.array([counts.species[name] for name in names]) / max(counts.teams, 1e-9) + FLOOR / 10
        self.species = species_strength * self._log_ratio(usage_share, train_share)
        self._details: Dict[str, List[np.ndarray]] = {}

    @staticmethod
    def _log_ratio(usage: np.ndarray, train: np.ndarray) -> np.ndarray:
        return np.clip(np.log(usage / train), -MAX_CORRECTION, MAX_CORRECTION).astype(np.float32)

    def details(self, species: str) -> List[np.ndarray]:
        """[unused, item, ability, tera, move] corrections over each field's vocabulary."""
        if species not in self._details:
            self._details[species] = [np.zeros(0, np.float32)] + [
                self._correction(species, field) for field in range(1, len(FIELDS))]
        return self._details[species]

    def _correction(self, species: str, field: int) -> np.ndarray:
        values = self.vocab.values[FIELDS[field]]
        used = self.usage.details.get(species, {}).get(USAGE_TABLES[field], {})
        if not used or self.detail_strength == 0:
            return np.zeros(len(values), np.float32)
        target = self._shares(used, values)
        # few reveals: the network only knows what is common on every species, so divide by that
        overall = self._shares(self.counts.overall[field], values)
        own = self.counts.values[field].get(species, {})
        train = (np.array([own.get(value, 0.0) for value in values]) + PRIOR_SMOOTHING * overall)
        if not train.any():     # nothing ever revealed: nothing to divide by
            return np.zeros(len(values), np.float32)
        train /= train.sum()
        return self.detail_strength * self._log_ratio(target + FLOOR, train + FLOOR)

    @staticmethod
    def _shares(counts: Dict[str, float], values: Sequence[str]) -> np.ndarray:
        shares = np.array([counts.get(value, 0.0) for value in values])
        return shares / max(shares.sum(), 1e-9)
