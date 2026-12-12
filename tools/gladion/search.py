"""
Search at decision time: a one-turn lookahead on Showdown's simulator, scored by the
model's value head.

The model alone plays its first choice. With search, at a turn where it has two or more
legal actions:

 1. our candidates are the model's `top_k` most likely actions, whatever their
    probability (`min_prob` 0: a model sure of a bad move still gets alternatives);
 2. `search_sim.js` rebuilds the position in Showdown's simulator `determinizations`
    times, each with its own guess of the opponent's unknown sets, and plays one turn for
    each of our candidates against each of the opponent's actions (its usable moves, with
    and without tera, and switches to its revealed Pokémon), `samples` times each;
 3. each simulated turn is replayed into a copy of our poke-env battle, encoded, and
    scored like training scores it: the faint reward of the turn plus gamma x the model's
    value of the new state (+-1 when the battle ended);
 4. per determinization, the turn is a simultaneous zero-sum game: regret matching finds
    the opponent's equilibrium mix, blended with what it chose at its earlier turns in the
    same matchup (opponent_history: after n of them, n / (n + `history_pseudo_count`) of
    the predicted mix), and each of our candidates gets its expected score against that;
 5. with such history, the scores are averaged over determinizations and we play the best
    (its policy probability breaks near ties, `prior_weight` x log probability). Without,
    and with `play_mix`, we play from our own equilibrium mix of the game (that prior
    bonus added to each candidate's row, so that exact ties go to the model's choice),
    averaged over determinizations, candidates under `mix_floor` left out: a position that
    always got the same answer could be read by the opponent.

Forced switches, and turns with one legal action, use the model alone, as does any turn
whose search fails. `SearchPlayer` is a `ModelPlayer`: anything that plays a model can play
it with search (train.py eval / elo --search).

`depth` 2 looks one decision further where it matters most. Per determinization, the
opponent's `expand_replies` likeliest replies in its equilibrium mix (those weighing at
least `expand_min_weight`) are deepened against each of our candidates: from each of those
leaves, the next decision is played (a full turn, or the forced switches when a Pokémon
fainted), our `expand_top_k` likeliest actions there (the model's policy at the leaf, among
what Showdown allows) against each of the opponent's. The leaf then scores its turn's faint
reward plus gamma x the value of that second game (equilibrium mixes for both sides)
instead of the model's value; the turn's game is solved again with the deepened scores.
"""

from __future__ import annotations

import asyncio
from collections import Counter
import copy
import itertools
import json
import logging
import re
import time
from dataclasses import dataclass
from pathlib import Path
from typing import Dict, List, NamedTuple, Optional, Sequence, Tuple

import numpy as np
from poke_env.battle.move import Move
from poke_env.data import GenData, to_id_str

import encoder as E
from history import active_turns, is_chosen_move, lines_of
from players import FAINT_REWARD, ModelPlayer

log = logging.getLogger("gladion")
SIM_SCRIPT = Path(__file__).resolve().parent / "search_sim.js"
DURATIONS = {"reflect": 5, "lightscreen": 5, "auroraveil": 5, "tailwind": 4, "safeguard": 5,
             "mist": 5}
WEATHER_TURNS, TERRAIN_TURNS, PSEUDO_TURNS = 5, 5, 5
ENDLESS_WEATHERS = {"desolateland", "primordialsea", "deltastream"}
VOLATILES = {"SUBSTITUTE": "substitute", "LEECH_SEED": "leechseed", "CONFUSION": "confusion",
             "TAUNT": "taunt", "YAWN": "yawn", "FOCUS_ENERGY": "focusenergy", "SALT_CURE": "saltcure"}
TERRAINS = {"electricterrain", "grassyterrain", "mistyterrain", "psychicterrain"}
SPECIAL_MOVES = {"struggle", "recharge"}


@dataclass
class SearchConfig:
    top_k: int = 3               # our candidate actions, most likely first
    min_prob: float = 0.0        # ...that the policy gives at least this (the first one always)
    determinizations: int = 2    # guesses of the opponent's sets
    samples: int = 1             # simulated turns per pair of actions and determinization
    gamma: float = 0.995         # as in training
    faint_reward: float = FAINT_REWARD  # the faint reward the model was trained with
    prior_weight: float = 0.02   # x log(policy probability), added to each candidate's score
    iterations: int = 400        # regret matching iterations per game
    depth: int = 1               # 2: one more decision after the opponent's likeliest replies
    expand_top_k: int = 2        # depth 2: our candidates at that decision
    expand_replies: int = 2      # depth 2: the opponent's replies deepened per determinization...
    expand_min_weight: float = 0.1  # ...those weighing at least this in its equilibrium mix
    history_pseudo_count: float = 2.0  # the opponent's equilibrium weighs this many turns of its history
    play_mix: bool = True        # without history in the matchup, play from our equilibrium mix
    mix_floor: float = 0.1       # candidates weighing less in our mix are left out of it
    # The deep search (deep_search.py, engine "mcts"): poke-engine's MCTS on top of this search
    engine: str = "showdown"     # "mcts": DeepSearchPlayer
    mcts_ms: int = 500           # per determinization, on one core
    mcts_iterations: int = 0     # > 0: that many iterations per determinization instead of mcts_ms
    mcts_determinizations: int = 4   # guesses searched by MCTS (the first ones are this search's)
    mcts_threads: int = 1        # determinizations searched at once (production has one core)
    mcts_tera_penalty: float = 0.0   # evaluation points a side loses once it terastallized (poke-engine: 75)
    combine: str = "tiebreak"    # "tiebreak" or "blend" (deep_search.combine)
    deep_weight: float = 0.5     # blend: the deep score's weight
    tie_margin: float = 0.02     # tiebreak: candidates this close to the best deep score are tied


# --------------------------------------------------------------------------
# Position: what our side knows, for search_sim.js
# --------------------------------------------------------------------------
def _name(key: str) -> str:
    return key.split(": ", 1)[-1]


def _status(status) -> str:
    return "" if status is None else status.name.lower()


def _gender(mon) -> str:
    gender = getattr(mon, "gender", None)
    return {"MALE": "M", "FEMALE": "F"}.get(getattr(gender, "name", ""), "")


ENCORE_TURNS, DISABLE_TURNS = 3, 4


def move_locks(lines: Sequence[Sequence[str]]) -> Dict[str, List[dict]]:
    """MoveLocks.Read: the Encore and Disable on each side's active Pokémon ("p1" / "p2"),
    as search_sim.js writes them: {"id": "encore" / "disable", "move": the locked or
    disabled move, "turns": the ends of turn left}. Encore locks the Pokémon into its last
    move for 3 turns, the current one included, or 4 when it had already moved that turn;
    Disable names its move and lasts 4 turns, or 5 when the Pokémon had already moved that
    turn (Cursed Body's, on the attacker as it moves, 4). Both end with their |-end| line or
    when the Pokémon leaves the field. poke-env knows a Pokémon is encored, not into which
    move nor for how long."""
    sides = {side: {"last": None, "moved": False, "locks": {}} for side in ("p1", "p2")}
    for line in lines:
        if len(line) < 2:
            continue
        if line[1] == "turn":
            for state in sides.values():
                state["moved"] = False
                state["locks"] = {effect: (move, turns - 1) for effect, (move, turns) in state["locks"].items()
                                  if turns > 1}
            continue
        if len(line) < 3 or line[2][:2] not in sides:
            continue
        state, kind = sides[line[2][:2]], line[1]
        if kind in ("switch", "drag", "faint"):
            state["locks"], state["last"] = {}, None
        elif kind == "move":
            if is_chosen_move(line) or "[from]lockedmove" in line[4:]:
                state["last"] = to_id_str(line[3])
            state["moved"] = True
        elif kind == "cant":
            state["moved"] = True
        elif kind == "-start" and len(line) > 3:
            effect = to_id_str(line[3].replace("move: ", ""))
            if effect == "encore" and state["last"] is not None:
                state["locks"]["encore"] = (state["last"], ENCORE_TURNS + int(state["moved"]))
            elif effect == "disable" and len(line) > 4:
                from_ability = any(part.startswith("[from] ability:") for part in line[5:])
                state["locks"]["disable"] = (to_id_str(line[4]),
                                             DISABLE_TURNS + int(state["moved"] and not from_ability))
        elif kind == "-end" and len(line) > 3:
            state["locks"].pop(to_id_str(line[3].replace("move: ", "")), None)
    return {side: [{"id": effect, "move": move, "turns": turns}
                   for effect, (move, turns) in sorted(state["locks"].items())]
            for side, state in sides.items()}


WISH_TURNS = 2
WISH_OUTCOME_END = ("move", "switch", "drag", "replace", "turn", "cant", "upkeep")


def pending_wishes(lines: Sequence[Sequence[str]]) -> Dict[str, dict]:
    """PendingWishes.Read: the Wish waiting to heal on each side ("p1" / "p2", sides
    without one absent), as search_sim.js writes it: {"wisher": the name of its user,
    "turns": the ends of turn left before it heals (1 when it was used in an earlier turn,
    2 during the turn it was used in)}. Wish heals whoever is in its user's slot at the end
    of the next turn and fails while one is pending there: it starts with its |move| line
    (called by another move too) unless a |-fail| of the same side follows, which keeps the
    pending one, and each |upkeep| counts one of its ends of turn down."""
    wishes: Dict[str, dict] = {}
    starting: Optional[str] = None
    replaced: Optional[dict] = None
    for line in lines:
        if len(line) < 2:
            continue
        kind = line[1]
        if kind == "-fail" and starting is not None and len(line) > 2 and line[2][:2] == starting:
            if replaced is None:
                wishes.pop(starting, None)
            else:
                wishes[starting] = replaced
            starting = None
            continue
        if kind in WISH_OUTCOME_END:
            starting = None
        if kind == "upkeep":
            wishes = {side: {**wish, "turns": wish["turns"] - 1} for side, wish in wishes.items() if wish["turns"] > 1}
        elif kind == "move" and len(line) > 3 and to_id_str(line[3]) == "wish":
            side = line[2][:2]
            replaced = wishes.get(side)
            wishes[side] = {"wisher": _name(line[2]), "turns": WISH_TURNS}
            starting = side
    return wishes


def _volatiles(mon, locks: Sequence[dict] = ()) -> List[dict]:
    """The volatiles search_sim.js writes onto an active Pokémon: `locks` (its side's
    Encore and Disable, move_locks), then those poke-env tracks; "stall" counts its
    protect-like moves in a row, which make its next one likely to fail."""
    volatiles = [dict(lock) for lock in locks]
    volatiles += [{"id": VOLATILES[e.name]} for e in mon.effects if e.name in VOLATILES]
    if mon.protect_counter > 0:
        volatiles.append({"id": "stall", "count": mon.protect_counter})
    return volatiles


def _condition(text: str) -> Tuple[int, int, str]:
    """"245/300 par" -> (245, 300, "par"); "0 fnt" -> (0, 0, "fnt")."""
    hp, _, status = text.partition(" ")
    current, _, maximum = hp.partition("/")
    return int(current or 0), int(maximum or 0), status


_POWER_SUFFIXED_MOVES = ("return", "frustration", "hiddenpower")


def _sim_move_id(move: str) -> str:
    """A move of the request's team list as Showdown's dex knows it. The list writes Return and
    Frustration with their power ("return102") and Hidden Power with its type and power
    ("hiddenpowerfire60"), where the active moves say "return" and "hiddenpower". search_sim.js
    builds a gen 9 battle, which has no "return102" move: its PP came out null and gladion-mcts
    refused the whole request (SearchPositionBuilder.SimulatorMoveId in C#)."""
    return re.sub(r"\d+$", "", move) if Move.retrieve_id(move) in _POWER_SUFFIXED_MOVES else move


def _ours(battle, request: dict, locks: Sequence[dict] = ()) -> dict:
    side = request.get("side") or {}
    active_request = (request.get("active") or [{}])[0]
    active_pp = {Move.retrieve_id(m.get("id") or ""): m.get("pp") for m in active_request.get("moves", [])}
    enabled = [m.get("id") for m in active_request.get("moves", []) if not m.get("disabled")]
    pokemon = []
    for p in side.get("pokemon", []):
        mon = battle.team.get(p["ident"])
        details = p["details"].split(", ")
        level = next((int(d[1:]) for d in details if re.fullmatch(r"L\d+", d)), 100)
        gender = next((d for d in details if d in ("M", "F")), "")
        hp, maxhp, status = _condition(p.get("condition", "0 fnt"))
        moves = [{"id": _sim_move_id(m), "pp": active_pp.get(Move.retrieve_id(m)) if p.get("active") else None}
                 for m in p.get("moves", [])]
        entry = {
            "name": _name(p["ident"]), "species": details[0], "level": level, "gender": gender,
            "moves": moves, "item": p.get("item", ""), "ability": p.get("ability") or p.get("baseAbility"),
            "teraType": p.get("teraType"), "terastallized": p.get("terastallized") or None,
            "hp": hp, "maxhp": maxhp, "status": "" if status == "fnt" else status,
            "fainted": status == "fnt", "stats": p.get("stats"), "active": bool(p.get("active")),
        }
        if mon is not None and p.get("active"):
            entry["boosts"] = {k: v for k, v in mon.boosts.items() if v}
            entry["activeTurns"] = active_turns(mon)
            entry["volatiles"] = _volatiles(mon, locks)
            item = p.get("item", "")
            if item.startswith("choice") and len(enabled) == 1 and len(active_request.get("moves", [])) > 1:
                entry["volatiles"].append({"id": "choicelock", "move": enabled[0]})
        pokemon.append(entry)
    return {"pokemon": pokemon, "size": len(pokemon), "teraUsed": bool(battle.used_tera),
            "conditions": _conditions(battle.side_conditions, battle.turn)}


def _theirs(battle, locks: Sequence[dict] = ()) -> dict:
    pokemon = []
    for key, mon in battle.opponent_team.items():
        item = mon.item
        pokemon.append({
            "name": _name(key), "species": mon.species, "forme": mon.species, "level": mon.level,
            "gender": _gender(mon),
            "moves": [{"id": m.id, "pp": m.current_pp} for m in list(mon.moves.values())[:E.N_MOVES]
                      if m.id not in SPECIAL_MOVES],
            "ability": mon.ability,
            "item": None if item == GenData.UNKNOWN_ITEM else (item or ""),
            "teraType": mon.tera_type.name.lower() if mon.is_terastallized and mon.tera_type else None,
            "terastallized": mon.tera_type.name.capitalize() if mon.is_terastallized and mon.tera_type else None,
            "hpFraction": mon.current_hp_fraction, "status": "" if mon.fainted else _status(mon.status),
            "fainted": mon.fainted, "active": bool(mon.active),
            "boosts": {k: v for k, v in mon.boosts.items() if v} if mon.active else {},
            "activeTurns": active_turns(mon) if mon.active else 0,
            "volatiles": _volatiles(mon, locks) if mon.active else [],
        })
    role = "p2" if battle.player_role == "p1" else "p1"
    size = getattr(battle, "_team_size", {}).get(role, 6)
    return {"pokemon": pokemon, "size": max(size, len(pokemon)), "teraUsed": bool(battle.opponent_used_tera),
            "conditions": _conditions(battle.opponent_side_conditions, battle.turn)}


def _conditions(conditions: dict, turn: int) -> Dict[str, int]:
    out = {}
    for condition, value in conditions.items():
        cid = condition.name.lower().replace("_", "")
        if cid in ("spikes", "toxicspikes"):
            out[cid] = int(value)
        elif cid in DURATIONS:
            out[cid] = max(1, DURATIONS[cid] - (turn - int(value)))
        else:
            out[cid] = 1
    return out


def _field(battle) -> dict:
    out: dict = {"pseudo": {}}
    for weather, start in battle.weather.items():
        wid = weather.name.lower()
        out["weather"] = wid
        out["weatherTurns"] = 0 if wid in ENDLESS_WEATHERS else max(1, WEATHER_TURNS - (battle.turn - start))
    for fld, start in battle.fields.items():
        fid = fld.name.lower().replace("_", "")
        turns = max(1, (TERRAIN_TURNS if fid in TERRAINS else PSEUDO_TURNS) - (battle.turn - start))
        if fid in TERRAINS:
            out["terrain"], out["terrainTurns"] = fid, turns
        elif fid in ("trickroom", "gravity", "magicroom", "wonderroom"):
            out["pseudo"][fid] = turns
    return out


def position_of(battle) -> dict:
    """What our side knows of the battle, for search_sim.js."""
    us = battle.player_role
    them = "p2" if us == "p1" else "p1"
    lines = lines_of(battle)
    locks = move_locks(lines)
    sides = {us: _ours(battle, battle.last_request or {}, locks.get(us, [])),
             them: _theirs(battle, locks.get(them, []))}
    for side, wish in pending_wishes(lines).items():
        if side in sides:
            sides[side]["wish"] = wish
    return {"us": us, "turn": battle.turn, "field": _field(battle), "sides": sides}


def sim_action(action: int, battle) -> Optional[dict]:
    """A compact action as search_sim.js plays it: a switch by name, a move by id."""
    if action < 6:
        team = list(battle.team)
        return {"kind": "switch", "name": _name(team[action])} if action < len(team) else None
    moves = E.move_options(battle)
    j = (action - 6) % E.N_MOVES
    if j >= len(moves) or moves[j].id in SPECIAL_MOVES:
        return None
    return {"kind": "move", "move": moves[j].id, "tera": action >= 10}


def leaf_candidates(leaf, choices: dict, probs: np.ndarray, top_k: int) -> Optional[List[dict]]:
    """Our candidates at the decision after a simulated turn: the `top_k` likeliest actions
    of the model's policy at the leaf among what Showdown allows there (`choices`, from
    search_sim.js); [] when we only wait for the opponent's forced switch, None when none of
    the model's actions is allowed."""
    if choices.get("wait"):
        return []
    moves, switches = set(choices.get("moves") or []), set(choices.get("switches") or [])
    out: List[dict] = []
    for action in np.argsort(-probs, kind="stable"):
        act = sim_action(int(action), leaf)
        if act is None or act in out:
            continue
        if act["kind"] == "switch":
            allowed = act["name"] in switches
        else:
            allowed = act["move"] in moves and (not act["tera"] or bool(choices.get("tera")))
        if allowed:
            out.append(act)
            if len(out) == top_k:
                break
    return out or None


# --------------------------------------------------------------------------
# The simulator processes
# --------------------------------------------------------------------------
class SimPool:
    """`workers` Node processes running search_sim.js, created on the loop that first uses
    them (poke-env's)."""

    def __init__(self, showdown_cwd: str | Path, workers: int = 2):
        self.showdown = str(Path(showdown_cwd).expanduser().resolve())
        self.workers = workers
        self._idle: Optional[asyncio.Queue] = None
        self._procs: List[asyncio.subprocess.Process] = []
        self._ids = itertools.count(1)

    async def _start(self) -> None:
        self._idle = asyncio.Queue()
        for _ in range(self.workers):
            proc = await asyncio.create_subprocess_exec(
                "node", str(SIM_SCRIPT), self.showdown, stdin=asyncio.subprocess.PIPE,
                stdout=asyncio.subprocess.PIPE, limit=1 << 28)
            self._procs.append(proc)
            self._idle.put_nowait(proc)

    async def simulate(self, request: dict) -> dict:
        if self._idle is None:
            await self._start()
        proc = await self._idle.get()
        try:
            request = {**request, "id": next(self._ids)}
            proc.stdin.write((json.dumps(request) + "\n").encode())
            await proc.stdin.drain()
            reply = json.loads(await proc.stdout.readline())
        finally:
            self._idle.put_nowait(proc)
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
# Scoring
# --------------------------------------------------------------------------
def leaf_battle(battle, lines: Sequence[str]):
    """Our battle after the simulated turn: a copy with its lines applied (one poke-env
    can't parse is skipped, as the live player does)."""
    leaf = copy.deepcopy(battle)
    for line in lines:
        try:
            leaf.parse_message(line.split("|"))
        except Exception:  # noqa: BLE001
            pass
    me = leaf.active_pokemon
    leaf._force_switch = bool(me is not None and me.fainted)
    leaf._trapped = False
    if leaf.used_tera:
        leaf._can_tera = False
    return leaf


def solve_zero_sum(payoff: np.ndarray, iterations: int = 400) -> Tuple[np.ndarray, np.ndarray]:
    """Equilibrium mixes (ours, theirs) of a zero-sum game where we maximize `payoff`
    [ours x theirs], by regret matching+ (the averages of the iterates)."""
    rows, cols = payoff.shape
    regret_r, regret_c = np.zeros(rows), np.zeros(cols)
    sum_r, sum_c = np.zeros(rows), np.zeros(cols)
    for t in range(1, iterations + 1):
        x = regret_r / regret_r.sum() if regret_r.sum() > 0 else np.full(rows, 1 / rows)
        y = regret_c / regret_c.sum() if regret_c.sum() > 0 else np.full(cols, 1 / cols)
        sum_r += t * x
        sum_c += t * y
        row_values = payoff @ y
        col_values = -(x @ payoff)
        regret_r = np.maximum(regret_r + row_values - x @ row_values, 0)
        regret_c = np.maximum(regret_c + col_values - y @ col_values, 0)
    return sum_r / sum_r.sum(), sum_c / sum_c.sum()


TERA_SUFFIX = "+tera"


def opponent_history(lines: Sequence[Sequence[str]], ours: Optional[str]) -> Dict[str, int]:
    """OpponentHistory.InCurrentMatchup: how many times the opponent chose each action at
    its earlier turns that began with the same two Pokémon facing each other as the last
    one, labeled like search_sim.js labels its actions (a move by id, "+tera" when it
    terastallized that turn; a switch by the name of the Pokémon it brought in). A switch
    is a choice when it comes before any |move|, |cant| or |faint| of the turn; a move is
    its first |move| of the turn unless locked into or called ("[from]"), and then, like a
    |cant| or its Pokémon fainting first, the turn tells nothing."""
    if ours is None:
        return {}
    theirs = "p2" if ours == "p1" else "p1"
    active: Dict[str, Optional[str]] = {ours: None, theirs: None}
    choices: Dict[Tuple[Optional[str], Optional[str]], Dict[str, int]] = {}
    matchup: Tuple[Optional[str], Optional[str]] = (None, None)
    is_open = resolved = tera = False
    for line in lines:
        if len(line) < 2:
            continue
        kind = line[1]
        if kind == "turn":
            matchup = (active[ours], active[theirs])
            is_open = None not in matchup
            resolved = tera = False
            continue
        if len(line) < 3:
            continue
        side, _, name = line[2].partition(":")
        side, name = side[:2], name.strip()
        if kind == "-terastallize" and side == theirs:
            tera = True
        elif kind in ("switch", "drag", "replace"):
            if is_open and not resolved and kind == "switch" and side == theirs:
                counts = choices.setdefault(matchup, {})
                counts[name] = counts.get(name, 0) + 1
                is_open = False
            if side in active:
                active[side] = name
        elif kind in ("move", "cant", "faint"):
            if is_open and side == theirs:
                if is_chosen_move(line):
                    label = to_id_str(line[3]) + (TERA_SUFFIX if tera else "")
                    counts = choices.setdefault(matchup, {})
                    counts[label] = counts.get(label, 0) + 1
                is_open = False
            resolved = True
    return dict(choices.get((active[ours], active[theirs]), {}))


def predicted_mix(equilibrium: np.ndarray, labels: Sequence[str], history: Dict[str, int],
                  pseudo_count: float) -> Tuple[np.ndarray, bool]:
    """GladionTurnSearch.Predict: the opponent's equilibrium mix over the game's columns
    (`labels`), blended with how often it chose each of them before in this matchup (a
    "+tera" choice counts for the plain move once it can't terastallize); whether any of
    its history counted."""
    labels = list(labels)
    counts = np.zeros(len(labels))
    for label, n in history.items():
        if label not in labels and label.endswith(TERA_SUFFIX):
            label = label[:-len(TERA_SUFFIX)]
        if label in labels:
            counts[labels.index(label)] += n
    seen = counts.sum()
    weight = seen / (seen + pseudo_count) if seen > 0 else 0.0
    if weight <= 0:
        return equilibrium, False
    return (1 - weight) * equilibrium + weight * counts / seen, True


class Game(NamedTuple):
    """One determinization's game: its rows and columns, the opponent's predicted mix over
    those columns, each candidate's expected score against it (NaN without a turn), our
    equilibrium mix (0 without a turn; computed with play_mix, when the prediction is the
    equilibrium alone), whether the prediction used the opponent's history."""
    d: int
    rows: np.ndarray
    cols: np.ndarray
    theirs_mix: np.ndarray
    q: np.ndarray
    ours_mix: np.ndarray
    uses_history: bool


class Scored(NamedTuple):
    """A simulated leaf's score: +-1 when it ended the battle, else `reward` (its faint
    reward) plus gamma x the model's value of `battle` (its poke-env copy); `probs` the
    model's policy there, over every action when it was asked for unmasked."""
    score: float
    reward: float
    battle: object
    probs: Optional[np.ndarray]


class DepthOne(NamedTuple):
    """The one-turn search of a decision, before choosing: our candidates (actions) and their
    compact form for the simulators, the request sent to search_sim.js and its reply, the games
    of the determinizations, each candidate's prior bonus and its score (the games' mean
    expected score plus the bonus, NaN without one), and whether a game used the opponent's
    history."""
    candidates: List[int]
    actions: List[dict]
    request: dict
    reply: dict
    games: List["Game"]
    bonus: np.ndarray
    scores: np.ndarray
    uses_history: bool

    @property
    def best(self) -> Optional[int]:
        """The index of the best scored candidate, None when none has a score."""
        return int(np.nanargmax(self.scores)) if np.isfinite(self.scores).any() else None


@dataclass
class SearchStats:
    searched: int = 0
    changed: int = 0
    failed: int = 0
    seconds: float = 0.0
    leaves: int = 0
    expanded: int = 0
    deep_searched: int = 0       # decisions the deep search chose
    deep_changed: int = 0        # ...where it played another candidate than the one-turn search's best
    deep_fallbacks: int = 0      # decisions it failed, played as the one-turn search would
    deep_iterations: int = 0     # MCTS iterations, over every determinization
    deep_engine_seconds: float = 0.0  # MCTS time on one core (the sum of the determinizations')
    deep_errors: Optional[Counter] = None   # why determinizations or decisions failed

    def describe(self) -> str:
        n = max(self.searched, 1)
        deeper = f", {self.expanded / n:.1f} leaves deepened" if self.expanded else ""
        text = (f"searched {self.searched} decisions ({self.changed} changed, {self.failed} failed), "
                f"{self.leaves / n:.0f} leaves{deeper} and {self.seconds / n:.2f}s each")
        if self.deep_searched or self.deep_fallbacks:
            d = max(self.deep_searched, 1)
            text += (f"; deep: {self.deep_searched} decisions ({self.deep_changed} changed the one-turn "
                     f"choice, {self.deep_fallbacks} fell back), {self.deep_iterations / d:,.0f} iterations "
                     f"and {self.deep_engine_seconds / d:.2f}s of engine time each")
            if self.deep_errors:
                text += " [" + ", ".join(f"{error}: {count}" for error, count in self.deep_errors.most_common(5)) + "]"
        return text


class SearchPlayer(ModelPlayer):
    """A ModelPlayer that searches one turn ahead before playing (see the module docstring)."""

    def __init__(self, batcher, sims: SimPool, config: Optional[SearchConfig] = None, **kwargs):
        super().__init__(batcher, **kwargs)
        self.sims = sims
        self.config = config or SearchConfig()
        self.stats = SearchStats()
        self._seed = itertools.count(int(time.time()) % 100000)
        self.rng = np.random.default_rng()

    async def _choose(self, battle):
        obs = self.batcher.encoder.encode(battle)
        legal = np.flatnonzero(obs["mask"])
        if len(legal) < 2 or battle.force_switch or battle.active_pokemon is None:
            return await super()._choose(battle)
        action, _, _, probs = await self.batcher.act(obs, True)
        try:
            chosen = await self._search(battle, legal, probs)
        except Exception as exc:  # noqa: BLE001
            self.stats.failed += 1
            if self.stats.failed <= 5:
                log.warning("search failed in %s: %s", battle.battle_tag, str(exc)[:300])
            chosen = None
        if chosen is None:
            chosen = action
        self.stats.changed += int(chosen != action)
        return E.action_to_order(chosen, battle)

    async def _search(self, battle, legal: np.ndarray, probs: np.ndarray) -> Optional[int]:
        t0 = time.perf_counter()
        turn = await self._depth_one(battle, legal, probs)
        if turn is None:
            return None
        self.stats.searched += 1
        self.stats.seconds += time.perf_counter() - t0
        return self._pick(turn)

    def _request_extras(self) -> dict:
        """What else the one-turn search's request asks search_sim.js for (DeepSearchPlayer: the
        determinizations' states)."""
        return {}

    async def _depth_one(self, battle, legal: np.ndarray, probs: np.ndarray) -> Optional[DepthOne]:
        """The one-turn search of the decision (see DepthOne), None when it has fewer than two
        candidates or no game."""
        cfg = self.config
        ranked = sorted(legal, key=lambda a: -probs[a])
        candidates = [int(a) for a in ranked[:cfg.top_k] if probs[a] >= cfg.min_prob or a == ranked[0]]
        actions = [sim_action(a, battle) for a in candidates]
        keep = [i for i, act in enumerate(actions) if act is not None]
        if len(keep) < 2:
            return None
        candidates = [candidates[i] for i in keep]
        actions = [actions[i] for i in keep]
        request = {"position": position_of(battle), "ours": actions, "determinizations": cfg.determinizations,
                   "samples": cfg.samples, "seed": next(self._seed), **self._request_extras()}
        reply = await self.sims.simulate(request)
        dets = reply["determinizations"]
        keys = [(d, a, b, s) for d, det in enumerate(dets) for a, row in enumerate(det["leaves"])
                for b, samples in enumerate(row) for s, leaf in enumerate(samples) if leaf is not None]
        leaves = [dets[d]["leaves"][a][b][s] for d, a, b, s in keys]
        scored = dict(zip(keys, await self._score([(battle, leaf) for leaf in leaves], unmasked=cfg.depth >= 2)))
        totals = {key: leaf_score.score for key, leaf_score in scored.items()}
        self.stats.leaves += len(leaves)
        history = opponent_history(lines_of(battle), battle.player_role)
        bonus = cfg.prior_weight * np.log(np.maximum(probs[candidates], 1e-6))
        if cfg.depth >= 2:
            await self._deepen(request, dets, scored, totals, len(candidates), history, bonus)
        games = self._games(dets, totals, len(candidates), history, bonus)
        if not games:
            return None
        stacked = np.vstack([game.q for game in games])
        valid = ~np.isnan(stacked).all(axis=0)
        scores = np.full(len(candidates), np.nan)
        scores[valid] = np.nanmean(stacked[:, valid], axis=0)
        scores += bonus
        return DepthOne(candidates, actions, request, reply, games, bonus, scores,
                        any(game.uses_history for game in games))

    def _pick(self, turn: DepthOne) -> Optional[int]:
        """The one-turn search's choice: drawn from our equilibrium mix without history in the
        matchup (play_mix), else the best scored candidate."""
        if self.config.play_mix and not turn.uses_history:
            drawn = self._draw(np.mean([game.ours_mix for game in turn.games], axis=0))
            if drawn is not None:
                return turn.candidates[drawn]
        best = turn.best
        return None if best is None else turn.candidates[best]

    def _draw(self, mix: np.ndarray) -> Optional[int]:
        """A candidate drawn from `mix`, those under mix_floor left out; None when none is left."""
        kept = np.flatnonzero(mix >= self.config.mix_floor)
        if len(kept) == 0:
            return None
        draw = self.rng.random() * mix[kept].sum()
        for a in kept:
            draw -= mix[a]
            if draw < 0:
                return int(a)
        return int(kept[-1])

    async def _score(self, pairs: Sequence[Tuple[object, dict]], unmasked: bool = False) -> List[Scored]:
        """Each (parent battle, simulated leaf after it) scored like training scores a turn
        (see Scored), the model's values in one batch. The leaf's mask is the last request's,
        stale after a simulated turn: `unmasked` asks the model's policy over every action."""
        cfg = self.config
        battles = [leaf_battle(parent, leaf["lines"]) if leaf["winner"] is None else None
                   for parent, leaf in pairs]
        observations = []
        for leaf_battle_ in battles:
            if leaf_battle_ is not None:
                obs = self.batcher.encoder.encode(leaf_battle_)
                if unmasked:
                    obs["mask"] = np.ones_like(obs["mask"])
                observations.append(obs)
        evaluated = iter(await asyncio.gather(*[self.batcher.act(o, True) for o in observations]))
        out = []
        for (parent, leaf), leaf_battle_ in zip(pairs, battles):
            if leaf["winner"] is not None:
                us = parent.player_role
                score = 0.0 if leaf["winner"] == "tie" else (1.0 if leaf["winner"] == us else -1.0)
                out.append(Scored(score, score, None, None))
                continue
            _, _, value, leaf_probs = next(evaluated)
            mine0, theirs0 = E.fainted_counts(parent)
            mine, theirs = E.fainted_counts(leaf_battle_)
            reward = cfg.faint_reward * ((theirs - theirs0) - (mine - mine0))
            out.append(Scored(reward + cfg.gamma * value, reward, leaf_battle_, leaf_probs))
        return out

    def _games(self, dets: List[dict], totals: Dict[Tuple[int, int, int, int], float], n_candidates: int,
               history: Dict[str, int], bonus: np.ndarray) -> List[Game]:
        """The game of each determinization that has one (see Game); `bonus` is each
        candidate's prior bonus, added to its row for our mix."""
        cfg = self.config
        out = []
        for d, det in enumerate(dets):
            n_theirs = len(det["theirs"])
            if n_theirs == 0:
                continue
            sums, counts = np.zeros((n_candidates, n_theirs)), np.zeros((n_candidates, n_theirs))
            for (dd, a, b, _), score in totals.items():
                if dd == d:
                    sums[a, b] += score
                    counts[a, b] += 1
            payoff = np.where(counts > 0, sums / np.maximum(counts, 1), np.nan)
            game, rows, cols = _playable(payoff)
            if game is None:
                continue
            _, equilibrium = solve_zero_sum(game, cfg.iterations)
            theirs_mix, uses_history = predicted_mix(equilibrium, [det["theirs"][c] for c in cols], history,
                                                     cfg.history_pseudo_count)
            q = np.full(n_candidates, np.nan)
            q[rows] = game @ theirs_mix
            ours_mix = np.zeros(n_candidates)
            if cfg.play_mix and not uses_history:
                ours_mix[rows], _ = solve_zero_sum(game + bonus[rows][:, None], cfg.iterations)
            out.append(Game(d, rows, cols, theirs_mix, q, ours_mix, uses_history))
        return out

    async def _deepen(self, request: dict, dets: List[dict], scored: Dict[tuple, Scored],
                      totals: Dict[tuple, float], n_candidates: int, history: Dict[str, int],
                      bonus: np.ndarray) -> None:
        """Depth 2 (see the module docstring): replaces the scores of the leaves after the
        opponent's likeliest replies with their turn's reward plus gamma x the value of the
        next decision."""
        cfg = self.config
        items, parents = [], []
        for d, rows, cols, theirs_mix, *_ in self._games(dets, totals, n_candidates, history, bonus):
            order = np.argsort(-theirs_mix, kind="stable")[:cfg.expand_replies]
            replies = [int(cols[j]) for j in order if theirs_mix[j] >= cfg.expand_min_weight]
            for a in (int(row) for row in rows):
                for b in replies:
                    for s, leaf in enumerate(dets[d]["leaves"][a][b]):
                        parent = scored.get((d, a, b, s))
                        if parent is None or parent.battle is None or not leaf.get("choices"):
                            continue
                        ours = leaf_candidates(parent.battle, leaf["choices"], parent.probs, cfg.expand_top_k)
                        if ours is None:
                            continue
                        items.append({"d": d, "a": a, "b": b, "s": s, "ours": ours})
                        parents.append(((d, a, b, s), leaf, parent))
        if not items:
            return
        reply = await self.sims.simulate({**request, "expand": items})
        expansions = [(key, parent, expansion) for (key, leaf, parent), expansion
                      in zip(parents, reply["expansions"])
                      if expansion is not None and expansion["first"] == leaf["lines"]]
        where, pairs = [], []
        for e, (_, parent, expansion) in enumerate(expansions):
            for r, row in enumerate(expansion["leaves"]):
                for c, samples in enumerate(row):
                    for leaf in samples:
                        if leaf is not None:
                            where.append((e, r, c))
                            pairs.append((parent.battle, leaf))
        values: Dict[Tuple[int, int, int], List[float]] = {}
        for (e, r, c), leaf_score in zip(where, await self._score(pairs)):
            values.setdefault((e, r, c), []).append(leaf_score.score)
        self.stats.leaves += len(pairs)
        for e, (key, parent, expansion) in enumerate(expansions):
            payoff = np.full((len(expansion["leaves"]), len(expansion["theirs"])), np.nan)
            for (ee, r, c), scores in values.items():
                if ee == e:
                    payoff[r, c] = float(np.mean(scores))
            game, _, _ = _playable(payoff)
            if game is None:
                continue
            ours_mix, theirs_mix = solve_zero_sum(game, cfg.iterations)
            totals[key] = parent.reward + cfg.gamma * float(ours_mix @ game @ theirs_mix)
            self.stats.expanded += 1


def _playable(payoff: np.ndarray):
    """The game left once rows without any score, then columns missing one, are dropped:
    (game, its rows, its columns), or (None, None, None)."""
    rows = np.flatnonzero(~np.isnan(payoff).all(axis=1))
    if len(rows) == 0:
        return None, None, None
    cols = np.flatnonzero(~np.isnan(payoff[rows]).any(axis=0))
    if len(cols) == 0:
        return None, None, None
    return payoff[np.ix_(rows, cols)], rows, cols
