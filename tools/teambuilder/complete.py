"""
Whole teams for every battle: what a player's battles revealed, the rest filled in.

    python complete.py --ckpt runs/base-full/best.pt                       # every replay
    python complete.py --ckpt runs/base-full/best.pt --since 2026-11-01    # the recent ones only

tools/gladion/human_data.py --teams reads the result to learn from battles without an input log: a model
sees its own team in full, and a public log shows about 10 of its 24 moves.

1. Read (`EvidenceReader`): what extract.py reads, and what the log implies about items. Stealth Rock that
   does no damage means Heavy-Duty Boots; two different moves in one stay, no Choice item; no recoil, no
   Life Orb... Each rule was checked on random battles, where the real items are known (README.md).
2. Merge: a player's battles with the same six Pokemon are one team as long as they agree
   (extract.merge_versions). Its player knew all of it in each of them, so nothing leaks from a later battle.
3. Fill (generate.py): the model draws the missing items, moves and Tera types, with the usage of the month
   before; abilities, EVs and natures come from the closest Smogon analysis set, or from usage.

data/<format>/complete.jsonl, one line per team, oldest first:
    {"battles": [["gen9ou-123", "p1"], ...], "first": <time>, "rating": ..., "team": [six sets]}
A set: species, item, ability, tera, moves, nature, evs, ivs, and `guessed`: what no battle showed, among
"item", "ability", "tera" and its move ids. EVs and natures are always guessed. Moves are shuffled, so that
their order does not tell which ones were really seen.
"""

from __future__ import annotations

import argparse
import json
import multiprocessing
import random
import time
from collections import Counter, defaultdict
from concurrent.futures import ProcessPoolExecutor
from datetime import date, datetime, timezone
from pathlib import Path
from typing import Dict, Iterator, List, Optional, Sequence, Set, Tuple

import numpy as np

from baseline import TeamBuilder
from extract import FROM, LogReader, Slot, merge_versions, read_replay, too_many_moves
from evaluate import previous_month, without_bans
from showdown import DATA, DEFAULT_FORMAT, GLADION, Dex, load_dex, to_id
from splits import month_of
from tokens import ABILITY, FIELDS, ITEM, TERA, Legality

CHOICE_ITEMS = {"choiceband", "choicescarf", "choicespecs"}
BOOTS = "heavydutyboots"
HAZARDS = {"stealthrock", "spikes"}
# Announced by whoever comes in with them. Weather and terrain abilities are not: they say nothing when it is already up
ANNOUNCED = {"intimidate", "pressure", "moldbreaker", "teravolt", "turboblaze", "unnerve", "airlock", "cloudnine",
             "neutralizinggas", "download", "swordofruin", "beadsofruin", "tabletsofruin", "vesselofruin"}
REGENERATED = 25        # % of HP a Pokemon must have won back on the bench: Regenerator gives 33
FILES_PER_TASK = 500


def percent(condition: str) -> int:
    """HP as the log shows it: "94/100 brn", "0 fnt", and "94/100g" (the bar's colour) at the end of April 2026."""
    health = condition.split(" ")[0].rstrip("gyr")
    shown, _, out_of = health.partition("/")
    return round(100 * int(shown) / int(out_of or 100)) if shown.isdigit() else 0


class EvidenceReader(LogReader):
    """LogReader, plus what the log implies: `implied` items, and the items `refused`, by slot. A rule only
    speaks of the item a Pokemon was brought with, so it stops once that one is lost or swapped."""

    def __init__(self, dex: Dex) -> None:
        super().__init__(dex)
        self.refused: Dict[int, Set[str]] = defaultdict(set)     # id(slot) -> items
        self.implied: Dict[int, str] = {}
        self.hp: Dict[str, int] = {}
        self.left_with: Dict[int, int] = {}                      # id(slot) -> HP when it left the field
        self.rocks: Dict[str, bool] = {"p1": False, "p2": False}
        self.weather = self.terrain = False
        self.heal_blocked: Set[str] = set()
        self.arrivals: Dict[str, Set[str]] = {}                  # side -> the hazards that touched who came in
        self.used: Dict[str, Set[str]] = {"p1": set(), "p2": set()}
        self.attacker: Optional[str] = None                      # who may owe a Life Orb its recoil
        self.attack_hit = False
        self.sated: Set[str] = set()                             # full, or fed by Leftovers, since the last pause

    # ---- helpers
    def _slot(self, side: str) -> Optional[Slot]:
        """The active Pokemon of `side`, while it still has the item it was brought with."""
        stint = self.stints.get(side)
        return None if stint is None or stint.item_changed or stint.slot.item_changed else stint.slot

    def _refuse(self, side: str, *items: str) -> None:
        slot = self._slot(side)
        if slot is not None:
            self.refused[id(slot)].update(items)

    def _can_have(self, slot: Slot, *abilities: str) -> bool:
        return any(self.dex.can_have(slot.species, ability) for ability in abilities)

    def _pause(self) -> None:
        """The end of an action: what had to show by now did, or never will."""
        for side, hazards in self.arrivals.items():
            stint, slot = self.stints.get(side), self._slot(side)
            if slot is None:
                continue
            if stint.item != "airballoon":
                self._refuse(side, "airballoon")
            if stint.item != "boosterenergy" and not self.weather and not self.terrain:
                self._refuse(side, "boosterenergy")
            if hazards:
                self._refuse(side, BOOTS)
            elif self.rocks[side] and self.hp.get(side, 0) > 0 and not self._can_have(slot, "magicguard"):
                self.implied[id(slot)] = BOOTS
        self.arrivals = {}
        if self.attacker and self.attack_hit and self.hp.get(self.attacker, 0) > 0:
            slot = self._slot(self.attacker)
            if slot is not None and not self._can_have(slot, "sheerforce", "magicguard"):
                self._refuse(self.attacker, "lifeorb")
        self.attacker, self.attack_hit = None, False

    # ---- the log
    def _on_(self, parts: List[str]) -> None:
        self._pause()
        self.sated = {side for side, hp in self.hp.items() if hp >= 100}

    def _on_turn(self, parts: List[str]) -> None:
        super()._on_turn(parts)
        self._pause()

    def _on_cant(self, parts: List[str]) -> None:
        self._pause()

    def _on_upkeep(self, parts: List[str]) -> None:
        self._pause()
        for side, hp in self.hp.items():
            if 0 < hp < 100 and side not in self.sated and side not in self.heal_blocked:
                self._refuse(side, "leftovers", "blacksludge")

    def _on_switch(self, parts: List[str]) -> None:
        side = parts[2][:2]
        if self.attacker != side:
            self.attacker = None            # dragged out by this attack: its recoil comes later
        leaving = self.stints.get(side)
        if leaving is not None:
            self.left_with[id(leaving.slot)] = self.hp.get(side, 0)
        super()._on_switch(parts)
        self.hp[side] = percent(parts[4])
        self.used[side] = set()
        self.heal_blocked.discard(side)
        self.arrivals[side] = set()
        stint = self.stints.get(side)
        if stint is not None and 0 < self.left_with.get(id(stint.slot), 0) <= self.hp[side] - REGENERATED \
                and self._can_have(stint.slot, "regenerator"):
            stint.abilities.append("regenerator")

    _on_drag = _on_switch

    def _on_move(self, parts: List[str]) -> None:
        self._pause()
        super()._on_move(parts)
        side, move = parts[2][:2], to_id(parts[3])
        entry = self.dex.moves.get(move)
        if entry is None:
            return
        if entry["category"] != "Status":
            self.attacker = side
        called = FROM.search("|".join(parts[4:]))
        if called is None and move != "struggle":
            self.used[side].add(move)
            if len(self.used[side]) > 1:
                self._refuse(side, *CHOICE_ITEMS)

    def _on__damage(self, parts: List[str]) -> None:
        side, hp = parts[2][:2], percent(parts[3])
        cause = FROM.search("|".join(parts[4:]))
        if cause is None:
            if self.attacker and self.attacker != side:
                self.attack_hit = True
            if hp == 0 and self.hp.get(side) == 100:
                self._refuse(side, "focussash")
        elif to_id(cause[2]) in HAZARDS and side in self.arrivals:
            self.arrivals[side].add(to_id(cause[2]))
        elif to_id(cause[2]) == "lifeorb":
            self.attacker = None
        self.hp[side] = hp

    def _on__heal(self, parts: List[str]) -> None:
        if parts[2][2:3] == ":":            # on the bench: Revival Blessing
            return
        side = parts[2][:2]
        self.hp[side] = percent(parts[3])
        if self.hp[side] >= 100 or "Leftovers" in parts[-1] or "Black Sludge" in parts[-1]:
            self.sated.add(side)

    def _on__sethp(self, parts: List[str]) -> None:
        self.hp[parts[2][:2]] = percent(parts[3])

    def _on__activate(self, parts: List[str]) -> None:
        super()._on__activate(parts)
        if len(parts) > 3 and parts[3] == "move: Sticky Web" and parts[2][:2] in self.arrivals:
            self.arrivals[parts[2][:2]].add("stickyweb")

    def _on__start(self, parts: List[str]) -> None:
        if len(parts) > 3 and to_id(parts[3]).endswith("healblock"):
            self.heal_blocked.add(parts[2][:2])

    def _on__end(self, parts: List[str]) -> None:
        if len(parts) > 3 and to_id(parts[3]).endswith("healblock"):
            self.heal_blocked.discard(parts[2][:2])
            self.sated.add(parts[2][:2])        # it ends after Leftovers' turn to heal

    def _on__weather(self, parts: List[str]) -> None:
        self.weather = parts[2] != "none"

    def _on__fieldstart(self, parts: List[str]) -> None:
        self.terrain |= "Terrain" in parts[2]

    def _on__fieldend(self, parts: List[str]) -> None:
        self.terrain &= "Terrain" not in parts[2]

    def _on__sidestart(self, parts: List[str]) -> None:
        if to_id(parts[3]).endswith("stealthrock"):
            self.rocks[parts[2][:2]] = True

    def _on__sideend(self, parts: List[str]) -> None:
        if to_id(parts[3]).endswith("stealthrock"):
            self.rocks[parts[2][:2]] = False

    def _on__swapsideconditions(self, parts: List[str]) -> None:
        self.rocks = {"p1": self.rocks["p2"], "p2": self.rocks["p1"]}


def read_sides(replay: dict, dex: Dex) -> Tuple[List[dict], Optional[str]]:
    """extract.read_replay's sides, with the implied items filled in and each set's `refused` items."""
    reader = EvidenceReader(dex)
    sides, problem = read_replay(replay, dex, reader)
    for side in sides:
        slots = sorted(reader.slots[side["side"]], key=lambda slot: slot.species)
        side["refused"] = []
        for slot, known in zip(slots, side["team"]):
            refused = reader.refused[id(slot)]
            implied = reader.implied.get(id(slot))
            if known["item"] is None and not slot.item_changed and implied not in refused:
                known["item"] = implied
            side["refused"].append(sorted(refused - {known["item"]}))
    return sides, problem


# ---- reading every replay
_DEX: List[Dex] = []


def tables_of(dex: Dex) -> dict:
    return {name: getattr(dex, name) for name in ("species", "moves", "items", "abilities", "natures")}


def _init_reader(tables: dict) -> None:
    _DEX[:] = [Dex(tables)]


def read_files(paths: Sequence[Path]) -> Tuple[List[Tuple[str, str]], Counter]:
    """(player, side as JSON) of each usable side: parsed, 300,000 of them take gigabytes."""
    import gzip
    out, dropped = [], Counter()
    for path in paths:
        try:
            sides, problem = read_sides(json.loads(gzip.decompress(path.read_bytes())), _DEX[0])
        except (OSError, ValueError, KeyError) as error:
            sides, problem = [], f"unreadable ({type(error).__name__})"
        if problem:
            dropped[problem] += 1
        for side in sides:
            if too_many_moves(side):
                dropped["sides with more than four moves on a Pokemon"] += 1
            else:
                out.append((side["player"], json.dumps(side, separators=(",", ":"))))
    return out, dropped


def replay_paths(folder: Path, since: Optional[date]) -> List[Path]:
    """The replays of the day folders from `since` on (YYYY-MM-DD: collect_replays.py's layout)."""
    days = [day for day in sorted(folder.iterdir()) if day.is_dir() and (since is None or day.name >= str(since))]
    return [path for day in days for path in sorted(day.glob("*.json.gz"))]


def read_teams(paths: Sequence[Path], dex: Dex, processes: int) -> List[str]:
    """What is known of each team, as JSON, oldest first."""
    chunks = [paths[start:start + FILES_PER_TASK] for start in range(0, len(paths), FILES_PER_TASK)]
    players: Dict[str, List[str]] = defaultdict(list)
    dropped: Counter = Counter()
    with ProcessPoolExecutor(processes, initializer=_init_reader, initargs=(tables_of(dex),)) as pool:
        for sides, problems in pool.map(read_files, chunks):
            dropped.update(problems)
            for player, side in sides:
                players[player].append(side)
    teams = []
    for own in players.values():
        for team, battles in merge_versions(map(json.loads, own)):
            refused = [sorted(set().union(*(side["refused"][k] for side in battles))) for k in range(len(team["team"]))]
            teams.append((team["first"], json.dumps({
                "battles": [[side["replay"], side["side"]] for side in battles], "first": team["first"],
                "rating": team["rating"], "refused": refused, "team": team["team"]}, separators=(",", ":"))))
    print(f"{len(paths)} replays: {sum(map(len, players.values()))} sides in {len(teams)} teams, "
          f"dropped {dict(dropped) or 'none'}", flush=True)
    return [text for _, text in sorted(teams)]


# ---- filling them in
def finish_slot(known: dict, filled: dict, spreads, legality: Legality, rng: random.Random, key: str) -> dict:
    """The set in ids, with what was guessed. `known`: before the model filled it in. What the rules leave no
    choice about (Gholdengo's ability, Ogerpon-Wellspring's mask) is no guess."""
    if filled["ability"] is None and known["seen"]:
        options = spreads.builder.dex.species[to_id(filled["species"])]["abilities"]
        silent = [ability for ability in options if ability not in ANNOUNCED]
        if len(silent) == 1:                    # any other one would have been announced
            filled = {**filled, "ability": silent[0]}
    built = spreads.finish(filled, rng)
    moves = sorted(filled["moves"])
    random.Random(key).shuffle(moves)
    item, ability = to_id(built["item"]), to_id(built["ability"])
    guessed = [FIELDS[field] for field in (ITEM, ABILITY, TERA)
               if not known[FIELDS[field]] and not legality.forced(filled["species"], field)]
    return {"species": filled["species"], "item": item, "ability": ability, "tera": to_id(built["teraType"]),
            "moves": moves, "nature": to_id(built["nature"]), "evs": {k: v for k, v in built["evs"].items() if v},
            "ivs": {k: v for k, v in built["ivs"].items() if v != 31},
            "guessed": guessed + [move for move in moves if move not in known["moves"]]}


def by_month(teams: Sequence[str], size: int) -> Iterator[Tuple[str, List[dict]]]:
    """Batches of teams first seen in the same month, in order."""
    batch: List[dict] = []
    for text in teams:
        team = json.loads(text)
        if batch and (len(batch) == size or month_of(team["first"]) != month_of(batch[0]["first"])):
            yield month_of(batch[0]["first"]), batch
            batch = []
        batch.append(team)
    if batch:
        yield month_of(batch[0]["first"]), batch


_FILL: Dict[str, object] = {}


def _init_filler(checkpoint: Path, tables: dict, args: argparse.Namespace) -> None:
    import torch

    from generate import torch_logits
    from model import load_checkpoint
    from stats import load_analysis_sets

    if args.processes > 1:
        torch.set_num_threads(1)            # one process per core instead
    model, vocab, counts, _ = load_checkpoint(checkpoint)
    past = without_bans(Dex(tables))
    _FILL.update(network=torch_logits(model.to(torch.device(args.device))), vocab=vocab, counts=counts, past=past, args=args,
                 legality=Legality(vocab, past, bans=False), analyses=load_analysis_sets(args.format), month=None)


def _use_month(month: str) -> None:
    from counts import UsagePrior
    from generate import DETAIL_STRENGTH, SPECIES_STRENGTH, SpreadFinder, TeamGenerator
    from stats import load_usage

    if _FILL["month"] != month:
        vocab, past = _FILL["vocab"], _FILL["past"]
        usage = load_usage(past, _FILL["args"].format, previous_month(month))
        _FILL.update(month=month, spreads=SpreadFinder(TeamBuilder(usage, _FILL["analyses"], past)), filler=TeamGenerator(
            _FILL["network"], vocab, _FILL["legality"], UsagePrior(vocab, _FILL["counts"], usage, SPECIES_STRENGTH, DETAIL_STRENGTH)))


def fill_batch(task: Tuple[int, str, List[dict]]) -> Tuple[str, Counter]:
    """The lines of one batch of teams. Its draws depend on its number, not on the process that fills it."""
    number, month, batch = task
    _use_month(month)
    args, vocab, legality = _FILL["args"], _FILL["vocab"], _FILL["legality"]
    rng, spread_rng = np.random.default_rng([args.seed, number]), random.Random(f"{args.seed}-{number}")
    totals: Counter = Counter()
    lines = []
    # one pass of the network per draw: teams of the same rating go together
    ratings: Dict[int, List[dict]] = defaultdict(list)
    for team in batch:
        ratings[vocab.rating_id(team["rating"])].append(team)
    for same in ratings.values():
        filled = _FILL["filler"].fill([team["team"] for team in same], rng, args.temperature, month, same[0]["rating"],
                                      args.per_step, [[set(items) for items in team["refused"]] for team in same])
        for team, whole in zip(same, filled):
            battle = "-".join(team["battles"][0])
            slots = [finish_slot(known, slot, _FILL["spreads"], legality, spread_rng, f"{battle}-{slot['species']}")
                     for known, slot in zip(team["team"], whole.slots)]
            totals.update(["teams"])
            totals.update(f"guessed {name if name in ('item', 'ability', 'tera') else 'move'}"
                          for slot in slots for name in slot["guessed"])
            lines.append(json.dumps({"battles": team["battles"], "first": team["first"], "rating": team["rating"],
                                     "team": slots}, separators=(",", ":")) + "\n")
    return "".join(lines), totals


def fill_teams(teams: Sequence[str], checkpoint: Path, dex: Dex, out: Path, args: argparse.Namespace) -> Counter:
    from stats import load_usage
    past = without_bans(dex)
    for month in sorted({previous_month(month_of(json.loads(text)["first"])) for text in teams}):
        load_usage(past, args.format, month)        # downloaded once, before the processes need it
    totals, started = Counter(), time.time()
    tasks = ((number, month, batch) for number, (month, batch) in enumerate(by_month(teams, args.batch)))
    temporary = out.with_suffix(".tmp")
    with open(temporary, "w", encoding="utf-8") as file, ProcessPoolExecutor(
            args.processes, mp_context=multiprocessing.get_context("spawn"), initializer=_init_filler,
            initargs=(checkpoint, tables_of(dex), args)) as pool:
        for text, counted in pool.map(fill_batch, tasks):
            file.write(text)
            totals.update(counted)
            if time.time() - started > 30:
                started = time.time()
                print(f"  {totals['teams']} / {len(teams)} teams", flush=True)
    temporary.replace(out)
    return totals


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--ckpt", type=Path, required=True, help="the team builder's weights (train.py)")
    parser.add_argument("--format", default=DEFAULT_FORMAT)
    parser.add_argument("--replays", type=Path, help="default: where collect_replays.py saves the format")
    parser.add_argument("--since", type=date.fromisoformat, help="only the battles uploaded from this day (UTC) on")
    parser.add_argument("--limit", type=int, help="only the first replays")
    parser.add_argument("--out", type=Path, help="default: data/<format>/complete.jsonl")
    parser.add_argument("--temperature", type=float, default=1.0, help="1 draws as often as players do; 0: the likeliest")
    parser.add_argument("--per-step", type=int, default=6, help="fields drawn per pass of the network, of different Pokemon")
    parser.add_argument("--batch", type=int, default=256)
    parser.add_argument("--device", default="cpu", help="cpu, cuda or mps")
    parser.add_argument("--processes", type=int, default=3, help="to read the replays, then to fill in the teams")
    parser.add_argument("--seed", type=int, default=0)
    args = parser.parse_args()
    out = args.out or DATA / args.format / "complete.jsonl"
    out.parent.mkdir(parents=True, exist_ok=True)
    dex = load_dex(args.format)
    paths = replay_paths(args.replays or GLADION / "replays" / "human" / args.format, args.since)[:args.limit]
    teams = read_teams(paths, dex, args.processes)
    totals = fill_teams(teams, args.ckpt, dex, out, args)
    slots = max(6 * totals["teams"], 1)
    print(f"{out}: {totals['teams']} teams. Guessed: " + ", ".join(
        f"{totals[f'guessed {name}'] / (slots * (4 if name == 'move' else 1)):.0%} of the {plural}"
        for name, plural in (("item", "items"), ("ability", "abilities"), ("tera", "Tera types"), ("move", "moves"))))
    print(f"written {datetime.now(timezone.utc):%Y-%m-%d %H:%M} UTC")


if __name__ == "__main__":
    main()
