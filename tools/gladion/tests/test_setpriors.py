import json

import pytest

from setpriors import SetPriors, find_sets_file
from tests.battles import default_team, make_battle, opponent_switch
from tests.priors import SETS, hand_priors


@pytest.fixture(scope="module")
def priors():
    return hand_priors()


def test_revealing_a_move_excludes_the_roles_without_it(priors):
    nothing = priors.infer("venusaur")
    assert (nothing.n_roles, nothing.n_consistent, nothing.fallback) == (3, 3, False)
    p = priors.infer("venusaur", ["earthpower"])
    assert p.n_consistent == 2                       # Bulky Support has no Earth Power
    assert "leechseed" not in dict(p.candidates)     # only Bulky Support has it
    assert "earthpower" not in dict(p.candidates)    # revealed: not a candidate
    p = priors.infer("venusaur", ["earthpower", "teraBlast"])
    assert p.n_consistent == 1
    assert dict(p.candidates) == {"gigadrain": 1.0, "growth": 1.0}
    assert p.abilities == [("chlorophyll", 1.0)] and p.tera_types == {"fire": 1.0}


def test_ability_and_tera_evidence(priors):
    p = priors.infer("venusaur", ability="overgrow")
    assert p.n_consistent == 2 and p.abilities == [("overgrow", 1.0)]
    p = priors.infer("venusaur", tera_type="dark")
    assert p.n_consistent == 1 and p.tera_types == {"dark": 1.0}
    assert dict(p.candidates)["earthpower"] == 1.0


def test_no_consistent_role_falls_back_to_the_whole_species_pool(priors):
    # Leech Seed (support only) + Tera Blast (Tera Blast user only)
    p = priors.infer("venusaur", ["leechseed", "terablast"], k=99)
    assert (p.n_consistent, p.fallback) == (0, True)
    assert dict(p.candidates)["sludgebomb"] == pytest.approx(2 / 3)
    assert {m for m, _ in priors.infer("venusaur", k=99).candidates} == {
        m for m, _ in p.candidates} | {"leechseed", "terablast"}


def test_evidence_outside_the_species_pool_is_ignored(priors):
    # Struggle, a move called by Sleep Talk, a Traced ability...
    assert priors.infer("venusaur", ["struggle", "earthquake"], ability="intimidate").n_consistent == 3


def test_candidate_ranking_is_deterministic(priors):
    p = priors.infer("venusaur", k=8)
    # 2/3: earthpower, gigadrain, sleeppowder, sludgebomb (ties by id), then 1/3 by id
    assert p.candidates == [
        ("earthpower", pytest.approx(2 / 3)), ("gigadrain", pytest.approx(2 / 3)),
        ("sleeppowder", pytest.approx(2 / 3)), ("sludgebomb", pytest.approx(2 / 3)),
        ("energyball", pytest.approx(1 / 3)), ("growth", pytest.approx(1 / 3)),
        ("knockoff", pytest.approx(1 / 3)), ("leechseed", pytest.approx(1 / 3))]
    assert priors.infer("venusaur", k=3).candidates == p.candidates[:3]
    shuffled = SetPriors.from_dict(json.loads(json.dumps(priors.to_dict())))
    assert shuffled.infer("venusaur", k=8).candidates == p.candidates


def test_ability_and_tera_weights(priors):
    p = priors.infer("venusaur")
    # chlorophyll: 1/2 + 1/2 + 1 over 3 roles; overgrow: 1/2 + 1/2
    assert p.abilities == [("chlorophyll", pytest.approx(2 / 3)), ("overgrow", pytest.approx(1 / 3))]
    assert sum(p.tera_types.values()) == pytest.approx(1.0)
    assert p.tera_types["fire"] == pytest.approx(1 / 3)
    assert p.items == []                             # gen 9 sets have no items


def test_choice_item_possible(priors):
    assert priors.infer("garchomp").choice_possible           # all-attacking pool
    assert priors.infer("garchomp", item="choicescarf").choice_possible
    assert not priors.infer("garchomp", item="lifeorb").choice_possible
    assert not priors.infer("garchomp", item="").choice_possible   # knocked off
    assert not priors.infer("venusaur", ["sleeppowder"]).choice_possible  # status move shown
    # Bulky Attacker can be dealt 4 attacks; the Tera Blast user has 3 in a 4-move pool
    assert priors.infer("venusaur", ["earthpower"]).choice_possible
    assert not priors.infer("venusaur", ["earthpower", "terablast"]).choice_possible


def test_species_forms_use_their_base_sets(priors):
    assert priors.key_for("palafinhero") == "palafin"          # battleOnly
    assert priors.key_for("garchomp") == "garchomp"
    assert priors.key_for("pikachu") is None
    assert not priors.infer("pikachu", ["thunderbolt"]).found


def test_priors_round_trip_and_hash(priors):
    again = SetPriors.from_dict(json.loads(priors.to_json()))
    assert again.sha256 == priors.sha256 and again.to_json() == priors.to_json()
    assert again.source_sha256 == priors.source_sha256 != ""


def test_finds_the_sets_file_where_showdown_kept_it(tmp_path):
    new = tmp_path / "new" / "data/random-battles/gen9/sets.json"
    old = tmp_path / "old" / "data/random-sets.json"
    for f in (new, old):
        f.parent.mkdir(parents=True)
        f.write_text(json.dumps(SETS))
    assert find_sets_file(None, tmp_path / "new") == new
    assert find_sets_file(None, tmp_path / "old") == old
    assert find_sets_file(old) == old
    with pytest.raises(FileNotFoundError):
        find_sets_file(None, tmp_path / "nothing")


def test_infer_from_a_poke_env_battle(priors):
    battle = make_battle(default_team(), [opponent_switch("Venusaur"), "|turn|1",
                                          "|move|p2a: Venusaur|Earth Power|p1a: Garchomp",
                                          "|turn|2"])
    p = priors.infer_mon(battle.opponent_active_pokemon)
    assert p.n_consistent == 2 and "earthpower" not in dict(p.candidates)


# Whole sets, as tools/teambuilder/set_priors.py writes them for gen9ou: 3 of 4 hold a Choice Scarf
WHOLE_SETS = {"garchomp": {"sets": [
    *[{"role": "", "movepool": ["Earthquake", "Outrage", "Stone Edge", "Fire Fang"], "abilities": ["Rough Skin"],
       "items": ["Choice Scarf"], "teraTypes": ["Steel"]}] * 3,
    {"role": "", "movepool": ["Earthquake", "Stealth Rock", "Spikes", "Dragon Tail"], "abilities": ["Rough Skin"],
     "items": ["Rocky Helmet"], "teraTypes": ["Water"]}]}}


def test_whole_sets_weigh_what_is_left_and_know_who_holds_a_choice_item():
    priors = SetPriors.from_sets_file_bytes(json.dumps(WHOLE_SETS).encode())
    assert priors.has_items and not hand_priors().has_items
    unseen = priors.infer("garchomp")
    assert unseen.items == [("choicescarf", 0.75), ("rockyhelmet", 0.25)] and unseen.choice_possible
    assert dict(unseen.candidates)["earthquake"] == 1 and dict(unseen.candidates)["outrage"] == 0.75
    rocks = priors.infer("garchomp", ["stealthrock"])
    assert (rocks.n_consistent, rocks.items, rocks.choice_possible) == (1, [("rockyhelmet", 1.0)], False)
    # four attacks could be dealt a Choice item in random battles; here the sets say who holds one
    assert not priors.infer("garchomp", ["dragontail"]).choice_possible
    assert SetPriors.from_dict(priors.to_dict()).sha256 == priors.sha256


def test_the_spec_says_how_sets_with_items_are_read():
    from encoder_v2 import EncoderV2
    ours, theirs = (EncoderV2(p)._priors_spec()["set_priors"] for p in (
        SetPriors.from_sets_file_bytes(json.dumps(WHOLE_SETS).encode()), hand_priors()))
    assert "holds one of them" in ours["choice_possible"] and "set_priors.py" in ours["source_files"]
    assert "damaging moves" in theirs["choice_possible"] and "random-battles" in theirs["source_files"]
    assert set(ours) == set(theirs)


def test_answers_are_kept_and_do_not_depend_on_the_order_of_the_moves(priors):
    first = priors.infer("venusaur", ["earthpower", "sludgebomb"])
    assert priors.infer("venusaur", ["sludgebomb", "earthpower"]) is first
    assert priors.infer("venusaur", ["earthpower"]) is not first


def test_a_model_trained_further_takes_the_datasets_priors(tmp_path):
    """gen9ou from a random battle model: exporting its old priors would feed it what it no longer reads."""
    from types import SimpleNamespace

    import train
    from checkpoint import save_checkpoint
    from encoder_v2 import model_encoder
    from model import GladionTransformer, preset
    model = GladionTransformer(preset("small", encoder_version=2))
    model.priors = hand_priors()
    save_checkpoint(tmp_path / "old.pt", model)
    gen9ou = SetPriors.from_sets_file_bytes(json.dumps(WHOLE_SETS).encode())
    data = SimpleNamespace(meta={"set_priors": gen9ou.to_dict()}, obs_layout=model_encoder(model).layout)
    args = train.build_parser().parse_args(["offline", "--data", "x", "--init", str(tmp_path / "old.pt")])
    assert train.offline_model(args, data).priors.sha256 == gen9ou.sha256
