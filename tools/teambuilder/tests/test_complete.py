import json
import random

import numpy as np
import pytest
from baseline import TeamBuilder
from complete import by_month, finish_slot, percent, read_sides
from extract import merge_versions
from generate import SpreadFinder, TeamGenerator
from helpers import make_dex
from test_extract import replay
from test_generate import TEAMS, flat, usage_of
from tokens import Legality, Vocab

TUSK = "|switch|p2a: Great Tusk|Great Tusk|100/100"
ROCKS = ["|-sidestart|p2: Bob|move: Stealth Rock", "|"]


@pytest.fixture
def dex():
    dex = make_dex()
    dex.species["pelipper"]["abilities"].append("regenerator")
    return dex


def read(dex, *lines):
    """Each side's (item, refused items) by species."""
    sides, problem = read_sides(replay(*lines), dex)
    assert problem is None
    return [{slot["species"]: (slot["item"], set(refused)) for slot, refused in zip(side["team"], side["refused"])}
            for side in sides]


# ---- what the log implies
def test_no_damage_from_stealth_rock_means_boots(dex):
    _, two = read(dex, *ROCKS, "|switch|p2a: Bird|Zapdos|100/100", "|turn|2",
                  "|switch|p2a: Ferro|Ferrothorn, F|100/100", "|-damage|p2a: Ferro|94/100|[from] Stealth Rock", "|turn|3")
    assert two["Zapdos"][0] == "heavydutyboots"
    assert two["Ferrothorn"][0] is None and "heavydutyboots" in two["Ferrothorn"][1]


def test_boots_are_not_implied_for_an_item_that_was_lost(dex):
    _, two = read(dex, "|-enditem|p2a: Great Tusk|Rocky Helmet|[from] move: Knock Off|[of] p1a: Goldie",
                  *ROCKS, "|switch|p2a: Bird|Zapdos|100/100", "|turn|2", TUSK, "|turn|3")
    assert (two["Great Tusk"][0], two["Zapdos"][0]) == ("rockyhelmet", "heavydutyboots")


def test_two_moves_in_one_stay_refuse_a_choice_item(dex):
    ball, recover = "|move|p1a: Goldie|Shadow Ball|p2a: Great Tusk", "|move|p1a: Goldie|Recover|p1a: Goldie"
    one, _ = read(dex, ball, "|turn|2", recover, "|turn|3")
    assert "choicescarf" in one["Gholdengo"][1]
    one, _ = read(dex, ball, "|turn|2", "|switch|p1a: Ditto|Ditto|100/100", "|turn|3",
                  "|switch|p1a: Goldie|Gholdengo|100/100", "|turn|4", recover, "|turn|5")
    assert "choicescarf" not in one["Gholdengo"][1]


@pytest.mark.parametrize("recoil", [True, False])
def test_an_attack_without_recoil_refuses_life_orb(dex, recoil):
    orb = ["|-damage|p1a: Goldie|90/100|[from] item: Life Orb"] if recoil else []
    one, _ = read(dex, "|move|p1a: Goldie|Shadow Ball|p2a: Great Tusk", "|-damage|p2a: Great Tusk|50/100", *orb, "|", "|turn|2")
    assert one["Gholdengo"][0] == ("lifeorb" if recoil else None)
    assert ("lifeorb" in one["Gholdengo"][1]) is not recoil


def test_no_healing_refuses_leftovers_unless_heal_block_was_on(dex):
    hurt = ["|move|p1a: Goldie|Shadow Ball|p2a: Great Tusk", "|-damage|p2a: Great Tusk|50/100", "|"]
    _, two = read(dex, *hurt, "|upkeep", "|turn|2")
    assert {"leftovers", "blacksludge"} <= two["Great Tusk"][1]
    _, two = read(dex, *hurt, "|-heal|p2a: Great Tusk|56/100|[from] item: Leftovers", "|upkeep", "|turn|2")
    assert two["Great Tusk"][0] == "leftovers" and "leftovers" not in two["Great Tusk"][1]
    _, two = read(dex, "|-start|p2a: Great Tusk|move: Heal Block", *hurt, "|-end|p2a: Great Tusk|move: Heal Block", "|upkeep")
    assert "leftovers" not in two["Great Tusk"][1]


def test_hp_won_back_on_the_bench_is_regenerator(dex):
    sides, _ = read_sides(replay("|switch|p2a: Bird|Pelipper, M|100/100", "|turn|2", "|-damage|p2a: Bird|40/100", "|turn|3",
                                 TUSK, "|turn|4", "|switch|p2a: Bird|Pelipper, M|73/100", "|turn|5"), dex)
    assert {slot["species"]: slot["ability"] for slot in sides[1]["team"]}["Pelipper"] == "regenerator"


def test_percent():
    assert [percent(text) for text in ("94/100 brn", "0 fnt", "150/300", "100/100", "53/100g", "20/100y par")] == [94, 0, 50, 100, 53, 20]


# ---- one team over several battles
def test_a_players_battles_are_one_team_until_they_disagree(dex):
    def sides(number, item):
        battle = {**replay(f"|-heal|p1a: Goldie|100/100|[from] item: {item}"), "id": f"gen9ou-{number}", "uploadtime": number}
        return [side for side in read_sides(battle, dex)[0] if side["side"] == "p1"]

    versions = merge_versions(sides(1, "Leftovers") + sides(3, "Black Sludge") + sides(2, "Leftovers"))
    assert [[battle["replay"] for battle in battles] for _, battles in versions] == [["gen9ou-1", "gen9ou-2"], ["gen9ou-3"]]


# ---- filling it in
def test_refused_items_are_never_drawn(dex):
    vocab = Vocab.build(TEAMS, min_count=1)
    slot = {"species": "Gholdengo", "item": None, "ability": None, "tera": None, "moves": []}
    filler = TeamGenerator(flat(vocab), vocab, Legality(vocab, dex))
    drawn = {refused: {team.slots[0]["item"] for team in filler.fill(
        [[slot]] * 20, np.random.default_rng(0), refused=[[{"airballoon"}] if refused else [set()]] * 20)}
        for refused in (True, False)}
    assert drawn == {True: {"leftovers"}, False: {"leftovers", "airballoon"}}


def test_a_finished_set_says_what_was_guessed(dex):
    usage = usage_of(dex)
    known = {"species": "Gholdengo", "item": "leftovers", "ability": None, "tera": None, "moves": ["trick"], "seen": True}
    filled = {**known, "tera": "steel", "moves": ["trick", "recover", "shadowball", "makeitrain"]}
    legality = Legality(Vocab.build(TEAMS, min_count=1), dex)
    spreads = SpreadFinder(TeamBuilder(usage, {}, dex))
    done = finish_slot(known, filled, spreads, legality, random.Random(0), "gen9ou-1-p1")
    assert (done["item"], done["ability"], done["tera"]) == ("leftovers", "goodasgold", "steel")
    # its only ability is no guess, and the order of the moves does not tell which one was seen
    assert sorted(done["guessed"]) == ["makeitrain", "recover", "shadowball", "tera"]
    assert done["moves"] == finish_slot(known, filled, spreads, legality, random.Random(1), "gen9ou-1-p1")["moves"]


def test_batches_never_mix_months():
    january, february = 1767300000, 1770000000
    texts = [json.dumps({"first": first}) for first in (january, january + 1, january + 2, february)]
    assert [(month, len(batch)) for month, batch in by_month(texts, 2)] == [("2026-01", 2), ("2026-01", 1), ("2026-02", 1)]
