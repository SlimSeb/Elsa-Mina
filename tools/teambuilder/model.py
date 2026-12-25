"""
The masked-completion network: 48 tokens, a month and a rating bucket in, logits for every token out.

A plain forward pass: what fields may hold, the order they are filled in and sampling are in generate.py.

No position tells the Pokemon or the moves apart: a token knows its field, its Pokemon's species, and
(through a bias in the attention) which tokens belong to the same Pokemon. So reordering the Pokemon or the
moves reorders the logits and changes nothing else, and the masked moves of a Pokemon share one distribution.
"""

from __future__ import annotations

import os
from dataclasses import asdict, dataclass
from pathlib import Path
from typing import Tuple

import torch
import torch.nn as nn
import torch.nn.functional as F

from counts import Counts
from tokens import FIELDS, N_POKEMON, N_SLOTS, N_TOKENS, RATING_EDGES, SLOT_FIELDS, SPECIES, Vocab


@dataclass
class ModelConfig:
    vocab_size: int
    n_months: int           # without "unknown"
    d_model: int = 192
    n_layers: int = 6
    n_heads: int = 6
    ff_mult: int = 4
    dropout: float = 0.1


SIZES = {
    "tiny": {"d_model": 64, "n_layers": 2, "n_heads": 4},
    "small": {"d_model": 128, "n_layers": 4, "n_heads": 4},
    "base": {"d_model": 192, "n_layers": 6, "n_heads": 6},
    "large": {"d_model": 256, "n_layers": 6, "n_heads": 8},
}


class Block(nn.Module):
    def __init__(self, cfg: ModelConfig) -> None:
        super().__init__()
        self.n_heads, self.dropout = cfg.n_heads, cfg.dropout
        self.norm_attention, self.norm_ff = nn.LayerNorm(cfg.d_model), nn.LayerNorm(cfg.d_model)
        self.qkv = nn.Linear(cfg.d_model, 3 * cfg.d_model)
        self.out = nn.Linear(cfg.d_model, cfg.d_model)
        self.ff = nn.Sequential(nn.Linear(cfg.d_model, cfg.ff_mult * cfg.d_model), nn.GELU(),
                                nn.Dropout(cfg.dropout), nn.Linear(cfg.ff_mult * cfg.d_model, cfg.d_model))
        self.drop = nn.Dropout(cfg.dropout)
        # per head, added to the attention between two tokens of the same Pokemon: half start looking inside
        self.same_pokemon = nn.Parameter(torch.tensor([2.0 if head % 2 else 0.0 for head in range(cfg.n_heads)]))

    def forward(self, x: torch.Tensor, same: torch.Tensor) -> torch.Tensor:
        batch, length, width = x.shape
        qkv = self.qkv(self.norm_attention(x)).view(batch, length, 3, self.n_heads, width // self.n_heads)
        query, key, value = qkv.permute(2, 0, 3, 1, 4).unbind(0)
        bias = self.same_pokemon.view(1, -1, 1, 1) * same
        mixed = F.scaled_dot_product_attention(query, key, value, attn_mask=bias.to(query.dtype),
                                               dropout_p=self.dropout if self.training else 0.0)
        x = x + self.drop(self.out(mixed.transpose(1, 2).reshape(batch, length, width)))
        return x + self.drop(self.ff(self.norm_ff(x)))


class TeamModel(nn.Module):
    def __init__(self, cfg: ModelConfig) -> None:
        super().__init__()
        self.cfg = cfg
        self.token = nn.Embedding(cfg.vocab_size, cfg.d_model)
        self.field = nn.Embedding(len(FIELDS), cfg.d_model)
        self.own_species = nn.Linear(cfg.d_model, cfg.d_model, bias=False)
        self.month = nn.Embedding(cfg.n_months + 1, cfg.d_model)
        self.rating = nn.Embedding(len(RATING_EDGES) + 2, cfg.d_model)
        self.blocks = nn.ModuleList(Block(cfg) for _ in range(cfg.n_layers))
        self.norm = nn.LayerNorm(cfg.d_model)
        self.head = nn.Linear(cfg.d_model, cfg.d_model)
        self.bias = nn.Parameter(torch.zeros(cfg.vocab_size))
        pokemon = torch.arange(N_TOKENS) // N_SLOTS
        self.register_buffer("same", (pokemon[:, None] == pokemon[None, :]).float()[None, None], persistent=False)
        self.register_buffer("fields", torch.tensor(SLOT_FIELDS * N_POKEMON), persistent=False)
        self.register_buffer("species_at", pokemon * N_SLOTS + SPECIES, persistent=False)
        for module in self.modules():   # much smaller weights (0.02) make a network this narrow learn very slowly
            if isinstance(module, nn.Embedding):
                nn.init.normal_(module.weight, std=cfg.d_model ** -0.5)
            elif isinstance(module, nn.Linear):
                nn.init.xavier_uniform_(module.weight)
                if module.bias is not None:
                    nn.init.zeros_(module.bias)

    def encode(self, tokens: torch.Tensor, month: torch.Tensor, rating: torch.Tensor) -> torch.Tensor:
        """[B, 48, d]: the team encoder, which the win predictor can start from."""
        embedded = self.token(tokens)
        x = (embedded + self.field(self.fields) + self.own_species(embedded[:, self.species_at])
             + (self.month(month) + self.rating(rating))[:, None])
        for block in self.blocks:
            x = block(x, self.same)
        return self.norm(x)

    def logits(self, encoded: torch.Tensor) -> torch.Tensor:
        return F.linear(F.gelu(self.head(encoded)), self.token.weight, self.bias)

    def forward(self, tokens: torch.Tensor, month: torch.Tensor, rating: torch.Tensor) -> torch.Tensor:
        """[B, 48], [B], [B] (int64) -> [B, 48, vocab]. Only a slot's own field's range means anything."""
        return self.logits(self.encode(tokens, month, rating))


def count_params(model: nn.Module) -> int:
    return sum(parameter.numel() for parameter in model.parameters())


def pick_device(name: str = "auto") -> torch.device:
    """CUDA (ROCm calls its GPU cuda too) or the CPU. A Mac's GPU only when asked for by name, and with at
    most half of the memory macOS recommends: it shares the machine's RAM."""
    if name == "mps":
        torch.mps.set_per_process_memory_fraction(0.5)
    return torch.device(("cuda" if torch.cuda.is_available() else "cpu") if name == "auto" else name)


def save_checkpoint(path: Path, model: TeamModel, vocab: Vocab, counts: Counts, **extra) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    temporary = path.with_name(path.name + ".tmp")
    torch.save({"model": {name: value.detach().cpu() for name, value in model.state_dict().items()},
                "cfg": asdict(model.cfg), "spec": vocab.spec(), "shares": counts.shares(), **extra}, temporary)
    os.replace(temporary, path)


def load_checkpoint(path: Path) -> Tuple[TeamModel, Vocab, Counts, dict]:
    state = torch.load(path, map_location="cpu", weights_only=True)
    model = TeamModel(ModelConfig(**state["cfg"]))
    model.load_state_dict(state["model"])
    return model.eval(), Vocab.from_spec(state["spec"]), Counts.from_shares(state["shares"]), state
