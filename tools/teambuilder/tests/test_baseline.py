import random
from datetime import date

import pytest
from baseline import TeamBuilder, export_team
from evaluate import species_ranks, split_by_time
from helpers import make_dex
from stats import Usage, previous_months


def entry(share, teammates=None, moves=None, items=None, spreads=None):
    return {"usage": share, "Abilities": {"protosynthesis": 1000.0}, "Teammates": teammates or {},
            "Moves": moves or {"shadowball": 900.0, "": 3.0, "notamove": 5.0}, "Items": items or {"leftovers": 1000.0},
            "Tera Types": {"steel": 900.0, "nothing": 5.0}, "Spreads": spreads or {"Timid:0/0/4/252/0/252": 1000.0}}


@pytest.fixture
def dex():
    return make_dex()


@pytest.fixture
def usage(dex):
    names = ["Great Tusk", "Ferrothorn", "Pelipper", "Zapdos", "Kingambit", "Porygon2", "Ditto"]
    data = {name: entry(0.3) for name in names}
    data["Gholdengo"] = entry(0.3, {"Pelipper": 900.0, "Zapdos": 10.0})
    return Usage({"data": data}, dex, "2026-11")


def test_usage_drops_unknown_and_banned(dex, usage):
    assert set(usage.details["Gholdengo"]["moves"]) == {"shadowball"}
    assert set(usage.details["Gholdengo"]["teras"]) == {"steel"}
    dex.species["gholdengo"]["banned"] = True
    assert "Gholdengo" not in Usage({"data": {"Gholdengo": entry(0.3)}}, dex).share


def test_teammates_raise_and_lower_the_score(dex, usage):
    scores = TeamBuilder(usage, {}, dex).log_scores(["Gholdengo"])
    assert scores["Pelipper"] > scores["Zapdos"]
    assert "Gholdengo" not in scores
    without = TeamBuilder(usage, {}, dex, synergy=0.0).log_scores(["Gholdengo"])
    assert without["Pelipper"] == pytest.approx(without["Zapdos"])


def test_team_is_six_different_species_with_the_core(dex, usage):
    team = TeamBuilder(usage, {}, dex).complete_species(["Gholdengo", "Ditto"], random.Random(1))
    assert team[:2] == ["Gholdengo", "Ditto"] and len(set(team)) == 6


@pytest.mark.parametrize("item, refused", [
    ("choicescarf", {"recover", "stealthrock"}), ("choiceband", {"recover", "stealthrock", "shadowball"}),
    ("choicespecs", {"recover", "stealthrock", "knockoff"}), ("assaultvest", {"recover", "stealthrock", "trick"}),
    ("leftovers", set())])
def test_moves_fit_the_item(dex, usage, item, refused):
    builder = TeamBuilder(usage, {}, dex)
    moves = {"recover", "stealthrock", "shadowball", "knockoff", "trick"}
    assert {move for move in moves if not builder._fits_item(move, item)} == refused


def test_spread_fits_the_moves(dex, usage):
    builder = TeamBuilder(usage, {}, dex)
    assert builder._fits_moves("Timid:0/0/4/252/0/252", ["shadowball", "recover"])
    assert not builder._fits_moves("Adamant:0/252/4/0/0/252", ["shadowball", "recover"])
    assert not builder._fits_moves("Timid:0/0/4/252/0/252", ["shadowball", "knockoff"])
    assert not builder._fits_moves("Jolly:0/252/0/0/4/252", ["bodypress"])


def test_set_from_analysis(dex, usage):
    analysis = {"Scarf": {"moves": ["Trick", ["Shadow Ball", "Trick"], "Recover", "Surf"], "item": "Choice Scarf",
                          "nature": ["Timid"], "evs": [{"spa": 252, "spe": 252}], "teratypes": "Ghost"}}
    built = TeamBuilder(usage, {"Gholdengo": analysis}, dex).build_set("Gholdengo", random.Random(1), set())
    assert sorted(built["moves"]) == ["Recover", "Shadow Ball", "Surf", "Trick"]
    assert (built["item"], built["teraType"], built["evs"]["spa"], built["ivs"]["atk"]) == ("Choice Scarf", "Ghost", 252, 0)
    assert "Gholdengo @ Choice Scarf" in export_team([built])
    assert "EVs: 252 SpA / 252 Spe" in export_team([built])


def test_analysis_with_only_banned_items_is_not_used(dex, usage):
    dex.items["choicescarf"]["banned"] = True
    analysis = {"Scarf": {"moves": ["Trick"], "item": "Choice Scarf", "nature": "Timid", "evs": {}}}
    assert TeamBuilder(usage, {"Gholdengo": analysis}, dex)._usable_analyses("Gholdengo") == {}


def test_second_rocker_is_rare(dex):
    data = {"Gholdengo": entry(0.3, moves={"stealthrock": 500.0, "recover": 500.0, "surf": 500.0,
                                           "shadowball": 500.0, "makeitrain": 500.0})}
    builder = TeamBuilder(Usage({"data": data}, dex), {}, dex)

    def rockers(team_moves):
        rng = random.Random(3)
        return sum("Stealth Rock" in builder.build_set("Gholdengo", rng, team_moves)["moves"] for _ in range(200))
    assert rockers(set()) > 130 and rockers({"stealthrock"}) < 60


def test_core_is_checked(dex, usage):
    builder = TeamBuilder(usage, {}, dex)
    assert builder.resolve_core(["gholdengo"]) == ["Gholdengo"]
    for names in (["Missingno"], ["Ditto", "ditto"]):
        with pytest.raises(ValueError):
            builder.resolve_core(names)


def test_previous_months_cross_the_year():
    assert previous_months(date(2027, 1, 3)) == ["2026-12", "2026-11"]


def test_hidden_species_rank(dex, usage):
    ranks = species_ranks(TeamBuilder(usage, {}, dex), [["Gholdengo", "Pelipper"], ["Gholdengo", "Keldeo"]])
    assert ranks[1] == 1 and ranks[3] == float("inf")


def test_split_counts_each_six_once_and_older_first():
    teams = [{"first": time, "team": [{"species": species}]} for time, species in ((3, "C"), (1, "A"), (2, "A"), (4, "D"), (0, "B"))]
    assert split_by_time(teams) == [[["B"], ["A"]], [["C"], ["D"]]]


def test_event_pokemon_only_get_the_events_iv_where_it_is_lowered(dex, usage):
    dex.species["gholdengo"]["eventIvs"] = dict.fromkeys(("hp", "atk", "def", "spa", "spd", "spe"), 20)
    ivs = TeamBuilder(usage, {}, dex).build_set("Gholdengo", random.Random(1), set())["ivs"]
    assert ivs == {"hp": 31, "atk": 20, "def": 31, "spa": 31, "spd": 31, "spe": 31}
