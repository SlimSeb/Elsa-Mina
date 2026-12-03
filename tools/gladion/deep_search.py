"""
The deep search: Gladion proposes, poke-engine's MCTS looks many turns ahead, Gladion breaks ties.

Today's search (search.py) looks one turn ahead, each simulated turn scored by Gladion's value.
The deep search keeps it whole and adds a deep score per candidate:

 1. the one-turn search runs as usual, its search_sim.js request also asking for the
    determinizations' states (`export`, `mcts_determinizations` of them: the first ones are the
    one-turn search's guesses, the others more guesses of the opponent's sets);
 2. gladion-mcts (tools/gladion/mcts, Rust, on poke-engine) runs MCTS from each state for
    `mcts_ms` (or `mcts_iterations`), our root restricted to the candidates, the opponent's free
    but for switches to Pokémon it hasn't revealed. Below the root both sides play anything,
    every node scored by poke-engine's hand-written evaluation (relative to the root's; the 75
    points it charges for a used tera are `mcts_tera_penalty`, 0 by default: when to tera is
    Gladion's call, its candidates come from its policy);
 3. a candidate's deep score is its MCTS mean score, mapped from [0, 1] to Gladion's value scale
    [-1, 1], averaged over the determinizations that searched it (deep_scores). The score is
    relative to the root, so it only ranks this decision's candidates;
 4. `combine` turns the two scores into a choice (combine):
    - "tiebreak": MCTS decides. Among the candidates within `tie_margin` of the best deep
      score, the one-turn search's score (with its prior bonus) decides;
    - "blend": `deep_weight` x deep score + (1 - deep_weight) x one-turn score (with its bonus).

Not always the same answer (the one-turn search's play_mix): without the opponent's history in
the matchup, we draw instead of playing the best (deep_mix). With "tiebreak", from the
one-turn search's equilibrium mix restricted to the tied candidates: where MCTS sees a clear
best we play it, where it can't separate candidates (a guessing game: MCTS's means at an
equilibrium are close) the one-turn search's equilibrium mixes between them, as it does today.
With "blend", from the mix blended like the scores: deep_weight x MCTS's root visit shares
(decoupled UCB's own mixed strategy) + (1 - deep_weight) x the one-turn equilibrium mix. In both
cases candidates under mix_floor are left out.

Any failure (an id poke-engine doesn't know, a timeout, an engine crash, no determinization
searched) falls back to the one-turn search's choice, never to an error.
"""

from __future__ import annotations

import asyncio
import itertools
import json
import logging
import time
from collections import Counter
from pathlib import Path
from typing import List, Optional, Sequence, Tuple

import numpy as np

from search import DepthOne, SearchPlayer, SimPool

log = logging.getLogger("gladion")
ENGINE_BINARY = Path(__file__).resolve().parent / "mcts" / "target" / "release" / "gladion-mcts"
COMBINES = ("tiebreak", "blend")


# --------------------------------------------------------------------------
# The engine processes
# --------------------------------------------------------------------------
class EnginePool:
    """`workers` gladion-mcts processes, each started by the first request it serves, on the
    loop that makes it (poke-env's). A request gets `timeout` seconds; a process that misses it,
    or dies, is killed and replaced at its slot's next request."""

    def __init__(self, binary: str | Path = ENGINE_BINARY, workers: int = 1, timeout: float = 30.0):
        self.binary = str(Path(binary).expanduser().resolve())
        self.workers = workers
        self.timeout = timeout
        self._idle: Optional[asyncio.Queue] = None
        self._procs: List[asyncio.subprocess.Process] = []
        self._ids = itertools.count(1)

    async def _spawn(self) -> asyncio.subprocess.Process:
        proc = await asyncio.create_subprocess_exec(
            self.binary, stdin=asyncio.subprocess.PIPE, stdout=asyncio.subprocess.PIPE, limit=1 << 26)
        self._procs = [*(p for p in self._procs if p.returncode is None), proc]
        return proc

    async def search(self, request: dict, timeout: Optional[float] = None) -> dict:
        """The engine's reply to `request` (gladion-mcts's protocol.rs), RuntimeError on a
        request error, asyncio.TimeoutError past the timeout."""
        if self._idle is None:
            self._idle = asyncio.Queue()
            for _ in range(self.workers):
                self._idle.put_nowait(None)   # a slot: its process starts with its first request
        proc = await self._idle.get()
        healthy = False
        try:
            if proc is None or proc.returncode is not None:
                proc = await self._spawn()
            request = {**request, "id": next(self._ids)}
            proc.stdin.write((json.dumps(request) + "\n").encode())
            await proc.stdin.drain()
            line = await asyncio.wait_for(proc.stdout.readline(), timeout or self.timeout)
            if not line:
                raise RuntimeError("the engine exited")
            reply = json.loads(line)
            healthy = reply.get("id") == request["id"]
            if not healthy:
                raise RuntimeError("the engine replied out of turn")
        finally:
            if healthy:
                self._idle.put_nowait(proc)
            else:
                # stale output, a run past its time or a dead process: never reuse it
                if proc is not None and proc.returncode is None:
                    proc.kill()
                self._idle.put_nowait(None)
        if "error" in reply:
            raise RuntimeError(reply["error"][:500])
        return reply

    def close(self) -> None:
        for proc in self._procs:
            if proc.returncode is None:
                proc.kill()
        self._procs.clear()

    async def aclose(self) -> None:
        """close(), waiting for the processes to exit (from the loop that started them)."""
        procs = list(self._procs)
        self.close()
        for proc in procs:
            await proc.wait()


# --------------------------------------------------------------------------
# Scores
# --------------------------------------------------------------------------
def deep_scores(results: Sequence[dict], n_candidates: int) -> Tuple[np.ndarray, np.ndarray, int]:
    """Each candidate's deep score: its MCTS mean score mapped to [-1, 1] (2 x mean - 1),
    averaged over the determinizations that searched it (NaN when none did); each candidate's
    share of the root visits, averaged over the determinizations searched; how many were."""
    sums, counts = np.zeros(n_candidates), np.zeros(n_candidates)
    shares = np.zeros(n_candidates)
    searched = 0
    for result in results:
        rows = result.get("candidates")
        if rows is None or len(rows) != n_candidates:
            continue
        visits = np.array([row["visits"] if row else 0 for row in rows], dtype=float)
        if visits.sum() <= 0:
            continue
        searched += 1
        shares += visits / visits.sum()
        for i, row in enumerate(rows):
            if row and row["visits"] > 0:
                sums[i] += 2.0 * row["score"] - 1.0
                counts[i] += 1
    scores = np.where(counts > 0, sums / np.maximum(counts, 1), np.nan)
    return scores, shares / max(searched, 1), searched


def tied(deep: np.ndarray, margin: float) -> np.ndarray:
    """The candidates within `margin` of the best deep score (none without a deep score)."""
    if not np.isfinite(deep).any():
        return np.zeros(len(deep), dtype=bool)
    return np.isfinite(deep) & (deep >= np.nanmax(deep) - margin)


def combine(deep: np.ndarray, shallow: np.ndarray, mode: str, tie_margin: float = 0.02,
            weight: float = 0.5) -> np.ndarray:
    """Each candidate's combined score (the highest is played; NaN: not a choice). `shallow` is
    the one-turn search's score with its prior bonus (DepthOne.scores). "tiebreak": the
    candidates tied for the best deep score keep their one-turn score (a tied candidate without
    one keeps a score below every other's), the others are out. "blend": weight x deep +
    (1 - weight) x shallow, a candidate missing either score out."""
    if mode == "tiebreak":
        ties = tied(deep, tie_margin)
        if not ties.any():
            return np.full(len(deep), np.nan)
        floor = np.nanmin(shallow) - 1.0 if np.isfinite(shallow).any() else 0.0
        without = floor + np.where(ties, deep, 0.0) - np.nanmax(deep)   # below every one-turn score, by deep score
        return np.where(ties, np.where(np.isfinite(shallow), shallow, without), np.nan)
    if mode == "blend":
        return weight * deep + (1.0 - weight) * shallow
    raise ValueError(f"unknown combine mode: {mode}")


def deep_mix(deep: np.ndarray, shares: np.ndarray, shallow_mix: np.ndarray, mode: str, tie_margin: float = 0.02,
             weight: float = 0.5) -> np.ndarray:
    """What we draw from without the opponent's history (see the module docstring): "tiebreak",
    the one-turn equilibrium mix over the tied candidates (their visit shares when that mix
    gives them nothing); "blend", weight x visit shares + (1 - weight) x the one-turn mix."""
    if mode == "tiebreak":
        ties = tied(deep, tie_margin)
        mix = np.where(ties, shallow_mix, 0.0)
        if mix.sum() <= 0:
            mix = np.where(ties, shares, 0.0)
        return mix / mix.sum() if mix.sum() > 0 else mix
    if mode == "blend":
        return weight * shares + (1.0 - weight) * shallow_mix
    raise ValueError(f"unknown combine mode: {mode}")


# --------------------------------------------------------------------------
# The player
# --------------------------------------------------------------------------
class DeepSearchPlayer(SearchPlayer):
    """A SearchPlayer that adds poke-engine's MCTS to its one-turn search (see the module
    docstring)."""

    def __init__(self, batcher, sims: SimPool, engines: EnginePool, config=None, **kwargs):
        super().__init__(batcher, sims, config, **kwargs)
        if self.config.combine not in COMBINES:
            raise ValueError(f"unknown combine mode: {self.config.combine}")
        self.engines = engines
        self.stats.deep_errors = Counter()

    def _request_extras(self) -> dict:
        return {"export": self.config.mcts_determinizations}

    def _engine_timeout(self) -> float:
        cfg = self.config
        rounds = -(-cfg.mcts_determinizations // max(1, cfg.mcts_threads))
        budget = rounds * (cfg.mcts_ms / 1000 if cfg.mcts_iterations <= 0 else 1.0)
        return 2.0 * budget + 5.0

    async def _search(self, battle, legal: np.ndarray, probs: np.ndarray) -> Optional[int]:
        t0 = time.perf_counter()
        turn = await self._depth_one(battle, legal, probs)
        if turn is None:
            return None
        self.stats.searched += 1
        try:
            chosen = await self._deep(turn)
        except Exception as exc:  # noqa: BLE001
            self._fell_back(str(exc) or type(exc).__name__)
            chosen = None
        if chosen is None:
            chosen = self._pick(turn)
        self.stats.seconds += time.perf_counter() - t0
        return chosen

    def _fell_back(self, reason: str) -> None:
        self.stats.deep_fallbacks += 1
        self.stats.deep_errors[reason[:60]] += 1
        if self.stats.deep_fallbacks <= 5:
            log.warning("deep search fell back: %s", reason[:300])

    async def _deep(self, turn: DepthOne) -> Optional[int]:
        """The deep search's choice (see the module docstring), None when it fails."""
        cfg = self.config
        states = turn.reply.get("states") or []
        if not states:
            self._fell_back("no state exported")
            return None
        request = {"states": states, "ours": turn.actions, "ms": cfg.mcts_ms, "iterations": cfg.mcts_iterations,
                   "seed": next(self._seed), "threads": cfg.mcts_threads, "tera_penalty": cfg.mcts_tera_penalty}
        reply = await self.engines.search(request, self._engine_timeout())
        results = reply.get("results") or []
        for result in results:
            if "error" in result:
                self.stats.deep_errors[result["error"][:60]] += 1
            else:
                self.stats.deep_iterations += result.get("iterations", 0)
                self.stats.deep_engine_seconds += result.get("ms", 0.0) / 1000
        deep, shares, searched = deep_scores(results, len(turn.candidates))
        if searched == 0 or not np.isfinite(deep).any():
            self._fell_back("no determinization searched")
            return None
        combined = combine(deep, turn.scores, cfg.combine, cfg.tie_margin, cfg.deep_weight)
        if not np.isfinite(combined).any():
            self._fell_back("no candidate scored")
            return None
        index = int(np.nanargmax(combined))
        if cfg.play_mix and not turn.uses_history:
            shallow_mix = np.mean([game.ours_mix for game in turn.games], axis=0)
            drawn = self._draw(deep_mix(deep, shares, shallow_mix, cfg.combine, cfg.tie_margin, cfg.deep_weight))
            if drawn is not None:
                index = drawn
        self.stats.deep_searched += 1
        self.stats.deep_changed += int(index != turn.best)
        return turn.candidates[index]
