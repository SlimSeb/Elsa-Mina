import json

import numpy as np
import onnx
import pytest
import torch
from counts import Counts
from export_onnx import export, parity
from helpers import make_dex, make_team
from masking import IGNORED, already_used, hide, masked_loss
from model import SIZES, ModelConfig, TeamModel, count_params, load_checkpoint, pick_device, save_checkpoint
from test_tokens import SIX
from tokens import FIRST_VALUE, ITEM, MASK, N_SLOTS, N_TOKENS, SPECIES, UNKNOWN, Vocab

SETS = [make_team(*SIX, item="leftovers", ability="goodasgold", tera="steel", moves=["recover", "shadowball", "trick"]),
        make_team("Keldeo", *SIX[1:], item="choicespecs", moves=["surf"]),
        make_team("Kingambit", "Porygon2", *SIX[2:], item="airballoon", moves=["knockoff", "swordsdance"])]


@pytest.fixture
def vocab():
    return Vocab.build(SETS, min_count=1)


@pytest.fixture
def model(vocab):
    torch.manual_seed(0)
    return TeamModel(ModelConfig(vocab.size, len(vocab.months), dropout=0.0, **SIZES["tiny"])).eval()


@pytest.fixture
def teams(vocab):
    return torch.from_numpy(np.stack([vocab.encode(team["team"]) for team in SETS]))


def test_order_of_pokemon_and_moves_changes_nothing(model, teams):
    pokemon, moves = torch.tensor([3, 0, 5, 1, 4, 2]), torch.tensor([0, 1, 2, 3, 6, 4, 7, 5])
    zeros = torch.zeros(3, dtype=torch.long)
    with torch.no_grad():
        straight = model(teams.flatten(1), zeros, zeros).view(3, 6, 8, -1)
        moved = model(teams[:, pokemon][:, :, moves].flatten(1), zeros, zeros).view(3, 6, 8, -1)
    assert torch.allclose(straight[:, pokemon][:, :, moves], moved, atol=1e-4)


def test_hidden_moves_of_a_pokemon_share_one_distribution(model, teams):
    shown = teams.clone()
    shown[:, 0, 4:] = MASK
    zeros = torch.zeros(3, dtype=torch.long)
    with torch.no_grad():
        logits = model(shown.flatten(1), zeros, zeros)
    assert torch.allclose(logits[:, 4], logits[:, 7], atol=1e-4)


def test_only_revealed_fields_are_asked(teams):
    many = teams.repeat(500, 1, 1)
    shown, targets = hide(many, torch.Generator().manual_seed(1))
    truth, asked = many.flatten(1), targets != IGNORED
    assert (shown[asked] == MASK).all() and (targets[asked] == truth[asked]).all()
    assert (truth[asked] >= FIRST_VALUE).all()
    assert ((shown == truth) | (shown == MASK)).all()
    # a hidden Pokemon does not show which of its fields were revealed
    whole = shown.view(-1, 6, N_SLOTS)
    hidden_species = (whole[:, :, SPECIES] == MASK) & (whole[:, :, 1:] == MASK).any(-1)
    assert (whole[hidden_species] == UNKNOWN).any(-1).float().mean() < 0.4      # only when fields are hidden one by one


def test_rare_values_are_never_asked(teams, vocab):
    teams[:, 0, ITEM] = vocab.id(ITEM, "never seen")
    _, targets = hide(teams.repeat(200, 1, 1), torch.Generator().manual_seed(1))
    assert (targets.view(-1, 6, N_SLOTS)[:, 0, ITEM] == IGNORED).all()


def test_visible_species_and_moves_rule_themselves_out(teams):
    shown = teams[:1].clone()
    shown[0, 0, 5], shown[0, 1, SPECIES] = MASK, MASK
    asked = torch.zeros(1, N_TOKENS, dtype=torch.bool)
    asked[0, 5] = asked[0, N_SLOTS] = True
    used = already_used(shown.flatten(1), asked)
    assert set(used[0].tolist()) >= set(teams[0, 0, [4, 6]].tolist()) and teams[0, 0, 5] not in used[0]
    assert set(teams[0, [0, 2, 3, 4, 5], SPECIES].tolist()) <= set(used[1].tolist())


def test_overfits_a_few_teams(vocab, teams):
    torch.manual_seed(0)
    model = TeamModel(ModelConfig(vocab.size, 1, dropout=0.0, **SIZES["tiny"]))
    optimizer = torch.optim.AdamW(model.parameters(), lr=3e-3)
    shown = teams.clone()
    shown[:, 0, ITEM] = MASK
    targets = torch.full_like(teams, IGNORED)
    targets[:, 0, ITEM] = teams[:, 0, ITEM]
    ones = torch.ones(3, dtype=torch.long)
    for _ in range(60):
        loss, _ = masked_loss(model, vocab, shown.flatten(1), targets.flatten(1), ones, ones, torch.ones(3))
        optimizer.zero_grad()
        loss.backward()
        optimizer.step()
    assert loss < 0.05


def test_sizes_are_within_budget():
    counts = {size: count_params(TeamModel(ModelConfig(1200, 10, **config))) for size, config in SIZES.items()}
    assert 1e6 < counts["base"] < 5e6 and 1e6 < counts["large"] < 5.5e6 and counts["small"] < 1.1e6


def test_checkpoint_round_trip(tmp_path, model, vocab, teams):
    save_checkpoint(tmp_path / "best.pt", model, vocab, Counts.of(SETS), epoch=3)
    loaded, own_vocab, counts, state = load_checkpoint(tmp_path / "best.pt")
    ones = torch.ones(3, dtype=torch.long)
    assert torch.equal(loaded(teams.flatten(1), ones, ones), model(teams.flatten(1), ones, ones))
    assert own_vocab.ids == vocab.ids and state["epoch"] == 3 and counts.species["Ferrothorn"] == 3


def test_export_has_the_agreed_signature_and_pytorchs_logits(tmp_path, model, vocab):
    path = export(model, vocab, tmp_path)
    graph = onnx.load(str(path)).graph
    shape = lambda value: [size.dim_param or size.dim_value for size in value.type.tensor_type.shape.dim]
    assert [(value.name, shape(value)) for value in graph.input] == [
        ("tokens", ["batch", 48]), ("month", ["batch"]), ("rating", ["batch"])]
    assert [(value.name, shape(value)) for value in graph.output] == [("logits", ["batch", 48, vocab.size])]
    for batch in (1, 7):
        assert parity(model, path, batch) < 1e-4
    assert json.loads((tmp_path / "teambuilder_spec.json").read_text()) == vocab.spec()


def test_a_macs_gpu_is_never_picked_on_its_own():
    assert pick_device().type in ("cpu", "cuda")


@pytest.mark.skipif(not torch.backends.mps.is_available(), reason="needs a Mac's GPU")
def test_mps_agrees_with_the_cpu(vocab, teams):
    results = []
    many = teams.repeat(30, 1, 1)
    shown, targets = hide(many, torch.Generator().manual_seed(1))
    for device in ("cpu", "mps"):
        torch.manual_seed(0)
        model = TeamModel(ModelConfig(vocab.size, 1, dropout=0.0, **SIZES["tiny"])).to(pick_device(device))
        ones = torch.ones(len(many), dtype=torch.long)
        loss, _ = masked_loss(model, vocab, *(part.to(device) for part in (shown, targets, ones, ones, torch.ones(len(many)))))
        loss.backward()
        results.append((loss.item(), model.blocks[0].qkv.weight.grad.cpu(), model.token.weight.grad.cpu()))
    (loss, *grads), (other_loss, *other_grads) = results
    assert loss == pytest.approx(other_loss, rel=1e-4)
    for one, other in zip(grads, other_grads):
        assert torch.allclose(one, other, atol=1e-5, rtol=1e-2)
