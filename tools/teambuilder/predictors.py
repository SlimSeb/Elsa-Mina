"""
Everything evaluate.py scores, behind one call: `ranks(questions)`, the rank each hidden value gets.

A question hides some fields of a real team and asks for one field of one Pokemon. Every predictor gets the
same questions, so the same hidden fields, and ranks among what the rules allow (no second Great Tusk, no
move twice). A value a predictor cannot name is ranked last, at infinity.
"""

from __future__ import annotations

import math
from dataclasses import dataclass
from typing import Callable, Dict, List, Optional, Sequence

import numpy as np
import torch

from baseline import TeamBuilder
from counts import USAGE_TABLES, Counts, UsagePrior
from showdown import to_id
from tokens import FIRST_MOVE, MASK, MOVE, N_SLOTS, SPECIES, Legality, Vocab


@dataclass
class Question:
    team: int
    pokemon: int
    field: int
    hidden: np.ndarray      # [6, 8] bool
    targets: List[str]      # several for the hidden moves of a set, or several hidden species


def rank_of(scores: Dict[str, float], target: str) -> float:
    """Among equal scores, the middle place: a tie is not a hit."""
    score = scores.get(target)
    if score is None:
        return math.inf
    values = list(scores.values())
    return 1 + sum(other > score for other in values) + (values.count(score) - 1) / 2


class TextPredictor:
    """Ranks names, given the visible species of the team or the visible part of a set."""

    def __init__(self, species: Optional[Callable[[Sequence[str]], Dict[str, float]]],
                 details: Optional[Callable[[str, int, Sequence[str]], Dict[str, float]]]) -> None:
        self.species, self.details = species, details

    def ranks(self, teams: Sequence[dict], questions: Sequence[Question]) -> List[List[float]]:
        return [self._ranks(teams[question.team]["values"], question) for question in questions]

    def _ranks(self, values: np.ndarray, question: Question) -> List[float]:
        if question.field == SPECIES:
            scores = self.species([values[row][SPECIES] for row in range(6) if not question.hidden[row][SPECIES]])
        else:
            row = question.pokemon
            moves = [values[row][slot] for slot in range(FIRST_MOVE, N_SLOTS)
                     if values[row][slot] and not question.hidden[row][slot]]
            scores = {value: score for value, score in self.details(values[row][SPECIES], question.field, moves).items()
                      if question.field != MOVE or value not in moves}
        return [rank_of(scores, target) for target in question.targets]


def usage_predictor(builders: Dict[str, TeamBuilder], month: str) -> TextPredictor:
    builder = builders[month]
    return TextPredictor(builder.log_scores, lambda species, field, moves:
                         builder.usage.details.get(species, {}).get(USAGE_TABLES[field], {}))


def counter_predictor(counts: Counts, use_moves: bool = True) -> TextPredictor:
    return TextPredictor(None, lambda species, field, moves: counts.scores(species, field, moves if use_moves else ()))


class ModelPredictor:
    """`network` maps numpy (tokens, month, rating) to logits: PyTorch's or ONNX Runtime's."""

    def __init__(self, network: Callable, vocab: Vocab, legality: Legality, prior: Optional[UsagePrior] = None,
                 batch: int = 512) -> None:
        self.network, self.vocab, self.legality, self.prior, self.batch = network, vocab, legality, prior, batch

    def ranks(self, teams: Sequence[dict], questions: Sequence[Question]) -> List[List[float]]:
        results: List[List[float]] = []
        for start in range(0, len(questions), self.batch):
            part = questions[start:start + self.batch]
            tokens = np.stack([np.where(question.hidden, MASK, teams[question.team]["tokens"]) for question in part])
            months = np.array([teams[question.team]["month"] for question in part])
            ratings = np.array([teams[question.team]["rating_id"] for question in part])
            slots = np.array([question.pokemon * N_SLOTS + (FIRST_MOVE if question.field == MOVE else question.field)
                              for question in part])
            if any(question.field == MOVE for question in part):    # read a hidden move slot, not a visible one
                for row, question in enumerate(part):
                    if question.field == MOVE:
                        slots[row] += int(np.argmax(question.hidden[question.pokemon][FIRST_MOVE:]))
            logits = self.network(tokens.reshape(len(part), -1), months, ratings, slots)
            results += [self._ranks(row, shown, teams[question.team]["values"], question)
                        for row, shown, question in zip(logits, tokens, part)]
        return results

    def _ranks(self, logits: np.ndarray, shown: np.ndarray, values: np.ndarray, question: Question) -> List[float]:
        field, (start, end) = question.field, self.vocab.ranges[question.field]
        scores = logits[start:end].astype(np.float64)
        if field == SPECIES:
            allowed = self.legality.species.copy()
            for row in range(6):
                if not question.hidden[row][SPECIES]:
                    entry = self.legality.dex.species.get(to_id(values[row][SPECIES]))
                    allowed &= self.legality.numbers != (entry["num"] if entry else -2)
            correction = self.prior.species if self.prior else 0.0
        else:
            species = values[question.pokemon][SPECIES]
            allowed = self.legality.details(species)[field].copy()
            if field == MOVE:
                known = shown[question.pokemon][FIRST_MOVE:]
                allowed[[token - start for token in known if token >= start]] = False
            correction = self.prior.details(species)[field] if self.prior else 0.0
        scores = np.where(allowed, scores + correction, -np.inf)
        ranks = []
        for target in question.targets:
            token = self.vocab.ids[field].get(target)
            score = -np.inf if token is None else scores[token - start]
            ranks.append(math.inf if score == -np.inf
                         else float(1 + (scores > score).sum() + ((scores == score).sum() - 1) / 2))
        return ranks


def torch_network(model) -> Callable:
    """Logits of one slot per team: scoring only looks at the hidden field."""
    device = next(model.parameters()).device

    @torch.no_grad()
    def run(tokens, months, ratings, slots) -> np.ndarray:
        send = lambda array: torch.from_numpy(np.asarray(array, dtype=np.int64)).to(device)
        encoded = model.encode(send(tokens), send(months), send(ratings))
        return model.logits(encoded[torch.arange(len(tokens), device=device), send(slots)]).float().cpu().numpy()
    return run


def prepare(teams: Sequence[dict], vocab: Vocab, dex, month_of: Callable) -> List[dict]:
    """Teams with their true values and tokens side by side, slot by slot."""
    prepared = []
    for team in teams:
        values = np.full((6, N_SLOTS), None, dtype=object)
        for row, slot in zip(values, team["team"]):
            row[:FIRST_MOVE] = slot["species"], slot["item"], slot["ability"], slot["tera"]
            entry = dex.species[to_id(slot["species"])]
            moves = [move for move in slot["moves"] if move in entry["moves"]]
            row[FIRST_MOVE:FIRST_MOVE + len(moves)] = moves
        prepared.append({"values": values, "tokens": vocab.encode(team["team"], dex),
                         "month": vocab.month_id(month_of(team["first"])), "rating_id": vocab.rating_id(team["rating"])})
    return prepared
