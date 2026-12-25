import pytest
from extract import merge_teams, read_replay, too_many_moves
from helpers import make_dex

TEAM_ONE = ["Gholdengo", "Zoroark-Hisui, M", "Porygon2", "Ditto", "Urshifu-*, M", "Keldeo-Resolute"]
TEAM_TWO = ["Great Tusk", "Ferrothorn, F", "Pelipper, M", "Zapdos", "Kingambit, M", "Gholdengo"]
LEADS = ["|switch|p1a: Goldie|Gholdengo|100/100", "|switch|p2a: Great Tusk|Great Tusk|100/100"]


def replay(*lines, leads=LEADS):
    log = ["|player|p1|Ann O.|1|1700", "|player|p2|Bob|2|1650"]
    log += [f"|poke|p1|{name}|" for name in TEAM_ONE] + [f"|poke|p2|{name}|" for name in TEAM_TWO]
    return {"id": "gen9ou-1", "uploadtime": 100, "log": "\n".join([*log, *leads, "|turn|1", *lines, "|win|Bob"])}


def read(*lines, leads=LEADS):
    sides, problem = read_replay(replay(*lines, leads=leads), make_dex())
    assert problem is None
    return [{slot["species"]: slot for slot in side["team"]} for side in sides]


def test_players_result_and_species():
    sides, _ = read_replay(replay(), make_dex())
    assert [(side["player"], side["rating"], side["won"], side["turns"]) for side in sides] == [
        ("anno", 1700, False, 1), ("bob", 1650, True, 1)]
    assert "Keldeo" in {slot["species"] for slot in sides[0]["team"]}
    assert [slot["species"] for slot in sides[1]["team"] if slot["seen"]] == ["Great Tusk"]
    assert (sides[0]["illusion"], sides[1]["illusion"]) == (True, False)


def test_preview_hidden_forme_is_known_once_sent_out():
    one, _ = read("|switch|p1a: Bear|Urshifu-Rapid-Strike, M|100/100")
    assert "Urshifu-Rapid-Strike" in one and "Urshifu" not in one


def test_moves_only_the_ones_the_pokemon_has():
    one, _ = read("|move|p1a: Goldie|Shadow Ball|p2a: Great Tusk",
                  "|move|p1a: Goldie|Sleep Talk|p1a: Goldie",
                  "|move|p1a: Goldie|Recover|p1a: Goldie|[from] move: Sleep Talk",
                  "|move|p1a: Goldie|Outrage|p2a: Great Tusk|[from] lockedmove",
                  "|move|p1a: Goldie|Surf|p2a: Great Tusk|[from]ability: Dancer")
    assert one["Gholdengo"]["moves"] == ["outrage", "shadowball", "sleeptalk"]


def test_broken_illusion_gives_the_whole_stay_to_zoroark():
    one, _ = read("|move|p1a: Goldie|Shadow Ball|p2a: Great Tusk",
                  "|switch|p1a: Goldie|Gholdengo|100/100",
                  "|move|p1a: Goldie|Poltergeist|p2a: Great Tusk",
                  "|-heal|p1a: Goldie|100/100|[from] item: Leftovers",
                  "|replace|p1a: Zoro|Zoroark-Hisui, M")
    assert (one["Gholdengo"]["moves"], one["Gholdengo"]["item"]) == (["shadowball"], None)
    assert one["Zoroark-Hisui"] == {"species": "Zoroark-Hisui", "item": "leftovers", "ability": "illusion",
                                    "tera": None, "moves": ["poltergeist"], "seen": True}


def test_transformed_moves_are_the_copied_ones():
    one, _ = read("|switch|p1a: Ditto|Ditto|100/100",
                  "|-transform|p1a: Ditto|p2a: Great Tusk|[from] ability: Imposter",
                  "|move|p1a: Ditto|Headlong Rush|p2a: Great Tusk")
    assert (one["Ditto"]["ability"], one["Ditto"]["moves"]) == ("imposter", [])


def test_trick_shows_what_each_side_brought():
    one, two = read("|move|p1a: Goldie|Trick|p2a: Great Tusk",
                    "|-activate|p1a: Goldie|move: Trick|[of] p2a: Great Tusk",
                    "|-item|p2a: Great Tusk|Choice Scarf|[from] move: Trick",
                    "|-item|p1a: Goldie|Leftovers|[from] move: Trick",
                    "|-heal|p1a: Goldie|90/100|[from] item: Leftovers",
                    "|switch|p1a: Goldie|Gholdengo|100/100",
                    "|-heal|p1a: Goldie|90/100|[from] item: Leftovers",
                    "|-activate|p1a: Goldie|move: Trick|[of] p2a: Great Tusk",
                    "|-item|p2a: Great Tusk|Leftovers|[from] move: Trick",
                    "|-item|p1a: Goldie|Choice Scarf|[from] move: Trick")
    assert (one["Gholdengo"]["item"], two["Great Tusk"]["item"]) == ("choicescarf", "leftovers")


def test_knocked_off_item_was_the_holders():
    _, two = read("|move|p1a: Goldie|Knock Off|p2a: Great Tusk",
                  "|-enditem|p2a: Great Tusk|Rocky Helmet|[from] move: Knock Off|[of] p1a: Goldie")
    assert two["Great Tusk"]["item"] == "rockyhelmet"


def test_stolen_item_was_the_victims():
    one, two = read("|-item|p1a: Goldie|Leftovers|[from] move: Thief|[of] p2a: Great Tusk")
    assert (one["Gholdengo"]["item"], two["Great Tusk"]["item"]) == (None, "leftovers")


@pytest.mark.parametrize("line, species, key, expected", [
    ("|-damage|p1a: Goldie|80/100|[from] item: Rocky Helmet|[of] p2a: Great Tusk", "Great Tusk", "item", "rockyhelmet"),
    ("|-item|p2a: Great Tusk|Air Balloon", "Great Tusk", "item", "airballoon"),
    ("|-item|p2a: Great Tusk|Leftovers|[from] ability: Frisk|[of] p1a: Goldie", "Great Tusk", "item", "leftovers"),
    ("|-item|p2a: Great Tusk|Leftovers|[from] move: Recycle", "Great Tusk", "item", None),
])
def test_item_sources(line, species, key, expected):
    _, two = read(line)
    assert two[species][key] == expected


def test_abilities_go_to_the_pokemon_that_can_have_them():
    leads = [LEADS[0], "|switch|p2a: Ferro|Ferrothorn, F|100/100"]
    one, two = read("|-damage|p1a: Goldie|88/100|[from] ability: Iron Barbs|[of] p2a: Ferro",
                    "|switch|p2a: Pelipper|Pelipper, M|100/100",
                    "|-weather|RainDance|[from] ability: Drizzle|[of] p2a: Pelipper",
                    "|switch|p1a: Pory|Porygon2|100/100",
                    "|-ability|p1a: Pory|Drizzle|[from] ability: Trace|[of] p2a: Pelipper", leads=leads)
    assert one["Gholdengo"]["ability"] is None
    assert one["Porygon2"]["ability"] == "trace"
    assert (two["Ferrothorn"]["ability"], two["Pelipper"]["ability"]) == ("ironbarbs", "drizzle")


def test_unusable_replay_says_why():
    broken = replay()
    broken["log"] = broken["log"].replace("|poke|p1|Ditto|\n", "")
    assert read_replay(broken, make_dex()) == ([], "not six Pokemon in preview")


def side(time, moves, item=None, won=True, player="ann"):
    slot = {"species": "Gholdengo", "item": item, "ability": None, "tera": None, "moves": moves, "seen": True}
    return {"replay": str(time), "time": time, "player": player, "rating": 1500 + time, "won": won,
            "illusion": False, "team": [slot]}


def test_merge_fills_in_and_splits_on_contradiction():
    teams = merge_teams([side(2, ["trick"], "choicescarf", won=False), side(1, ["shadowball"]),
                         side(3, ["recover"], "leftovers"), side(4, ["surf"], player="bob")])
    assert [(team["player"], team["games"], team["wins"], team["rating"]) for team in teams] == [
        ("ann", 2, 1, 1502), ("ann", 1, 1, 1503), ("bob", 1, 1, 1504)]
    assert teams[0]["team"][0]["moves"] == ["shadowball", "trick"]
    assert teams[0]["team"][0]["item"] == "choicescarf"


def test_too_many_moves():
    assert not too_many_moves(side(1, ["a", "b", "c", "d"]))
    assert too_many_moves(side(1, ["a", "b", "c", "d", "e"]))
