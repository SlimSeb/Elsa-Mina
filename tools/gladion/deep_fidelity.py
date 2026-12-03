"""
Does poke-engine play a turn as Showdown does? The deep search's MCTS (deep_search.py) plays
poke-engine's mechanics from the states search_sim.js exports; this checks them on real positions.

    python deep_fidelity.py <folder of the bot's .log files> --battles 200 --out runs/deep-search/fidelity.jsonl

For a few decision points of each battle (the bot's saved logs, replayed into poke-env as
analyze_replays.py does), it picks a damaging move of our active and one of the opponent's
active in the determinization (no multi-hit, switching, charging or one-hit KO move), and plays
the pair from the same determinization:

- on Showdown (search_sim.js, `--samples` seeds): the samples without a crit, a miss or a
  switch, grouped by their other random events (status, boosts, flinches...: each sample's
  status, boost, cant and start lines); the most common group is the likeliest outcome, its
  damage rolls spread between 85% and 100%. HP fractions of both actives after the turn: ours
  exact, the opponent's in percent;
- on poke-engine (gladion-mcts's "turn"): every outcome, damage at the average roll.

The engine matches when one of its outcomes (of 1% or more) puts both actives within
`--tolerance` (0.015: the opponent's HP shows in percent) of Showdown's likeliest outcome's HP
range; an active mismatches when even the closest outcome misses its range by more. Each comparison is a line of --out,
with what was on the field; the summary prints the mismatch rate and the largest gaps.
"""

from __future__ import annotations

import argparse
import asyncio
import json
import logging
import random
import re
from pathlib import Path
from typing import Dict, List, Optional

from poke_env.concurrency import POKE_LOOP
from poke_env.data import GenData

from analyze_replays import ReplayPlayer, parse_log, read_lines
from deep_search import ENGINE_BINARY, EnginePool
from search import SimPool, position_of

MOVES = GenData.from_gen(9).moves
HP = re.compile(r"^(\d+)(?:/(\d+))?")


EVENTS = {"-status", "-boost", "-unboost", "cant", "-start", "-curestatus", "-fail", "-immune", "-activate",
          "-clearboost", "-sidestart", "-fieldstart", "-weather", "-enditem", "-item"}


def comparable(move_id: str) -> bool:
    """A damaging move whose turn both engines play as one outcome and a roll (or a few outcomes
    told apart by their events): no multi-hit, switching, charging or one-hit KO move."""
    data = MOVES.get(move_id)
    if not data or data.get("category") == "Status" or move_id in ("struggle", "recharge"):
        return False
    flags = data.get("flags") or {}
    return (not data.get("multihit") and not data.get("selfSwitch") and not data.get("forceSwitch")
            and not data.get("ohko") and "charge" not in flags)


class PositionRecorder(ReplayPlayer):
    """ReplayPlayer keeping position_of at each decision with an active Pokémon (and the moves
    its opponent revealed)."""

    def __init__(self, username: str):
        super().__init__(username, {})
        self.positions: List[dict] = []

    def choose_move(self, battle):
        me, them = battle.active_pokemon, battle.opponent_active_pokemon
        if not battle.force_switch and me is not None and them is not None and not me.fainted:
            try:
                self.positions.append({"turn": battle.turn, "position": position_of(battle),
                                       "theirs": [m.id for m in them.moves.values()]})
            except Exception:  # noqa: BLE001 - a position we can't describe is skipped
                pass
        return self.choose_default_move()


def positions_of(path: Path) -> List[dict]:
    lines = read_lines(path)
    info = parse_log(lines)
    if not info.our_name:
        return []
    player = PositionRecorder(info.our_name)
    asyncio.run_coroutine_threadsafe(player.replay(f"battle-{path.stem}", lines), POKE_LOOP).result()
    return player.positions


def signature(lines: List[str]) -> tuple:
    """A simulated turn's random events besides damage rolls (EVENTS lines, HP left out)."""
    return tuple("|".join(line.split("|")[1:4]) for line in lines
                 if len(line.split("|")) > 2 and line.split("|")[1] in EVENTS)


def final_fractions(lines: List[str], ours: str, theirs: str) -> Optional[Dict[str, float]]:
    """Both actives' HP fractions after a simulated turn (`ours` and `theirs` their idents,
    "p1a: Name"; None for one whose HP didn't change), None for a turn with a crit, a miss or a
    switch other than a fainted Pokémon's replacement."""
    hp: Dict[str, Optional[float]] = {ours: None, theirs: None}
    fainted = set()
    for line in lines:
        parts = line.split("|")
        if len(parts) < 3:
            continue
        if parts[1] in ("-crit", "-miss"):
            return None
        if parts[1] in ("switch", "drag", "replace"):
            if not any(ident[:2] == parts[2][:2] for ident in fainted):
                return None   # a switch mid-turn (Eject Button, Red Card...), not a fainted one's replacement
            continue
        if parts[1] in ("-damage", "-heal", "-sethp") and parts[2] in hp and len(parts) > 3:
            match = HP.match(parts[3])
            if match:
                current, total = int(match.group(1)), int(match.group(2) or 100)
                hp[parts[2]] = current / total if total else 0.0
        elif parts[1] == "faint" and parts[2] in hp:
            hp[parts[2]] = 0.0
            fainted.add(parts[2])
    return hp


async def compare(position: dict, sims: SimPool, engines: EnginePool, rng: random.Random, samples: int,
                  tolerance: float) -> Optional[dict]:
    pos = position["position"]
    us = pos["us"]
    them = "p2" if us == "p1" else "p1"
    me = next(m for m in pos["sides"][us]["pokemon"] if m["active"])
    ours_moves = [m["id"] for m in me["moves"] if comparable(m["id"]) and (m.get("pp") is None or m["pp"] > 0)]
    if not ours_moves:
        return None
    ours = rng.choice(ours_moves)
    action = {"kind": "move", "move": ours, "tera": False}
    reply = await sims.simulate({"position": pos, "ours": [action], "determinizations": 1, "samples": samples,
                                 "seed": rng.randrange(1 << 30), "export": 1})
    det, state = reply["determinizations"][0], reply["states"][0]
    theirs_moves = [label for label in det["theirs"] if comparable(label)]
    if not theirs_moves:
        return None
    theirs = rng.choice(theirs_moves)
    sides = state["sides"]
    my_mon = sides[us]["pokemon"][sides[us]["active"]]
    their_mon = sides[them]["pokemon"][sides[them]["active"]]
    idents = (f"{us}a: {my_mon['name']}", f"{them}a: {their_mon['name']}")
    start = {"ours": my_mon["hp"] / my_mon["maxhp"], "theirs": their_mon["hp"] / their_mon["maxhp"]}
    groups: Dict[tuple, Dict[str, List[float]]] = {}
    for leaf in det["leaves"][0][det["theirs"].index(theirs)]:
        if leaf is None:
            continue
        hp = final_fractions(leaf["lines"], *idents)
        if hp is None:
            continue
        group = groups.setdefault(signature(leaf["lines"]), {"ours": [], "theirs": [], "lines": leaf["lines"]})
        group["ours"].append(start["ours"] if hp[idents[0]] is None else hp[idents[0]])
        group["theirs"].append(start["theirs"] if hp[idents[1]] is None else hp[idents[1]])
    if not groups:
        return None
    events, showdown = max(groups.items(), key=lambda kv: len(kv[1]["ours"]))
    engine = await engines.search({"states": [state], "ours": [action], "turn": {"theirs": theirs}})
    played = engine["results"][0]
    out = {"turn": position["turn"], "ours": {"species": my_mon["species"], "move": ours, "ability": my_mon["ability"],
                                               "item": my_mon["item"]},
           "theirs": {"species": their_mon["species"], "move": theirs, "ability": their_mon["ability"],
                      "item": their_mon["item"]},
           "field": state["field"], "boosts": {side: sides[side]["boosts"] for side in (us, them)},
           "samples": len(showdown["ours"]), "events": list(events), "lines": showdown["lines"],
           "likeliest_share": len(showdown["ours"]) / sum(len(g["ours"]) for g in groups.values()),
           "status": {"ours": my_mon["status"], "theirs": their_mon["status"]},
           "volatiles": {side: sides[side]["volatiles"] for side in (us, them)}}
    if "error" in played:
        return {**out, "error": played["error"]}
    out["engine_outcomes"] = sorted(played["outcomes"], key=lambda outcome: -outcome["percentage"])[:4]
    ranges = {side: (min(showdown[side]), max(showdown[side])) for side in ("ours", "theirs")}
    maxhp = {"ours": my_mon["maxhp"], "theirs": their_mon["maxhp"]}
    active = {"ours": sides[us]["active"], "theirs": sides[them]["active"]}

    def gaps(outcome) -> Dict[str, float]:
        fractions = {side: outcome[side][active[side]] / maxhp[side] for side in ("ours", "theirs")}
        return {side: max(ranges[side][0] - fractions[side], fractions[side] - ranges[side][1], 0.0)
                for side in ("ours", "theirs")}

    # the engine outcome closest to Showdown's likeliest (both actives at once), among those it gives 1% or more
    candidates = [outcome for outcome in played["outcomes"] if outcome["percentage"] >= 1.0] or played["outcomes"]
    closest = min(candidates, key=lambda outcome: max(gaps(outcome).values()))
    closest_gaps = gaps(closest)
    out["engine_percentage"] = round(closest["percentage"], 1)
    for side in ("ours", "theirs"):
        out[side].update({"start": round(start[side], 4), "showdown": [round(v, 4) for v in ranges[side]],
                          "engine": round(closest[side][active[side]] / maxhp[side], 4),
                          "gap": round(closest_gaps[side], 4), "mismatch": closest_gaps[side] > tolerance})
    return out


async def run(args) -> List[dict]:
    rng = random.Random(args.seed)
    logs = sorted(Path(args.folder).glob("*.log"))
    rng.shuffle(logs)
    sims, engines = SimPool(args.showdown, args.workers), EnginePool(args.engine, args.workers)
    results = []
    try:
        for path in logs[:args.battles]:
            try:
                positions = await asyncio.get_running_loop().run_in_executor(None, positions_of, path)
            except Exception as exc:  # noqa: BLE001
                logging.warning("%s: %s", path.name, exc)
                continue
            for position in rng.sample(positions, min(args.per_battle, len(positions))):
                try:
                    compared = await compare(position, sims, engines, rng, args.samples, args.tolerance)
                except Exception as exc:  # noqa: BLE001
                    compared = {"turn": position["turn"], "error": f"{type(exc).__name__}: {exc}"[:200]}
                if compared is not None:
                    results.append({"battle": path.stem, **compared})
    finally:
        await sims.aclose()
        await engines.aclose()
    return results


def summarize(results: List[dict], tolerance: float) -> str:
    compared = [r for r in results if "error" not in r]
    errors = [r for r in results if "error" in r]
    lines = [f"{len(compared)} turns compared ({len(errors)} could not be), tolerance {tolerance}"]
    for side in ("ours", "theirs"):
        mismatches = [r for r in compared if r[side]["mismatch"]]
        lines.append(f"  {side}: {len(mismatches)} mismatches ({len(mismatches) / max(len(compared), 1):.1%})")
    both = [r for r in compared if r["ours"]["mismatch"] or r["theirs"]["mismatch"]]
    lines.append(f"  either active: {len(both)} ({len(both) / max(len(compared), 1):.1%})")
    worst = sorted(both, key=lambda r: -max(r["ours"]["gap"], r["theirs"]["gap"]))[:15]
    for r in worst:
        side = "ours" if r["ours"]["gap"] >= r["theirs"]["gap"] else "theirs"
        lines.append(f"  {r['battle']} t{r['turn']} {side} gap {r[side]['gap']:.3f}: "
                     f"{r['ours']['species']} {r['ours']['move']} vs {r['theirs']['species']} {r['theirs']['move']} "
                     f"(showdown {r[side]['showdown']}, engine {r[side]['engine']})")
    for error, count in sorted({e["error"]: sum(x["error"] == e["error"] for x in errors) for e in errors}.items(),
                               key=lambda kv: -kv[1])[:8]:
        lines.append(f"  could not compare ({count}): {error}")
    return "\n".join(lines)


def main() -> None:
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    p.add_argument("folder", help="the bot's saved battles (.log files)")
    p.add_argument("--battles", type=int, default=200)
    p.add_argument("--per-battle", type=int, default=3, help="decision points per battle")
    p.add_argument("--samples", type=int, default=24, help="Showdown seeds per turn")
    p.add_argument("--tolerance", type=float, default=0.015)
    p.add_argument("--workers", type=int, default=1)
    p.add_argument("--seed", type=int, default=0)
    p.add_argument("--showdown", default=str(Path(__file__).resolve().parent / "pokemon-showdown"))
    p.add_argument("--engine", default=str(ENGINE_BINARY))
    p.add_argument("--out", default=None, help="write each comparison to this JSON lines file")
    args = p.parse_args()
    logging.basicConfig(level=logging.WARNING)
    results = asyncio.run(run(args))
    if args.out:
        Path(args.out).parent.mkdir(parents=True, exist_ok=True)
        Path(args.out).write_text("".join(json.dumps(r) + "\n" for r in results))
    print(summarize(results, args.tolerance))


if __name__ == "__main__":
    main()
