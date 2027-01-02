"""
Export a trained checkpoint for use outside Python (e.g. ElsaMina in C#).

    python export_onnx.py --ckpt checkpoints/ppo_latest.pt --out export/

Writes:
    export/gladion.onnx        the network (inputs below, outputs: logits [B,14], value [B])
    export/encoder_spec.json    everything a non-Python encoder must reproduce exactly:
                                vocabularies, item hashing, one-hot orderings, feature sizes,
                                action layout
    export/set_priors.json      encoder v2 only: the random battle set priors it was
                                trained with (normalized, see setpriors.py)

A V1 model's encoder_spec.json is byte-identical to the released V1 one. A v2
spec adds "encoder_version": 2, the ONNX "inputs" (V1's six, then v2's), the
rules of every v2 array and the model's flags.

A model with memory (Gladion v1.2, memory.py) takes its cache after the observation, `past_kv`
[B, L, 2, K, d] and `past_len` [B], and also returns the decision's own token, `new_kv`
[B, L, 2, d]; its spec gains a "memory" section (the shapes, the slot order, which decisions add a
token). Every other spec stays as it was.

--int8 also writes gladion.int8.onnx: ONNX Runtime's dynamic quantization of the weights (the
MatMuls with a constant weight, and the Gemms, which it turns into MatMuls first; the attention's
products, the memory's included, stay float32), and how often it agrees with the float32 model.
"""

from __future__ import annotations

import argparse
import json
from pathlib import Path

import numpy as np
import torch
import torch.nn as nn

import encoder as E
from encoder_v2 import ENCODER_FLAGS, OPTIONAL_FLAGS, model_encoder, random_obs
from model import GladionTransformer, build_model, describe

INPUTS = ["mon_ids", "move_ids", "mon_feats", "move_feats", "field", "mask"]
OUTPUTS = ["logits", "value"]
MEMORY_INPUTS = ["past_kv", "past_len"]
MEMORY_OUTPUTS = ["new_kv"]
INT8_FILE = "gladion.int8.onnx"
OPSET = 17
APPEND_RULE = ("one token per decision point, in order: each poke-env choose_move on a request that asks "
               "for a choice (the start of a turn, a forced switch after a faint, a mid-turn switch); "
               "none for wait requests, team preview or after the end. A re-decision of the same decision "
               "point, after Showdown rejects a choice (|error|[Invalid choice] or [Unavailable choice]), "
               "replaces its token instead. The token is new_kv, whatever action is then chosen. A cache "
               "that cannot be rebuilt (a restart, a reconnection, a strategy switch) starts empty.")


class OnnxWrapper(nn.Module):
    def __init__(self, model: GladionTransformer, names=None):
        super().__init__()
        self.model = model
        self.names = list(names or INPUTS)

    def forward(self, *inputs):
        return self.model(dict(zip(self.names, inputs)))


class OnnxMemoryWrapper(OnnxWrapper):
    """A model with memory: the observation's inputs, then past_kv and past_len; returns the
    logits, the value and new_kv (GladionTransformer.forward_step)."""

    def forward(self, *inputs):
        obs = dict(zip(self.names, inputs[:len(self.names)]))
        past_kv, past_len = inputs[len(self.names):]
        return self.model.forward_step(obs, past_kv, past_len)


def has_memory(model) -> bool:
    return bool(getattr(model.cfg, "memory", 0))


def wrapper_of(model: GladionTransformer, names) -> OnnxWrapper:
    return OnnxMemoryWrapper(model, names) if has_memory(model) else OnnxWrapper(model, names)


def memory_inputs(batch: int, seed: int, model: GladionTransformer):
    """A random cache per row (past_kv, past_len): lengths from 0 to K (the first row empty, the
    last full when there are two rows or more), the empty slots zeros as a real cache keeps them."""
    cfg = model.cfg
    g = torch.Generator().manual_seed(seed + 1)
    kv = torch.randn(batch, cfg.n_layers, 2, cfg.memory, cfg.d_model, generator=g)
    length = torch.randint(0, cfg.memory + 1, (batch,), generator=g)
    length[0] = 0
    if batch > 1:
        length[-1] = cfg.memory
    filled = torch.arange(cfg.memory).unsqueeze(0) >= cfg.memory - length.unsqueeze(1)
    return kv * filled[:, None, None, :, None], length


def export_inputs(model: GladionTransformer, batch: int, seed: int = 0):
    """Random inputs of every ONNX input, in order: the observation's, then the cache's."""
    x = random_inputs(batch, seed, model=model)
    return x + memory_inputs(batch, seed, model) if has_memory(model) else x


def export_names(model: GladionTransformer):
    """(ONNX input names, output names)."""
    if has_memory(model):
        return model_inputs(model) + MEMORY_INPUTS, OUTPUTS + MEMORY_OUTPUTS
    return model_inputs(model), list(OUTPUTS)


def dummy_inputs(batch: int = 2):
    return (
        torch.ones(batch, E.N_MONS, 3, dtype=torch.long),
        torch.ones(batch, E.N_MONS, E.N_MOVES, dtype=torch.long),
        torch.zeros(batch, E.N_MONS, E.F_MON),
        torch.zeros(batch, E.N_MONS, E.N_MOVES, E.F_MOVE),
        torch.zeros(batch, E.F_FIELD),
        torch.ones(batch, E.ACT_DIM, dtype=torch.bool),
    )


def model_inputs(model: GladionTransformer):
    return model_encoder(model).input_names


def random_inputs(batch: int, seed: int = 0, model: GladionTransformer = None):
    """Plausible observations (ids in range, one active Pokémon, some legal
    actions) so the parity check exercises every branch of the network. V1's six
    arrays, then (for a v2 model) its other inputs, in model_inputs() order."""
    v1 = _random_v1(batch, seed)
    if model is None or model.cfg.encoder_version == 1:
        return v1
    extra = random_obs(model_encoder(model).layout, batch, seed)
    return v1 + tuple(torch.from_numpy(extra[n]) for n in model_inputs(model)[len(INPUTS):])


def _random_v1(batch: int, seed: int):
    g = torch.Generator().manual_seed(seed)
    mon_ids = torch.stack([torch.randint(0, E.VOCAB_SIZES[k], (batch, E.N_MONS), generator=g)
                           for k in ("species", "item", "ability")], dim=-1)
    move_ids = torch.randint(0, E.VOCAB_SIZES["move"], (batch, E.N_MONS, E.N_MOVES), generator=g)
    mon_feats = torch.rand(batch, E.N_MONS, E.F_MON, generator=g)
    mon_feats[..., 3] = 0.0
    mon_feats[torch.arange(batch), torch.randint(0, E.N_SLOTS, (batch,), generator=g), 3] = 1.0
    move_feats = torch.rand(batch, E.N_MONS, E.N_MOVES, E.F_MOVE, generator=g)
    move_feats[..., 0] = (move_feats[..., 0] > 0.2).float()
    field = torch.rand(batch, E.F_FIELD, generator=g)
    mask = torch.rand(batch, E.ACT_DIM, generator=g) > 0.5
    mask[:, 6] = True
    return mon_ids, move_ids, mon_feats, move_feats, field, mask


def write_spec(path: Path, model: GladionTransformer = None) -> None:
    names = lambda xs: [x.name for x in xs]
    spec = {
        "n_mons": E.N_MONS, "n_slots": E.N_SLOTS, "n_moves": E.N_MOVES, "act_dim": E.ACT_DIM,
        "f_mon": E.F_MON, "f_move": E.F_MOVE, "f_field": E.F_FIELD,
        "pad_id": E.PAD_ID, "unk_id": E.UNK_ID,
        "item_hash": {"algorithm": "crc32(utf8(item_id)) % buckets + 2",
                      "buckets": E.N_ITEM_BUCKETS},
        "vocab": {"species": E.SPECIES_VOCAB, "move": E.MOVE_VOCAB, "ability": E.ABILITY_VOCAB},
        "orderings": {
            "types": names(E.TYPES), "statuses": names(E.STATUSES), "boosts": E.BOOSTS,
            "stats": E.STATS, "effects": names(E.EFFECTS), "weathers": names(E.WEATHERS),
            "fields": names(E.FIELDS), "side_conditions": names(E.SIDE_CONDS),
            "categories": names(E.CATEGORIES),
        },
        "actions": {"0-5": "switch to team slot i (stable first-seen team order)",
                    "6-9": "move j (order of the active Pokémon's moves)",
                    "10-13": "terastallize + move j"},
    }
    if model is not None and model.cfg.encoder_version > 1:
        # Only v2+ specs carry the version: V1's file stays byte-identical to the released one
        encoder = model_encoder(model)
        extra = encoder.spec()
        spec = {"encoder_version": encoder.version, **spec,
                "inputs": [{"name": n, "shape": ["batch", *shape], "dtype": dt}
                           for n, (shape, dt) in encoder.layout.items()],
                "model": {k: v for k, v in model.cfg.to_dict().items()
                          if k in ENCODER_FLAGS and (v or k not in OPTIONAL_FLAGS)},
                **{k: v for k, v in extra.items() if k != "orderings"}}
        spec["orderings"].update(extra.get("orderings", {}))
    if model is not None and has_memory(model):
        spec["memory"] = memory_spec(model)
    # "\n" on every OS: ElsaMina's copy must stay byte-identical (write_text would emit CRLF on Windows)
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(json.dumps(spec, indent=1))


def memory_spec(model: GladionTransformer) -> dict:
    """The spec's "memory" section: what ElsaMina needs to keep a battle's cache."""
    cfg = model.cfg
    window, layers, d = cfg.memory, cfg.n_layers, cfg.d_model
    return {
        "window": window, "layers": layers, "d_model": d, "heads": cfg.n_heads, "token": "field",
        "inputs": [{"name": "past_kv", "shape": ["batch", layers, 2, window, d], "dtype": "float32"},
                   {"name": "past_len", "shape": ["batch"], "dtype": "int64"}],
        "outputs": [{"name": "new_kv", "shape": ["batch", layers, 2, d], "dtype": "float32"}],
        "slots": (f"past_kv[b, l, 0 | 1, i]: the key | value of the field token at layer l of the decision "
                  f"{window} - i decisions back (slot {window - 1}: the previous decision); the last "
                  f"past_len slots are filled, the others zeros. After a decision, drop slot 0, shift the "
                  f"others down by one and write new_kv[b, l, 0 | 1] into slot {window - 1}; past_len + 1, "
                  f"at most {window}"),
        "append": APPEND_RULE,
    }


def export(model: GladionTransformer, out_dir: Path | str) -> Path:
    """Writes gladion.onnx and encoder_spec.json into out_dir. The graph has the
    same inputs and outputs for every model size (see tests/test_export_contract.py); a model
    with memory adds its cache's."""
    out = Path(out_dir)
    out.mkdir(parents=True, exist_ok=True)
    onnx_path = out / "gladion.onnx"
    model = model.to("cpu").eval()
    names, outputs = export_names(model)
    v1 = model.cfg.encoder_version == 1 and not has_memory(model)
    torch.onnx.export(
        wrapper_of(model, model_inputs(model)), dummy_inputs() if v1 else export_inputs(model, 2),
        str(onnx_path), input_names=names, output_names=outputs,
        dynamic_axes={n: {0: "batch"} for n in names + outputs},
        opset_version=OPSET, dynamo=False,
    )
    if has_memory(model):
        write_memory_output_shape(onnx_path, model)
    write_spec(out / "encoder_spec.json", model)
    if model.priors is not None:
        with open(out / "set_priors.json", "w", encoding="utf-8", newline="\n") as f:
            f.write(model.priors.to_json())
    return onnx_path


def write_memory_output_shape(onnx_path: Path, model: GladionTransformer) -> None:
    """new_kv's sizes after the batch: the tracer leaves them symbolic ("Reshapenew_kv_dim_1"...),
    ONNX's shape inference finds [L, 2, d]; written into the graph so that a reader can trust them."""
    import onnx
    graph_model = onnx.load(str(onnx_path))
    output = next(o for o in graph_model.graph.output if o.name == "new_kv")
    for dim, size in zip(output.type.tensor_type.shape.dim[1:], (model.cfg.n_layers, 2, model.cfg.d_model)):
        dim.Clear()
        dim.dim_value = size
    onnx.checker.check_model(graph_model)
    onnx.save(graph_model, str(onnx_path))


def parity(model: GladionTransformer, onnx_path: Path | str, batch: int = 64) -> dict:
    """Max |ONNX - PyTorch| on random observations (and caches), or {} without onnxruntime. Also
    how often both pick the same legal action ("agreement")."""
    try:
        import onnxruntime as ort
    except ImportError:
        return {}
    x = export_inputs(model, batch)
    names, _ = export_names(model)
    with torch.no_grad():
        ref = [t.numpy() for t in wrapper_of(model.to("cpu").eval(), model_inputs(model))(*x)]
    sess = ort.InferenceSession(str(onnx_path), providers=["CPUExecutionProvider"])
    got = sess.run(None, {n: t.numpy() for n, t in zip(names, x)})
    legal = x[5].numpy()
    out = {"logits": float(np.abs(got[0] - ref[0])[legal].max()),
           "value": float(np.abs(got[1] - ref[1]).max()),
           "agreement": float(np.mean(np.where(legal, got[0], -np.inf).argmax(-1)
                                      == np.where(legal, ref[0], -np.inf).argmax(-1)))}
    if has_memory(model):
        out["new_kv"] = float(np.abs(got[2] - ref[2]).max())
    return out


def quantize_int8(onnx_path: Path | str, out_path: Path | str | None = None) -> Path:
    """gladion.int8.onnx next to `onnx_path` (or `out_path`): ONNX Runtime's dynamic quantization
    of every constant weight (int8, the activations quantized at run time): the MatMuls whose weight
    is a constant, and the Gemms (2-D Linears), which it turns into MatMuls first. The attention's
    MatMuls (both operands computed, the memory's included) and every other operator stay float32."""
    import tempfile

    import onnx
    from onnxruntime.quantization import QuantType, quantize_dynamic
    out = Path(out_path) if out_path is not None else Path(onnx_path).with_name(INT8_FILE)
    graph_model = onnx.load(str(onnx_path))
    bypass_weight_identities(graph_model.graph)
    with tempfile.TemporaryDirectory() as tmp:
        plain = Path(tmp) / "gladion.onnx"
        onnx.save(graph_model, str(plain))
        quantize_dynamic(str(plain), str(out), weight_type=QuantType.QInt8, op_types_to_quantize=["MatMul"],
                         extra_options={"MatMulConstBOnly": True})
    return out


def bypass_weight_identities(graph) -> int:
    """Feeds the nodes that read a weight through an Identity (how the exporter shares a weight
    between two uses: the move MLP on known and candidate moves) the weight itself, so that the
    quantizer sees a constant there too. Returns how many Identities it removed."""
    weights = {init.name for init in graph.initializer}
    outputs = {o.name for o in graph.output}
    alias = {node.output[0]: node.input[0] for node in graph.node
             if node.op_type == "Identity" and node.input[0] in weights and node.output[0] not in outputs}
    for node in graph.node:
        for i, name in enumerate(node.input):
            if name in alias:
                node.input[i] = alias[name]
    kept = [node for node in graph.node if not (node.op_type == "Identity" and node.output[0] in alias)]
    del graph.node[:]
    graph.node.extend(kept)
    return len(alias)


def export_checkpoint(ckpt: Path | str, out_dir: Path | str, int8: bool = False) -> dict:
    state = torch.load(ckpt, map_location="cpu", weights_only=False)
    model = build_model(state)
    onnx_path = export(model, out_dir)
    diff = parity(model, onnx_path)
    print(f"[export] {ckpt} ({describe(model)}) -> {onnx_path}")
    if diff:
        print(f"[export] parity vs PyTorch: max |logits diff| {diff['logits']:.2e}, "
              f"max |value diff| {diff['value']:.2e}"
              + (f", max |new_kv diff| {diff['new_kv']:.2e}" if "new_kv" in diff else ""))
    else:
        print("[export] (pip install onnxruntime to run the parity check)")
    if int8:
        int8_path = quantize_int8(onnx_path)
        diff["int8"] = parity(model, int8_path, batch=512)
        print(f"[export] int8 -> {int8_path} ({int8_path.stat().st_size / 2**20:.1f} MiB): same action as "
              f"PyTorch float32 on {diff['int8']['agreement']:.1%} of 512 random observations, max |logits "
              f"diff| {diff['int8']['logits']:.2e} (measure it on the test battles: train.py offline-eval)")
    return diff


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--ckpt", required=True)
    ap.add_argument("--out", default="export")
    ap.add_argument("--int8", action="store_true",
                    help="also write gladion.int8.onnx (dynamic quantization of the MatMul weights)")
    args = ap.parse_args()
    export_checkpoint(args.ckpt, args.out, int8=args.int8)


if __name__ == "__main__":
    main()
