"""
Rebuilds what each player's client received from a replay that has no input log (gen9ou and the
other formats with player-built teams): its public log, plus both teams.

    python spectator.py check replays/human/gen9randombattle-from-mac --limit 200

The public log is what spectators saw: the opponent's side as each player saw it, and one's own side
without what only its player knows (requests, exact HP, hidden sets). `rebuild` puts that back and
returns the same shape as a re-simulation (resim.Resim: each side's lines with its |request| lines, and
the choice that answered each), so human_data.py encodes both the same way. The teams come from
tools/teambuilder/complete.py: what the player's battles revealed, the rest guessed (`guessed`).

How it works:
- The server writes "|" and "|t:|" each time both players' choices are in: these lines cut the log into
  the updates the simulator sent, and a request follows each of them.
- What a request asks is read from the update (it ends with |turn|: a move), else from who switches in
  the next one (U-turn, a fainted Pokemon...).
- The choice is what the player's Pokemon does next: its first move that nothing else chose for it
  (Sleep Talk, Dancer, an Encore just received...), or a switch before it moves. A choice that never
  showed (asleep, flinched, fainted first, forfeited) stays None: an unlabelled decision.
- What the player could choose (Choice items, Taunt, Encore, trapping, PP...) is tracked from the lines.
  When the player did what these rules refuse, the rules were wrong: they give way (`notes`).

HP comes as a percentage rounded up: a player's own HP is the middle of what it can be, off by at most
half a point (one point when it shows 99%). A side with an Illusion Pokemon has no view: the log does not say
which Pokemon was really out.

`check` hides the input logs of random battles, rebuilds them from their public log and their real
teams, and compares the requests, choices and encodings with the re-simulation's.
"""

from __future__ import annotations

import argparse
import json
import logging
import math
import re
from collections import Counter, defaultdict
from dataclasses import dataclass, field
from pathlib import Path
from typing import Dict, List, Optional, Sequence, Set, Tuple

from poke_env.data import GenData, to_id_str

from resim import SIDES, Replay, Resim, battle_lines, line_kind

GD = GenData.from_gen(9)
STATS = ("hp", "atk", "def", "spa", "spd", "spe")
FROM = re.compile(r"\[from\] ?([^|]*)")
OF = re.compile(r"\[of\] ?([^|]+)")
HP_FIELD = {"switch": 4, "drag": 4, "-damage": 3, "-heal": 3, "-sethp": 3}
RAMPAGES = {"outrage", "petaldance", "thrash", "ragingfury"}
NOT_TWICE = {"gigatonhammer", "bloodmoon"}
CHOICE_ITEMS = {"choiceband", "choicescarf", "choicespecs"}
STEALS = {"thief", "covet", "magician", "pickpocket"}
TRAPS_BY_MOVE = {"move: No Retreat", "move: Ingrain", "move: Octolock"}
PRESSURE_TARGETS_SELF = {"self", "allySide", "allyTeam", "adjacentAlly", "adjacentAllyOrSelf", "allies"}


class Unusable(Exception):
    """This replay cannot be rebuilt with these teams."""


# --------------------------------------------------------------------------
# Pokemon
# --------------------------------------------------------------------------
def dex_entry(species: str) -> dict:
    entry = GD.pokedex.get(to_id_str(species))
    if entry is None:
        raise Unusable(f"unknown species {species}")
    return entry


def base_name(species: str) -> str:
    """The name a Pokemon without a nickname goes by: "Rotom-Wash" is "Rotom"."""
    entry = dex_entry(species)
    base = GD.pokedex.get(to_id_str(entry.get("baseSpecies") or entry["name"]), entry)
    return base["name"]


def has_illusion(species: str) -> bool:
    return "Illusion" in (dex_entry(species).get("abilities") or {}).values()


def stat(name: str, base: int, level: int, ev: int, iv: int, nature: str) -> int:
    value = (2 * base + iv + ev // 4) * level // 100
    if name == "hp":
        return 1 if base == 1 else value + level + 10
    multiplier = (GD.natures.get(to_id_str(nature)) or {}).get(name, 1)
    return math.floor(round((value + 5) * multiplier, 6))


def exact_hp(percent: int, max_hp: int) -> int:
    """The middle of what a percentage stands for: the server rounds up, but says 99 until full."""
    if percent >= 100:
        return max_hp
    lowest = (percent - 1) * max_hp // 100 + 1
    highest = max_hp - 1 if percent == 99 else percent * max_hp // 100
    return max(1, (lowest + max(lowest, highest)) // 2)


def shown_percent(hp: int, max_hp: int) -> int:
    percent = math.ceil(100 * hp / max_hp)
    return 99 if percent == 100 and hp < max_hp else percent


@dataclass
class Stay:
    """What only lasts while a Pokemon is on the field."""
    last_move: Optional[str] = None
    choice_lock: Optional[str] = None
    taunted: bool = False
    encored: bool = False
    tormented: bool = False
    heal_blocked: bool = False
    throat_chopped: bool = False
    disabled: Optional[str] = None
    trapper: Optional["Pokemon"] = None      # the Pokemon that keeps it in: free once that one leaves
    rooted: bool = False                     # by its own move (No Retreat, Ingrain)
    recharging: bool = False
    rampage: Optional[str] = None            # Outrage and the like, until it ends
    charging: Optional[str] = None           # the first turn of Fly, Meteor Beam...
    copied_moves: Optional[List[str]] = None  # Transform


class Pokemon:
    """One Pokemon as its player knows it. `spec`: its set, from complete.py: {"species", "item",
    "ability", "tera", "moves", "nature", "evs", "ivs", "guessed"} (ids), or its real `stats`."""

    def __init__(self, spec: dict, name: str, details: str) -> None:
        self.spec, self.name, self.details = spec, name, details
        level = re.search(r", L(\d+)", details)
        self.level = int(level[1]) if level else 100
        self.species = to_id_str(spec["species"])
        self.stats = self._stats()
        self.max_hp = self.hp = self.stats["hp"]
        self.status = ""
        self.item = spec.get("item") or ""
        self.base_ability = self.ability = spec["ability"]
        self.moves: List[str] = list(spec["moves"])
        self.max_pp = {move: self._max_pp(move) for move in self.moves}
        self.pp = dict(self.max_pp)
        self.tera_type = (spec.get("tera") or "").capitalize()
        self.terastallized = ""
        self.stay = Stay()
        self.reviving = False

    @staticmethod
    def _max_pp(move: str) -> int:
        entry = GD.moves.get(move) or {}
        pp = entry.get("pp", 1)
        return pp if entry.get("noPPBoosts") else pp * 8 // 5

    def _stats(self) -> Dict[str, int]:
        base = dex_entry(self.species)["baseStats"]
        if self.spec.get("stats"):
            # known for the forme it was brought in: another one's from a random battle's spread
            brought = dex_entry(self.spec["species"])["baseStats"]
            forme = lambda name, stats: stat(name, stats[name], self.level, 85, 31, "")
            return {name: value + forme(name, base) - forme(name, brought) for name, value in self.spec["stats"].items()}
        evs, ivs = self.spec.get("evs") or {}, self.spec.get("ivs") or {}
        return {name: stat(name, base[name], self.level, evs.get(name, 0), ivs.get(name, 31),
                           self.spec.get("nature") or "") for name in STATS}

    @property
    def fainted(self) -> bool:
        return self.hp <= 0

    @property
    def types(self) -> List[str]:
        return [self.terastallized] if self.terastallized else dex_entry(self.species)["types"]

    @property
    def current_moves(self) -> List[str]:
        return self.moves if self.stay.copied_moves is None else self.stay.copied_moves

    @property
    def condition(self) -> str:
        return "0 fnt" if self.fainted else f"{self.hp}/{self.max_hp}" + (f" {self.status}" if self.status else "")

    def show(self, condition: str) -> None:
        """`condition` as the public log writes it: "94/100 brn", "0 fnt", or "94/100g" (with the bar's
        colour) at the end of April 2026."""
        health, _, status = condition.partition(" ")
        health = health.rstrip("gyr")
        if status == "fnt" or health == "0":
            self.hp, self.status = 0, ""
            return
        shown, _, out_of = health.partition("/")
        percent = math.ceil(100 * int(shown) / int(out_of or 100))
        if self.fainted or shown_percent(self.hp, self.max_hp) != percent:
            self.hp = exact_hp(percent, self.max_hp)
        self.status = status

    def change_forme(self, details: str) -> None:
        """|detailschange|: a forme it keeps (Palafin-Hero, Ogerpon's masks once terastallized)."""
        self.details = details
        species = to_id_str(details.split(",")[0])
        if species == self.species or species not in GD.pokedex:
            return
        self.species = species
        self.base_ability = self.ability = to_id_str(dex_entry(species)["abilities"]["0"])
        self.stats = self._stats()
        if self.stats["hp"] != self.max_hp:
            self.hp += self.stats["hp"] - self.max_hp if not self.fainted else 0
            self.max_hp = self.stats["hp"]

    def faint(self) -> None:
        self.hp, self.status, self.terastallized = 0, "", ""
        self.ability = self.base_ability
        self.stay = Stay()

    def leave(self, facing: Optional["Pokemon"] = None) -> None:
        suppressed = facing is not None and not facing.fainted and facing.ability == "neutralizinggas" \
            and self.item != "abilityshield"
        if not self.fainted and not suppressed:
            if self.ability == "regenerator":
                self.hp = min(self.max_hp, self.hp + self.max_hp // 3)
            elif self.ability == "naturalcure":
                self.status = ""
        self.ability = self.base_ability
        self.stay = Stay()

    def entry(self, side: str, active: bool) -> dict:
        return {
            "ident": f"{side}: {self.name}", "details": self.details, "condition": self.condition,
            "active": active, "stats": {name: self.stats[name] for name in STATS[1:]},
            "moves": list(self.current_moves), "baseAbility": self.base_ability, "item": self.item,
            "pokeball": "pokeball", "ability": self.ability, "commanding": False, "reviving": self.reviving,
            "teraType": self.tera_type, "terastallized": self.terastallized,
            "guessed": list(self.spec.get("guessed") or []),
        }


# --------------------------------------------------------------------------
# A side
# --------------------------------------------------------------------------
class Side:
    def __init__(self, side: str, name: str, mons: List[Pokemon]) -> None:
        self.id, self.name = side, name
        self.mons = mons                     # the order of its requests: the active one first
        self.by_name = {mon.name: mon for mon in mons}
        self.size = len(mons)
        self.on_field = False
        self.used_tera = False
        self.lines: List[str] = []
        self.requests: List[dict] = []

    @property
    def active(self) -> Optional[Pokemon]:
        return self.mons[0] if self.on_field else None

    @property
    def beaten(self) -> bool:
        return sum(mon.fainted for mon in self.mons) >= self.size

    def can_switch(self) -> bool:
        return any(not mon.fainted for mon in self.mons[1:])

    def send_out(self, name: str, facing: Optional[Pokemon] = None) -> None:
        mon = self.by_name.get(name)
        if mon is None:
            raise Unusable(f"{self.id}: {name} is not in its team")
        position = self.mons.index(mon)
        if self.on_field:
            self.mons[0].leave(facing)
            self.mons[0], self.mons[position] = self.mons[position], self.mons[0]
        else:                               # the lead chosen at team preview goes first, the others keep their order
            self.mons.insert(0, self.mons.pop(position))
        self.on_field = True
        mon.stay = Stay()

    def request(self, body: dict, choice: Optional[str], rqid: int) -> None:
        body = {**body, "side": {"name": self.name, "id": self.id,
                                 "pokemon": [mon.entry(self.id, k == 0)
                                             for k, mon in enumerate(self.mons)]}, "rqid": rqid}
        self.requests.append({"line": len(self.lines), "wait": bool(body.get("wait")), "choice": choice})
        self.lines.append("|request|" + json.dumps(body, separators=(",", ":")))


def nicknames(log: Sequence[str]) -> Dict[str, Dict[int, Tuple[str, str]]]:
    """side -> Pokedex number -> (name, details) of the Pokemon sent out, as first seen. The Species
    Clause makes the number enough to tell a team's Pokemon apart, whatever its forme."""
    out: Dict[str, Dict[int, Tuple[str, str]]] = {side: {} for side in SIDES}
    for line in log:
        if line_kind(line) not in ("switch", "drag", "replace"):
            continue
        parts = line.split("|")
        side, name, details = parts[2][:2], parts[2].split(": ", 1)[1], parts[3]
        out[side].setdefault(dex_entry(details.split(",")[0])["num"], (name, re.sub(r", tera:\w+", "", details)))
    return out


def make_team(side: str, team: Sequence[dict], log: Sequence[str],
              seen: Dict[int, Tuple[str, str]]) -> List[Pokemon]:
    """A side's Pokemon in the order of its team: the preview's, or `team`'s without one."""
    numbers = {dex_entry(spec["species"])["num"]: spec for spec in team}
    preview = [line.split("|")[3] for line in log if line.startswith(f"|poke|{side}|")]
    previewed = {dex_entry(details.split(",")[0].replace("-*", ""))["num"]: details for details in preview}
    if len(numbers) != len(team) or (previewed and set(previewed) != set(numbers)) or set(seen) - set(numbers):
        raise Unusable(f"{side}: the team given is not the one of the battle")
    mons = []
    for number in previewed or numbers:
        spec = numbers[number]
        species = dex_entry(spec["species"])["name"]
        gender = previewed[number].partition(",")[2] if previewed else ""
        unseen = spec.get("details") or species + (f",{gender}" if gender else "")
        name, details = seen.get(number, (base_name(species), unseen))
        mons.append(Pokemon(spec, name, details))
    if len({mon.name for mon in mons}) != len(mons):
        raise Unusable(f"{side}: two Pokemon with the same name")
    return mons


# --------------------------------------------------------------------------
# The battle
# --------------------------------------------------------------------------
def split_updates(log: Sequence[str]) -> List[List[str]]:
    """The log's battle lines, one list per update: each starts at the "|", "|t:|" the simulator
    writes when both choices are in. The room's own |t:| (when it opened) has no "|" before it.
    What makes a Pokemon move first (Custap Berry, Quick Claw) is written before that mark, but it is
    already the answer: the players had not seen it when they chose."""
    updates: List[List[str]] = [[]]
    for line in battle_lines(log, requests=False, timestamps=True):
        if not line.startswith("|t:|"):
            updates[-1].append(line)
        elif updates[-1] and updates[-1][-1] == "|":
            update = updates[-1]
            update.pop()
            turn = next((i for i, old in enumerate(update) if old.startswith("|turn|")), len(update))
            early = [old for old in update[turn + 1:] if old.startswith(("|-activate|", "|-enditem|"))]
            updates[-1] = [old for i, old in enumerate(update) if i <= turn or old not in early]
            updates.append([*early, "|", line])
    return updates


def source(line: str) -> str:
    """What a line's [from] names, as an id without its kind: "sleeptalk", "lockedmove", ""."""
    found = FROM.search(line)
    return to_id_str(found[1].split(":")[-1]) if found else ""


def chosen_by_player(line: str) -> bool:
    """A |move| line that nothing else chose (Sleep Talk, Dancer, Magic Bounce...)."""
    return source(line) in ("", "lockedmove")


@dataclass
class Rebuilt(Resim):
    problems: Dict[str, str] = field(default_factory=dict)   # side -> why it has no view
    notes: Counter = field(default_factory=Counter)          # where the rules and the log disagreed


@dataclass
class Shown:
    """What the log shows of an answer to a move request."""
    move: Optional[str] = None
    switch: Optional[str] = None
    tera: bool = False
    locked: bool = False
    hidden: str = "never acted"               # why there is no choice to read


class Rebuilder:
    def __init__(self, log: Sequence[str], names: Dict[str, str], teams: Dict[str, Sequence[dict]]) -> None:
        self.updates = split_updates(log)
        seen = nicknames(log)
        self.sides = {side: Side(side, names[side], make_team(side, teams[side], log, seen[side]))
                      for side in SIDES}
        for line in log:
            if line.startswith("|teamsize|"):
                _, _, side, size = line.split("|")[:4]
                self.sides[side].size = int(size)
        self.public: List[str] = []
        self.notes: Counter = Counter()
        self.rqid = 1

    # ------------------------------------------------------------------ lines
    def _mon(self, ident: str) -> Optional[Pokemon]:
        side = self.sides.get(ident[:2])
        return side.by_name.get(ident.split(": ", 1)[1]) if side and ": " in ident else None

    def _other(self, side: str) -> Side:
        return self.sides[SIDES[1 - SIDES.index(side)]]

    def _emit(self, line: str) -> None:
        """Applies a public line to the state, and gives it to both sides: with its exact HP to the
        side of the Pokemon it is about."""
        parts = line.split("|")
        kind = parts[1] if len(parts) > 1 else ""
        own, private = None, line
        if kind in ("switch", "drag"):
            side = parts[2][:2]
            self.sides[side].send_out(parts[2].split(": ", 1)[1], facing=self._other(side).active)
        mon = self._mon(parts[2]) if len(parts) > 2 else None
        if mon is not None:
            index = HP_FIELD.get(kind)
            if index is not None and len(parts) > index and re.match(r"\d", parts[index]):
                before = mon.hp
                mon.show(parts[index])
                if kind == "switch" and mon.hp != before:
                    self.notes["hp_changed_on_the_bench"] += 1
                own = parts[2][:2]
                private = "|".join([*parts[:index], mon.condition, *parts[index + 1:]])
            self._update(kind, parts, line, mon)
        self.public.append(line)
        for side in SIDES:
            self.sides[side].lines.append(private if side == own else line)

    def _update(self, kind: str, parts: List[str], line: str, mon: Pokemon) -> None:
        side, stay = self.sides[parts[2][:2]], mon.stay
        what = parts[3] if len(parts) > 3 else ""
        if kind == "move":
            self._moved(side, mon, to_id_str(what), line, parts)
        elif kind == "faint":
            mon.faint()
        elif kind == "-terastallize":
            mon.terastallized, side.used_tera = what, True
        elif kind == "detailschange":
            mon.change_forme(re.sub(r", tera:\w+", "", what))
        elif kind == "-status":
            mon.status = what
        elif kind == "-curestatus":
            mon.status = ""
        elif kind == "-item":
            mon.item = to_id_str(what)
            if source(line) != "frisk":                    # which only announces it
                stay.choice_lock = None                    # even one Choice item swapped for another
            victim = self._mon((OF.search(line) or ["", ""])[1])
            if victim is not None and victim is not mon and source(line) in STEALS:
                victim.item = ""
        elif kind == "-enditem":
            mon.item, stay.choice_lock = "", None
        elif kind == "-damage" and source(line) == "stickybarb" and mon.item != "stickybarb":
            mon.item = "stickybarb"                        # it moved on contact, which no line says
            former = self._other(side.id).active
            if former is not None and former.item == "stickybarb":
                former.item = ""
        elif kind == "-ability" and "[from]" in line:      # else it announces the one it has
            mon.ability = to_id_str(what)
        elif kind == "-endability":
            mon.ability = ""
        elif kind == "-transform":
            target = self._mon(what)
            if target is not None:
                stay.copied_moves, mon.ability = list(target.current_moves), target.ability
        elif kind == "-mustrecharge":
            stay.recharging = True
        elif kind == "-prepare":
            stay.charging = to_id_str(what)
        elif kind == "-anim":
            stay.charging = None
        elif kind == "cant":
            stay.recharging, stay.charging = False, None
        elif kind in ("-miss", "-fail"):
            stay.rampage = None
        elif kind == "-activate":
            if what in ("ability: Mummy", "ability: Lingering Aroma"):
                attacker = self._mon((OF.search(line) or ["", ""])[1])
                if attacker is not None:
                    attacker.ability = to_id_str(what.partition(": ")[2])
            elif to_id_str(what.split(":")[-1]) == "skillswap" and len(parts) > 5:
                target = self._mon((OF.search(line) or ["", ""])[1])
                if target is not None and parts[4] and parts[5]:
                    mon.ability, target.ability = to_id_str(parts[4]), to_id_str(parts[5])
            elif what == "item: Leppa Berry" and len(parts) > 4 and to_id_str(parts[4]) in mon.pp:
                move = to_id_str(parts[4])
                mon.pp[move] = min(mon.max_pp[move], mon.pp[move] + 10)
            elif what == "trapped" or "[of]" in line and self._is_partial_trap(what):
                # the source is always the opposing active, some lines don't say it
                stay.trapper = self._other(side.id).active
        elif kind in ("-start", "-end"):
            self._volatile(stay, what, parts, kind == "-start", line)

    @staticmethod
    def _is_partial_trap(effect: str) -> bool:
        entry = GD.moves.get(to_id_str(effect.partition(": ")[2])) or {}
        return entry.get("volatileStatus") == "partiallytrapped"

    def _volatile(self, stay: Stay, what: str, parts: List[str], starts: bool, line: str) -> None:
        name = to_id_str(what.split(":")[-1])
        if name == "taunt":
            stay.taunted = starts
        elif name == "encore":
            stay.encored = starts
        elif name == "torment":
            stay.tormented = starts
        elif name == "healblock":
            stay.heal_blocked = starts
        elif name == "throatchop":
            stay.throat_chopped = starts
        elif name == "disable":
            stay.disabled = to_id_str(parts[4]) if starts and len(parts) > 4 else None
        elif name == "confusion" and starts:
            stay.rampage = None
        elif what in TRAPS_BY_MOVE and starts:
            stay.rooted = True
        elif not starts and "[partiallytrapped]" in line:
            stay.trapper = None

    def _moved(self, side: Side, mon: Pokemon, move: str, line: str, parts: List[str]) -> None:
        stay = mon.stay
        if not chosen_by_player(line):
            return
        locked = source(line) == "lockedmove"
        stay.last_move, stay.charging, stay.recharging = move, None, False
        stay.rampage = move if move in RAMPAGES and "[notarget]" not in line else None
        if mon.item in CHOICE_ITEMS and move in mon.current_moves:
            stay.choice_lock = stay.choice_lock or move
        if move in mon.pp and stay.copied_moves is None and not locked:
            foe = self._other(side.id).active
            aims_at_foe = (GD.moves.get(move) or {}).get("target") not in PRESSURE_TARGETS_SELF
            pressure = foe is not None and not foe.fainted and foe.ability == "pressure" and aims_at_foe
            mon.pp[move] = max(0, mon.pp[move] - (2 if pressure else 1))

    # ------------------------------------------------------------------ what a player could choose
    def _refused(self, mon: Pokemon) -> Dict[str, str]:
        """The moves `mon` could not choose, with why."""
        stay, out = mon.stay, {}
        for move in mon.current_moves:
            entry = GD.moves.get(move) or {}
            flags = entry.get("flags") or {}
            if stay.copied_moves is None and mon.pp.get(move, 1) <= 0:
                out[move] = "no PP left"
            elif stay.choice_lock and stay.choice_lock != move and stay.choice_lock in mon.current_moves:
                out[move] = "Choice item"
            elif mon.item == "assaultvest" and entry.get("category") == "Status":
                out[move] = "Assault Vest"
            elif stay.taunted and entry.get("category") == "Status":
                out[move] = "Taunt"
            elif stay.encored and stay.last_move in mon.current_moves and move != stay.last_move:
                out[move] = "Encore"
            elif stay.disabled == move:
                out[move] = "Disable"
            elif stay.heal_blocked and "heal" in flags:
                out[move] = "Heal Block"
            elif stay.throat_chopped and "sound" in flags:
                out[move] = "Throat Chop"
            elif stay.last_move == move and (stay.tormented or move in NOT_TWICE):
                out[move] = "not twice in a row"
        return out

    def _trapped(self, side: Side, mon: Pokemon) -> bool:
        """By a move. An ability that traps (Shadow Tag) is only a "maybeTrapped" for the player."""
        held = mon.stay.trapper is not None and mon.stay.trapper is self._other(side.id).active \
            and not mon.stay.trapper.fainted
        return (held or mon.stay.rooted) and "Ghost" not in mon.types and mon.item != "shedshell"

    def _move_request(self, side: Side, shown: Shown) -> dict:
        mon, stay = side.active, side.active.stay
        forced = "recharge" if stay.recharging else (shown.move if shown.locked else None)
        if forced is None and shown.move is None and shown.switch is None:
            forced = stay.charging or stay.rampage     # nothing shows whether it went on: it would have
        if forced is None and shown.move == "struggle":
            return {"active": [{"moves": [{"move": "Struggle", "id": "struggle", "target": "randomNormal",
                                           "disabled": False}]}]}
        if forced is not None:
            name = "Recharge" if forced == "recharge" else (GD.moves.get(forced) or {}).get("name", forced)
            return {"active": [{"moves": [{"move": name, "id": forced}], "trapped": True}]}
        refused = self._refused(mon)
        if shown.move in refused:
            self.notes[f"chose a move refused by: {refused.pop(shown.move)}"] += 1
        active: dict = {"moves": [{
            "move": (GD.moves.get(move) or {}).get("name", move), "id": move,
            "pp": mon.pp.get(move, 5), "maxpp": mon.max_pp.get(move, 5),
            "target": (GD.moves.get(move) or {}).get("target", "normal"), "disabled": move in refused,
        } for move in mon.current_moves]}
        tera = self._tera(side, mon)
        if all(option["disabled"] for option in active["moves"]):
            active["moves"] = [{"move": "Struggle", "id": "struggle", "target": "randomNormal", "disabled": False}]
            tera = {}
        if side.can_switch() and self._trapped(side, mon):
            if shown.switch is None:
                active["trapped"] = True
            else:
                self.notes["switched out while trapped"] += 1
        return {"active": [{**active, **tera}]}

    @staticmethod
    def _tera(side: Side, mon: Pokemon) -> dict:
        return {} if side.used_tera or not mon.tera_type else {"canTerastallize": mon.tera_type}

    # ------------------------------------------------------------------ what a player chose
    def _shown_choice(self, side: Side, k: int) -> Shown:
        """The answer to the move request sent after update `k`, from the lines up to the next turn."""
        shown = Shown()
        mon = side.active
        overridden = False
        for later, update in enumerate(self.updates[k + 1:]):
            for line in update:
                parts = line.split("|")
                kind = parts[1] if len(parts) > 1 else ""
                if kind == "turn":
                    return shown
                if len(parts) < 3 or parts[2][:2] != side.id:
                    continue
                if kind == "switch" and later == 0:
                    shown.switch = parts[2].split(": ", 1)[1]
                    return shown
                if kind in ("switch", "drag"):
                    shown.hidden = "dragged out first" if kind == "drag" else shown.hidden
                    return shown
                if self._mon(parts[2]) is not mon:
                    continue
                if kind == "faint":
                    shown.hidden = "fainted first"
                    return shown
                if kind == "-terastallize":
                    shown.tera = True
                elif kind == "-start" and to_id_str(parts[3]) == "encore":
                    overridden = True
                elif kind == "move" and chosen_by_player(line):
                    if overridden:
                        shown.hidden = "Encore chose its move"
                        return shown
                    shown.move, shown.locked = to_id_str(parts[3]), source(line) == "lockedmove"
                    return shown
                elif kind == "cant":
                    shown.hidden = f"could not move: {parts[3].split(': ')[-1]}"
                    if parts[3] == "recharge":
                        shown.move = "recharge"
                        return shown
                    if len(parts) > 4 and parts[4] and "[of]" not in line and not overridden:
                        shown.move = to_id_str(parts[4])
                        return shown
        if shown.hidden == "never acted":
            shown.hidden = "the battle ended"
        return shown

    def _replacement(self, side: Side, k: int) -> Tuple[Optional[str], bool]:
        """(the Pokemon that answers a switch request sent after update `k`, whether it is revived)."""
        for line in self.updates[k + 1] if k + 1 < len(self.updates) else ():
            parts = line.split("|")
            if len(parts) > 2 and parts[2][:2] == side.id:
                if parts[1] == "switch":
                    return parts[2].split(": ", 1)[1], False
                if parts[1] == "-heal" and source(line) == "revivalblessing":
                    return parts[2].split(": ", 1)[1], True
        return None, False

    def _unanswered_switch(self, update: Sequence[str]) -> Set[str]:
        """Who had to switch when the battle was given up right then: the side that used a pivoting
        move, else the ones whose Pokemon fainted."""
        for line in reversed(update):
            parts = line.split("|")
            if parts[1:2] == ["move"]:
                side, move = self.sides[parts[2][:2]], GD.moves.get(to_id_str(parts[3])) or {}
                if move.get("selfSwitch") and not side.active.fainted and side.can_switch():
                    return {side.id}
                break
        return {side.id for side in self.sides.values() if side.active and side.active.fainted and side.can_switch()}

    # ------------------------------------------------------------------ requests
    def _ask(self, k: int, update: Sequence[str]) -> None:
        """The requests that follow update `k`: both sides get one, "wait" when there is nothing to do."""
        bodies: Dict[str, dict] = {}
        choices: Dict[str, Optional[str]] = {side: None for side in SIDES}
        if "|teampreview" in update or any(line.startswith("|teampreview|") for line in update):
            for side in self.sides.values():
                lead, _ = self._replacement(side, k)
                bodies[side.id] = {"teamPreview": True}
                if lead is not None:
                    choices[side.id] = f"team {self._position(side, lead)}"
        elif any(line.startswith("|turn|") for line in update):
            for side in self.sides.values():
                if side.active is None:
                    raise Unusable(f"{side.id} has no active Pokemon")
                shown = self._shown_choice(side, k)
                bodies[side.id] = self._move_request(side, shown)
                if shown.switch is not None:
                    choices[side.id] = f"switch {self._position(side, shown.switch)}"
                elif shown.move is not None:
                    choices[side.id] = f"move {shown.move}" + (" terastallize" if shown.tera else "")
                else:
                    self.notes[f"hidden: {shown.hidden}"] += 1
        else:
            answers = {side.id: self._replacement(side, k) for side in self.sides.values()}
            asked = {side for side, (name, _) in answers.items() if name is not None} or self._unanswered_switch(update)
            for side_id in asked:
                name, revived = answers[side_id]
                side = self.sides[side_id]
                side.active.reviving = revived
                bodies[side_id] = {"forceSwitch": [True]}
                if name is not None:
                    choices[side_id] = f"switch {self._position(side, name)}"
        if not bodies:
            raise Unusable(f"update {k} asks nothing: {update[-1] if update else ''!r}")
        for side in self.sides.values():
            self.rqid += 1
            body = bodies.get(side.id, {"wait": True})
            if len(bodies) == 1 and side.id in bodies:
                body["noCancel"] = True
            side.request(body, choices[side.id], self.rqid)
            if side.active is not None:
                side.active.reviving = False

    @staticmethod
    def _position(side: Side, name: str) -> int:
        mon = side.by_name.get(name)
        if mon is None:
            raise Unusable(f"{side.id}: {name} is not in its team")
        return side.mons.index(mon) + 1

    def run(self) -> None:
        for k, update in enumerate(self.updates):
            end = next((i for i, line in enumerate(update) if line.startswith("|win|") or line == "|tie"), None)
            body, rest = (update, []) if end is None else (update[:end], update[end:])
            if rest and body and body[-1] == "|":
                body, rest = body[:-1], ["|", *rest]
            for line in body:
                self._emit(line)
            # A battle won by the last faint asks nothing more; one given up was waiting for choices
            over = end is not None and any(side.beaten for side in self.sides.values())
            before_start = "|start" not in self.public and not any(line.startswith("|teampreview") for line in body)
            last = k == len(self.updates) - 1 and end is None
            if not over and not before_start and not last:
                self._ask(k, body)
            for line in rest:
                self._emit(line)


def rebuild(replay: Replay, teams: Dict[str, Sequence[dict]]) -> Rebuilt:
    """`replay` (resim.read_replay) as each player saw it, given both `teams`: side -> its six sets
    (Pokemon). Raises Unusable. A side with a Pokemon that has Illusion gets no lines."""
    names = {side: replay.name(side) for side in SIDES}
    battle = Rebuilder(replay.log, names, teams)
    if not any(line.startswith("|win|") or line == "|tie" for line in battle.updates[-1]):
        raise Unusable("the battle has no end")
    battle.run()
    problems = {side: "illusion" for side in SIDES if any(has_illusion(spec["species"]) for spec in teams[side])}
    return Rebuilt(replay, "ok", omniscient=battle.public, problems=problems, notes=battle.notes,
                   sides={side: [] if side in problems else battle.sides[side].lines for side in SIDES},
                   requests={side: [] if side in problems else battle.sides[side].requests for side in SIDES})


# --------------------------------------------------------------------------
# check: against re-simulated random battles
# --------------------------------------------------------------------------
def real_teams(res: Resim) -> Dict[str, List[dict]]:
    """Both sides' real sets, from the first request of a re-simulation."""
    out = {}
    for side in SIDES:
        line = next(res.sides[side][record["line"]] for record in res.requests[side])
        out[side] = [{
            "species": mon["details"].split(",")[0], "details": mon["details"], "item": mon["item"],
            "ability": mon["baseAbility"], "tera": mon["teraType"], "moves": mon["moves"],
            "stats": {**mon["stats"], "hp": int(mon["condition"].split("/")[1].split(" ")[0])},
        } for mon in json.loads(line[len("|request|"):])["side"]["pokemon"]]
    return out


def compare_requests(real: dict, ours: dict) -> List[str]:
    """What differs between two requests, but for HP within what a percentage hides."""
    out = []
    kind = lambda request: next((k for k in ("wait", "forceSwitch", "teamPreview") if request.get(k)), "move")
    if kind(real) != kind(ours):
        return [f"kind: {kind(real)} read as {kind(ours)}"]
    if kind(real) == "move":
        one, two = real["active"][0], ours["active"][0]
        usable = lambda active: sorted(move["id"] for move in active["moves"] if not move.get("disabled"))
        if usable(one) != usable(two):
            out.append("usable moves")
        for key in ("trapped", "canTerastallize"):
            if bool(one.get(key)) != bool(two.get(key)):
                out.append(key)
    mons, others = real["side"]["pokemon"], ours["side"]["pokemon"]
    if [mon["ident"] for mon in mons] != [mon["ident"] for mon in others]:
        return out + ["team order"]
    for mon, other in zip(mons, others):
        out += [f"pokemon {key}" for key in ("details", "moves", "item", "ability", "baseAbility", "stats",
                                             "terastallized", "reviving", "active") if mon[key] != other[key]]
        hp, their_hp = (int(m["condition"].split("/")[0].split(" ")[0]) for m in (mon, other))
        full = int(mon["condition"].split("/")[1].split(" ")[0]) if "/" in mon["condition"] else 1
        hides = 0.02 if hp > 0.98 * full else 0.011        # "99" is anything between 98% and full
        if abs(hp - their_hp) > max(1.5, hides * full):
            out.append("pokemon hp")
        if mon["condition"].partition(" ")[2] != other["condition"].partition(" ")[2]:
            out.append("pokemon status")
    return out


def cmd_check(args) -> None:
    import numpy as np

    from human_data import load_encoder
    from resim import answered_choices, read_replay, replay_files, resimulate, side_decisions
    from showdown_versions import ShowdownVersions

    paths, _ = replay_files(args.replays)
    paths = paths[:: max(1, len(paths) // args.limit)][: args.limit] if args.limit else paths
    encoder, _, _ = load_encoder(args.encoder_from)
    counts, differences, examples = Counter(), Counter(), {}
    arrays: Dict[str, List[float]] = defaultdict(list)
    for res in resimulate([read_replay(path) for path in paths], ShowdownVersions(), args.workers):
        if not res.ok:
            counts["not re-simulated"] += 1
            continue
        counts["battles"] += 1
        try:
            ours = rebuild(res.replay, real_teams(res))
        except Unusable as exc:
            counts["battles not rebuilt"] += 1
            examples.setdefault("not rebuilt", f"{res.replay.id}: {exc}")
            continue
        for note, number in ours.notes.items():
            differences[f"note: {note}"] += number
        for side in SIDES:
            if side in ours.problems:
                counts["sides with an Illusion"] += 1
                continue
            counts["sides"] += 1
            real_requests, our_requests = res.requests[side], ours.requests[side]
            if len(real_requests) != len(our_requests):
                counts["sides with other requests"] += 1
                examples.setdefault("other requests", f"{res.replay.id} {side}: {len(real_requests)} "
                                                      f"are {len(our_requests)}")
                continue
            for one, two in zip(real_requests, our_requests):
                counts["requests"] += 1
                problems = compare_requests(json.loads(res.sides[side][one["line"]][9:]),
                                            json.loads(ours.sides[side][two["line"]][9:]))
                counts["requests that differ"] += bool(problems)
                for problem in set(problems):
                    differences[problem] += 1
                    examples.setdefault(problem, f"{res.replay.id} {side} line {two['line']}")
                if one["wait"]:
                    continue
                counts["choices"] += one["choice"] is not None
                if two["choice"] is None:
                    counts["choices hidden"] += one["choice"] is not None
                elif one["choice"] != two["choice"]:
                    counts["choices read wrong"] += 1
                    examples.setdefault("wrong choice", f"{res.replay.id} {side} line {two['line']}: "
                                                        f"{one['choice']} read as {two['choice']}")
            if not args.encode:
                continue
            real, rebuilt = (side_decisions(r.sides[side], res.replay.name(side), {"s": encoder}, res.replay.id)
                             for r in (res, ours))
            counts["poke-env errors, real"] += len(real["parse_errors"])
            counts["poke-env errors, rebuilt"] += len(rebuilt["parse_errors"])
            if rebuilt["parse_errors"]:
                examples.setdefault("poke-env error", f"{res.replay.id} {side}: {rebuilt['parse_errors'][0]}")
            counts["stray decisions"] += answered_choices(rebuilt["decisions"], our_requests)[1]
            if len(real["decisions"]) != len(rebuilt["decisions"]):
                counts["sides with other decisions"] += 1
                continue
            for one, two in zip(real["decisions"], rebuilt["decisions"]):
                counts["decisions"] += 1
                same = True
                for name, array in one["obs"]["s"].items():
                    gap = np.abs(array.astype(np.float64) - two["obs"]["s"][name].astype(np.float64)).max()
                    arrays[name].append(gap)
                    same &= gap <= (0.011 if array.dtype.kind == "f" else 0)
                counts["decisions encoded the same"] += bool(same)
    print("\n".join(f"{name}: {number}" for name, number in counts.items()))
    print("\nwhat differs (requests), and where the rules gave way:")
    print("\n".join(f"  {number:6d}  {name}" for name, number in differences.most_common()))
    if arrays:
        print("\narrays that differ by more than HP rounding (share of the decisions):")
        for name, gaps in arrays.items():
            print(f"  {name:12s} {np.mean(np.asarray(gaps) > 0.011):.2%}")
    print("\nexamples:")
    print("\n".join(f"  {name}: {text}" for name, text in examples.items()))


def main(argv: Optional[List[str]] = None) -> None:
    logging.basicConfig(level=logging.WARNING)
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="command", required=True)
    check = commands.add_parser("check", help="random battles rebuilt from their public log, against the truth")
    check.add_argument("replays", nargs="+", type=Path)
    check.add_argument("--limit", type=int, default=200, help="battles, spread over the replays (0: all)")
    check.add_argument("--workers", type=int, default=2)
    check.add_argument("--encoder-from", help="as in human_data.py")
    check.add_argument("--encode", action="store_true", help="compare what poke-env and the encoder make of them too")
    cmd_check(parser.parse_args(argv))


if __name__ == "__main__":
    main()
