"""
Trains the win predictor, starting from the completion model's encoder.

    python train_win.py --ckpt runs/small/best.pt --epochs 5 --out runs/win            # measured on October
    python train_win.py --out runs/win --evaluate-only [--split test]                  # the test: once, at the end

Compared with a coin flip and with a logistic regression on species alone. Intervals resample players. "New
players" are battles whose two players are not in the training period: players upload the battles they like, so a
team can look strong because of who uploads it, and only this subset is free of that.
"""

from __future__ import annotations

import argparse
import json
import math
import time
from pathlib import Path
from typing import Callable, Dict

import numpy as np
import torch
import torch.nn.functional as F

from model import load_checkpoint, pick_device
from showdown import DATA, DEFAULT_FORMAT, load_dex
from tokens import N_POKEMON, N_SLOTS, SPECIES, UNKNOWN, Vocab
from win_data import load_battles
from win_model import WinModel, load_win_model, save_win_model

SPECIES_ONLY = 0.3      # battles trained with only the species known
RESAMPLES = 1000


def as_tensors(battles: dict) -> Dict[str, torch.Tensor]:
    return {"teams": torch.from_numpy(battles["teams"].astype(np.int64)),
            "gap": torch.from_numpy((battles["ratings"][:, 0] - battles["ratings"][:, 1]) / 400.0),
            "won": torch.from_numpy(battles["won"]), "weight": torch.from_numpy(battles["weight"])}


def forget_details(teams: torch.Tensor, chosen: torch.Tensor) -> torch.Tensor:
    details = torch.ones(N_SLOTS, dtype=torch.bool)
    details[SPECIES] = False
    return teams.masked_fill(chosen[:, None, None] & details.repeat(N_POKEMON), UNKNOWN)


def predict(model: WinModel, data: dict, device, batch: int = 512) -> np.ndarray:
    """Logits at equal ratings."""
    model.eval()
    logits = []
    with torch.no_grad():
        for rows in torch.arange(len(data["won"])).split(batch):
            teams = data["teams"][rows].to(device)
            logits.append(model(model.encode(teams[:, 0]), model.encode(teams[:, 1])).cpu())
    return torch.cat(logits).numpy().astype(np.float64)


def fit_species(train: dict, vocab: Vocab, decay: float = 3e-3, steps: int = 300) -> Callable:
    """Logistic regression on which species each team has: one strength per species, plus the rating gap."""
    def features(data):
        counts = torch.zeros(len(data["won"]), vocab.size)
        for side, sign in ((0, 1.0), (1, -1.0)):
            counts.scatter_add_(1, data["teams"][:, side, ::N_SLOTS], torch.full((len(counts), N_POKEMON), sign))
        return counts[:, :vocab.ranges[SPECIES][1]]
    x, strength, gap = features(train), torch.zeros(vocab.ranges[SPECIES][1], requires_grad=True), torch.zeros(1, requires_grad=True)
    optimizer = torch.optim.Adam([strength, gap], lr=0.02)
    for _ in range(steps):
        losses = F.binary_cross_entropy_with_logits(x @ strength + gap * train["gap"], train["won"], train["weight"])
        optimizer.zero_grad()
        (losses / train["weight"].mean() + decay * strength.square().sum()).backward()
        optimizer.step()
    return lambda data: (features(data) @ strength.detach()).numpy().astype(np.float64)


def measure(logits: np.ndarray, won: np.ndarray, clusters: np.ndarray, chosen: np.ndarray) -> dict:
    logits, won, clusters = logits[chosen], won[chosen], clusters[chosen]
    loss = np.logaddexp(0, logits) - won * logits
    hit = np.where(logits == 0, 0.5, (logits > 0) == (won > 0))
    _, owner = np.unique(clusters, return_inverse=True)
    n = owner.max() + 1
    sums = np.stack([np.bincount(owner, values, n) for values in (loss, hit, np.ones(len(won)))])
    resamples = np.random.default_rng(0).multinomial(n, np.full(n, 1 / n), RESAMPLES)
    drawn = resamples @ sums.T
    spread = lambda values: [round(float(value), 4) for value in np.quantile(values, (0.025, 0.975))]
    order = np.argsort(logits)
    ranks = np.empty(len(logits))
    ranks[order] = np.arange(1, len(logits) + 1)
    positives = won.sum()
    auc = (ranks[won > 0].sum() - positives * (positives + 1) / 2) / max(positives * (len(won) - positives), 1)
    return {"battles": len(won), "log_loss": round(float(loss.mean()), 4), "log_loss_ci": spread(drawn[:, 0] / drawn[:, 2]),
            "accuracy": round(float(hit.mean()), 4), "accuracy_ci": spread(drawn[:, 1] / drawn[:, 2]), "auc": round(float(auc), 4)}


def report(battles: dict, period: str, predictors: dict, known_players: np.ndarray) -> dict:
    own = battles[period]
    subsets = {"all": np.ones(len(own["won"]), bool), "new players": ~known_players}
    result = {subset: {name: measure(logits, own["won"], own["cluster"], chosen) for name, logits in predictors.items()}
              for subset, chosen in subsets.items() if chosen.any()}
    for subset, rows in result.items():
        for name, row in rows.items():
            print(f"  {subset:<12} {name:<18} " + "  ".join(f"{key} {value}" for key, value in row.items()), flush=True)
    return result


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--ckpt", type=Path, help="the completion model to start from")
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--epochs", type=int, default=5)
    parser.add_argument("--batch", type=int, default=256)
    parser.add_argument("--lr", type=float, default=3e-4, help="the encoder learns at a fifth of it")
    parser.add_argument("--weight-decay", type=float, default=0.1)
    parser.add_argument("--device", default="auto")
    parser.add_argument("--seed", type=int, default=1)
    parser.add_argument("--evaluate-only", action="store_true")
    parser.add_argument("--split", choices=("val", "test"), default="val")
    args = parser.parse_args()
    torch.manual_seed(args.seed)
    device, dex = pick_device(args.device), load_dex()
    path = args.out / "best.pt"
    if args.evaluate_only:
        model, vocab, _ = load_win_model(path)
        model.to(device)
    else:
        source, vocab, _, _ = load_checkpoint(args.ckpt)
        source.cfg.dropout = 0.1
        model = WinModel(source.cfg)
        model.encoder.load_state_dict(source.state_dict())
        model.to(device)
    battles = load_battles(DATA / DEFAULT_FORMAT / "sides.jsonl", vocab, dex)
    data = {period: as_tensors(own) for period, own in battles.items()}
    species = fit_species(data["train"], vocab)
    train_players = set(battles["train"]["players"].ravel().tolist())
    known = lambda period: np.isin(battles[period]["players"], list(train_players)).any(1)

    if not args.evaluate_only:
        train, val, best = data["train"], data["val"], math.inf
        groups = [{"params": model.encoder.parameters(), "lr": args.lr / 5},
                  {"params": [value for name, value in model.named_parameters() if not name.startswith("encoder.")], "lr": args.lr}]
        optimizer = torch.optim.AdamW(groups, weight_decay=args.weight_decay)
        steps = args.epochs * math.ceil(len(train["won"]) / args.batch)
        schedule = torch.optim.lr_scheduler.LambdaLR(optimizer, lambda step: min(1.0, (step + 1) / 200) * (1 - step / steps))
        generator = torch.Generator().manual_seed(args.seed)
        for epoch in range(1, args.epochs + 1):
            started, total = time.time(), torch.zeros((), device=device)
            model.train()
            for rows in torch.randperm(len(train["won"]), generator=generator).split(args.batch):
                teams = forget_details(train["teams"][rows],
                                       torch.rand(len(rows), generator=generator) < SPECIES_ONLY).to(device)
                gap, won, weight = (train[key][rows].to(device) for key in ("gap", "won", "weight"))
                logits = model(model.encode(teams[:, 0]), model.encode(teams[:, 1])) + model.rating * gap
                loss = F.binary_cross_entropy_with_logits(logits, won, weight) / weight.mean()
                optimizer.zero_grad(set_to_none=True)
                loss.backward()
                torch.nn.utils.clip_grad_norm_(model.parameters(), 1.0)
                optimizer.step()
                schedule.step()
                total += loss.detach()
            logits = predict(model, val, device)
            val_loss = float((np.logaddexp(0, logits) - battles["val"]["won"] * logits).mean())
            print(f"epoch {epoch}: train {float(total) * args.batch / len(train['won']):.4f}, val {val_loss:.4f} "
                  f"({time.time() - started:.0f} s)", flush=True)
            if val_loss < best:
                best = val_loss
                save_win_model(path, model, vocab, epoch=epoch, val=val_loss)
        model, _, _ = load_win_model(path)
        model.to(device)
    predictors = {"coin flip": np.zeros(len(data[args.split]["won"])), "species": species(data[args.split]),
                  "network": predict(model, data[args.split], device)}
    blank = {**data[args.split], "teams": forget_details(data[args.split]["teams"], torch.ones(len(data[args.split]["won"]), dtype=torch.bool))}
    predictors["network, names"] = predict(model, blank, device)
    result = report(battles, args.split, predictors, known(args.split))
    (args.out / f"{args.split}.json").write_text(json.dumps(result, indent=1))


if __name__ == "__main__":
    main()
