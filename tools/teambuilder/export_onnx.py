"""
The model outside Python: teambuilder.onnx and teambuilder_spec.json (see tokens.py).

    python export_onnx.py --ckpt runs/base/best.pt --out export/base     # with its size and speed on one thread

One input per tensor (int64 `tokens` [batch, 48], `month` [batch], `rating` [batch]), one output (`logits`
[batch, 48, vocab]). Releasing a model into the bot is phase 4.
"""

from __future__ import annotations

import argparse
import json
import time
from pathlib import Path

import numpy as np
import torch

from model import TeamModel, count_params, load_checkpoint
from tokens import N_TOKENS, RATING_EDGES, Vocab

INPUTS, OUTPUT, OPSET = ("tokens", "month", "rating"), "logits", 17


def random_inputs(model: TeamModel, batch: int, seed: int = 0) -> tuple:
    generator = torch.Generator().manual_seed(seed)
    draw = lambda high, *shape: torch.randint(0, high, shape, generator=generator)
    return (draw(model.cfg.vocab_size, batch, N_TOKENS), draw(model.cfg.n_months + 1, batch),
            draw(len(RATING_EDGES) + 2, batch))


def export(model: TeamModel, vocab: Vocab, out: Path) -> Path:
    out.mkdir(parents=True, exist_ok=True)
    path = out / "teambuilder.onnx"
    torch.onnx.export(model.to("cpu").eval(), random_inputs(model, 2), str(path), input_names=list(INPUTS),
                      output_names=[OUTPUT], dynamic_axes={name: {0: "batch"} for name in (*INPUTS, OUTPUT)},
                      opset_version=OPSET, dynamo=False)
    # "\n" on every OS, as in tools/gladion: copies stay byte-identical
    with open(out / "teambuilder_spec.json", "w", encoding="utf-8", newline="\n") as file:
        json.dump(vocab.spec(), file, indent=1, ensure_ascii=False)
    return path


def session(path: Path, threads: int = 1):
    import onnxruntime
    options = onnxruntime.SessionOptions()
    options.intra_op_num_threads = options.inter_op_num_threads = threads
    return onnxruntime.InferenceSession(str(path), options, providers=["CPUExecutionProvider"])


def onnx_logits(running):
    return lambda tokens, months, ratings: running.run(None, dict(zip(INPUTS, (tokens, months, ratings))))[0]


def parity(model: TeamModel, path: Path, batch: int) -> float:
    """The largest difference between ONNX Runtime's logits and PyTorch's."""
    inputs = random_inputs(model, batch, seed=1)
    with torch.no_grad():
        expected = model.eval()(*inputs).numpy()
    return float(np.abs(onnx_logits(session(path))(*(value.numpy() for value in inputs)) - expected).max())


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--ckpt", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    args = parser.parse_args()
    model, vocab, _, _ = load_checkpoint(args.ckpt)
    path = export(model, vocab, args.out)
    print(f"{path}: {count_params(model):,} parameters, {path.stat().st_size / 2**20:.1f} MiB, "
          f"largest difference with PyTorch {parity(model, path, 64):.1e}")
    network = onnx_logits(session(path))
    for batch in (1, 8, 64):
        inputs, times = [value.numpy() for value in random_inputs(model, batch)], []
        for _ in range(20):
            started = time.perf_counter()
            network(*inputs)
            times.append(time.perf_counter() - started)
        print(f"  batch {batch}: {1000 * np.median(times):.1f} ms a pass, {1000 * np.median(times) / batch:.2f} ms a team, one thread")


if __name__ == "__main__":
    main()
