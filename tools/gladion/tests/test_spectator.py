"""spectator.py: each player's view of a battle, rebuilt from its public log and both teams.

The three re-simulated games of tests/fixtures/resim (test_resim.py) have an input log: hidden from the
rebuild, it gives the requests and choices to find again. The rules they don't meet are tested on short
gen9ou logs written here."""

import json
from pathlib import Path

import numpy as np
import pytest

import human_data as H
import opp_targets as T
import resim as R
import spectator as S
from dataset import ShardDataset
from encoder import MOVE_VOCAB
from test_resim import STEMS, resim_of, stored

MODELS = Path(__file__).resolve().parents[3] / "src" / "ElsaMina.Battles" / "Models"


def spec(species, *moves, item="leftovers", ability="pressure", tera="water", nature="serious", guessed=(), **evs):
    return {"species": species, "item": item, "ability": ability, "tera": tera, "moves": list(moves),
            "nature": nature, "evs": evs, "ivs": {}, "guessed": list(guessed)}


TEAMS = {
    "p1": [spec("Gholdengo", "shadowball", "trick", "recover", "makeitrain", item="choicescarf", ability="goodasgold"),
           spec("Slowking-Galar", "sludgebomb", "futuresight", "slackoff", "skillswap", ability="regenerator"),
           spec("Great Tusk", "headlongrush", "rapidspin", "icespinner", "knockoff", ability="protosynthesis")],
    "p2": [spec("Dragapult", "dracometeor", "uturn", "willowisp", "hex", item="choicespecs", ability="infiltrator"),
           spec("Weezing-Galar", "gunkshot", "willowisp", "painsplit", "taunt", ability="neutralizinggas"),
           spec("Primarina", "surf", "moonblast", "psychicnoise", "flipturn", item="custapberry", ability="torrent")],
}
PREVIEW = [
    "|j|☆Ann", "|t:|1", "|gametype|singles", "|player|p1|Ann|1|1700", "|player|p2|Bob|2|1650", "|teamsize|p1|3",
    "|teamsize|p2|3", "|gen|9", "|tier|[Gen 9] OU", "|clearpoke", "|poke|p1|Gholdengo|", "|poke|p1|Slowking-Galar, M|",
    "|poke|p1|Great Tusk|", "|poke|p2|Dragapult, F|", "|poke|p2|Weezing-Galar, M|", "|poke|p2|Primarina, F|", "|teampreview"]
LEADS = ["|start", "|switch|p1a: Goldie|Gholdengo|100/100", "|switch|p2a: Dragapult|Dragapult, F|100/100", "|turn|1"]


def replay(*updates, leads=LEADS):
    """A battle's public log, given up by Ann: `updates` are the lines between two choices."""
    log = list(PREVIEW)
    for time, update in enumerate([leads, *updates], 2):
        log += ["|", f"|t:|{time}", *update]
    log += ["|-message|Ann forfeited.", "|", "|win|Bob"]
    return R.Replay("gen9ou-1", Path("x"), 100, "", "", log, {"p1": {"name": "Ann", "rating": "1700"},
                                                             "p2": {"name": "Bob", "rating": "1650"}})


def requests(rebuilt, side):
    """(request, choice) of each of a side's requests after team preview."""
    return [(json.loads(rebuilt.sides[side][record["line"]][len("|request|"):]), record["choice"])
            for record in rebuilt.requests[side]][1:]


def rebuild(*updates, side="p1", teams=TEAMS, **how):
    return requests(S.rebuild(replay(*updates, **how), teams), side)


def usable(request):
    return [move["id"] for move in request["active"][0]["moves"] if not move["disabled"]]


def own(request, species):
    return next(mon for mon in request["side"]["pokemon"] if mon["details"].startswith(species))



# --------------------------------------------------------------------------
# Against the re-simulation
# --------------------------------------------------------------------------
@pytest.mark.parametrize("stem", STEMS)
def test_a_rebuilt_battle_is_the_resimulated_one(stem):
    res = resim_of(stem, stored(stem))
    ours = S.rebuild(res.replay, S.real_teams(res))
    assert ours.ok and not ours.problems
    read = 0
    for side in R.SIDES:
        assert len(ours.requests[side]) == len(res.requests[side])
        for real, rebuilt in zip(res.requests[side], ours.requests[side]):
            texts = (view.sides[side][record["line"]] for view, record in ((res, real), (ours, rebuilt)))
            assert S.compare_requests(*(json.loads(text[len("|request|"):]) for text in texts)) == []
            assert rebuilt["wait"] == real["wait"]
            if rebuilt["choice"] is not None:
                assert rebuilt["choice"] == real["choice"]
                read += 1
    answered = sum(record["choice"] is not None for side in R.SIDES for record in res.requests[side])
    assert read > 0.7 * answered          # the others never showed


def test_poke_env_encodes_the_rebuilt_view_like_the_real_one():
    encoder, _, _ = H.load_encoder(None)
    res = resim_of(STEMS[0], stored(STEMS[0]))
    ours = S.rebuild(res.replay, S.real_teams(res))
    for side in R.SIDES:
        real, rebuilt = (R.side_decisions(view.sides[side], res.replay.name(side), {"s": encoder}, res.replay.id)
                         for view in (res, ours))
        assert rebuilt["parse_errors"] == [] and len(real["decisions"]) == len(rebuilt["decisions"]) > 5
        for one, two in zip(real["decisions"], rebuilt["decisions"]):
            for name, array in one["obs"]["s"].items():      # HP within what a percentage hides
                assert np.abs(array.astype(float) - two["obs"]["s"][name].astype(float)).max() <= 0.021, name


# --------------------------------------------------------------------------
# Requests and choices
# --------------------------------------------------------------------------
def test_the_lead_the_first_choice_and_the_own_side_in_full():
    rebuilt = S.rebuild(replay(leads=[line.replace("Goldie|Gholdengo", "Tusk|Great Tusk") for line in LEADS]), TEAMS)
    assert [record["choice"] for record in rebuilt.requests["p1"]][0] == "team 3"
    request, choice = requests(rebuilt, "p2")[0]
    assert choice is None and request["active"][0]["canTerastallize"] == "Water"
    order = [mon["details"] for mon in requests(rebuilt, "p1")[0][0]["side"]["pokemon"]]
    assert order == ["Great Tusk", "Gholdengo", "Slowking-Galar, M"]


def test_stats_and_exact_hp_on_the_own_side_only():
    teams = {**TEAMS, "p1": [{**TEAMS["p1"][0], "nature": "timid", "evs": {"hp": 4, "spa": 252, "spe": 252}}, *TEAMS["p1"][1:]]}
    rebuilt = S.rebuild(replay(["|move|p2a: Dragapult|Hex|p1a: Goldie", "|-damage|p1a: Goldie|50/100", "|turn|2"]), teams)
    goldie = own(requests(rebuilt, "p1")[1][0], "Gholdengo")
    assert goldie["stats"] == {"atk": 140, "def": 226, "spa": 365, "spd": 218, "spe": 293}
    assert goldie["condition"].endswith("/316") and abs(int(goldie["condition"].split("/")[0]) - 158) <= 2
    assert f"|-damage|p1a: Goldie|{goldie['condition']}" in rebuilt.sides["p1"]
    assert "|-damage|p1a: Goldie|50/100" in rebuilt.sides["p2"]


def test_hp_written_with_the_colour_of_its_bar():
    seen = rebuild(["|move|p2a: Dragapult|Hex|p1a: Goldie", "|-damage|p1a: Goldie|50/100y", "|turn|2"])
    plain = rebuild(["|move|p2a: Dragapult|Hex|p1a: Goldie", "|-damage|p1a: Goldie|50/100", "|turn|2"])
    assert own(seen[1][0], "Gholdengo") == own(plain[1][0], "Gholdengo")


def test_the_exact_hp_shows_as_the_same_percentage():
    for full in (1, 100, 255, 316, 404, 714):
        for percent in range(1, 101):
            hp = S.exact_hp(percent, full)
            assert 1 <= hp <= full
            assert full < 100 or S.shown_percent(hp, full) == percent


def test_a_switch_a_replacement_and_a_tera_move():
    seen = rebuild(["|switch|p1a: King|Slowking-Galar, M|100/100", "|move|p2a: Dragapult|Hex|p1a: King",
                    "|-damage|p1a: King|0 fnt", "|faint|p1a: King", "|upkeep"],
                   ["|switch|p1a: Tusk|Great Tusk|100/100", "|turn|2"],
                   ["|-terastallize|p1a: Tusk|Water", "|move|p1a: Tusk|Knock Off|p2a: Dragapult",
                    "|-damage|p2a: Dragapult|20/100", "|turn|3"])
    assert [choice for _, choice in seen] == ["switch 2", "switch 3", "move knockoff terastallize", None]
    assert seen[1][0]["forceSwitch"] == [True]
    assert "canTerastallize" in seen[2][0]["active"][0] and "canTerastallize" not in seen[3][0]["active"][0]
    assert own(seen[3][0], "Great Tusk")["terastallized"] == "Water"


def test_a_choice_that_never_showed_is_none():
    rebuilt = S.rebuild(replay(["|move|p2a: Dragapult|Hex|p1a: Goldie", "|-damage|p1a: Goldie|0 fnt",
                                "|faint|p1a: Goldie", "|upkeep"],
                               ["|switch|p1a: Tusk|Great Tusk|100/100", "|turn|2"],
                               ["|cant|p1a: Tusk|flinch", "|turn|3"]), TEAMS)
    assert [choice for _, choice in requests(rebuilt, "p1")] == [None, "switch 3", None, None]
    assert rebuilt.notes["hidden: fainted first"] == 1 and rebuilt.notes["hidden: could not move: flinch"] == 1


# --------------------------------------------------------------------------
# What a player could choose
# --------------------------------------------------------------------------
SHADOW_BALL = ["|move|p1a: Goldie|Shadow Ball|p2a: Dragapult", "|-damage|p2a: Dragapult|60/100"]


def test_a_choice_item_locks_until_the_pokemon_leaves():
    seen = rebuild([*SHADOW_BALL, "|turn|2"], ["|switch|p1a: Tusk|Great Tusk|100/100", "|turn|3"],
                   ["|switch|p1a: Goldie|Gholdengo|100/100", "|turn|4"])
    assert usable(seen[1][0]) == ["shadowball"]
    assert len(usable(seen[0][0])) == len(usable(seen[3][0])) == 4


def test_a_swapped_choice_item_frees_and_an_announced_one_does_not():
    swapped = rebuild(["|move|p1a: Goldie|Trick|p2a: Dragapult", "|-activate|p1a: Goldie|move: Trick|[of] p2a: Dragapult",
                       "|-item|p2a: Dragapult|Choice Scarf|[from] move: Trick",
                       "|-item|p1a: Goldie|Choice Specs|[from] move: Trick", "|turn|2"])
    assert len(usable(swapped[1][0])) == 4 and own(swapped[1][0], "Gholdengo")["item"] == "choicespecs"
    announced = rebuild([*SHADOW_BALL, "|-item|p1a: Goldie|Choice Scarf|[from] ability: Frisk|[of] p2a: Dragapult", "|turn|2"])
    assert usable(announced[1][0]) == ["shadowball"]


def test_the_players_real_choice_wins_over_the_rules():
    rebuilt = S.rebuild(replay([*SHADOW_BALL, "|turn|2"], ["|move|p1a: Goldie|Recover|p1a: Goldie", "|turn|3"]), TEAMS)
    request, choice = requests(rebuilt, "p1")[1]
    assert choice == "move recover" and "recover" in usable(request)
    assert rebuilt.notes["chose a move refused by: Choice item"] == 1


def test_taunt_refuses_status_moves_and_moves_use_pp():
    seen = rebuild(["|switch|p2a: Weezing|Weezing-Galar, M|100/100", "|-ability|p2a: Weezing|Neutralizing Gas",
                    "|switch|p1a: King|Slowking-Galar, M|100/100", "|turn|2"],
                   ["|move|p2a: Weezing|Taunt|p1a: King", "|-start|p1a: King|move: Taunt",
                    "|move|p1a: King|Sludge Bomb|p2a: Weezing", "|-damage|p2a: Weezing|90/100", "|turn|3"])
    assert usable(seen[2][0]) == ["sludgebomb", "futuresight"]
    assert [move["pp"] for move in seen[2][0]["active"][0]["moves"]] == [15, 16, 8, 16]


# --------------------------------------------------------------------------
# What changes without being said
# --------------------------------------------------------------------------
@pytest.mark.parametrize("facing, healed", [("Dragapult|Dragapult, F", True), ("Weezing|Weezing-Galar, M", False)])
def test_regenerator_heals_on_the_bench_unless_neutralizing_gas_is_up(facing, healed):
    name = facing.split("|")[0]
    seen = rebuild(["|switch|p2a: " + facing + "|100/100", "|switch|p1a: King|Slowking-Galar, M|100/100", "|turn|2"],
                   [f"|move|p2a: {name}|Hex|p1a: King", "|-damage|p1a: King|40/100", "|turn|3"],
                   ["|switch|p1a: Goldie|Gholdengo|100/100", "|turn|4"])
    hp, full = map(int, own(seen[3][0], "Slowking")["condition"].split("/"))
    assert round(100 * hp / full) == (73 if healed else 40)


def test_skill_swap_and_a_barb_that_moved():
    teams = {**TEAMS, "p2": [{**TEAMS["p2"][0], "item": "stickybarb"}, *TEAMS["p2"][1:]]}
    lines = ["|switch|p1a: King|Slowking-Galar, M|100/100", "|turn|2"], [
        "|move|p1a: King|Skill Swap|p2a: Dragapult",
        "|-activate|p1a: King|move: Skill Swap|Infiltrator|Regenerator|[of] p2a: Dragapult",
        "|-damage|p1a: King|88/100|[from] item: Sticky Barb", "|turn|3"]
    king = own(rebuild(*lines, teams=teams)[2][0], "Slowking")
    assert (king["ability"], king["baseAbility"], king["item"]) == ("infiltrator", "regenerator", "stickybarb")
    pult = own(rebuild(*lines, teams=teams, side="p2")[2][0], "Dragapult")
    assert (pult["ability"], pult["item"]) == ("regenerator", "")


def test_a_berry_eaten_to_move_first_is_not_known_before_the_choice():
    primarina = ["|switch|p2a: Primarina|Primarina, F|20/100", "|turn|2",
                 "|-enditem|p2a: Primarina|Custap Berry|[eat]", "|-activate|p2a: Primarina|item: Custap Berry|[consumed]"]
    rebuilt = S.rebuild(replay(primarina, ["|move|p2a: Primarina|Surf|p1a: Goldie", "|-damage|p1a: Goldie|50/100", "|turn|3"]), TEAMS)
    seen = requests(rebuilt, "p2")
    assert [own(request, "Primarina")["item"] for request, _ in seen] == ["custapberry", "custapberry", ""]
    request = rebuilt.requests["p1"][2]["line"]
    assert not any("Custap" in line for line in rebuilt.sides["p1"][:request])


# --------------------------------------------------------------------------
# What cannot be rebuilt
# --------------------------------------------------------------------------
def test_a_side_with_an_illusion_has_no_view():
    log = replay()
    log.log[log.log.index("|poke|p1|Great Tusk|")] = "|poke|p1|Zoroark-Hisui, M|"
    teams = {**TEAMS, "p1": [*TEAMS["p1"][:2], spec("Zoroark-Hisui", "poltergeist", ability="illusion")]}
    assert set(S.rebuild(log, teams).problems) == {"p1"}


def test_a_team_that_is_not_the_battles_is_unusable():
    with pytest.raises(S.Unusable):
        S.rebuild(replay(), {**TEAMS, "p1": TEAMS["p2"]})


# --------------------------------------------------------------------------
# The dataset (human_data.py --teams)
# --------------------------------------------------------------------------
def test_guessed_sets_are_no_target_for_the_opponent_heads():
    request = {"side": {"pokemon": [{"ident": "p2: Dragapult", "item": "choicespecs", "baseAbility": "infiltrator",
                                     "teraType": "ghost", "moves": ["hex", "uturn"], "guessed": ["item", "tera", "hex"]}]}}
    targets = T.set_targets(request, ["p2: Dragapult"])
    assert (targets["opp_item"][0], targets["opp_tera_type"][0]) == (T.NO_TARGET, T.NO_TARGET)
    assert targets["opp_ability"][0] != T.NO_TARGET
    assert targets["opp_moves"][0].tolist() == [T.NO_TARGET, MOVE_VOCAB["uturn"], 0, 0]


def write_battles(root, count=20):
    """`count` copies of a short gen9ou battle, and the file with their teams (one line per player's team)."""
    folder = root / "replays"
    folder.mkdir()
    turns = [[*SHADOW_BALL, "|turn|2"], ["|move|p2a: Dragapult|Hex|p1a: Goldie", "|-damage|p1a: Goldie|40/100",
                                         "|move|p1a: Goldie|Shadow Ball|p2a: Dragapult", "|-damage|p2a: Dragapult|10/100", "|turn|3"],
             ["|move|p2a: Dragapult|Hex|p1a: Goldie", "|-damage|p1a: Goldie|5/100", *SHADOW_BALL, "|turn|4"]]
    names = [f"gen9ou-{number}" for number in range(1, count + 1)]
    for number, name in enumerate(names):
        (folder / f"{name}.json").write_text(json.dumps(
            {"id": name, "uploadtime": 1000 + number, "log": "\n".join(replay(*turns).log)}))
    guessed = {side: [{**one, "guessed": ["item", *one["moves"][:2]] if side == "p2" else []} for one in TEAMS[side]]
               for side in R.SIDES}
    lines = [{"battles": [[name, side] for name in names], "first": 1000, "rating": 1700, "team": guessed[side]}
             for side in R.SIDES]
    (root / "teams.jsonl").write_text("".join(json.dumps(line, separators=(",", ":")) + "\n" for line in lines))
    return folder, root / "teams.jsonl", names


def test_teams_are_found_by_battle_and_side(tmp_path):
    _, path, names = write_battles(tmp_path, 3)
    index = H.index_teams(path)
    assert set(index) == set(names) and index[names[0]] == index[names[2]]
    with open(path, "rb") as file:
        teams = {side: H.read_team(file, index[names[1]][side]) for side in R.SIDES}
    assert [mon["species"] for mon in teams["p2"]] == ["Dragapult", "Weezing-Galar", "Primarina"]
    assert H.known_share(teams["p1"]) == 1 and H.known_share(teams["p2"]) == pytest.approx(1 - 9 / 42)


def test_building_a_dataset_from_public_logs(tmp_path):
    folder, teams, names = write_battles(tmp_path)
    common = [str(folder), "--format", "gen9ou", "--teams", str(teams), "--processes", "1"]
    H.main([*common, "--out", str(tmp_path / "all")])
    battles = [json.loads(line) for line in (tmp_path / "all" / "battles.jsonl").read_text().splitlines()]
    assert {battle["id"] for battle in battles} == set(names)
    assert battles[0]["known"] == {"p1": 1.0, "p2": pytest.approx(0.786, abs=0.001)}
    meta = json.loads((tmp_path / "all" / "meta.json").read_text())
    assert meta["format"] == "gen9ou" and meta["teams"] == str(teams)
    data = ShardDataset(tmp_path / "all" / "train", val_frac=0.0)
    actions, items = data.column("action"), data.column("opp_item")
    assert len(data) > 4 * len(names) and (actions >= 0).any() and (actions == -1).any()
    ours, theirs = (items[data.column("traj") % 2 == side][:, 0] for side in (0, 1))
    assert (ours == T.NO_TARGET).all() and (theirs != T.NO_TARGET).all()      # only Bob's items are guessed
    H.main([*common, "--out", str(tmp_path / "known"), "--min-known", "0.9"])
    battles = [json.loads(line) for line in (tmp_path / "known" / "battles.jsonl").read_text().splitlines()]
    assert all(len(battle["sides"]) == 1 for battle in battles)


def test_a_dataset_takes_the_formats_own_set_priors(tmp_path):
    folder, teams, _ = write_battles(tmp_path)
    whole = {"role": "", "movepool": ["Hex", "U-turn", "Draco Meteor", "Will-O-Wisp"], "abilities": ["Infiltrator"],
             "items": ["Choice Specs"], "teraTypes": ["Ghost"]}
    (tmp_path / "sets.json").write_text(json.dumps({"dragapult": {"sets": [whole]}}))
    command = [str(folder), "--format", "gen9ou", "--teams", str(teams), "--processes", "1", "--set-priors", str(tmp_path / "sets.json")]
    with pytest.raises(SystemExit, match="reads no set priors"):
        H.main([*command, "--out", str(tmp_path / "v1")])
    H.main([*command, "--encoder-from", str(MODELS / "GladionV1_1_22M"), "--out", str(tmp_path / "v2")])
    meta = json.loads((tmp_path / "v2" / "meta.json").read_text())
    assert list(meta["set_priors"]["species"]) == ["dragapult"]
    data = ShardDataset(tmp_path / "v2" / "train", val_frac=0.0)
    batch = next(data.batches("train", len(data)))
    ours = batch["traj"] % 2 == 0                            # Ann faces the Dragapult: its item is known at once
    item = T.item_index("choicespecs")
    assert (batch["obs"]["prior_ids"][ours][:, 0, 1, 0] == item).all() and (batch["obs"]["prior_w"][ours][:, 0, 1, 0] == 1).all()
