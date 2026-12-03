"""deep_search.py: the deep score, combining it with the one-turn search's, the fallbacks, and
the engine (gladion-mcts) on states search_sim.js exports."""

import asyncio
import os
import shutil
import stat
from pathlib import Path

import numpy as np
import pytest

from deep_search import ENGINE_BINARY, DeepSearchPlayer, EnginePool, combine, deep_mix, deep_scores, tied
from search import SearchConfig, SimPool, position_of, sim_action
from tests.battles import default_team, make_battle, opponent_switch
from tests.test_search import SHOWDOWN, FakeActiveBatcher, FakeBatcher, FakeGuessSims, FixedRng

ROTOM = opponent_switch("Rotom-Wash")
# GLADION_MCTS: another build of the engine than tools/gladion/mcts's (one an eval is playing with)
ENGINE = Path(os.environ.get("GLADION_MCTS", ENGINE_BINARY))
NEEDS_SHOWDOWN = pytest.mark.skipif(shutil.which("node") is None or not (SHOWDOWN / "dist").exists(),
                                    reason="needs Node and the Showdown clone")
NEEDS_ENGINE = pytest.mark.skipif(not ENGINE.exists(),
                                  reason="needs gladion-mcts: cargo build --release in tools/gladion/mcts")


def result(*rows, iterations=1000):
    """An engine result: rows of (visits, mean score), None for a candidate it couldn't play."""
    return {"iterations": iterations, "ms": 10.0, "opponent": [],
            "candidates": [None if row is None else {"visits": row[0], "score": row[1]} for row in rows]}


# --------------------------------------------------------------------------
# Scores
# --------------------------------------------------------------------------
def test_deep_scores_map_to_the_value_scale_and_average_over_determinizations():
    scores, shares, searched = deep_scores([result((600, 0.75), (400, 0.5)), result((200, 0.25), (800, 0.5))], 2)
    assert searched == 2
    assert scores == pytest.approx([0.0, 0.0])          # (0.5 + -0.5) / 2, (0 + 0) / 2
    assert shares == pytest.approx([0.4, 0.6])          # (0.6 + 0.2) / 2, (0.4 + 0.8) / 2


def test_deep_scores_skip_failed_determinizations_and_candidates_the_engine_could_not_play():
    scores, shares, searched = deep_scores([result((900, 0.6), None), {"error": "unknown item: scopelens"}], 2)
    assert searched == 1
    assert scores[0] == pytest.approx(0.2) and np.isnan(scores[1])
    assert shares == pytest.approx([1.0, 0.0])
    assert deep_scores([{"error": "x"}], 2)[2] == 0


def test_tiebreak_lets_mcts_decide_and_the_one_turn_score_break_ties():
    deep = np.array([0.30, 0.29, 0.10])
    shallow = np.array([-0.5, 0.2, 0.9])
    assert list(tied(deep, 0.02)) == [True, True, False]
    combined = combine(deep, shallow, "tiebreak", tie_margin=0.02)
    assert np.isnan(combined[2]) and int(np.nanargmax(combined)) == 1     # tied with the best, better one-turn
    assert int(np.nanargmax(combine(deep, shallow, "tiebreak", tie_margin=0.0))) == 0


def test_tiebreak_ranks_a_tied_candidate_without_a_one_turn_score_last():
    combined = combine(np.array([0.3, 0.3]), np.array([np.nan, -0.8]), "tiebreak")
    assert int(np.nanargmax(combined)) == 1 and np.isfinite(combined).all()
    assert np.isnan(combine(np.array([np.nan, np.nan]), np.array([0.1, 0.2]), "tiebreak")).all()


def test_blend_weighs_both_scores():
    combined = combine(np.array([0.4, 0.0]), np.array([0.0, 0.3]), "blend", weight=0.5)
    assert combined == pytest.approx([0.2, 0.15])
    assert int(np.argmax(combine(np.array([0.4, 0.0]), np.array([0.0, 0.3]), "blend", weight=0.2))) == 1
    with pytest.raises(ValueError):
        combine(np.zeros(2), np.zeros(2), "average")


def test_tiebreak_draws_among_the_tied_candidates_from_the_one_turn_mix():
    deep, shares = np.array([0.3, 0.3, 0.0]), np.array([0.5, 0.3, 0.2])
    assert deep_mix(deep, shares, np.array([0.2, 0.2, 0.6]), "tiebreak") == pytest.approx([0.5, 0.5, 0.0])
    # the one-turn mix gives the tied candidates nothing: their visit shares
    assert deep_mix(deep, shares, np.array([0.0, 0.0, 1.0]), "tiebreak") == pytest.approx([0.625, 0.375, 0.0])


def test_blend_draws_from_the_visit_shares_and_the_one_turn_mix_blended():
    mix = deep_mix(np.zeros(2), np.array([1.0, 0.0]), np.array([0.0, 1.0]), "blend", weight=0.25)
    assert mix == pytest.approx([0.25, 0.75])


# --------------------------------------------------------------------------
# The player, on fake simulators and engines
# --------------------------------------------------------------------------
class FakeExportSims(FakeGuessSims):
    """FakeGuessSims (Rotom stays or Heatran comes in; the one-turn search prefers Outrage when
    Rotom stays), exporting a state per determinization asked for."""

    def __init__(self):
        self.requests = []

    async def simulate(self, request):
        self.requests.append(request)
        reply = await super().simulate(request)
        return {**reply, "states": [{"guess": d} for d in range(request.get("export", 0))]}


class FakeEngine:
    """Replies with `results` (or raises `error`), recording the requests."""

    def __init__(self, results=None, error=None):
        self.results = results or []
        self.error = error
        self.requests = []

    async def search(self, request, timeout=None):
        self.requests.append((request, timeout))
        if self.error:
            raise self.error
        return {"results": self.results}


# Rotom stayed in once in this matchup: the one-turn search plays its best score (Outrage)
STAYED = ["|move|p2a: Rotom-Wash|Hydro Pump|p1a: Garchomp", "|-damage|p1a: Garchomp|150/250", "|upkeep", "|turn|2"]
EARTHQUAKE_DEEPER = [result((700, 0.70), (300, 0.55)), result((650, 0.66), (350, 0.50))]


def deep_player(engine, sims=None, draw=0.5, **config):
    player = DeepSearchPlayer(FakeActiveBatcher(), sims or FakeExportSims(), engine,
                              SearchConfig(top_k=2, engine="mcts", mcts_determinizations=2, **config),
                              start_listening=False)
    player.rng = FixedRng(draw)
    return player


def play(player, lines):
    battle = make_battle(default_team(), [ROTOM, "|turn|1", *lines])
    return asyncio.run(player._choose(battle)).message


def test_deep_search_plays_what_mcts_prefers_over_the_one_turn_choice():
    engine = FakeEngine(EARTHQUAKE_DEEPER)
    player = deep_player(engine)
    assert "earthquake" in play(player, STAYED)
    stats = player.stats
    assert (stats.searched, stats.deep_searched, stats.deep_changed, stats.deep_fallbacks) == (1, 1, 1, 0)
    assert stats.deep_iterations == 2000 and stats.deep_engine_seconds == pytest.approx(0.02)


def test_deep_search_asks_for_the_states_and_searches_our_candidates():
    sims, engine = FakeExportSims(), FakeEngine(EARTHQUAKE_DEEPER)
    play(deep_player(engine, sims, mcts_ms=300, mcts_tera_penalty=75.0), STAYED)
    assert sims.requests[0]["export"] == 2 and sims.requests[0]["determinizations"] == 2
    request, timeout = engine.requests[0]
    assert request["states"] == [{"guess": 0}, {"guess": 1}]
    assert [action["move"] for action in request["ours"]] == ["earthquake", "outrage"]
    assert (request["ms"], request["iterations"], request["threads"], request["tera_penalty"]) == (300, 0, 1, 75.0)
    assert timeout == pytest.approx(2 * 0.6 + 5)


def test_a_close_deep_score_leaves_the_choice_to_the_one_turn_search():
    engine = FakeEngine([result((500, 0.505), (500, 0.50))])
    assert "outrage" in play(deep_player(engine, tie_margin=0.02), STAYED)
    assert "earthquake" in play(deep_player(FakeEngine([result((500, 0.505), (500, 0.50))]), tie_margin=0.0), STAYED)


def test_blend_lets_the_one_turn_score_win_with_a_small_deep_weight():
    assert "earthquake" in play(deep_player(FakeEngine(EARTHQUAKE_DEEPER), combine="blend", deep_weight=0.9), STAYED)
    assert "outrage" in play(deep_player(FakeEngine(EARTHQUAKE_DEEPER), combine="blend", deep_weight=0.05), STAYED)


@pytest.mark.parametrize("engine", [FakeEngine(error=RuntimeError("engine panic: boom")),
                                    FakeEngine(error=asyncio.TimeoutError()),
                                    FakeEngine([{"error": "unknown item: scopelens"}] * 2)])
def test_any_engine_failure_falls_back_to_the_one_turn_choice(engine):
    player = deep_player(engine)
    assert "outrage" in play(player, STAYED)
    assert (player.stats.deep_fallbacks, player.stats.deep_searched, player.stats.failed) == (1, 0, 0)
    assert sum(player.stats.deep_errors.values()) >= 1


def test_without_history_the_deep_search_draws_among_the_tied_candidates():
    # MCTS ties both candidates: the one-turn equilibrium mix decides (Earthquake 5 times in 14)
    tie = [result((500, 0.6), (500, 0.6))]
    assert "earthquake" in play(deep_player(FakeEngine(tie), draw=0.2), [])
    assert "outrage" in play(deep_player(FakeEngine(tie), draw=0.9), [])
    # MCTS sees a clear best: no draw
    assert "earthquake" in play(deep_player(FakeEngine(EARTHQUAKE_DEEPER), draw=0.9), [])


def test_the_one_turn_search_alone_never_asks_for_states():
    sims = FakeExportSims()
    player = deep_player(FakeEngine(EARTHQUAKE_DEEPER), sims)
    assert player._request_extras() == {"export": 2}
    from search import SearchPlayer
    plain = SearchPlayer(FakeActiveBatcher(), sims, SearchConfig(top_k=2), start_listening=False)
    asyncio.run(plain._choose(make_battle(default_team(), [ROTOM, "|turn|1"])))
    assert "export" not in sims.requests[-1]


# --------------------------------------------------------------------------
# The engine pool
# --------------------------------------------------------------------------
def script(tmp_path, body: str):
    path = tmp_path / "engine.sh"
    path.write_text("#!/bin/sh\n" + body + "\n")
    path.chmod(path.stat().st_mode | stat.S_IEXEC)
    return path


def test_engine_pool_replaces_a_process_that_misses_its_time(tmp_path):
    async def run():
        pool = EnginePool(script(tmp_path, "exec sleep 30"), workers=1, timeout=0.2)
        try:
            for _ in range(2):
                with pytest.raises(asyncio.TimeoutError):
                    await pool.search({"states": []})
            return len(pool._procs)
        finally:
            await pool.aclose()

    assert asyncio.run(run()) == 1     # the first one was killed, the second replaced it


def test_engine_pool_reports_a_dead_process_and_a_request_error(tmp_path):
    async def run(body):
        pool = EnginePool(script(tmp_path, body), workers=1, timeout=5)
        try:
            await pool.search({"states": []})
        finally:
            await pool.aclose()

    with pytest.raises(RuntimeError, match="exited"):
        asyncio.run(run("exit 0"))
    with pytest.raises(RuntimeError, match="bad request"):
        asyncio.run(run('read line; echo \'{"id": 1, "error": "bad request: x"}\''))


# --------------------------------------------------------------------------
# On Showdown and the real engine
# --------------------------------------------------------------------------
def exported_states(battle, ours, count=2, seed=3):
    request = {"position": position_of(battle), "ours": ours, "determinizations": 1, "samples": 1, "seed": seed,
               "export": count}

    async def run():
        sims = SimPool(SHOWDOWN, 1)
        try:
            return await sims.simulate(request)
        finally:
            await sims.aclose()

    return asyncio.run(run())


def engine_search(request):
    async def run():
        pool = EnginePool(ENGINE, workers=1)
        try:
            return await pool.search(request)
        finally:
            await pool.aclose()

    return asyncio.run(run())


@NEEDS_SHOWDOWN
def test_search_sim_exports_each_determinization_as_plain_data():
    battle = make_battle(default_team(), [ROTOM, "|turn|1"])
    reply = exported_states(battle, [sim_action(6, battle), sim_action(7, battle)], count=3)
    assert len(reply["determinizations"]) == 1 and len(reply["states"]) == 3
    state = reply["states"][0]
    ours, theirs = state["sides"]["p1"], state["sides"]["p2"]
    garchomp = ours["pokemon"][ours["active"]]
    assert state["us"] == "p1" and garchomp["species"] == "garchomp" and garchomp["revealed"]
    assert {move["id"] for move in garchomp["moves"]} >= {"earthquake", "outrage"}
    assert theirs["pokemon"][theirs["active"]]["species"] == "rotomwash"
    assert [mon["revealed"] for mon in theirs["pokemon"]] == [True] + [False] * (len(theirs["pokemon"]) - 1)


@NEEDS_SHOWDOWN
@NEEDS_ENGINE
def test_the_engine_searches_the_exported_states():
    battle = make_battle(default_team(), [ROTOM, "|turn|1"])
    ours = [sim_action(6, battle), sim_action(7, battle), sim_action(1, battle)]
    states = exported_states(battle, ours)["states"]
    reply = engine_search({"states": states, "ours": ours, "iterations": 3000, "seed": 5})
    assert len(reply["results"]) == 2
    for searched in reply["results"]:
        assert searched["iterations"] == 3000
        assert all(row is not None and row["visits"] > 0 for row in searched["candidates"])
        labels = [option["label"] for option in searched["opponent"]]
        assert labels and not any(label.startswith("Unrevealed") for label in labels)
    again = engine_search({"states": states, "ours": ours, "iterations": 3000, "seed": 5})
    strip = lambda results: [{k: v for k, v in r.items() if k != "ms"} for r in results]
    assert strip(again["results"]) == strip(reply["results"])    # seeded: replays exactly


@NEEDS_SHOWDOWN
@NEEDS_ENGINE
def test_the_engine_reports_an_item_it_does_not_know():
    battle = make_battle(default_team(), [ROTOM, "|turn|1"])
    ours = [sim_action(6, battle), sim_action(7, battle)]
    state = exported_states(battle, ours, count=1)["states"][0]
    state["sides"]["p1"]["pokemon"][0]["item"] = "scopelens"
    reply = engine_search({"states": [state], "ours": ours, "iterations": 100})
    assert reply["results"] == [{"error": "unknown item: scopelens"}]


@NEEDS_SHOWDOWN
@NEEDS_ENGINE
def test_the_engine_searches_a_light_clay_holder():
    battle = make_battle(default_team(), [ROTOM, "|turn|1"])
    ours = [sim_action(6, battle), sim_action(7, battle)]
    state = exported_states(battle, ours, count=1)["states"][0]
    state["sides"]["p1"]["pokemon"][0]["item"] = "lightclay"
    reply = engine_search({"states": [state], "ours": ours, "iterations": 100})
    assert reply["results"][0]["iterations"] == 100


@NEEDS_SHOWDOWN
@NEEDS_ENGINE
def test_the_deep_search_plays_on_showdown_and_the_engine():
    battle = make_battle(default_team(), [ROTOM, "|turn|1"])

    async def run():
        sims, engines = SimPool(SHOWDOWN, 1), EnginePool(ENGINE, workers=1)
        player = DeepSearchPlayer(FakeBatcher(), sims, engines,
                                  SearchConfig(top_k=2, engine="mcts", mcts_iterations=2000, mcts_determinizations=3),
                                  start_listening=False)
        try:
            return await player._choose(battle), player.stats
        finally:
            await sims.aclose()
            await engines.aclose()

    order, stats = asyncio.run(run())
    assert order.message.startswith("/choose move")
    assert (stats.deep_searched, stats.deep_fallbacks, stats.failed) == (1, 0, 0)
    assert stats.deep_iterations == 3 * 2000


# --------------------------------------------------------------------------
# train.py: the flags
# --------------------------------------------------------------------------
def eval_args(*extra):
    import train
    return train.build_parser().parse_args(["eval", "--ckpt", "model", "--search", *extra])


def test_the_deep_flags_reach_the_search_config_of_ckpt_and_not_of_its_opponent():
    import train
    args = eval_args("--search-engine", "mcts", "--search-mcts-ms", "250", "--search-mcts-determinizations", "8",
                     "--search-combine", "blend", "--search-deep-weight", "0.3", "--search-mcts-tera-penalty", "75")
    config = train.search_config(args, 1)
    assert (config.engine, config.mcts_ms, config.mcts_determinizations) == ("mcts", 250, 8)
    assert (config.combine, config.deep_weight, config.mcts_tera_penalty, config.mcts_threads) == ("blend", 0.3, 75.0, 1)
    assert train.search_config(args, 1, deep=False).engine == "showdown"
    spec = {k: getattr(args, k) for k in train.EVAL_SPEC}
    assert train.search_config(spec, 1) == config


def test_the_one_turn_search_stays_the_default():
    import train
    from search import SearchPlayer
    config = train.search_config(eval_args(), 1)
    assert config.engine == "showdown" and train.engine_pool(config, eval_args()) is None
    player = train.searching_player(FakeBatcher(), FakeExportSims(), None, config, start_listening=False)
    assert type(player) is SearchPlayer
    assert train.with_search(eval_args()) == " with search"
    assert "deep (4 x 500 ms, tiebreak 0.02)" in train.with_search(eval_args("--search-engine", "mcts"))
