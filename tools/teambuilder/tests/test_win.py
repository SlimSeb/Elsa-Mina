import json

import numpy as np
import pytest
import torch
from export_bot import WinSessions, export_win
from helpers import make_dex, make_team
from model import SIZES, ModelConfig
from splits import period_of
from test_model import SETS
from test_tokens import SIX, SEPTEMBER, NOVEMBER
from tokens import ITEM, UNKNOWN, Vocab
from train_win import fit_species, forget_details, measure
from win_data import known_before, load_battles
from win_model import WinModel, load_win_model, save_win_model


@pytest.fixture
def vocab():
    return Vocab.build(SETS, min_count=1)


@pytest.fixture
def model(vocab):
    torch.manual_seed(0)
    return WinModel(ModelConfig(vocab.size, 1, dropout=0.0, **SIZES["tiny"])).eval()


def test_swapping_the_teams_swaps_the_odds(model, vocab):
    teams = torch.from_numpy(np.stack([vocab.encode(team["team"]).reshape(-1) for team in SETS]))
    encoded = model.encode(teams)
    assert torch.allclose(model(encoded[:2], encoded[1:]), -model(encoded[1:], encoded[:2]), atol=1e-6)
    assert torch.allclose(model(encoded, encoded), torch.zeros(3), atol=1e-6)


def side(replay, time, player, won, position, **details):
    return {"replay": replay, "time": time, "side": position, "player": player, "rating": 1600, "won": won,
            "illusion": False, "team": make_team(*SIX, **details)["team"]}


def test_a_battle_does_not_tell_what_it_revealed_itself():
    sides = [side("a", 1, "ann", True, "p1", item="leftovers"), side("b", 2, "ann", False, "p1", moves=["trick"]),
             side("c", 3, "ann", True, "p1", item="choicescarf")]
    before = known_before(sides)
    assert [team[0]["item"] for team in before] == [None, "leftovers", "leftovers"]
    assert [team[0]["moves"] for team in before] == [[], [], ["trick"]]


def test_battles_are_paired_and_split_by_time(tmp_path, vocab):
    lines = [side(replay, time, player, won, position, item="leftovers")
             for replay, time in (("a", SEPTEMBER), ("b", NOVEMBER))
             for player, won, position in (("ann", True, "p1"), ("bob", False, "p2"))]
    lines.append(side("alone", SEPTEMBER, "ann", True, "p1"))
    path = tmp_path / "sides.jsonl"
    path.write_text("".join(json.dumps(line, separators=(",", ":")) + "\n" for line in lines))
    battles = load_battles(path, vocab, make_dex())
    assert [len(battles[period]["won"]) for period in ("train", "val", "test")] == [1, 0, 1]
    assert period_of(NOVEMBER) == "test"
    assert battles["train"]["teams"][0, 0, ITEM] == UNKNOWN and battles["test"]["teams"][0, 0, ITEM] != UNKNOWN
    assert battles["test"]["weight"][0] < battles["train"]["weight"][0] == 1


def test_forgetting_keeps_the_species(vocab):
    teams = torch.from_numpy(np.stack([vocab.encode(team["team"]).reshape(-1) for team in SETS[:2]]))[None]
    forgotten = forget_details(teams, torch.tensor([True]))
    assert torch.equal(forgotten[..., ::8], teams[..., ::8]) and forgotten[..., 1::8].sum() == 0


def test_species_strengths_are_learned(vocab):
    strong, weak = (torch.from_numpy(vocab.encode(SETS[index]["team"]).reshape(-1)) for index in (0, 1))
    teams = torch.stack([torch.stack([strong, weak]), torch.stack([weak, strong])]).repeat(50, 1, 1)
    data = {"teams": teams, "gap": torch.zeros(100), "won": torch.tensor([1.0, 0.0]).repeat(50), "weight": torch.ones(100)}
    logits = fit_species(data, vocab)(data)
    assert logits[0] > 0.5 and logits[1] == pytest.approx(-logits[0])


def test_measures():
    won, clusters, everyone = np.array([1.0, 0.0, 1.0, 0.0]), np.array([5, 5, 7, 9]), np.ones(4, bool)
    perfect, coin = measure(np.array([9.0, -9.0, 9.0, -9.0]), won, clusters, everyone), measure(np.zeros(4), won, clusters, everyone)
    assert (perfect["accuracy"], perfect["auc"], coin["accuracy"]) == (1.0, 1.0, 0.5)
    assert coin["log_loss"] == pytest.approx(0.6931, abs=1e-4)


def test_exported_networks_agree_with_pytorch(tmp_path, model, vocab):
    save_win_model(tmp_path / "best.pt", model, vocab)
    loaded, _, _ = load_win_model(tmp_path / "best.pt")
    export_win(loaded, tmp_path)
    one, two = (torch.randint(0, vocab.size, (5, 48)) for _ in range(2))
    with torch.no_grad():
        expected = model(model.encode(one), model.encode(two)).numpy()
        after_export = loaded(loaded.encode(one), loaded.encode(two)).numpy()
    assert not loaded.training and np.allclose(after_export, expected, atol=1e-6)
    assert np.allclose(WinSessions(tmp_path).logits(one.numpy(), two.numpy()), expected, atol=1e-5)
