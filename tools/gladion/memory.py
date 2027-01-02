"""
Memory across the decisions of a battle (Gladion v1.2, ModelConfig.memory = K).

Each decision point leaves one token in a cache: its field token's key and value at every layer.
The next decisions' tokens attend to the last K of them, on top of their own 15 tokens (see
model.py). The cached token is a function of the observations only, never of the action chosen,
so it is known before the search runs and is the same for every candidate.

A decision point is one poke-env `choose_move` on a request that asks for a choice: the start of a
turn, a forced switch after a faint, a mid-turn switch (U-turn, Eject Button...). `wait` requests,
team preview and the end of the battle add nothing. A re-decision of the same decision point (after
Showdown rejects a choice: `|error|[Invalid choice]`, e.g. a switch while trapped) replaces its
token instead of adding one. In the human dataset every row is one decision point, in order: the
input log only holds accepted choices.

The window, oldest first: slot K - 1 holds the previous decision, slot 0 the one K decisions back.
A cache holds `length` decisions, in its last `length` slots; the others are empty (zeros) and
masked. Training builds the same windows out of the rows of a batch of whole battles
(`window_index`), so a decision sees exactly what it would see with a cache carried through the
battle.

Truncation: a restart, a reconnection or a strategy switch mid-battle starts over with an empty
cache (the |request| lines are not in the log, so past decisions cannot always be rebuilt).
Training cuts some battles at a random decision (`visible_from`): from the cut on, a decision only
sees the decisions made since the cut, as after a restart there.
"""

from __future__ import annotations

from dataclasses import dataclass
from typing import Optional, Tuple

import numpy as np
import torch

MODES = ("full", "empty", "reset")


@dataclass
class Window:
    """Training: each row's past decisions are other rows of the same batch.
    index [N, K] long: the row holding each slot's decision, -1 when the slot is empty."""
    index: torch.Tensor


@dataclass
class Past:
    """Inference: the cache. kv [N, L, 2, K, d] (keys, values), length [N] long (filled slots, the
    last ones)."""
    kv: torch.Tensor
    length: torch.Tensor


def window_index(seq_pos: np.ndarray, window: int, visible_from: Optional[np.ndarray] = None) -> np.ndarray:
    """[N, window] row index of the decision in each slot of each row's window, -1 when empty.
    `seq_pos` [N]: each row's position in its trajectory, the rows of a trajectory contiguous and
    in order. `visible_from` [N]: each row's first visible position (a truncation cut), default 0."""
    seq_pos = np.asarray(seq_pos, dtype=np.int64)
    start = np.arange(len(seq_pos)) - seq_pos
    pos = seq_pos[:, None] - np.arange(window, 0, -1)[None, :]      # slot i: `window - i` back
    first = 0 if visible_from is None else np.asarray(visible_from, dtype=np.int64)[:, None]
    return np.where(pos >= first, start[:, None] + pos, -1)


def visible_from(seq_pos: np.ndarray, mode: str = "full", rng: Optional[np.random.Generator] = None,
                 p: float = 1.0) -> np.ndarray:
    """Each row's first visible position in its trajectory:
    - "full": 0, the whole battle so far;
    - "empty": its own position, nothing before it;
    - "reset": with probability `p`, a trajectory of 2+ decisions is cut at c, uniform in [1, n-1]:
      its rows from c on see from c (the cache emptied there), the rows before see everything."""
    seq_pos = np.asarray(seq_pos, dtype=np.int64)
    if mode == "full":
        return np.zeros_like(seq_pos)
    if mode == "empty":
        return seq_pos.copy()
    if mode != "reset":
        raise ValueError(f"unknown memory mode {mode!r}: one of {MODES}")
    first = np.flatnonzero(seq_pos == 0)
    lengths = np.diff(np.append(first, len(seq_pos)))
    # Both drawn for every trajectory, so the generator moves on by as much whatever `p` is
    cut = rng.integers(1, np.maximum(lengths, 2))
    cut[(rng.random(len(first)) >= p) | (lengths < 2)] = 0
    cut_row = np.repeat(cut, lengths)
    return np.where((cut_row > 0) & (seq_pos >= cut_row), cut_row, 0)


def empty_cache(batch: int, layers: int, window: int, d_model: int,
                device=None) -> Tuple[torch.Tensor, torch.Tensor]:
    """(kv zeros [batch, layers, 2, window, d_model], length zeros [batch])."""
    return (torch.zeros(batch, layers, 2, window, d_model, device=device),
            torch.zeros(batch, dtype=torch.long, device=device))


def append(kv: torch.Tensor, length: torch.Tensor, new_kv: torch.Tensor) -> Tuple[torch.Tensor, torch.Tensor]:
    """The cache after one more decision: its token new_kv [N, L, 2, d] in the last slot, the
    oldest dropped. Returns new tensors."""
    window = kv.shape[3]
    return torch.cat([kv[:, :, :, 1:], new_kv.unsqueeze(3).to(kv.dtype)], dim=3), (length + 1).clamp(max=window)


def memory_window(model) -> int:
    """K of a model with memory, else 0 (also for policies without a config)."""
    return int(getattr(getattr(model, "cfg", None), "memory", 0) or 0)
