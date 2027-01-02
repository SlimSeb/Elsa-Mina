"""
Teams from public replays' battle logs.

    python extract.py                       # replays from collect_replays.py -> data/gen9ou/{sides,teams}.jsonl
    python extract.py --replays <folder>

Formats with player-built teams have no input log, so a team is what the battle showed: all six
species (team preview), and the moves, items, abilities and Tera type that were revealed. A field that
was not revealed is null and a set can have fewer than four moves: that means unknown, not absent. EVs
and natures are never shown.

- sides.jsonl: one line per player per battle, with the result.
- teams.jsonl: one line per team: the battles of a player using the same six species are put together
  as long as what they reveal agrees, which fills in more of each set.

What is only implied is left out (a Choice item from repeated moves, Boots from no Stealth Rock damage).
"""

from __future__ import annotations

import argparse
import gzip
import json
import re
from collections import Counter, defaultdict
from dataclasses import dataclass, field
from pathlib import Path
from typing import Dict, Iterable, Iterator, List, Optional, Tuple

from showdown import DATA, DEFAULT_FORMAT, GLADION, Dex, load_dex, to_id

FROM = re.compile(r"\[from\] ?(?:(item|ability|move): ?)?([^|]+)")
# Damage from these comes with [of] the Pokemon holding the item
HOLDER_IS_SOURCE = {"rockyhelmet", "jabocaberry", "rowapberry"}
SWAP_MOVES = {"trick", "switcheroo"}
STEAL_MOVES = {"thief", "covet"}
STEAL_ABILITIES = {"magician", "pickpocket"}
NOT_OWN_MOVES = {"struggle", "recharge"}
ILLUSION = "illusion"


@dataclass
class Slot:
    """What a battle showed of one Pokemon of a team."""
    species: str
    base: str
    starred: bool = False           # team preview hid its forme ("Urshifu-*")
    item: Optional[str] = None
    ability: Optional[str] = None
    tera: Optional[str] = None
    moves: List[str] = field(default_factory=list)
    seen: bool = False
    item_changed: bool = False      # it lost or swapped the item it was brought with

    def as_dict(self) -> dict:
        return {"species": self.species, "item": self.item, "ability": self.ability, "tera": self.tera,
                "moves": sorted(self.moves), "seen": self.seen}


@dataclass
class Stint:
    """One Pokemon's stay on the field. What it reveals is only credited when it ends: an Illusion
    that breaks says that all of it was the Zoroark's."""
    slot: Slot
    moves: List[str] = field(default_factory=list)
    abilities: List[str] = field(default_factory=list)
    item: Optional[str] = None
    item_changed: bool = False
    tera: Optional[str] = None
    transformed: bool = False


class LogReader:
    def __init__(self, dex: Dex) -> None:
        self.dex = dex
        self.players: Dict[str, dict] = {}
        self.slots: Dict[str, List[Slot]] = {"p1": [], "p2": []}
        self.stints: Dict[str, Stint] = {}
        self.before_swap: Dict[str, bool] = {}   # side -> had it already changed item before this Trick
        self.winner: Optional[str] = None
        self.turns = 0

    # ---- helpers
    def _stint(self, identifier: str) -> Optional[Stint]:
        """The stay of "p1a: Nickname". Without a position ("p1: Nickname") it is a benched one."""
        return self.stints.get(identifier[:2]) if re.match(r"p[12][a-c]:", identifier) else None

    def _end_stint(self, side: str) -> None:
        stint = self.stints.pop(side, None)
        if stint is None:
            return
        slot = stint.slot
        slot.seen = True
        slot.moves += [move for move in dict.fromkeys(stint.moves) if move not in slot.moves]
        slot.item = slot.item or (None if slot.item_changed else stint.item)
        slot.item_changed |= stint.item_changed
        slot.tera = slot.tera or stint.tera
        for ability in stint.abilities:
            if slot.ability is None and self.dex.can_have(slot.species, ability):
                slot.ability = ability

    def _find_slot(self, side: str, details: str) -> Optional[Slot]:
        name = details.split(",")[0]
        species, base = self.dex.canonical(name), self.dex.base(name)
        slots = self.slots[side]
        exact = next((slot for slot in slots if slot.species == species and not slot.starred), None)
        if exact:
            return exact
        slot = next((slot for slot in slots if slot.base == base), None)
        if slot and slot.starred:
            slot.species, slot.starred = species, False
        return slot

    def _item(self, stint: Optional[Stint], item: str, changed: bool = False) -> None:
        """`stint`'s Pokemon holds `item`, or held it until now (`changed`)."""
        if stint is None:
            return
        if not (stint.item_changed or stint.slot.item_changed) and stint.item is None:
            stint.item = to_id(item)
        stint.item_changed |= changed

    def _ability(self, ability: str, *identifiers: Optional[str]) -> None:
        """Whose ability it is depends on the message: it goes to the one whose species can have it."""
        stints = [stint for stint in (self._stint(identifier) for identifier in identifiers if identifier)
                  if stint and not stint.transformed and self.dex.can_have(stint.slot.species, ability)]
        if len({id(stint) for stint in stints}) == 1:
            stints[0].abilities.append(to_id(ability))

    # ---- the log
    def read(self, log: str) -> None:
        for line in log.split("\n"):
            parts = line.split("|")
            if len(parts) < 2:
                continue
            handler = getattr(self, "_on_" + parts[1].replace("-", "_"), None)
            if handler:
                handler(parts)
            if len(parts) > 2 and parts[1][:1] == "-":
                self._sources(parts)
        for side in list(self.stints):
            self._end_stint(side)

    def _on_player(self, parts: List[str]) -> None:
        if len(parts) > 3 and parts[3] and parts[2] not in self.players:
            rating = parts[5].strip() if len(parts) > 5 else ""
            self.players[parts[2]] = {"name": to_id(parts[3]), "rating": int(rating) if rating.isdigit() else None}

    def _on_poke(self, parts: List[str]) -> None:
        name = parts[3].split(",")[0]
        self.slots[parts[2]].append(Slot(self.dex.canonical(name), self.dex.base(name), name.endswith("-*")))

    def _on_turn(self, parts: List[str]) -> None:
        self.turns = int(parts[2])

    def _on_win(self, parts: List[str]) -> None:
        self.winner = to_id(parts[2])

    def _on_switch(self, parts: List[str]) -> None:
        side = parts[2][:2]
        self._end_stint(side)
        slot = self._find_slot(side, parts[3])
        if slot:
            self.stints[side] = Stint(slot)

    _on_drag = _on_switch

    def _on_replace(self, parts: List[str]) -> None:
        stint = self._stint(parts[2])
        slot = self._find_slot(parts[2][:2], parts[3])
        if stint and slot:
            stint.slot = slot
            stint.abilities.append(ILLUSION)

    def _on_move(self, parts: List[str]) -> None:
        stint = self._stint(parts[2])
        move = to_id(parts[3])
        called = FROM.search("|".join(parts[4:]))
        # [from] means that something else chose the move (Sleep Talk, Dancer...), except a locked move
        if stint and not stint.transformed and move in self.dex.moves and move not in NOT_OWN_MOVES \
                and (called is None or to_id(called[2]) == "lockedmove"):
            stint.moves.append(move)

    def _on__transform(self, parts: List[str]) -> None:
        stint = self._stint(parts[2])
        if stint:
            self._ability("Imposter", parts[2])
            stint.transformed = True

    def _on__terastallize(self, parts: List[str]) -> None:
        stint = self._stint(parts[2])
        if stint:
            stint.tera = to_id(parts[3])

    def _on__ability(self, parts: List[str]) -> None:
        source = FROM.search(line_end(parts))
        if source is None:
            self._ability(parts[3], parts[2])   # Trace's own line is read by _sources

    def _on__activate(self, parts: List[str]) -> None:
        kind, _, name = (parts[3] if len(parts) > 3 else "").partition(": ")
        if kind == "move" and to_id(name) in SWAP_MOVES:
            for side, stint in self.stints.items():
                self.before_swap[side] = stint.item_changed or stint.slot.item_changed
                stint.item_changed = True
        elif kind == "item":
            self._item(self._stint(parts[2]), name)
        elif kind == "ability":
            self._ability(name, parts[2])

    def _on__item(self, parts: List[str]) -> None:
        stint = self._stint(parts[2])
        kind, name, giver_id = source_of(parts)
        if stint is None:
            return
        if kind == "move" and name in SWAP_MOVES:
            side = parts[2][:2]
            other = "p2" if side == "p1" else "p1"
            giver = self.stints.get(other)
            if giver and not self.before_swap.get(other, True) and giver.item is None and giver.slot.item is None:
                giver.item = to_id(parts[3])
        elif name in STEAL_MOVES or name in STEAL_ABILITIES:
            self._item(self._stint(giver_id or ""), parts[3], changed=True)
            stint.item_changed = True
        elif kind is None or name == "frisk":
            self._item(stint, parts[3])
        else:   # Recycle, Harvest, Pickup, Bestow: not (or no longer) the item it was brought with
            stint.item_changed = True

    def _on__enditem(self, parts: List[str]) -> None:
        self._item(self._stint(parts[2]), parts[3], changed=True)

    def _sources(self, parts: List[str]) -> None:
        """[from] item / ability, on any message."""
        kind, name, of = source_of(parts)
        if kind == "ability":
            self._ability(name, parts[2], of)
        elif kind == "item" and parts[1] not in ("-item", "-enditem"):
            holder = of if parts[1] == "-damage" and name in HOLDER_IS_SOURCE else parts[2]
            self._item(self._stint(holder or ""), name)


def line_end(parts: List[str]) -> str:
    return "|".join(parts[3:])


def source_of(parts: List[str]) -> Tuple[Optional[str], Optional[str], Optional[str]]:
    """A message's [from] (what kind of effect, its id) and its [of] Pokemon."""
    text = line_end(parts)
    source = FROM.search(text)
    of = re.search(r"\[of\] ?([^|]+)", text)
    return (source[1] or "effect" if source else None, to_id(source[2]) if source else None, of[1] if of else None)


def read_replay(replay: dict, dex: Dex, reader: Optional[LogReader] = None) -> Tuple[List[dict], Optional[str]]:
    """Both sides of a replay, or why it is not usable."""
    reader = reader or LogReader(dex)
    reader.read(replay["log"])
    if set(reader.players) != {"p1", "p2"}:
        return [], "players missing"
    if any(len(slots) != 6 for slots in reader.slots.values()):
        return [], "not six Pokemon in preview"
    if any(to_id(slot.species) not in dex.species for slots in reader.slots.values() for slot in slots):
        return [], "unknown species"
    sides = []
    for side, player in reader.players.items():
        slots = reader.slots[side]
        other = reader.players["p2" if side == "p1" else "p1"]
        sides.append({
            "replay": replay["id"], "time": replay["uploadtime"], "side": side, "player": player["name"],
            "rating": player["rating"], "opponent_rating": other["rating"], "turns": reader.turns,
            "won": None if reader.winner is None else reader.winner == player["name"],
            # an Illusion that never broke leaves Zoroark's moves on the Pokemon it looked like
            "illusion": any(ILLUSION in dex.species[to_id(slot.species)]["abilities"] for slot in slots),
            "team": [slot.as_dict() for slot in sorted(slots, key=lambda slot: slot.species)],
        })
    return sides, None


def too_many_moves(side: dict) -> bool:
    return any(len(slot["moves"]) > 4 for slot in side["team"])


def merge_sets(known: List[dict], seen: List[dict]) -> Optional[List[dict]]:
    """Two reveals of the same six species as one, or None if they contradict each other."""
    merged = []
    for one, other in zip(known, seen):
        for key in ("item", "ability", "tera"):
            if one[key] and other[key] and one[key] != other[key]:
                return None
        moves = sorted(set(one["moves"]) | set(other["moves"]))
        if len(moves) > 4:
            return None
        merged.append({"species": one["species"], "item": one["item"] or other["item"],
                       "ability": one["ability"] or other["ability"], "tera": one["tera"] or other["tera"],
                       "moves": moves, "seen": one["seen"] or other["seen"]})
    return merged


def merge_versions(sides: Iterable[dict]) -> List[Tuple[dict, List[dict]]]:
    """(team, its battles' sides) per player and version of a team, oldest first. A battle that
    contradicts the player's last version of the team starts a new one."""
    versions: Dict[tuple, List[Tuple[dict, List[dict]]]] = defaultdict(list)
    for side in sorted(sides, key=lambda side: (side["time"], side["replay"])):
        teams = versions[(side["player"], tuple(slot["species"] for slot in side["team"]))]
        merged = merge_sets(teams[-1][0]["team"], side["team"]) if teams else None
        if merged is None:
            teams.append(({"player": side["player"], "first": side["time"], "last": side["time"], "rating": None,
                           "games": 0, "wins": 0, "illusion": side["illusion"], "team": side["team"]}, []))
            merged = side["team"]
        team, battles = teams[-1]
        battles.append(side)
        team.update(team=merged, last=side["time"], games=team["games"] + 1, wins=team["wins"] + bool(side["won"]),
                    rating=max(filter(None, (team["rating"], side["rating"])), default=None))
    return sorted((version for teams in versions.values() for version in teams), key=lambda version: version[0]["first"])


def merge_teams(sides: Iterable[dict]) -> List[dict]:
    """The teams of merge_versions."""
    return [team for team, _ in merge_versions(sides)]


def read_replays(folder: Path) -> Iterator[dict]:
    for path in sorted(folder.glob("*/*.json.gz")):
        yield json.loads(gzip.decompress(path.read_bytes()))


def coverage(teams: List[dict]) -> str:
    slots = [slot for team in teams for slot in team["team"]]
    total = max(len(slots), 1)
    moves = Counter(len(slot["moves"]) for slot in slots)
    known = ", ".join(f"{key} {sum(slot[key] is not None for slot in slots) / total:.0%}"
                      for key in ("item", "ability", "tera"))
    return (f"known per Pokemon: {known}, {sum(count * number for count, number in moves.items()) / total:.2f} moves "
            f"(all four: {moves[4] / total:.0%}, none: {moves[0] / total:.0%})")


def write_lines(path: Path, entries: List[dict]) -> None:
    path.write_text("".join(json.dumps(entry, separators=(",", ":")) + "\n" for entry in entries))


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--format", default=DEFAULT_FORMAT)
    parser.add_argument("--replays", type=Path, help="default: where collect_replays.py saves the format")
    parser.add_argument("--out", type=Path, help="default: data/<format>")
    args = parser.parse_args()
    dex = load_dex(args.format)
    sides: List[dict] = []
    dropped: Counter = Counter()
    replays = 0
    for replay in read_replays(args.replays or GLADION / "replays" / "human" / args.format):
        replays += 1
        read, problem = read_replay(replay, dex)
        if problem:
            dropped[problem] += 1
        for side in read:
            if too_many_moves(side):
                dropped["sides with more than four moves on a Pokemon"] += 1
            else:
                sides.append(side)
    teams = merge_teams(sides)
    out = args.out or DATA / args.format
    out.mkdir(parents=True, exist_ok=True)
    write_lines(out / "sides.jsonl", sides)
    write_lines(out / "teams.jsonl", teams)
    print(f"{replays} replays: {len(sides)} sides, dropped {dict(dropped) or 'none'}")
    print(f"{len(teams)} teams, {len({tuple(slot['species'] for slot in team['team']) for team in teams})} "
          f"different sets of six species, {sum(team['games'] > 1 for team in teams)} seen in several battles")
    print(f"one battle: {coverage(sides)}")
    print(f"merged:     {coverage(teams)}")


if __name__ == "__main__":
    main()
