"""search.py: the position sent to Showdown's simulator, leaf scoring and the turn's game."""

import asyncio
import shutil
from pathlib import Path

import numpy as np
import pytest

from encoder_v2 import EncoderV1
from search import (SearchConfig, SearchPlayer, SimPool, leaf_battle, leaf_candidates, move_locks, opponent_history,
                    pending_wishes,
                    position_of, predicted_mix, sim_action, solve_zero_sum)
from tests.battles import default_team, feed, make_battle, mon, opponent_switch

SHOWDOWN = Path(__file__).resolve().parent.parent / "pokemon-showdown"
ROTOM = opponent_switch("Rotom-Wash")


def test_regret_matching_finds_the_equilibrium():
    pennies = np.array([[1.0, -1.0], [-1.0, 1.0]])
    ours, theirs = solve_zero_sum(pennies, 2000)
    assert ours == pytest.approx([0.5, 0.5], abs=0.03) and theirs == pytest.approx([0.5, 0.5], abs=0.03)
    dominated = np.array([[1.0, 2.0], [0.0, 0.5]])
    ours, theirs = solve_zero_sum(dominated, 2000)
    assert ours[0] > 0.97 and theirs[0] > 0.97


def test_position_holds_our_request_and_what_the_opponent_revealed():
    battle = make_battle(default_team(), [ROTOM, "|turn|1", "|move|p2a: Rotom-Wash|Hydro Pump|p1a: Garchomp",
                                          "|-damage|p1a: Garchomp|100/250", "|-sidestart|p1: me|move: Stealth Rock",
                                          "|turn|2"])
    pos = position_of(battle)
    ours, theirs = pos["sides"]["p1"], pos["sides"]["p2"]
    garchomp = ours["pokemon"][0]
    assert (pos["us"], pos["turn"]) == ("p1", 2)
    assert garchomp["name"] == "Garchomp" and garchomp["active"] and garchomp["maxhp"] == 250
    assert garchomp["stats"]["spe"] == 190 and garchomp["moves"][0] == {"id": "earthquake", "pp": 8}
    assert ours["conditions"] == {"stealthrock": 1} and ours["size"] == 3
    rotom, = theirs["pokemon"]
    assert rotom["name"] == "Rotom-Wash" and rotom["moves"] == [{"id": "hydropump", "pp": 7}]
    assert rotom["item"] is None and rotom["hpFraction"] == 1.0 and theirs["size"] == 6


def test_position_writes_moves_as_the_dex_names_them_when_the_team_list_adds_their_power():
    # gen 5 to 7 random battles: the team list says "return102" and "hiddenpowerice60", the active moves
    # say "return" and "hiddenpower" (SearchPositionBuilderTest checks C#'s the same way)
    team = [mon("Snorlax", ["Return", "Hidden Power", "Curse", "Rest"], active=True),
            mon("Tauros", ["Frustration", "Earthquake", "Rock Slide", "Zen Headbutt"])]
    battle = make_battle(team)
    team[0]["moves"][:2] = ["return102", "hiddenpowerice60"]
    team[1]["moves"][0] = "frustration102"
    battle.last_request["side"]["pokemon"] = team
    pp = {"return": 20, "hiddenpower": 24, "curse": 16, "rest": 8}
    for move in battle.last_request["active"][0]["moves"]:
        move["pp"] = pp[move["id"]]
    snorlax, tauros = position_of(battle)["sides"]["p1"]["pokemon"]
    assert snorlax["moves"] == [{"id": "return", "pp": 20}, {"id": "hiddenpowerice", "pp": 24},
                                {"id": "curse", "pp": 16}, {"id": "rest", "pp": 8}]
    assert tauros["moves"][0] == {"id": "frustration", "pp": None}


PROTECTED = [ROTOM, "|turn|1", "|move|p1a: Toxapex|Protect|p1a: Toxapex", "|-singleturn|p1a: Toxapex|Protect",
             "|move|p2a: Rotom-Wash|Hydro Pump|p1a: Toxapex", "|-activate|p1a: Toxapex|move: Protect", "|turn|2"]


def protect_team():
    return [mon("Toxapex", ["Protect", "Surf", "Toxic", "Recover"], level=86, ability="regenerator", active=True),
            *default_team(0)[1:]]


def test_position_counts_the_protects_in_a_row_of_an_active():
    battle = make_battle(protect_team(), PROTECTED)
    toxapex = position_of(battle)["sides"]["p1"]["pokemon"][0]
    assert {"id": "stall", "count": 1} in toxapex["volatiles"]
    feed(battle, "|move|p1a: Toxapex|Surf|p2a: Rotom-Wash", "|turn|3")
    assert not any(v["id"] == "stall" for v in position_of(battle)["sides"]["p1"]["pokemon"][0]["volatiles"])


# MoveLocksTest's lines: we are p1, Jumpluff against Cobalion
LOCK_START = ["|switch|p1a: Jumpluff|Jumpluff, L87|100/100", "|switch|p2a: Cobalion|Cobalion, L80|100/100", "|turn|1",
              "|move|p2a: Cobalion|Calm Mind|p2a: Cobalion", "|-boost|p2a: Cobalion|spa|1", "|upkeep", "|turn|2"]
ENCORED_FIRST = [*LOCK_START, "|move|p1a: Jumpluff|Encore|p2a: Cobalion", "|-start|p2a: Cobalion|Encore",
                 "|move|p2a: Cobalion|Calm Mind|p2a: Cobalion", "|upkeep", "|turn|3"]


def locks(side, lines):
    return [(v["id"], v["move"], v["turns"]) for v in move_locks([line.split("|") for line in lines])[side]]


def test_move_locks_read_the_encore_and_its_turns_left():
    assert locks("p2", ENCORED_FIRST) == [("encore", "calmmind", 2)]
    after = [*LOCK_START, "|move|p2a: Cobalion|Flash Cannon|p1a: Jumpluff", "|move|p1a: Jumpluff|Encore|p2a: Cobalion",
             "|-start|p2a: Cobalion|Encore", "|upkeep", "|turn|3"]
    assert locks("p2", after) == [("encore", "flashcannon", 3)]          # it had moved: one more turn
    assert locks("p2", [*ENCORED_FIRST, "|-end|p2a: Cobalion|Encore", "|turn|4"]) == []
    assert locks("p2", [*ENCORED_FIRST, "|switch|p2a: Rotom|Rotom-Wash, L86|100/100", "|turn|4"]) == []
    assert locks("p2", [*ENCORED_FIRST, "|turn|4", "|turn|5"]) == []
    assert locks("p1", ENCORED_FIRST) == []


def test_move_locks_read_the_disabled_move():
    disabled = [*LOCK_START, "|move|p2a: Cobalion|Flash Cannon|p1a: Jumpluff",
                "|move|p1a: Jumpluff|Disable|p2a: Cobalion", "|-start|p2a: Cobalion|Disable|Flash Cannon", "|upkeep",
                "|turn|3"]
    assert locks("p2", disabled) == [("disable", "flashcannon", 4)]
    cursed = [*LOCK_START, "|move|p1a: Jumpluff|Acrobatics|p2a: Cobalion", "|-damage|p2a: Cobalion|60/100",
              "|-start|p1a: Jumpluff|Disable|Acrobatics|[from] ability: Cursed Body|[of] p2a: Cobalion", "|upkeep",
              "|turn|3"]
    assert locks("p1", cursed) == [("disable", "acrobatics", 3)]


# PendingWishesTest's lines: we are p1, Scream Tail against Wo-Chien (a real battle's turns 26 to 28)
WISHED = ["|turn|26", "|move|p2a: Wo-Chien|Ruination|p1a: Scream Tail", "|-damage|p1a: Scream Tail|165/330 par",
          "|move|p1a: Scream Tail|Wish|p1a: Scream Tail", "|upkeep", "|turn|27"]
WISH_FAILED = ["|move|p1a: Scream Tail|Wish||[still]", "|-fail|p1a: Scream Tail",
               "|-heal|p1a: Scream Tail|330/330 par|[from] move: Wish|[wisher] Scream Tail", "|upkeep", "|turn|28"]


def wishes(lines):
    return pending_wishes([line.split("|") for line in lines])


def test_pending_wishes_last_until_the_end_of_the_next_turn():
    assert wishes(WISHED[:4]) == {"p1": {"wisher": "Scream Tail", "turns": 2}}
    assert wishes(WISHED) == {"p1": {"wisher": "Scream Tail", "turns": 1}}
    assert wishes(WISHED + WISH_FAILED[:2]) == {"p1": {"wisher": "Scream Tail", "turns": 1}}   # the failed one
    assert wishes(WISHED + WISH_FAILED) == {}
    paralyzed = ["|cant|p1a: Scream Tail|par", "|upkeep", "|turn|28"]
    assert wishes(WISHED + paralyzed) == {}


def test_pending_wishes_are_read_per_side_and_called_ones_count():
    called = ["|turn|3", "|move|p2a: Clefable|Metronome|p2a: Clefable", "|move|p2a: Clefable|Wish|p2a: Clefable|[from]move: Metronome",
              "|move|p1a: Garchomp|Stealth Rock|p2a: Clefable", "|-fail|p1a: Garchomp", "|upkeep", "|turn|4"]
    assert wishes(called) == {"p2": {"wisher": "Clefable", "turns": 1}}


def test_position_writes_the_pending_wish_of_a_side():
    lines = [ROTOM, "|turn|1", "|move|p2a: Rotom-Wash|Wish|p2a: Rotom-Wash", "|upkeep", "|turn|2"]
    pos = position_of(make_battle(default_team(), lines))
    assert pos["sides"]["p2"]["wish"] == {"wisher": "Rotom-Wash", "turns": 1}
    assert "wish" not in pos["sides"]["p1"]


ENCORED_ROTOM = [ROTOM, "|turn|1", "|move|p2a: Rotom-Wash|Hydro Pump|p1a: Garchomp", "|-damage|p1a: Garchomp|150/250",
                 "|move|p1a: Garchomp|Encore|p2a: Rotom-Wash", "|-start|p2a: Rotom-Wash|Encore", "|upkeep", "|turn|2"]


def test_position_writes_the_encore_of_an_active():
    rotom, = position_of(make_battle(default_team(), ENCORED_ROTOM))["sides"]["p2"]["pokemon"]
    assert {"id": "encore", "move": "hydropump", "turns": 3} in rotom["volatiles"]


def test_sim_actions_name_switches_and_moves():
    battle = make_battle(default_team(), [ROTOM, "|turn|1"])
    assert sim_action(1, battle) == {"kind": "switch", "name": "Rotom-Wash"}
    assert sim_action(6, battle) == {"kind": "move", "move": "earthquake", "tera": False}
    assert sim_action(13, battle) == {"kind": "move", "move": "swordsdance", "tera": True}


def test_leaf_candidates_are_the_likeliest_actions_showdown_allows():
    leaf = make_battle(default_team(), [ROTOM, "|turn|1"])
    probs = np.zeros(14)
    probs[[1, 2, 6, 7, 10]] = [0.1, 0.05, 0.2, 0.4, 0.25]   # Rotom, Corviknight, EQ, Outrage, tera EQ
    choices = {"wait": False, "moves": ["earthquake", "stealthrock"], "tera": False, "switches": ["Corviknight"]}
    # Outrage isn't allowed (Showdown's choices at the leaf), tera EQ neither, nor Rotom (fainted, say)
    assert leaf_candidates(leaf, choices, probs, 2) == [{"kind": "move", "move": "earthquake", "tera": False},
                                                        {"kind": "switch", "name": "Corviknight"}]
    assert leaf_candidates(leaf, {**choices, "tera": True}, probs, 2) == [
        {"kind": "move", "move": "earthquake", "tera": True}, {"kind": "move", "move": "earthquake", "tera": False}]
    assert leaf_candidates(leaf, {"wait": True}, probs, 2) == []
    assert leaf_candidates(leaf, {"wait": False, "moves": ["struggle"], "tera": False, "switches": []},
                           probs, 2) is None


def test_a_leaf_is_a_copy_of_the_battle_after_the_simulated_turn():
    battle = make_battle(default_team(), [ROTOM, "|turn|1"])
    leaf = leaf_battle(battle, ["|move|p2a: Rotom-Wash|Hydro Pump|p1a: Garchomp",
                                "|-damage|p1a: Garchomp|0 fnt", "|faint|p1a: Garchomp", "|upkeep", "|turn|2"])
    assert leaf.turn == 2 and leaf.active_pokemon.fainted and leaf.force_switch
    assert battle.turn == 1 and not battle.active_pokemon.fainted


class FakeBatcher:
    """Policy: Earthquake first. Value: the opponent's HP fraction, negated."""
    encoder = EncoderV1()

    async def act(self, obs, greedy=False):
        probs = np.zeros(14)
        probs[6], probs[7] = 0.7, 0.3
        hp = obs["mon_feats"][6, 5]
        return 6, 0.0, float(-hp), probs


class FakeSims:
    """Earthquake does nothing (Levitate), Outrage halves the opponent."""

    async def simulate(self, request):
        assert [a["move"] for a in request["ours"]] == ["earthquake", "outrage"]   # top_k 2
        end = ["|upkeep", "|turn|2"]
        leaves = [[[{"lines": ["|move|p1a: Garchomp|Earthquake|p2a: Rotom-Wash",
                               "|-immune|p2a: Rotom-Wash|[from] ability: Levitate", *end], "winner": None}]],
                  [[{"lines": ["|move|p1a: Garchomp|Outrage|p2a: Rotom-Wash",
                               "|-damage|p2a: Rotom-Wash|50/100", *end], "winner": None}]]]
        return {"determinizations": [{"theirs": ["hydropump"], "leaves": leaves}]}


def test_search_plays_the_candidate_with_the_best_simulated_turn():
    battle = make_battle(default_team(), [ROTOM, "|turn|1"])
    player = SearchPlayer(FakeBatcher(), FakeSims(), SearchConfig(top_k=2), start_listening=False)
    order = asyncio.run(player._choose(battle))
    assert "outrage" in order.message
    assert (player.stats.searched, player.stats.changed) == (1, 1)


# OpponentHistoryTest's lines: we are p1, Lunala against Terapagos and Giratina
HISTORY = [
    "|switch|p1a: Lunala|Lunala, L80|100/100", "|switch|p2a: Terapagos|Terapagos, L77|100/100", "|turn|1",
    # Lunala vs Terapagos: switches to Giratina
    "|switch|p2a: Giratina|Giratina-Origin, L72|100/100", "|move|p1a: Lunala|Focus Blast|p2a: Giratina",
    "|-immune|p2a: Giratina", "|upkeep", "|turn|2",
    # Lunala vs Giratina (another matchup): switches back
    "|switch|p2a: Terapagos|Terapagos, L77|100/100", "|move|p1a: Lunala|Moongeist Beam|p2a: Terapagos",
    "|-immune|p2a: Terapagos", "|upkeep", "|turn|3",
    # Lunala vs Terapagos: terastallizes and attacks after our move
    "|-terastallize|p2a: Terapagos|Stellar", "|move|p1a: Lunala|Calm Mind|p1a: Lunala",
    "|move|p2a: Terapagos|Tera Starstorm|p1a: Lunala", "|-damage|p1a: Lunala|50/100", "|upkeep", "|turn|4",
    # Lunala vs Terapagos: U-turn, then the switch it makes is no choice
    "|move|p2a: Terapagos|U-turn|p1a: Lunala", "|switch|p2a: Giratina|Giratina-Origin, L72|100/100", "|upkeep",
    "|turn|5",
    # Lunala vs Giratina: can't move, faints, Terapagos replaces it
    "|cant|p2a: Giratina|par", "|move|p1a: Lunala|Moongeist Beam|p2a: Giratina", "|faint|p2a: Giratina",
    "|upkeep", "|switch|p2a: Terapagos|Terapagos, L77|100/100", "|turn|6",
    # Lunala vs Terapagos: locked into Outrage, no choice
    "|move|p2a: Terapagos|Outrage|p1a: Lunala|[from]lockedmove", "|upkeep", "|turn|7",
]


def test_opponent_history_counts_its_choices_in_the_current_matchup():
    split = [line.split("|") for line in HISTORY]
    assert opponent_history(split, "p1") == {"Giratina": 1, "terastarstorm+tera": 1, "uturn": 1}
    assert opponent_history(split[:HISTORY.index("|turn|5") + 1], "p1") == {"Terapagos": 1}
    assert opponent_history(split, None) == {}


def test_predicted_mix_blends_the_equilibrium_with_the_history():
    equilibrium = np.array([0.5, 0.5])
    assert predicted_mix(equilibrium, ["thunderbolt", "Heatran"], {}, 2.0) == (pytest.approx([0.5, 0.5]), False)
    mix, used = predicted_mix(equilibrium, ["thunderbolt", "Heatran"], {"Heatran": 2, "uturn": 5}, 2.0)
    assert used and mix == pytest.approx([0.25, 0.75])     # 2 turns of history weigh half
    mix, used = predicted_mix(equilibrium, ["thunderbolt", "Heatran"], {"thunderbolt+tera": 1}, 1.0)
    assert used and mix == pytest.approx([0.75, 0.25])     # a tera move counts for the plain one


class FakeActiveBatcher(FakeBatcher):
    """FakeBatcher, valued by the HP of the opponent's active Pokémon (features 3 and 5)."""

    async def act(self, obs, greedy=False):
        action, logp, _, probs = await super().act(obs, greedy)
        feats = obs["mon_feats"]
        active = next((slot for slot in range(6, 12) if feats[slot, 3] > 0), 6)
        return action, logp, float(-feats[active, 5]), probs


HEATRAN = opponent_switch("Heatran", level=80)


class FakeGuessSims:
    """GladionTurnSearchTest's guessing game: Rotom-Wash stays in (Hydro Pump) or Heatran comes
    in. Earthquake only hurts Heatran (to 10%, Rotom has Levitate), Outrage hurts Rotom (to
    40%) more than Heatran (to 90%). The equilibrium mixes: Rotom stays 4 times in 7, we play
    Earthquake 5 times in 14."""

    async def simulate(self, request):
        end = ["|upkeep", "|turn|9"]
        leaves = [
            [[{"lines": ["|move|p1a: Garchomp|Earthquake|p2a: Rotom-Wash",
                         "|-immune|p2a: Rotom-Wash|[from] ability: Levitate", *end], "winner": None}],
             [{"lines": [HEATRAN, "|move|p1a: Garchomp|Earthquake|p2a: Heatran", "|-damage|p2a: Heatran|10/100",
                         *end], "winner": None}]],
            [[{"lines": ["|move|p1a: Garchomp|Outrage|p2a: Rotom-Wash", "|-damage|p2a: Rotom-Wash|40/100", *end],
               "winner": None}],
             [{"lines": [HEATRAN, "|move|p1a: Garchomp|Outrage|p2a: Heatran", "|-damage|p2a: Heatran|90/100", *end],
               "winner": None}]]]
        return {"determinizations": [{"theirs": ["hydropump", "Heatran"], "leaves": leaves}]}


class FixedRng:
    def __init__(self, draw: float):
        self.draw = draw

    def random(self) -> float:
        return self.draw


def guess(lines, draw: float = 0.5, **config) -> str:
    battle = make_battle(default_team(), [ROTOM, "|turn|1", *lines])
    player = SearchPlayer(FakeActiveBatcher(), FakeGuessSims(), SearchConfig(top_k=2, **config), start_listening=False)
    player.rng = FixedRng(draw)
    return asyncio.run(player._choose(battle)).message


def test_search_without_the_mix_plays_the_best_score_against_the_equilibrium():
    assert "earthquake" in guess([], play_mix=False)     # a tie: the model's choice


@pytest.mark.parametrize("draw, move", [(0.2, "earthquake"), (0.5, "outrage"), (0.9, "outrage")])
def test_search_draws_from_our_equilibrium_mix_without_history(draw, move):
    assert move in guess([], draw)


def test_search_expects_the_opponent_to_do_what_it_did_in_the_same_matchup():
    stayed = ["|move|p2a: Rotom-Wash|Hydro Pump|p1a: Garchomp", "|-damage|p1a: Garchomp|150/250", "|upkeep",
              "|turn|2"]
    assert "outrage" in guess(stayed, 0.2)
    switched = [HEATRAN, "|move|p1a: Garchomp|Outrage|p2a: Heatran", "|-damage|p2a: Heatran|90/100", "|upkeep",
                "|turn|2", ROTOM, "|upkeep", "|turn|3"]
    assert "earthquake" in guess(switched, 0.9)


END = ["|upkeep", "|turn|2"]
EARTHQUAKE = ["|move|p1a: Garchomp|Earthquake|p2a: Rotom-Wash", "|-immune|p2a: Rotom-Wash|[from] ability: Levitate",
              *END]
OUTRAGE = ["|move|p1a: Garchomp|Outrage|p2a: Rotom-Wash", "|-damage|p2a: Rotom-Wash|50/100", *END]
CHOICES = {"wait": False, "moves": ["earthquake", "outrage"], "tera": False, "switches": []}


class FakeDeepSims:
    """Turn 1 as FakeSims (Outrage looks better). Turn 2: after Earthquake, Rotom-Wash goes
    down (we win); after Outrage, it heals back to full."""

    def __init__(self, first_lines_match: bool = True):
        self.expanded = []
        self.first_lines_match = first_lines_match

    async def simulate(self, request):
        if "expand" not in request:
            leaves = [[[{"lines": EARTHQUAKE, "winner": None, "choices": CHOICES}]],
                      [[{"lines": OUTRAGE, "winner": None, "choices": CHOICES}]]]
            return {"determinizations": [{"theirs": ["hydropump"], "leaves": leaves}]}
        self.expanded = request["expand"]
        expansions = []
        for item in request["expand"]:
            first = EARTHQUAKE if item["a"] == 0 else OUTRAGE
            if item["a"] == 0:
                leaf = {"lines": ["|-damage|p2a: Rotom-Wash|0 fnt", "|faint|p2a: Rotom-Wash", "|win|me"],
                        "winner": "p1"}
            else:
                leaf = {"lines": ["|-heal|p2a: Rotom-Wash|100/100", "|upkeep", "|turn|3"], "winner": None}
            expansions.append({"first": first if self.first_lines_match else first[1:], "wait": False,
                               "theirs": ["hydropump"], "leaves": [[[leaf]] for _ in item["ours"]]})
        return {"expansions": expansions}


def test_depth_two_scores_the_likeliest_replies_with_the_next_decision():
    battle = make_battle(default_team(), [ROTOM, "|turn|1"])
    sims = FakeDeepSims()
    player = SearchPlayer(FakeBatcher(), sims, SearchConfig(top_k=2, depth=2), start_listening=False)
    order = asyncio.run(player._choose(battle))
    assert "earthquake" in order.message
    ours = [{"kind": "move", "move": "earthquake", "tera": False}, {"kind": "move", "move": "outrage", "tera": False}]
    assert sims.expanded == [{"d": 0, "a": 0, "b": 0, "s": 0, "ours": ours},
                             {"d": 0, "a": 1, "b": 0, "s": 0, "ours": ours}]
    assert player.stats.expanded == 2


def test_depth_two_keeps_a_leaf_whose_replayed_turn_differs():
    battle = make_battle(default_team(), [ROTOM, "|turn|1"])
    player = SearchPlayer(FakeBatcher(), FakeDeepSims(first_lines_match=False), SearchConfig(top_k=2, depth=2),
                          start_listening=False)
    order = asyncio.run(player._choose(battle))
    assert "outrage" in order.message and player.stats.expanded == 0


@pytest.mark.skipif(shutil.which("node") is None or not (SHOWDOWN / "dist").exists(),
                    reason="needs Node and the Showdown clone")
def test_showdown_plays_each_pair_of_actions_from_the_position():
    battle = make_battle(default_team(), [ROTOM, "|turn|1"])
    request = {"position": position_of(battle), "determinizations": 2, "samples": 1, "seed": 3,
               "ours": [sim_action(6, battle), sim_action(1, battle)]}

    async def run():
        sims = SimPool(SHOWDOWN, 1)
        try:
            return await sims.simulate(request)
        finally:
            await sims.aclose()

    reply = asyncio.run(run())
    det = reply["determinizations"][0]
    assert det["theirs"] and len(det["leaves"]) == 2 and len(det["leaves"][0]) == len(det["theirs"])
    earthquake = det["leaves"][0][0][0]["lines"]
    assert "|-immune|p2a: Rotom-Wash|[from] ability: Levitate" in earthquake
    assert any(line.startswith("|switch|p1a: Rotom-Wash") for line in det["leaves"][1][0][0]["lines"])


@pytest.mark.skipif(shutil.which("node") is None or not (SHOWDOWN / "dist").exists(),
                    reason="needs Node and the Showdown clone")
def test_showdown_fails_a_protect_in_a_row_as_often_as_the_battle_would():
    battle = make_battle(protect_team(), PROTECTED)
    request = {"position": position_of(battle), "determinizations": 20, "samples": 1, "seed": 11,
               "ours": [sim_action(6, battle)]}

    async def run():
        sims = SimPool(SHOWDOWN, 1)
        try:
            return await sims.simulate(request)
        finally:
            await sims.aclose()

    leaves = [leaf for det in asyncio.run(run())["determinizations"] for samples in det["leaves"][0]
              for leaf in samples if leaf is not None]
    succeeded = sum("|-singleturn|p1a: Toxapex|Protect" in leaf["lines"] for leaf in leaves)
    assert len(leaves) >= 60 and 0.2 < succeeded / len(leaves) < 0.47  # Showdown: 1 in 3


def opponent_actions(battle) -> set:
    request = {"position": position_of(battle), "determinizations": 3, "samples": 1, "seed": 5,
               "ours": [sim_action(6, battle)]}

    async def run():
        sims = SimPool(SHOWDOWN, 1)
        try:
            return await sims.simulate(request)
        finally:
            await sims.aclose()

    return {label for det in asyncio.run(run())["determinizations"] for label in det["theirs"]}


@pytest.mark.skipif(shutil.which("node") is None or not (SHOWDOWN / "dist").exists(),
                    reason="needs Node and the Showdown clone")
def test_showdown_keeps_an_encored_or_disabled_opponent_to_its_moves():
    free = opponent_actions(make_battle(default_team(), [ROTOM, "|turn|1", *ENCORED_ROTOM[2:4], "|upkeep", "|turn|2"]))
    encored = opponent_actions(make_battle(default_team(), ENCORED_ROTOM))
    disabled = opponent_actions(make_battle(default_team(), [*ENCORED_ROTOM[:4],
                                                            "|move|p1a: Garchomp|Disable|p2a: Rotom-Wash",
                                                            "|-start|p2a: Rotom-Wash|Disable|Hydro Pump", "|upkeep",
                                                            "|turn|2"]))
    assert "hydropump" in free and len(free - {"hydropump", "hydropump+tera"}) > 0
    assert encored == {"hydropump", "hydropump+tera"}        # nothing else: no other Pokémon revealed
    assert "hydropump" not in disabled and len(disabled) > 0


@pytest.mark.skipif(shutil.which("node") is None or not (SHOWDOWN / "dist").exists(),
                    reason="needs Node and the Showdown clone")
def test_showdown_plays_the_next_decision_from_a_replayed_leaf():
    battle = make_battle(default_team(), [ROTOM, "|turn|1"])
    request = {"position": position_of(battle), "determinizations": 1, "samples": 1, "seed": 5,
               "ours": [sim_action(7, battle), sim_action(1, battle)]}

    async def run():
        sims = SimPool(SHOWDOWN, 1)
        try:
            first = await sims.simulate(request)
            leaves = first["determinizations"][0]["leaves"]
            expand = [{"d": 0, "a": 0, "b": 0, "s": 0, "ours": [{"kind": "move", "move": "outrage", "tera": False}]},
                      {"d": 0, "a": 1, "b": 0, "s": 0, "ours": [{"kind": "switch", "name": "Garchomp"},
                                                                 {"kind": "move", "move": "hydropump", "tera": False}]}]
            return leaves, await sims.simulate({**request, "expand": expand})
        finally:
            await sims.aclose()

    leaves, reply = asyncio.run(run())
    outrage, switch = reply["expansions"]
    # Outrage locks Garchomp in: Showdown only offers it, and the next turn plays it again
    assert leaves[0][0][0]["choices"] == {"wait": False, "moves": ["outrage"], "tera": False, "switches": []}
    assert outrage["first"] == leaves[0][0][0]["lines"] and len(outrage["leaves"]) == 1
    assert any("|Outrage|" in line for line in outrage["leaves"][0][0][0]["lines"])
    # After switching to Rotom-Wash: back to Garchomp, or Hydro Pump
    assert switch["first"] == leaves[1][0][0]["lines"] and len(switch["leaves"]) == 2
    assert len(switch["leaves"][0]) == len(switch["theirs"])
    assert any(line.startswith("|switch|p1a: Garchomp") for line in switch["leaves"][0][0][0]["lines"])
    assert any("|Hydro Pump|" in line for line in switch["leaves"][1][0][0]["lines"])


@pytest.mark.skipif(shutil.which("node") is None or not (SHOWDOWN / "dist").exists(),
                    reason="needs Node and the Showdown clone")
def test_depth_two_search_on_showdown_deepens_leaves():
    battle = make_battle(default_team(), [ROTOM, "|turn|1"])

    async def run():
        sims = SimPool(SHOWDOWN, 1)
        try:
            player = SearchPlayer(FakeBatcher(), sims, SearchConfig(top_k=2, depth=2), start_listening=False)
            return player, await player._choose(battle)
        finally:
            await sims.aclose()

    player, order = asyncio.run(run())
    assert player.stats.failed == 0 and player.stats.searched == 1 and player.stats.expanded > 0
    assert "earthquake" in order.message or "outrage" in order.message


@pytest.mark.skipif(shutil.which("node") is None or not (SHOWDOWN / "dist").exists(),
                    reason="needs Node and the Showdown clone")
def test_showdown_undoes_what_the_battle_start_did_to_the_leads():
    # Gyarados's Intimidate fired when search_sim.js started its battle: the position has no boost
    battle = make_battle(default_team(), [opponent_switch("Gyarados"), "|-ability|p2a: Gyarados|Intimidate|boost",
                                          "|turn|1"])
    assert not position_of(battle)["sides"]["p1"]["pokemon"][0].get("boosts")
    request = {"position": position_of(battle), "determinizations": 1, "samples": 1, "seed": 4, "export": 3,
               "ours": [sim_action(6, battle)]}

    async def run():
        sims = SimPool(SHOWDOWN, 1)
        try:
            return await sims.simulate(request)
        finally:
            await sims.aclose()

    for state in asyncio.run(run())["states"]:
        assert state["sides"]["p1"]["boosts"]["atk"] == 0
        assert state["sides"]["p2"]["pokemon"][0]["ability"] == "intimidate"
