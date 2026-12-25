import json

import numpy as np
import pytest
from helpers import make_dex, make_team
from splits import distinct_sixes, month_of, period_of, split_sides
from tokens import ABILITY, FIRST_MOVE, ITEM, MASK, MOVE, SPECIES, TERA, UNKNOWN, Legality, Vocab

OCTOBER, SEPTEMBER, NOVEMBER = 1790812800, 1790812799, 1793491200      # 2026-10-01, a second before, 2026-11-01
SIX = ["Gholdengo", "Great Tusk", "Ferrothorn", "Pelipper", "Zapdos", "Ditto"]


@pytest.fixture
def vocab():
    return Vocab.build([make_team(*SIX, item="leftovers", tera="steel", ability="goodasgold",
                                  moves=["recover", "shadowball"])], min_count=1)


def test_periods_are_calendar_months_in_utc():
    assert [period_of(time) for time in (SEPTEMBER, OCTOBER, NOVEMBER)] == ["train", "val", "test"]


def test_a_period_only_holds_what_its_own_battles_revealed(tmp_path):
    lines = [{"replay": str(time), "time": time, "side": "p1", "player": "ann", "rating": 1500, "won": True,
              "illusion": False, "team": make_team("Gholdengo", item=item)["team"]}
             for time, item in ((SEPTEMBER, None), (NOVEMBER, "leftovers"))]
    path = tmp_path / "sides.jsonl"
    path.write_text("".join(json.dumps(line, separators=(",", ":")) + "\n" for line in lines))
    split = split_sides(path)
    assert [split[period][0]["team"][0]["item"] for period in ("train", "test")] == [None, "leftovers"]
    assert split["val"] == []


def test_distinct_sixes_keep_the_most_revealed_team():
    teams = [make_team(*SIX), make_team(*SIX[::-1], player="bob", moves=["transform"]), make_team("Keldeo")]
    assert [team["player"] for team in distinct_sixes(teams)] == ["bob", "ann"]


def test_unrevealed_is_unknown_and_rare_is_other(vocab):
    tokens = vocab.encode(make_team("Gholdengo", "Keldeo", item="airballoon", moves=["recover"])["team"])
    assert tokens[0][ITEM] not in (UNKNOWN, MASK) and vocab.value(ITEM, tokens[0][ITEM]) is None
    assert vocab.value(MOVE, tokens[0][FIRST_MOVE]) == "recover"
    assert list(tokens[0][FIRST_MOVE + 1:]) == [UNKNOWN] * 3 and tokens[0][TERA] == UNKNOWN
    assert vocab.value(SPECIES, tokens[1][SPECIES]) is None and tokens[1][SPECIES] != UNKNOWN


def test_moves_the_species_cannot_have_are_unknown(vocab):
    team = make_team("Ditto", moves=["recover"])["team"]
    assert vocab.encode(team, make_dex())[0][FIRST_MOVE] == UNKNOWN


def test_later_months_count_as_the_last_one(vocab):
    known = month_of(1765000000.0)
    assert vocab.month_id(None) == 0
    assert vocab.month_id("2030-01") == vocab.month_id(known) == vocab.month_id("2020-01") == 1
    assert [vocab.rating_id(rating) for rating in (None, 1400, 1500, 2100)] == [0, 1, 2, 6]


def test_spec_gives_the_vocabulary_back(vocab):
    spec = json.loads(json.dumps(vocab.spec()))
    assert Vocab.from_spec(spec).ids == vocab.ids and spec["vocab_size"] == vocab.size
    with pytest.raises(ValueError):
        Vocab.from_spec({**spec, "spec_version": 99})


def test_legality_follows_bans_only_when_asked(vocab):
    dex = make_dex()
    dex.species["zapdos"]["banned"] = dex.items["leftovers"]["banned"] = True
    index = vocab.values["species"].index("Zapdos")
    today, then = Legality(vocab, dex), Legality(vocab, dex, bans=False)
    assert (today.species[index], then.species[index]) == (False, True)
    assert (today.details("Gholdengo")[ITEM].any(), then.details("Gholdengo")[ITEM].any()) == (False, True)


def test_legality_of_a_species_the_vocabulary_lacks(vocab):
    allowed = Legality(vocab, make_dex()).details("Keldeo")
    assert allowed[MOVE].all() and not allowed[ABILITY].any()


def test_required_item_and_tera(vocab):
    dex = make_dex()
    dex.species["zapdos"].update(requiredItems=["airballoon"], requiredTera="steel")
    legality = Legality(vocab, dex)
    assert not legality.details("Zapdos")[ITEM].any() and legality.details("Zapdos")[TERA].sum() == 1
    assert legality.forced("Zapdos", ITEM) and legality.forced("Gholdengo", ABILITY) and not legality.forced("Zapdos", ABILITY)
    assert np.array_equal(legality.numbers, [dex.species[name.lower().replace(" ", "")]["num"] for name in vocab.values["species"]])
