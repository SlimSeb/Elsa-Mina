"""
Trains the masked-completion model on the training period, and keeps the epoch that is best on October.

    python train.py --size small --epochs 12 --out runs/small            # a small CPU run
    python train.py --size base --epochs 60 --amp bf16 --out runs/base   # on a GPU
    python train.py --size tiny --overfit 100 --out runs/overfit         # can it learn 100 teams by heart?
"""

from __future__ import annotations

import argparse
import json
import math
import time
from pathlib import Path
from typing import List, Sequence

import numpy as np
import torch

from counts import Counts, team_weights
from masking import hide, masked_loss
from model import SIZES, ModelConfig, TeamModel, count_params, pick_device, save_checkpoint
from showdown import load_dex
from splits import distinct_sixes, load_split, month_of
from tokens import FIELDS, Vocab

NO_CONDITION = 0.1      # teams trained without their month, or without their rating
VAL_SEED, VAL_REPEATS = 12345, 4


class TeamTensors:
    def __init__(self, teams: Sequence[dict], vocab: Vocab, dex, weights) -> None:
        self.tokens = torch.from_numpy(np.stack([vocab.encode(team["team"], dex) for team in teams]))
        self.months = torch.tensor([[vocab.month_id(month_of(team[key])) for key in ("first", "last")] for team in teams])
        self.ratings = torch.tensor([vocab.rating_id(team["rating"]) for team in teams])
        self.weights = torch.tensor(np.asarray(weights), dtype=torch.float32)

    def __len__(self) -> int:
        return len(self.tokens)

    def batch(self, rows: torch.Tensor, generator: torch.Generator, train: bool = True) -> tuple:
        shown, targets = hide(self.tokens[rows], generator)
        first, last = self.months[rows].unbind(1)
        ratings = self.ratings[rows]
        if train:   # a team played over several months stands for any of them
            months = first + (torch.rand(len(rows), generator=generator) * (last - first + 1)).long()
            months = months.masked_fill(torch.rand(len(rows), generator=generator) < NO_CONDITION, 0)
            ratings = ratings.masked_fill(torch.rand(len(rows), generator=generator) < NO_CONDITION, 0)
        else:
            months = first
        return shown, targets, months, ratings, self.weights[rows]


@torch.no_grad()
def validate(model: TeamModel, vocab: Vocab, data: TeamTensors, device, batch_size: int) -> dict:
    model.eval()
    generator = torch.Generator().manual_seed(VAL_SEED)     # the same fields hidden every time
    sums = {name: [0.0, 0.0] for name in FIELDS}
    for _ in range(VAL_REPEATS):
        for rows in torch.arange(len(data)).split(batch_size):
            _, parts = masked_loss(model, vocab, *(part.to(device) for part in data.batch(rows, generator, False)))
            for name, (summed, count) in parts.items():
                sums[name][0] += float(summed)
                sums[name][1] += float(count)
    losses = {name: summed / max(count, 1e-9) for name, (summed, count) in sums.items()}
    losses["mean"] = sum(losses[name] for name in FIELDS) / len(FIELDS)
    return losses


def learning_rate(step: int, steps: int, warmup: int) -> float:
    if step < warmup:
        return (step + 1) / warmup
    return 0.02 + 0.98 * 0.5 * (1 + math.cos(math.pi * (step - warmup) / max(1, steps - warmup)))


def train(args: argparse.Namespace) -> float:
    torch.manual_seed(args.seed)
    if args.threads:
        torch.set_num_threads(args.threads)
    device, dex = pick_device(args.device), load_dex()
    teams = load_split("train")
    if args.overfit:
        teams = distinct_sixes(teams)[:args.overfit]
    vocab, weights = Vocab.build(teams, 1 if args.overfit else args.min_count), team_weights(teams)
    counts = Counts.of(teams, weights)
    data = TeamTensors(teams, vocab, dex, weights)
    val_teams = teams if args.overfit else distinct_sixes(load_split("val"))
    val = TeamTensors(val_teams, vocab, dex, np.ones(len(val_teams)))
    dropout = 0.0 if args.overfit else args.dropout
    model = TeamModel(ModelConfig(vocab.size, len(vocab.months), dropout=dropout, **SIZES[args.size])).to(device)
    decayed = [value for value in model.parameters() if value.dim() > 1]
    rest = [value for value in model.parameters() if value.dim() <= 1]
    optimizer = torch.optim.AdamW([{"params": decayed, "weight_decay": args.weight_decay},
                                   {"params": rest, "weight_decay": 0.0}], lr=args.lr, betas=(0.9, 0.98))
    steps_per_epoch = math.ceil(len(data) / args.batch)
    steps, warmup = args.epochs * steps_per_epoch, min(500, args.epochs * steps_per_epoch // 10 + 1)
    schedule = torch.optim.lr_scheduler.LambdaLR(optimizer, lambda step: learning_rate(step, steps, warmup))
    generator = torch.Generator().manual_seed(args.seed)
    amp = torch.autocast(device.type, torch.bfloat16, enabled=args.amp == "bf16")
    args.out.mkdir(parents=True, exist_ok=True)
    log = open(args.out / "metrics.jsonl", "w", encoding="utf-8")
    print(f"{args.size}: {count_params(model):,} parameters, {len(data)} teams, {steps} steps on {device}", flush=True)
    best, stale = math.inf, 0
    for epoch in range(1, args.epochs + 1):
        started, total = time.time(), torch.zeros((), device=device)
        model.train()
        for rows in torch.randperm(len(data), generator=generator).split(args.batch):
            batch = [part.to(device, non_blocking=True) for part in data.batch(rows, generator)]
            with amp:
                loss, _ = masked_loss(model, vocab, *batch)
            optimizer.zero_grad(set_to_none=True)
            loss.backward()
            torch.nn.utils.clip_grad_norm_(model.parameters(), 1.0)
            optimizer.step()
            schedule.step()
            total += loss.detach()
        entry = {"epoch": epoch, "train": float(total) / steps_per_epoch, "seconds": round(time.time() - started, 1)}
        last = epoch == args.epochs
        if epoch % args.val_every == 0 or last:
            entry["val"] = validate(model, vocab, val, device, args.batch)
            if entry["val"]["mean"] < best:
                best, stale = entry["val"]["mean"], 0
                settings = {key: str(value) if isinstance(value, Path) else value for key, value in vars(args).items()}
                save_checkpoint(args.out / "best.pt", model, vocab, counts, epoch=epoch, val=entry["val"], args=settings)
            else:
                stale += 1
            print(f"epoch {epoch}: train {entry['train']:.3f}, val " + "  ".join(
                f"{name} {value:.3f}" for name, value in entry["val"].items()) + f" ({entry['seconds']} s)", flush=True)
        log.write(json.dumps(entry) + "\n")
        log.flush()
        if stale >= args.patience:
            print(f"no better for {stale} measures: stopping", flush=True)
            break
    return best


def parse_args(arguments: List[str] = None) -> argparse.Namespace:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--size", choices=SIZES, default="base")
    parser.add_argument("--epochs", type=int, default=60)
    parser.add_argument("--batch", type=int, default=256)
    parser.add_argument("--lr", type=float, default=1e-3)
    parser.add_argument("--weight-decay", type=float, default=0.05)
    parser.add_argument("--dropout", type=float, default=0.1)
    parser.add_argument("--min-count", type=int, default=3)
    parser.add_argument("--seed", type=int, default=1)
    parser.add_argument("--threads", type=int, default=0, help="CPU threads (default: PyTorch's choice)")
    parser.add_argument("--device", default="auto")
    parser.add_argument("--amp", choices=("none", "bf16"), default="none")
    parser.add_argument("--val-every", type=int, default=1)
    parser.add_argument("--patience", type=int, default=8, help="stop after this many measures without a better one")
    parser.add_argument("--overfit", type=int, default=0, metavar="TEAMS", help="train and measure on the same few teams")
    parser.add_argument("--out", type=Path, required=True)
    return parser.parse_args(arguments)


if __name__ == "__main__":
    train(parse_args())
