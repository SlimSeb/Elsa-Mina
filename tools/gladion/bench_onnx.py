"""
A model's ONNX graph in float32 and in int8 (export_onnx.py --int8's dynamic quantization) on the
battles recorded by make_fixtures.py: how often they pick the same action, how far their outputs
are, the milliseconds per decision on one thread, and the memory a session takes, each variant in
its own process (ONNX Runtime with ElsaMina's options: all graph optimizations, one intra-op
thread).

A model with memory (its encoder_spec.json has a "memory" section) carries its cache through each
fixture's decisions, in order, as ElsaMina does.

    python bench_onnx.py --model ../../src/ElsaMina.Battles/Models/GladionV1_1_22M

The fixtures default to the model's in test/ElsaMina.UnitTests (Battles/Strategies/<folder name>/
Fixtures). The int8 graph is written to --out (a temporary folder by default), never into the
model's folder; --int8 reads an existing one instead.
"""

from __future__ import annotations

import argparse
import gzip
import json
import statistics
import subprocess
import sys
import tempfile
import time
from pathlib import Path
from typing import Dict, List, Optional

import numpy as np

ROOT = Path(__file__).resolve().parents[2]
DTYPES = {"tensor(int64)": np.int64, "tensor(float)": np.float32, "tensor(bool)": np.bool_}


def default_fixtures(model_dir: Path) -> Path:
    return ROOT / "test/ElsaMina.UnitTests/Battles/Strategies" / model_dir.name / "Fixtures"


def load_fixtures(folder: Path) -> List[List[dict]]:
    """Each fixture's decisions, in order (one battle side each)."""
    files = sorted(folder.glob("*.json.gz"))
    if not files:
        raise SystemExit(f"no fixtures (*.json.gz) in {folder}")
    out = []
    for path in files:
        with gzip.open(path, "rt", encoding="utf-8") as f:
            out.append(json.load(f)["decisions"])
    return out


def rss_mb() -> float:
    import psutil
    return psutil.Process().memory_info().rss / 2**20


def peak_mb() -> float:
    import resource
    peak = resource.getrusage(resource.RUSAGE_SELF).ru_maxrss
    return peak / 2**20 if sys.platform == "darwin" else peak / 2**10


def run_worker(onnx_path: Path, spec_path: Path, fixtures: Path, threads: int, repeat: int) -> dict:
    """One variant in this process: the session's memory, every decision's outputs, the timings."""
    import onnxruntime as ort
    battles = load_fixtures(fixtures)
    spec = json.loads(spec_path.read_text())
    memory = spec.get("memory")
    before = rss_mb()
    options = ort.SessionOptions()
    options.graph_optimization_level = ort.GraphOptimizationLevel.ORT_ENABLE_ALL
    options.intra_op_num_threads = threads
    options.inter_op_num_threads = 1
    session = ort.InferenceSession(str(onnx_path), options, providers=["CPUExecutionProvider"])
    loaded = rss_mb()
    # The fixtures hold each array flattened: back to the graph's shape, batch 1
    inputs = [(i.name, DTYPES[i.type], [1] + list(i.shape[1:]))
              for i in session.get_inputs() if i.name not in ("past_kv", "past_len")]
    times: List[float] = []
    outputs: Dict[str, list] = {"logits": [], "value": [], "fixture_logits": [], "mask": []}
    for rep in range(repeat):
        for decisions in battles:
            if memory:
                kv = np.zeros((1, memory["layers"], 2, memory["window"], memory["d_model"]), np.float32)
                length = np.zeros(1, np.int64)
            for decision in decisions:
                feed = {name: np.asarray(decision[name], dtype=dtype).reshape(shape) for name, dtype, shape in inputs}
                if memory:
                    feed.update(past_kv=kv, past_len=length)
                start = time.perf_counter()
                result = session.run(None, feed)
                times.append(time.perf_counter() - start)
                if memory:
                    kv = np.concatenate([kv[:, :, :, 1:], result[2][:, :, :, None]], axis=3)
                    length = np.minimum(length + 1, memory["window"])
                if rep == 0:
                    outputs["logits"].append(result[0][0].tolist())
                    outputs["value"].append(float(result[1][0]))
                    outputs["fixture_logits"].append(decision.get("logits"))
                    outputs["mask"].append(decision["mask"])
    n = len(outputs["logits"])
    timed = times[n:] if repeat > 1 else times          # the first pass warms up
    return {"onnx": str(onnx_path), "mib": onnx_path.stat().st_size / 2**20, "decisions": n,
            "rss_before_mb": before, "session_mb": loaded - before, "after_runs_mb": rss_mb() - before,
            "peak_mb": peak_mb(), "ms_median": 1000 * statistics.median(timed),
            "ms_p90": 1000 * float(np.percentile(timed, 90)), **outputs}


def worker(onnx_path: Path, spec: Path, fixtures: Path, threads: int, repeat: int) -> dict:
    """run_worker in a fresh process, so that each variant's memory is its own."""
    proc = subprocess.run([sys.executable, __file__, "--worker", str(onnx_path), "--spec", str(spec),
                           "--fixtures", str(fixtures), "--threads", str(threads), "--repeat", str(repeat)],
                          capture_output=True, text=True)
    if proc.returncode:
        raise SystemExit(f"{onnx_path.name} failed:\n{proc.stderr}")
    return json.loads(proc.stdout.strip().splitlines()[-1])


def legal_argmax(logits: np.ndarray, mask: np.ndarray) -> np.ndarray:
    return np.where(mask, logits, -np.inf).argmax(-1)


def compare(base: dict, other: dict) -> dict:
    """How close `other`'s outputs are to `base`'s on the same decisions."""
    mask = np.asarray(base["mask"], bool)
    a, b = np.asarray(base["logits"]), np.asarray(other["logits"])
    same = legal_argmax(a, mask) == legal_argmax(b, mask)
    lo, hi = wilson(int(same.sum()), len(same))
    return {"agreement": float(same.mean()), "agreement_ci95": [lo, hi],
            "max_logit_diff": float(np.abs(a - b)[mask].max()),
            "mean_value_diff": float(np.abs(np.asarray(base["value"]) - np.asarray(other["value"])).mean())}


def wilson(k: int, n: int, z: float = 1.96):
    if n == 0:
        return 0.0, 1.0
    p = k / n
    centre = (p + z * z / (2 * n)) / (1 + z * z / n)
    half = z * np.sqrt(p * (1 - p) / n + z * z / (4 * n * n)) / (1 + z * z / n)
    return float(centre - half), float(centre + half)


def fixture_check(result: dict) -> Optional[float]:
    """Max |logits - the fixture's recorded logits| over legal actions (None without them)."""
    rows = [(l, f, m) for l, f, m in zip(result["logits"], result["fixture_logits"], result["mask"]) if f]
    if not rows:
        return None
    logits, recorded, mask = (np.asarray(x) for x in zip(*rows))
    return float(np.abs(logits - recorded)[mask.astype(bool)].max())


def main() -> None:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--model", help="a model folder (gladion.onnx, encoder_spec.json)")
    ap.add_argument("--fixtures", help="make_fixtures.py's folder (default: the model's in the unit tests)")
    ap.add_argument("--int8", help="an existing int8 graph (default: quantize gladion.onnx into --out)")
    ap.add_argument("--out", help="where to write the int8 graph (default: a temporary folder)")
    ap.add_argument("--threads", type=int, default=1)
    ap.add_argument("--repeat", type=int, default=3, help="passes over the fixtures (the first warms up)")
    ap.add_argument("--json", help="write the measurements here")
    ap.add_argument("--worker", help=argparse.SUPPRESS)
    ap.add_argument("--spec", help=argparse.SUPPRESS)
    args = ap.parse_args()
    if args.worker:
        print(json.dumps(run_worker(Path(args.worker), Path(args.spec), Path(args.fixtures), args.threads,
                                    args.repeat)))
        return
    if not args.model:
        ap.error("--model is required")
    model_dir = Path(args.model).resolve()
    spec = model_dir / "encoder_spec.json"
    fixtures = Path(args.fixtures) if args.fixtures else default_fixtures(model_dir)
    with tempfile.TemporaryDirectory() as tmp:
        if args.int8:
            int8 = Path(args.int8)
        else:
            from export_onnx import INT8_FILE, quantize_int8
            out = Path(args.out) if args.out else Path(tmp)
            if out.resolve() == model_dir:
                raise SystemExit("--out is the model's folder: write the int8 graph elsewhere")
            out.mkdir(parents=True, exist_ok=True)
            int8 = quantize_int8(model_dir / "gladion.onnx", out / INT8_FILE)
        results = {name: worker(path, spec, fixtures, args.threads, args.repeat)
                   for name, path in (("fp32", model_dir / "gladion.onnx"), ("int8", int8))}
    summary = {"model": str(model_dir), "fixtures": str(fixtures), "threads": args.threads,
               "int8_vs_fp32": compare(results["fp32"], results["int8"]),
               "fp32_vs_fixtures": fixture_check(results["fp32"])}
    print(f"{model_dir.name}: {results['fp32']['decisions']} decisions of {fixtures}")
    for name, r in results.items():
        print(f"  {name}: {r['mib']:.1f} MiB file, session +{r['session_mb']:.0f} MB, "
              f"+{r['after_runs_mb']:.0f} MB after the runs (peak RSS {r['peak_mb']:.0f} MB), "
              f"{r['ms_median']:.2f} ms median, {r['ms_p90']:.2f} ms p90 per decision ({args.threads} thread)")
    c = summary["int8_vs_fp32"]
    print(f"  int8 vs fp32: same action on {c['agreement']:.1%} (95% CI {c['agreement_ci95'][0]:.1%}-"
          f"{c['agreement_ci95'][1]:.1%}), max |logit diff| {c['max_logit_diff']:.3f}, mean |value diff| "
          f"{c['mean_value_diff']:.4f}")
    if summary["fp32_vs_fixtures"] is not None:
        print(f"  fp32 vs the fixtures' logits: max diff {summary['fp32_vs_fixtures']:.2e}")
    if args.json:
        slim = {name: {k: v for k, v in r.items() if k not in ("logits", "value", "fixture_logits", "mask")}
                for name, r in results.items()}
        Path(args.json).write_text(json.dumps({**summary, **slim}, indent=1))


if __name__ == "__main__":
    main()
