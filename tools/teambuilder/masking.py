"""
What training hides, and the loss on it.

Each team of a batch gets one of these, so that every state the generator goes through was seen:
- fields: a few revealed fields, or a random share of them (fix this set);
- pokemon: one to six whole Pokemon (finish these four, build around this one, start from nothing), the
  others with their sets or, often, only their species (which is all that is known at first);
- sets: every species shown, the sets of one to six Pokemon hidden.

A loss is only computed on fields that were revealed. A hidden Pokemon is hidden whole, so that the
pattern of its unrevealed fields gives nothing away. Unrevealed fields are shown as UNKNOWN or, for half of
the teams, as MASK like the hidden ones: generating means every unknown field is a MASK.
"""

from __future__ import annotations

from typing import Tuple

import torch
import torch.nn.functional as F

from tokens import FIELDS, FIRST_MOVE, FIRST_VALUE, MASK, N_MOVES, N_POKEMON, N_SLOTS, SLOT_FIELDS, SPECIES, UNKNOWN

IGNORED = -100
FEW_FIELDS, SHARE, POKEMON, SETS = range(4)
MODES = (0.25, 0.20, 0.35, 0.20)
HIDDEN_POKEMON = (0.35, 0.15, 0.15, 0.10, 0.15, 0.10)   # P(1..6 Pokemon hidden)
SPECIES_ONLY = 0.4          # the Pokemon still shown only have their species
UNKNOWN_AS_MASK = 0.5
SPECIES_WEIGHT = 2.0


def _choose(count: torch.Tensor, scores: torch.Tensor) -> torch.Tensor:
    """In each row, the `count` entries with the highest scores."""
    return scores.argsort(-1, descending=True).argsort(-1) < count[:, None]


def hide(teams: torch.Tensor, generator: torch.Generator) -> Tuple[torch.Tensor, torch.Tensor]:
    """[B, 6, 8] true tokens -> what the network sees and what it must find (IGNORED elsewhere)."""
    batch = teams.shape[0]
    rand = lambda *shape: torch.rand(batch, *shape, generator=generator)
    draw = lambda weights: torch.multinomial(torch.tensor(weights), batch, True, generator=generator)
    known = teams != UNKNOWN
    mode = draw(MODES)

    scores = rand(N_POKEMON * N_SLOTS) + known.flatten(1)
    few = _choose(draw((1.0, 1.0, 1.0, 1.0)) + 1, scores).view_as(known)
    share = rand(N_POKEMON, N_SLOTS) < rand(1, 1) * 0.8 + 0.1

    chosen = _choose(draw(HIDDEN_POKEMON) + 1, rand(N_POKEMON))[:, :, None].expand_as(known)
    details = torch.ones(N_SLOTS, dtype=torch.bool)
    details[SPECIES] = False
    species_only = (rand(1, 1) < SPECIES_ONLY) & details
    pick = lambda value: (mode == value)[:, None, None]
    hidden = (pick(FEW_FIELDS) & few & known) | (pick(SHARE) & share & known) \
        | (pick(POKEMON) & (chosen | species_only)) | (pick(SETS) & chosen & details)

    shown = teams.masked_fill(hidden, MASK)
    shown = shown.masked_fill((shown == UNKNOWN) & (rand(1, 1) < UNKNOWN_AS_MASK), MASK)
    targets = teams.masked_fill(~hidden | (teams < FIRST_VALUE), IGNORED)   # too rare for the vocabulary: not asked
    return shown.flatten(1), targets.flatten(1)


def already_used(shown: torch.Tensor, asked: torch.Tensor) -> torch.Tensor:
    """For each asked slot, the 6 species or 4 moves on show that rule themselves out: the generator never
    repeats one, so the network is not asked to learn it. Padded with MASK, which no field's range holds."""
    teams = shown.view(-1, N_POKEMON, N_SLOTS)
    batch, position = asked.nonzero(as_tuple=True)
    used = torch.full((len(batch), N_POKEMON), MASK, device=shown.device)
    slot = position % N_SLOTS
    species, move = slot == SPECIES, slot >= FIRST_MOVE
    used[species] = teams[batch[species], :, SPECIES]
    used[move, :N_MOVES] = teams[batch[move], position[move] // N_SLOTS, FIRST_MOVE:]
    return used


def masked_loss(model, vocab, shown, targets, month, rating, weights) -> Tuple[torch.Tensor, dict]:
    """Weighted cross-entropy, each field among its own values. The hidden moves of a Pokemon share one
    distribution, so which slot each move is in does not matter: they are scored as a set."""
    asked = targets != IGNORED
    encoded = model.encode(shown, month, rating)[asked]
    logits, wanted = model.logits(encoded).float(), targets[asked]
    logits = logits.scatter(1, already_used(shown, asked), float("-inf"))
    row_weights = weights[:, None].expand_as(targets)[asked]
    field_of = torch.tensor(SLOT_FIELDS * N_POKEMON, device=shown.device).expand_as(targets)[asked]
    total, divisor, parts = 0.0, 0.0, {}
    for field, name in enumerate(FIELDS):
        rows = field_of == field
        start, end = vocab.ranges[field]
        losses = F.cross_entropy(logits[rows, start:end], wanted[rows] - start, reduction="none")
        summed, count = (losses * row_weights[rows]).sum(), row_weights[rows].sum()
        weight = SPECIES_WEIGHT if field == SPECIES else 1.0
        total, divisor = total + weight * summed, divisor + weight * count
        parts[name] = (summed.detach(), count)
    return total / divisor.clamp(min=1e-9), parts
