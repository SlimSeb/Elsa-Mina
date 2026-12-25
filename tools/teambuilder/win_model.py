"""
P(first team beats second team): the completion model's team encoder, then a comparison of the two teams.

The logit is f(one, two) - f(two, one), so swapping the teams swaps the odds exactly. The rating gap is only a
control while training (saved replays over-represent upsets): a prediction is always made at equal ratings.
"""

from __future__ import annotations

import os
from dataclasses import asdict
from pathlib import Path
from typing import Tuple

import torch
import torch.nn as nn

from model import ModelConfig, TeamModel
from tokens import N_POKEMON, N_SLOTS, Vocab


class WinModel(nn.Module):
    def __init__(self, cfg: ModelConfig, dropout: float = 0.2) -> None:
        super().__init__()
        self.encoder = TeamModel(cfg)
        width = cfg.d_model
        self.query, self.key = nn.Linear(width, width, bias=False), nn.Linear(width, width, bias=False)
        self.compare = nn.Sequential(nn.Linear(2 * width, width), nn.GELU(), nn.Dropout(dropout), nn.Linear(width, 1))
        self.rating = nn.Parameter(torch.zeros(1))

    def encode(self, tokens: torch.Tensor) -> torch.Tensor:
        """[B, 48] -> [B, 6, d]: one vector per Pokemon, in no particular order. Month and rating unknown."""
        unknown = torch.zeros_like(tokens[:, 0])
        return self.encoder.encode(tokens, unknown, unknown).view(-1, N_POKEMON, N_SLOTS, self.encoder.cfg.d_model).mean(2)

    def _score(self, own: torch.Tensor, other: torch.Tensor) -> torch.Tensor:
        """How well each Pokemon does given the opponents it pays attention to, averaged over the team."""
        attention = (self.query(own) @ self.key(other).transpose(1, 2) / own.shape[-1] ** 0.5).softmax(-1)
        return self.compare(torch.cat([own, attention @ other], -1)).mean((1, 2))

    def forward(self, one: torch.Tensor, two: torch.Tensor) -> torch.Tensor:
        """The logit at equal ratings, from two encoded teams."""
        return self._score(one, two) - self._score(two, one)


def save_win_model(path: Path, model: WinModel, vocab: Vocab, **extra) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = path.with_name(path.name + ".tmp")
    torch.save({"model": {name: value.detach().cpu() for name, value in model.state_dict().items()},
                "cfg": asdict(model.encoder.cfg), "spec": vocab.spec(), **extra}, temporary)
    os.replace(temporary, path)


def load_win_model(path: Path) -> Tuple[WinModel, Vocab, dict]:
    state = torch.load(path, map_location="cpu", weights_only=True)
    model = WinModel(ModelConfig(**state["cfg"]))
    model.load_state_dict(state["model"])
    return model.eval(), Vocab.from_spec(state["spec"]), state
