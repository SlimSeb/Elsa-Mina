"""Gladion v1.2's memory across a battle's decisions (memory.py; model.py's memory; dataset.py's
trajectory_batches; offline.py and train.py with batch_by battle; export_onnx.py's cache inputs and
--int8). Synthetic data, CPU (and CUDA when there is one), no Showdown.

The equivalences that make the memory trustworthy: the windowed training form (memory.Window) gives
the same outputs as running the battle one decision at a time with a cache (memory.Past, what
ONNX and ElsaMina run), and as a flattened block-causal reference (every decision's tokens in one
sequence, plain SDPA with a boolean mask)."""

import json
import math
from pathlib import Path
from types import SimpleNamespace

import numpy as np
import onnx
import pytest
import torch
import torch.nn.functional as F

import human_data as H
import memory as M
import offline as O
from checkpoint import load_checkpoint, save_checkpoint
from dataset import ShardDataset, ShardWriter, discounted_returns, pack, row_range, trajectories, write_meta
from encoder_v2 import V1_LAYOUT
from export_onnx import (INT8_FILE, MEMORY_INPUTS, MEMORY_OUTPUTS, export, export_inputs, export_names,
                         memory_inputs, model_inputs, parity, quantize_int8, random_inputs)
from model import FIELD_TOK, build_model
from tests.helpers import make_model, random_obs

K = 4
LENGTHS = [7, 3, 1, 9, 2]          # trajectories in one batch, two longer than K
V21 = dict(encoder_version=2, history=True, move_effects=True)       # v1.1's observation
CONFIGS = {
    "v1": dict(),
    "v2.1-meanmax": dict(move_pool="meanmax", **V21),                 # v1.1's recipe
    "v2-matchups-typed-history-tokens": dict(encoder_version=2, matchup_tokens=True, typed_ffn=True,
                                             history_tokens=4),
}
TOL = dict(atol=2e-5, rtol=1e-4)
GAMMA = 0.995


def memory_model(name="v2.1-meanmax", window=K, seed=0, **cfg):
    """An eval-mode model with memory and a large random age embedding (so a wrong slot shows)."""
    model = make_model("small", seed=seed, memory=window, **{**CONFIGS[name], **cfg}).eval()
    with torch.no_grad():
        model.age_emb.normal_(0, 0.5)
    return model


def obs_of(model, n, seed=0):
    return dict(zip(model_inputs(model), random_inputs(n, seed, model=model)))


def positions(lengths):
    return np.concatenate([np.arange(n) for n in lengths])


def windowed(model, obs, lengths, visible=None):
    index = M.window_index(positions(lengths), model.cfg.memory, visible)
    return model.forward_train(obs, memory=M.Window(torch.as_tensor(index)))[:2]


def stepwise(model, obs, lengths, cuts=None):
    """Each trajectory one decision at a time with its cache (forward_step, memory.append), the
    cache emptied at the trajectory's cut (cuts[t] > 0): what ElsaMina does."""
    cfg = model.cfg
    logits, values, row = [], [], 0
    for t, n in enumerate(lengths):
        kv, length = M.empty_cache(1, cfg.n_layers, cfg.memory, cfg.d_model)
        for step in range(n):
            if cuts is not None and step == cuts[t] > 0:
                kv, length = M.empty_cache(1, cfg.n_layers, cfg.memory, cfg.d_model)
            one = {key: value[row: row + 1] for key, value in obs.items()}
            step_logits, step_value, new_kv = model.forward_step(one, kv, length)
            kv, length = M.append(kv, length, new_kv)
            logits.append(step_logits)
            values.append(step_value)
            row += 1
    return torch.cat(logits), torch.cat(values)


# --------------------------------------------------------------------------
# memory.py: windows, truncation, the cache
# --------------------------------------------------------------------------
def test_window_index_holds_the_previous_rows_of_the_same_trajectory_oldest_first():
    seq_pos = np.array([0, 1, 2, 3, 0, 1])
    np.testing.assert_array_equal(M.window_index(seq_pos, 3), [
        [-1, -1, -1], [-1, -1, 0], [-1, 0, 1], [0, 1, 2],     # slot 2: the previous decision
        [-1, -1, -1], [-1, -1, 4]])                            # another trajectory: never the first's rows
    np.testing.assert_array_equal(M.window_index(seq_pos, 3, np.array([0, 0, 0, 2, 0, 0]))[3], [-1, -1, 2])
    np.testing.assert_array_equal(M.window_index(seq_pos, 2)[3], [1, 2])     # the K latest


def test_visible_from_full_empty_and_unknown_modes():
    seq_pos = positions(LENGTHS)
    np.testing.assert_array_equal(M.visible_from(seq_pos, "full"), np.zeros(len(seq_pos)))
    np.testing.assert_array_equal(M.visible_from(seq_pos, "empty"), seq_pos)
    assert (M.window_index(seq_pos, K, M.visible_from(seq_pos, "empty")) == -1).all()
    with pytest.raises(ValueError, match="unknown memory mode"):
        M.visible_from(seq_pos, "half")


def cuts_of(seq_pos, visible):
    """Each trajectory's cut (0: not cut), read back from visible_from's rows."""
    starts = np.flatnonzero(seq_pos == 0)
    return [int(visible[s: e].max()) for s, e in zip(starts, np.append(starts[1:], len(seq_pos)))]


def test_reset_cuts_each_trajectory_once_after_its_first_decision():
    lengths = [1, 2, 5, 9] * 50
    seq_pos = positions(lengths)
    visible = M.visible_from(seq_pos, "reset", np.random.default_rng(0), p=1.0)
    cuts = cuts_of(seq_pos, visible)
    for n, cut, start in zip(lengths, cuts, np.flatnonzero(seq_pos == 0)):
        assert cut == 0 if n == 1 else 1 <= cut <= n - 1
        rows = visible[start: start + n]
        np.testing.assert_array_equal(rows, np.where(np.arange(n) >= cut, cut, 0))
    assert {c for n, c in zip(lengths, cuts) if n == 9} == set(range(1, 9))     # uniform in [1, n-1]


def test_reset_cuts_about_p_of_the_trajectories_and_draws_as_much_whatever_p():
    seq_pos = positions([6] * 4000)
    share = np.mean(np.array(cuts_of(seq_pos, M.visible_from(seq_pos, "reset", np.random.default_rng(1), 0.25))) > 0)
    assert abs(share - 0.25) < 0.03
    np.testing.assert_array_equal(M.visible_from(seq_pos, "reset", np.random.default_rng(1), 0.0), 0)
    after = []
    for p in (0.0, 0.25, 1.0):
        rng = np.random.default_rng(2)
        M.visible_from(seq_pos, "reset", rng, p)
        after.append(rng.random())
    assert after[0] == after[1] == after[2]        # a resumed run's generator stays in step


def test_append_drops_the_oldest_and_writes_the_new_token_last():
    kv, length = M.empty_cache(2, 3, K, 8)
    for i in range(K + 2):
        new = torch.full((2, 3, 2, 8), float(i + 1))
        kv, length = M.append(kv, length, new)
        assert kv[:, :, :, -1].eq(i + 1).all() and length.tolist() == [min(i + 1, K)] * 2
    assert kv[0, 0, 0, :, 0].tolist() == [3.0, 4.0, 5.0, 6.0]


def test_the_cache_of_large_with_memory_64_is_1_25_mib_a_battle():
    kv, length = M.empty_cache(1, 5, 64, 512)                  # large: 5 layers, d_model 512
    assert kv.numel() * kv.element_size() == 1.25 * 2**20 and length.shape == (1,)


def test_memory_window_reads_the_config():
    assert M.memory_window(make_model("small", memory=K)) == K
    assert M.memory_window(make_model("small")) == 0
    assert M.memory_window(object()) == 0


# --------------------------------------------------------------------------
# model.py: the windowed form == step by step with a cache == the flattened reference
# --------------------------------------------------------------------------
@pytest.mark.parametrize("name", list(CONFIGS))
def test_windowed_training_equals_step_by_step_inference_with_a_cache(name):
    model = memory_model(name)
    obs = obs_of(model, sum(LENGTHS))
    with torch.no_grad():
        logits, value = windowed(model, obs, LENGTHS)
        step_logits, step_value = stepwise(model, obs, LENGTHS)
        alone_logits, alone_value = model(obs)
    torch.testing.assert_close(logits, step_logits, **TOL)
    torch.testing.assert_close(value, step_value, **TOL)
    # The memory is used: past decisions change the outputs, the first decisions see nothing
    first = torch.as_tensor(positions(LENGTHS) == 0)
    torch.testing.assert_close(value[first], alone_value[first], **TOL)
    assert (value[~first] - alone_value[~first]).abs().min() > 1e-6


def reference_layer(layer, x, mask, index, segments):
    """EncoderLayer.forward on every decision's tokens flattened into one sequence: each token's
    keys are its own decision's (the usual mask) and the field token of the decisions in its window."""
    rows, tokens, dim = x.shape
    heads = layer.n_heads
    head_dim = dim // heads
    q, k, v = layer.qkv(layer.norm1(x)).view(rows, tokens, 3, heads, head_dim).permute(2, 0, 3, 1, 4)

    def flat(t):                                  # [rows, H, T, dh] -> [1, H, rows x T, dh]
        return t.transpose(0, 1).reshape(1, heads, rows * tokens, head_dim)

    own = (mask if mask.dim() == 4 else mask[None, None]).expand(rows, 1, tokens, tokens)[:, 0]
    big = torch.zeros(rows * tokens, rows * tokens, dtype=torch.bool)
    for r in range(rows):
        block = slice(r * tokens, (r + 1) * tokens)
        big[block, block] = own[r]
        for past in index[r][index[r] >= 0]:
            big[block, int(past) * tokens + FIELD_TOK] = True
    a = F.scaled_dot_product_attention(flat(q), flat(k), flat(v), attn_mask=big)
    a = a[0].reshape(heads, rows, tokens, head_dim).permute(1, 2, 0, 3).reshape(rows, tokens, dim)
    x = x + layer.proj(a)
    return x + layer.feed_forward(layer.norm2(x), segments)


def reference_forward(model, obs, index):
    x, key_present, move_vec, _ = model._embed(obs)
    mask, segments = model.attention_mask(key_present), model.segments
    for i, layer in enumerate(model.layers):
        if i == model.inject_at:
            x, key_present = model._inject_matchups(obs, x, key_present)
            mask, segments = model.attention_mask(key_present, full=True), model.segments_full
        x = reference_layer(layer, x, mask, index, segments)
    return model._heads(obs, model.final_norm(x), move_vec)[:2]


@pytest.mark.parametrize("name", list(CONFIGS))
@pytest.mark.parametrize("window", [K, 16], ids=["sliding", "whole-battle"])
def test_windowed_training_equals_a_flattened_block_causal_mask(name, window):
    """The reference has no age embedding (a per-query, per-key bias): zeroed here, tested above."""
    model = memory_model(name, window=window)
    with torch.no_grad():
        model.age_emb.zero_()
    obs = obs_of(model, sum(LENGTHS), seed=1)
    index = M.window_index(positions(LENGTHS), window)
    with torch.no_grad():
        logits, value = windowed(model, obs, LENGTHS)
        ref_logits, ref_value = reference_forward(model, obs, index)
    torch.testing.assert_close(logits, ref_logits, **TOL)
    torch.testing.assert_close(value, ref_value, **TOL)


def test_a_cut_battle_sees_what_a_cache_emptied_at_the_cut_would():
    model = memory_model()
    obs = obs_of(model, sum(LENGTHS), seed=2)
    seq_pos = positions(LENGTHS)
    visible = M.visible_from(seq_pos, "reset", np.random.default_rng(3), p=1.0)
    with torch.no_grad():
        logits, value = windowed(model, obs, LENGTHS, visible)
        step_logits, step_value = stepwise(model, obs, LENGTHS, cuts_of(seq_pos, visible))
    torch.testing.assert_close(logits, step_logits, **TOL)
    torch.testing.assert_close(value, step_value, **TOL)


def test_forward_is_the_step_with_an_empty_cache():
    model = memory_model()
    obs = obs_of(model, 6)
    kv, length = M.empty_cache(6, model.cfg.n_layers, K, model.cfg.d_model)
    with torch.no_grad():
        logits, value = model(obs)
        step_logits, step_value, new_kv = model.forward_step(obs, kv, length)
    torch.testing.assert_close(step_logits, logits, **TOL)
    torch.testing.assert_close(step_value, value, **TOL)
    assert new_kv.shape == (6, model.cfg.n_layers, 2, model.cfg.d_model)


def test_a_decision_depends_neither_on_later_decisions_nor_on_other_battles():
    model = memory_model()
    obs = obs_of(model, sum(LENGTHS), seed=4)
    other = obs_of(model, sum(LENGTHS), seed=5)
    changed = {k: v.clone() for k, v in obs.items()}
    rows = slice(10, 13)                       # the second trajectory (7 rows, then 3)...
    changed_rows = slice(12, 13)               # ...its last decision, and then the next battles
    for key in changed:
        changed[key][changed_rows] = other[key][changed_rows]
        changed[key][13:] = other[key][13:]
    with torch.no_grad():
        logits, value = windowed(model, obs, LENGTHS)
        new_logits, new_value = windowed(model, changed, LENGTHS)
    torch.testing.assert_close(new_value[:12], value[:12], **TOL)
    torch.testing.assert_close(new_logits[:12], logits[:12], **TOL)
    assert not torch.allclose(new_value[rows], value[rows])


def test_the_loss_of_a_decision_reaches_the_past_decisions_only():
    model = make_model("small", memory=K, **CONFIGS["v1"]).train()
    obs = obs_of(model, sum(LENGTHS))
    feats = obs["mon_feats"].requires_grad_(True)
    value = windowed(model, obs, LENGTHS)[1]
    value[5].backward()                       # the first trajectory's 6th decision
    touched = feats.grad.abs().flatten(1).sum(1) > 0
    assert touched.tolist() == [i <= 5 for i in range(sum(LENGTHS))]


def test_memory_options_are_checked():
    with pytest.raises(ValueError, match="memory -1"):
        make_model("small", memory=-1)
    plain = make_model("small")
    obs = obs_of(plain, 3)
    with pytest.raises(ValueError, match="no memory"):
        plain.forward_train(obs, memory=M.Window(torch.full((3, K), -1)))
    assert not hasattr(plain, "age_emb")


def test_a_checkpoint_keeps_the_memory_and_its_age_embedding(tmp_path):
    model = memory_model()
    save_checkpoint(tmp_path / "m.pt", model)
    back = build_model(load_checkpoint(tmp_path / "m.pt")).eval()
    assert back.cfg.memory == K
    torch.testing.assert_close(back.age_emb, model.age_emb)
    obs = obs_of(model, sum(LENGTHS))
    with torch.no_grad():
        torch.testing.assert_close(windowed(back, obs, LENGTHS)[1], windowed(model, obs, LENGTHS)[1])


@pytest.mark.skipif(not torch.cuda.is_available(), reason="no GPU")
def test_memory_on_cuda_matches_the_cache_and_trains_in_bf16():
    model = memory_model().to("cuda")
    obs = {k: v.to("cuda") for k, v in obs_of(model, sum(LENGTHS)).items()}
    index = torch.as_tensor(M.window_index(positions(LENGTHS), K), device="cuda")
    with torch.no_grad():
        logits, value = model.forward_train(obs, memory=M.Window(index))[:2]
        cpu = model.to("cpu")
        step_value = stepwise(cpu, {k: v.cpu() for k, v in obs.items()}, LENGTHS)[1]
    torch.testing.assert_close(value.cpu(), step_value, atol=1e-4, rtol=1e-3)
    model = model.to("cuda").train()
    with torch.autocast("cuda", dtype=torch.bfloat16):
        value = model.forward_train(obs, memory=M.Window(index))[1]
    value.float().sum().backward()
    assert all(torch.isfinite(p.grad).all() for p in model.parameters() if p.grad is not None)
    assert model.age_emb.grad.abs().sum() > 0


# --------------------------------------------------------------------------
# export_onnx.py: the cache's inputs and output, step by step in ONNX Runtime, int8
# --------------------------------------------------------------------------
def signature(values):
    return [(v.name, v.type.tensor_type.elem_type,
             [d.dim_param or d.dim_value for d in v.type.tensor_type.shape.dim]) for v in values]


@pytest.fixture(scope="module")
def exported_memory(tmp_path_factory):
    model = memory_model()
    out = tmp_path_factory.mktemp("memory")
    return model, export(model, out), out


def test_a_memory_model_exports_its_cache_inputs_and_output(exported_memory):
    model, onnx_path, out = exported_memory
    graph = onnx.load(str(onnx_path)).graph
    layers, d = model.cfg.n_layers, model.cfg.d_model
    inputs = signature(graph.input)
    assert [name for name, _, _ in inputs] == model_inputs(model) + MEMORY_INPUTS
    assert inputs[-2:] == [("past_kv", onnx.TensorProto.FLOAT, ["batch", layers, 2, K, d]),
                           ("past_len", onnx.TensorProto.INT64, ["batch"])]
    assert signature(graph.output)[2:] == [("new_kv", onnx.TensorProto.FLOAT, ["batch", layers, 2, d])]
    assert [o.name for o in graph.output] == ["logits", "value"] + MEMORY_OUTPUTS
    assert export_names(model) == (model_inputs(model) + MEMORY_INPUTS, ["logits", "value"] + MEMORY_OUTPUTS)
    spec = json.loads((out / "encoder_spec.json").read_text())
    memory = spec["memory"]
    assert (memory["window"], memory["layers"], memory["d_model"], memory["token"]) == (K, layers, d, "field")
    assert [i["name"] for i in memory["inputs"]] == MEMORY_INPUTS and "Invalid choice" in memory["append"]
    assert spec["model"]["encoder_version"] == 2 and "memory" not in spec["model"]


def test_a_model_without_memory_exports_no_memory_section(tmp_path):
    export(make_model("small", move_pool="meanmax", **V21).eval(), tmp_path)
    assert "memory" not in json.loads((tmp_path / "encoder_spec.json").read_text())


def test_the_onnx_step_matches_pytorch(exported_memory):
    model, onnx_path, _ = exported_memory
    diff = parity(model, onnx_path, batch=16)
    assert diff["logits"] < 1e-4 and diff["value"] < 1e-4 and diff["new_kv"] < 1e-4
    assert diff["agreement"] == 1.0


def test_memory_inputs_are_empty_first_full_last_and_zero_where_empty():
    model = memory_model()
    kv, length = memory_inputs(6, 0, model)
    assert length[0] == 0 and length[-1] == K
    for row in range(6):
        empty = K - int(length[row])
        assert kv[row, :, :, :empty].eq(0).all() and kv[row, :, :, empty:].ne(0).all()
    assert len(export_inputs(model, 6)) == len(model_inputs(model)) + 2


def run_battle_in_onnx(session, model, obs, lengths):
    """What ElsaMina does: each trajectory one decision at a time, the cache (numpy) carried."""
    cfg = model.cfg
    names = model_inputs(model)
    values, row = [], 0
    for n in lengths:
        kv = np.zeros((1, cfg.n_layers, 2, cfg.memory, cfg.d_model), np.float32)
        length = np.zeros(1, np.int64)
        for _ in range(n):
            feed = {name: obs[name][row: row + 1].numpy() for name in names}
            _, value, new_kv = session.run(None, {**feed, "past_kv": kv, "past_len": length})
            kv = np.concatenate([kv[:, :, :, 1:], new_kv[:, :, :, None]], axis=3)
            length = np.minimum(length + 1, cfg.memory)
            values.append(value)
            row += 1
    return np.concatenate(values)


def test_a_battle_run_step_by_step_in_onnx_runtime_matches_the_windowed_model(exported_memory):
    ort = pytest.importorskip("onnxruntime")
    model, onnx_path, _ = exported_memory
    session = ort.InferenceSession(str(onnx_path), providers=["CPUExecutionProvider"])
    obs = obs_of(model, sum(LENGTHS), seed=6)
    with torch.no_grad():
        value = windowed(model, obs, LENGTHS)[1].numpy()
    np.testing.assert_allclose(run_battle_in_onnx(session, model, obs, LENGTHS), value, atol=1e-4)


def matmuls(graph):
    """(MatMuls with a constant weight, MatMuls of two computed operands). A weight used twice
    (the move MLP on known and candidate moves) reaches its second MatMul through an Identity."""
    weights = {init.name for init in graph.initializer}
    weights |= {node.output[0] for node in graph.node if node.op_type == "Identity" and node.input[0] in weights}
    plain = [node for node in graph.node if node.op_type == "MatMul"]
    return ([node for node in plain if any(i in weights for i in node.input)],
            [node for node in plain if not any(i in weights for i in node.input)])


def test_int8_quantizes_every_weight_matmul_and_keeps_the_attention_in_float32(exported_memory):
    ort = pytest.importorskip("onnxruntime")
    model, onnx_path, out = exported_memory
    int8_path = quantize_int8(onnx_path)
    assert int8_path == out / INT8_FILE
    weight_matmuls, computed = matmuls(onnx.load(str(onnx_path)).graph)
    graph = onnx.load(str(int8_path)).graph
    quantized = [node for node in graph.node if node.op_type == "MatMulInteger"]
    left, still_computed = matmuls(graph)
    # Every weight in int8: the MatMuls', and the Gemms' (2-D Linears, turned into MatMuls first)
    assert len(quantized) >= len(weight_matmuls) > 0 and left == []
    assert not any(node.op_type == "Gemm" for node in graph.node)
    # QK^T and attention x V of every layer, the memory's keys and values among them, in float32
    assert [n.name for n in still_computed] == [n.name for n in computed]
    assert len(computed) == 2 * model.cfg.n_layers
    assert int8_path.stat().st_size < 0.5 * onnx_path.stat().st_size
    diff = parity(model, int8_path, batch=256)
    assert math.isfinite(diff["logits"]) and diff["new_kv"] < 0.5 and diff["agreement"] > 0.8
    session = ort.InferenceSession(str(int8_path), providers=["CPUExecutionProvider"])
    obs = obs_of(model, sum(LENGTHS), seed=7)
    with torch.no_grad():
        value = windowed(model, obs, LENGTHS)[1].numpy()
    np.testing.assert_allclose(run_battle_in_onnx(session, model, obs, LENGTHS), value, atol=0.1)


def test_bench_onnx_carries_the_cache_through_each_fixture_in_order(exported_memory, tmp_path):
    import gzip

    import bench_onnx as B
    model, onnx_path, out = exported_memory
    parts = [obs_of(model, n, seed=10 + i) for i, n in enumerate((5, 3))]
    for i, obs in enumerate(parts):
        n = len(obs["mask"])
        decisions = [{name: value[row].flatten().tolist() for name, value in obs.items()} for row in range(n)]
        with gzip.open(tmp_path / f"battle-{i}.json.gz", "wt", encoding="utf-8") as f:
            json.dump({"decisions": decisions}, f)
    result = B.run_worker(onnx_path, out / "encoder_spec.json", tmp_path, threads=1, repeat=2)
    obs = {name: torch.cat([part[name] for part in parts]) for name in parts[0]}
    with torch.no_grad():
        logits, value = windowed(model, obs, [5, 3])
    legal = obs["mask"].numpy()
    np.testing.assert_allclose(np.asarray(result["logits"])[legal], logits.numpy()[legal], atol=1e-4)
    np.testing.assert_allclose(result["value"], value.numpy(), atol=1e-4)
    assert result["decisions"] == 8 and result["ms_median"] > 0
    assert B.compare(result, result)["agreement"] == 1.0


def test_the_released_models_have_no_memory():
    root = Path(__file__).resolve().parents[3] / "src/ElsaMina.Battles/Models"
    specs = sorted(root.glob("Gladion*/encoder_spec.json"))
    assert specs and all("memory" not in json.loads(p.read_text()) for p in specs)


def test_players_and_the_onnx_policy_refuse_a_memory_model(exported_memory):
    from players import InferenceBatcher
    model, _, out = exported_memory
    with pytest.raises(ValueError, match="memory"):
        InferenceBatcher(model, torch.device("cpu"))
    with pytest.raises(ValueError, match="memory"):
        O.OnnxPolicy(out)


# --------------------------------------------------------------------------
# dataset.py: whole trajectories
# --------------------------------------------------------------------------
def write_chunks(root: Path, chunks, seed: int, first_battle: int = 0, shard_size: int = 8) -> None:
    """A human_data.py-like split: one folder per chunk (c00000...), each battle's two sides one
    after the other, rows in step order. chunks: per chunk, per battle, the two sides' lengths."""
    rng = np.random.default_rng(seed)
    obs = random_obs(sum(a + b for chunk in chunks for a, b in chunk), seed)
    shards, row, battle = [], 0, first_battle
    for c, chunk in enumerate(chunks):
        writer = ShardWriter(root / f"c{c:05d}", shard_size=shard_size, obs_layout=V1_LAYOUT, extra=H.EXTRA)
        for sides in chunk:
            result = float(rng.choice([1.0, -1.0]))
            for side, n in enumerate(sides):
                rewards = [float(rng.choice([0.0, 0.1, -0.1])) for _ in range(n)]
                rewards[-1] += result if side == 0 else -result
                rets = discounted_returns(rewards, GAMMA)
                rating = int(rng.choice([1550, 1800]))
                for step in range(n):
                    o = obs[row]
                    action = int(rng.choice(np.flatnonzero(o["mask"])))
                    probs = np.zeros(len(o["mask"]), dtype=np.float32)
                    probs[action] = 1.0
                    writer.add(o, probs, action, 0.0, float(rets[step]), traj=battle * 2 + side, step=step,
                               reward=rewards[step], done=int(step == n - 1), rating=rating, turn=step + 1,
                               label_ok=1, result=int(result if side == 0 else -result))
                    row += 1
            battle += 1
        shards += [{"file": f"c{c:05d}/{s['file']}", "n": s["n"]} for s in writer.close()]
    write_meta(root, shards, {}, V1_LAYOUT, H.EXTRA)


def random_chunks(rng, n_chunks, battles=(2, 5), longest=12):
    return [[(int(rng.integers(1, longest)), int(rng.integers(1, longest)))
             for _ in range(int(rng.integers(*battles)))] for _ in range(n_chunks)]


@pytest.fixture
def chunked(tmp_path):
    """A dataset in chunk folders: 10 train chunks, 2 val, 2 test."""
    rng = np.random.default_rng(0)
    root = tmp_path / "chunked"
    for i, (split, n) in enumerate((("train", 10), ("val", 2), ("test", 2))):
        write_chunks(root / split, random_chunks(rng, n), seed=i, first_battle=1000 * i)
    (root / "meta.json").write_text(json.dumps({"model_flags": {"encoder_version": 1},
                                                "set_priors": None, "gamma": GAMMA}))
    return root


def check_batches(batches, max_rows):
    """Every batch: whole trajectories, in step order, at most max_rows rows unless one alone."""
    seen = []
    for mb in batches:
        traj, step = mb["traj"], mb["step"]
        starts, lengths = trajectories(traj, step)
        np.testing.assert_array_equal(mb["seq_pos"], step)
        assert len(traj) <= max_rows or len(starts) == 1
        assert mb["obs"]["mask"].shape[0] == len(traj) == len(mb["row"])
        seen.append(mb)
    return seen


def test_trajectory_batches_visit_each_row_once_in_whole_trajectories(chunked):
    train = ShardDataset(chunked / "train", val_frac=0.0)
    batches = check_batches(train.trajectory_batches("train", 16, rng=np.random.default_rng(0),
                                                     buffer_folders=3), 16)
    rows = np.concatenate([mb["row"] for mb in batches])
    assert sorted(rows.tolist()) == list(range(len(train)))
    traj = np.concatenate([mb["traj"] for mb in batches])
    starts, _ = trajectories(traj, np.concatenate([mb["step"] for mb in batches]))
    assert len(starts) == len(np.unique(traj))                       # never split across batches
    assert len(batches) <= math.ceil(len(train) / 16) + 2 * len(train.folders())


def test_trajectory_batches_are_shuffled_by_the_seed_and_in_order_without_one(chunked):
    train = ShardDataset(chunked / "train", val_frac=0.0)

    def order(rng):
        return np.concatenate([mb["row"] for mb in train.trajectory_batches("train", 16, rng=rng)]).tolist()
    assert order(np.random.default_rng(1)) == order(np.random.default_rng(1))
    assert order(np.random.default_rng(1)) != order(np.random.default_rng(2))
    assert order(None) == list(range(len(train)))


def test_a_trajectory_longer_than_a_batch_comes_alone(tmp_path):
    write_chunks(tmp_path / "train", [[(20, 3), (2, 2)]], seed=0)
    train = ShardDataset(tmp_path / "train", val_frac=0.0)
    batches = check_batches(train.trajectory_batches("train", 8), 8)
    assert [len(mb["row"]) for mb in batches] == [20, 7]


def test_trajectory_batches_refuse_what_they_cannot_read_whole(tmp_path, chunked):
    with pytest.raises(ValueError, match="val_frac 0"):
        next(ShardDataset(chunked / "train", val_frac=0.05).trajectory_batches("train", 16))
    writer = ShardWriter(tmp_path / "interleaved", shard_size=8, obs_layout=V1_LAYOUT, extra=H.EXTRA)
    for o, (traj, step) in zip(random_obs(4), [(0, 0), (1, 0), (0, 1), (1, 1)]):
        writer.add(o, np.eye(14, dtype=np.float32)[0], 0, 0.0, 0.0, traj=traj, step=step, reward=0.0,
                   done=0, rating=1500, turn=1, label_ok=1, result=1)
    writer.close()
    with pytest.raises(ValueError, match="not contiguous"):
        next(ShardDataset(tmp_path / "interleaved", val_frac=0.0).trajectory_batches("train", 16))
    plain = ShardWriter(tmp_path / "plain", shard_size=8)
    for o in random_obs(2):
        plain.add(o, np.eye(14, dtype=np.float32)[0], 0, 0.0, 0.0)
    plain.close()
    with pytest.raises(ValueError, match="no trajectory fields"):
        next(ShardDataset(tmp_path / "plain", val_frac=0.0).trajectory_batches("train", 16))


def test_trajectory_lengths_checks_every_folder(tmp_path, chunked):
    train = ShardDataset(chunked / "train", val_frac=0.0)
    lengths = train.trajectory_lengths()
    assert lengths.sum() == len(train) and len(lengths) == len(np.unique(train.column("traj")))
    # The same trajectory id in two folders: each folder alone looks fine
    split = tmp_path / "split"
    shards = []
    for c, steps in enumerate((range(0, 3), range(3, 5))):
        writer = ShardWriter(split / f"c{c:05d}", shard_size=8, obs_layout=V1_LAYOUT, extra=H.EXTRA)
        for o, step in zip(random_obs(len(steps), c), steps):
            writer.add(o, np.eye(14, dtype=np.float32)[0], 0, 0.0, 0.0, traj=7, step=step - steps[0], reward=0.0,
                       done=0, rating=1500, turn=1, label_ok=1, result=1)
        shards += [{"file": f"c{c:05d}/{s['file']}", "n": s["n"]} for s in writer.close()]
    write_meta(split, shards, {}, V1_LAYOUT, H.EXTRA)
    with pytest.raises(ValueError, match="two chunk folders"):
        ShardDataset(split, val_frac=0.0).trajectory_lengths()


def test_trajectories_pack_and_row_range():
    starts, lengths = trajectories(np.array([4, 4, 4, 9, 2, 2]), np.array([0, 1, 2, 0, 0, 1]))
    assert starts.tolist() == [0, 3, 4] and lengths.tolist() == [3, 1, 2]
    with pytest.raises(ValueError):
        trajectories(np.array([4, 4]), np.array([0, 2]))                 # a missing step
    with pytest.raises(ValueError):
        trajectories(np.array([4, 9, 4]), np.array([0, 0, 1]))           # the same id twice
    assert list(pack([3, 4, 2, 9, 1], 6)) == [[0], [1, 2], [3], [4]]
    assert row_range(np.array([5, 0]), np.array([2, 3])).tolist() == [5, 6, 0, 1, 2]
    assert row_range(np.array([], np.int64), np.array([], np.int64)).tolist() == []


def test_subset_keeps_whole_folders_numbered_from_zero(chunked):
    train = ShardDataset(chunked / "train", val_frac=0.0)
    folders = train.folders()
    assert folders == [f"c{i:05d}" for i in range(10)]
    part = train.subset([folders[3], folders[7]])
    assert part.folders() == [folders[3], folders[7]]
    rows = np.concatenate([mb["row"] for mb in part.trajectory_batches("train", 16)])
    assert sorted(rows.tolist()) == list(range(len(part))) and len(part) < len(train)
    assert len(train.folders()) == 10                                     # the original is untouched


def test_restrict_train_draws_whole_folders_until_it_has_the_battles(chunked):
    data = O.HumanData(chunked)
    sizes = {len(data["val"]), len(data["test"])}
    battles = {f: len(np.unique(data["train"].subset([f]).column("traj") // 2)) for f in data["train"].folders()}
    kept = data.restrict_train(12, seed=3)
    assert kept["of"] == sum(battles.values()) and kept["battles"] == sum(battles[f] for f in kept["folders"])
    assert kept["battles"] >= 12 and kept["battles"] - battles[kept["folders"][-1]] < 12 or len(kept["folders"]) == 1
    assert data["train"].folders() == [f for f in battles if f in kept["folders"]]
    assert {len(data["val"]), len(data["test"])} == sizes
    again = O.HumanData(chunked).restrict_train(12, seed=3)
    assert again["folders"] == kept["folders"]


# --------------------------------------------------------------------------
# offline.py / train.py: training and measuring on whole battles
# --------------------------------------------------------------------------
def train_run(root, out, model, save=None, resume=None, **cfg):
    torch.manual_seed(0)
    config = O.OfflineConfig(minibatch=24, warmup_steps=2, patience=5, lr=3e-3, **cfg)
    out.mkdir(parents=True, exist_ok=True)
    return O.offline_train(model, O.HumanData(root), config, "cpu", out, save or save_checkpoint,
                           log=lambda *_: None, resume=resume)


@pytest.mark.parametrize("algo", ["bc", "awbc"])
@pytest.mark.parametrize("window", [0, K], ids=["control", "memory"])
def test_offline_training_on_whole_battles(chunked, tmp_path, algo, window):
    model = make_model("small", memory=window)
    result = train_run(chunked, tmp_path / "run", model, algo=algo, batch_by="battle", epochs=3,
                       warmup_epochs=1)
    assert len(result["history"]) == 3 and (tmp_path / "run" / "offline.pt").exists()
    assert all(math.isfinite(h["val_nll"]) for h in result["history"])
    best = build_model(load_checkpoint(tmp_path / "run" / "offline.pt"))
    assert best.cfg.memory == window
    if algo == "bc":                 # awbc's actor loss is weighted by advantages that change
        assert result["history"][-1]["actor"] < result["history"][0]["actor"]


def test_offline_training_refuses_rows_for_a_memory_model_and_unknown_batching(chunked, tmp_path):
    with pytest.raises(ValueError, match="batch_by battle"):
        train_run(chunked, tmp_path / "a", make_model("small", memory=K), epochs=1)
    with pytest.raises(ValueError, match="unknown batch_by"):
        train_run(chunked, tmp_path / "b", make_model("small"), batch_by="game", epochs=1)


class Stopped(Exception):
    pass


def stop_after(epoch):
    def save(path, m, optimizer, **extra):
        save_checkpoint(path, m, optimizer, **extra)
        if path.name == "offline_last.pt" and extra["offline"]["epoch"] == epoch:
            raise Stopped
    return save


def test_a_stopped_memory_run_resumes_as_if_it_had_not_stopped(chunked, tmp_path):
    cfg = dict(algo="awbc", batch_by="battle", epochs=3, warmup_epochs=1, memory_trunc=0.5)
    straight = train_run(chunked, tmp_path / "straight", make_model("small", memory=K), **cfg)
    with pytest.raises(Stopped):
        train_run(chunked, tmp_path / "stopped", make_model("small", memory=K), save=stop_after(2), **cfg)
    last = load_checkpoint(tmp_path / "stopped" / "offline_last.pt")
    resumed = train_run(chunked, tmp_path / "stopped", build_model(last),
                        resume={**last["offline"], "opt": last["opt"]}, **cfg)
    assert [h["val_nll"] for h in resumed["history"]] == pytest.approx(
        [h["val_nll"] for h in straight["history"]], rel=1e-5)


def test_metrics_with_an_empty_cache_are_the_model_alone(chunked):
    model = memory_model("v1")
    test = O.HumanData(chunked)["test"]
    empty = O.predict(model, test, "cpu", batch=16, memory_mode="empty")
    alone = np.zeros(len(test), np.float32)
    with torch.no_grad():
        for mb in test.batches("train", 16):
            logits, _ = model(O.to_tensors(mb["obs"], "cpu"))
            logq = F.log_softmax(logits, -1)
            alone[mb["row"]] = logq.gather(1, torch.as_tensor(mb["action"]).unsqueeze(1)).squeeze(1).numpy()
    np.testing.assert_allclose(empty["logp"], alone, atol=1e-5)
    full = O.predict(model, test, "cpu", batch=16)
    assert not np.allclose(full["logp"], alone, atol=1e-4)
    for mode in M.MODES:
        m = O.offline_metrics(model, test, "cpu", memory_mode=mode)
        assert 0 <= m["all"]["top1"] <= 1 and math.isfinite(m["all"]["nll"])


def test_the_ordered_pass_gives_every_row_its_value_from_the_start_of_its_battle(chunked):
    model = memory_model("v1")
    train = O.HumanData(chunked)["train"]
    values = O.ordered_pass(model, train, "cpu", batch=16)
    with torch.no_grad():
        for mb in train.trajectory_batches("train", 16):
            index = M.window_index(mb["seq_pos"], K)
            value = model.forward_train(O.to_tensors(mb["obs"], "cpu"), memory=M.Window(torch.as_tensor(index)))[1]
            np.testing.assert_allclose(values[mb["row"]], value.numpy(), atol=1e-5)


def test_train_memory_options(chunked, tmp_path):
    import train
    args = train.build_parser().parse_args(["offline", "--data", str(chunked), "--size", "small",
                                            "--memory", str(K), "--train-battles", "10"])
    assert (args.memory_trunc, args.batch_by, args.buffer_folders, args.subset_seed) == (0.25, None, 4, 0)
    data = O.HumanData(chunked)
    model = train.offline_model(args, data)
    assert model.cfg.memory == K
    save_checkpoint(tmp_path / "plain.pt", make_model("small"))
    init = SimpleNamespace(**{**vars(args), "init": str(tmp_path / "plain.pt")})
    with pytest.raises(SystemExit, match="--memory"):
        train.offline_model(init, data)
    assert train.memory_mode_metrics(make_model("small"), data["test"], "cpu", 1700) == {}
    modes = train.memory_mode_metrics(model.eval(), data["test"], "cpu", 1700)
    assert set(modes) == {"empty", "reset"} and all("strong" in m for m in modes.values())


def test_training_on_a_subset_of_the_battles_with_either_loader(chunked, tmp_path):
    for batch_by in ("row", "battle"):
        data = O.HumanData(chunked)
        kept = data.restrict_train(12, seed=0)
        config = O.OfflineConfig(minibatch=24, warmup_steps=2, patience=5, lr=3e-3, epochs=1, batch_by=batch_by)
        torch.manual_seed(0)
        result = O.offline_train(make_model("small"), data, config, "cpu", tmp_path / batch_by, save_checkpoint,
                                 log=lambda *_: None)
        assert len(data["train"]) < len(O.HumanData(chunked)["train"]) and kept["battles"] >= 12
        assert math.isfinite(result["history"][0]["val_nll"])
