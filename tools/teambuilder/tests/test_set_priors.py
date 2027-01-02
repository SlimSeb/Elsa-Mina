import json
import random
import sys
from collections import Counter

import numpy as np
import pytest
from baseline import TeamBuilder
from helpers import make_dex
from set_priors import ENOUGH, SETS, Set, as_sets_file, build, built_sets, fit, ladder_sets, pick, questions
from showdown import GLADION
from test_generate import usage_of

SCARF = Set(("makeitrain", "recover", "shadowball", "trick"), "choicescarf", "goodasgold", "steel")
LEFTOVERS = Set(("makeitrain", "poltergeist", "recover", "shadowball"), "leftovers", "goodasgold", "ghost")
DETAILS = {"moves": {"makeitrain": 100, "recover": 100, "shadowball": 100, "trick": 80, "poltergeist": 20},
           "items": {"choicescarf": 80, "leftovers": 20}, "abilities": {"goodasgold": 100}, "teras": {"steel": 80, "ghost": 20}}


@pytest.fixture
def dex():
    return make_dex()


@pytest.fixture
def usage(dex):
    return usage_of(dex)


@pytest.fixture
def builder(dex, usage):
    return TeamBuilder(usage, {}, dex)


def team(first, *sets, species="Gholdengo"):
    return {"first": first, "team": [{"species": species, "moves": list(one.moves), "item": one.item, "ability": one.ability,
                                      "tera": one.tera} for one in sets]}


def test_the_sets_get_smogons_frequencies_whatever_the_ladder_showed():
    sets = [SCARF] * 10 + [LEFTOVERS] * 90          # battles show Leftovers more than they are played
    weights = fit(sets, DETAILS, 100)
    assert weights[:10].sum() == pytest.approx(0.8, abs=0.01) and weights.sum() == pytest.approx(1)
    assert Counter(one.item for one in pick(sets, weights, 50, random.Random(0))) == {"choicescarf": 40, "leftovers": 10}


def test_sets_that_nothing_tells_apart_keep_the_same_weight():
    assert fit([SCARF] * 4, DETAILS, 100) == pytest.approx(np.full(4, 0.25))


def test_ladder_sets_are_the_latest_before_a_day():
    sets = ladder_sets([team(1, SCARF), team(2, LEFTOVERS), team(3, SCARF)], before=3)
    assert sets == {"Gholdengo": [SCARF, LEFTOVERS]}


def test_common_species_get_more_sets_and_rare_ones_built_ones(usage, builder):
    priors = build({"Gholdengo": [SCARF] * ENOUGH, "Zapdos": [LEFTOVERS] * 5, "Ditto": [LEFTOVERS]}, usage, builder)
    assert len(priors["Gholdengo"]) == SETS[0][1] and set(priors["Gholdengo"]) == {SCARF}
    assert len(priors["Great Tusk"]) == SETS[0][1]              # no ladder set: from its usage
    assert all(len(one.moves) and one.item == "leftovers" for one in priors["Great Tusk"])
    assert len(priors["Zapdos"]) == SETS[-1][1] and "Ditto" not in priors    # not in the usage: seen 5 times, or once


def test_the_file_is_read_by_gladion(usage, builder):
    sys.path.append(str(GLADION))
    setpriors = pytest.importorskip("setpriors")
    text = as_sets_file({"Gholdengo": [SCARF, SCARF, SCARF, LEFTOVERS]})
    assert list(json.loads(text)) == ["gholdengo"]
    priors = setpriors.SetPriors.from_sets_file_bytes(text.encode())
    assert priors.infer("Gholdengo").items == [("choicescarf", 0.75), ("leftovers", 0.25)]
    assert dict(priors.infer("Gholdengo", ["trick"]).candidates) == {"makeitrain": 1, "recover": 1, "shadowball": 1}


def test_questions_ask_each_revealed_move_after_the_ones_before():
    asked = questions([{"team": [{"species": "Gholdengo", "moves": ["recover", "trick"], "item": "leftovers", "tera": None}]}],
                      random.Random(0))
    moves = [(seen, truth) for what, _, seen, truth in asked if what == "move"]
    assert [len(seen) for seen, _ in moves] == [0, 1] and moves[1][0] == [moves[0][1]]
    assert [(what, truth) for what, _, _, truth in asked if what != "move"] == [("item", "leftovers")]
