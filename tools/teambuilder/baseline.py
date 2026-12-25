"""
Teams from usage statistics, without a trained model: the baseline a model has to beat.

    python baseline.py                                  # one team
    python baseline.py "Gholdengo, Great Tusk" -n 3     # three teams around a core

Species are added one at a time, weighted by their usage and by how much more often than chance they
are used with those already there. Each then gets one of its Smogon analysis sets, its options weighted
by usage, or, without an analysis, a set drawn from usage alone. Showdown's validator has the last word.
"""

from __future__ import annotations

import argparse
import math
import random
from typing import Dict, List, Optional, Sequence

from showdown import DEFAULT_FORMAT, Dex, load_dex, to_id, validate
from stats import DEFAULT_CUTOFF, Usage, load_analysis_sets, load_usage

TEAM_SIZE = 6
SMOOTHING = 200.0       # sets' worth of "no better than chance" added to each teammate count
SYNERGY = 0.8           # exponent on the teammate lifts (chosen by evaluate.py)
MIN_SHARE = 0.002       # species rarer than this are only used when asked for
REPEATED_ROLE = 0.05    # weight of a move one Pokemon per team is enough for, once the team has it
ONE_PER_TEAM = {"stealthrock", "spikes", "toxicspikes", "stickyweb", "defog", "rapidspin", "mortalspin",
                "tidyup", "trickroom", "auroraveil", "reflect", "lightscreen", "healingwish"}
TRICKS = {"trick", "switcheroo"}
STATS = ("hp", "atk", "def", "spa", "spd", "spe")
ATTEMPTS = 20


def weighted_choice(rng: random.Random, weights: Dict[str, float]) -> Optional[str]:
    options = [(option, weight) for option, weight in weights.items() if weight > 0]
    if not options:
        return None
    return rng.choices([option for option, _ in options], [weight for _, weight in options])[0]


def as_list(value) -> list:
    return value if isinstance(value, list) else [value]


def fits_item(dex: Dex, move: str, item: Optional[str]) -> bool:
    if item is None:
        return True
    category = dex.moves[move]["category"]
    if item == "assaultvest":
        return category != "Status"
    if not dex.items[item]["choice"]:
        return True
    if category == "Status":
        return move in TRICKS
    return not (item == "choiceband" and category == "Special" or item == "choicespecs" and category == "Physical")


class TeamBuilder:
    def __init__(self, usage: Usage, analysis_sets: Dict[str, Dict[str, dict]], dex: Dex,
                 synergy: float = SYNERGY, fmt: str = DEFAULT_FORMAT) -> None:
        self.usage = usage
        self.analysis_sets = analysis_sets
        self.dex = dex
        self.synergy = synergy
        self.fmt = fmt

    # ---- species
    def log_scores(self, team: Sequence[str], min_share: float = 0.0) -> Dict[str, float]:
        """How well each species completes `team`: log usage plus the log lift with each teammate."""
        usage = self.usage
        taken = {usage.nums[species] for species in team if species in usage.nums}
        scores = {}
        for candidate, share in usage.share.items():
            if usage.nums[candidate] in taken or share < min_share:
                continue
            score = math.log(share)
            for species in team:
                if species in usage.weight:
                    weight = usage.weight[species]
                    together = usage.teammates[species].get(candidate, 0.0)
                    smoothed = (together * weight + SMOOTHING * share) / (weight + SMOOTHING)
                    score += self.synergy * math.log(smoothed / share)
            scores[candidate] = score
        return scores

    def complete_species(self, core: Sequence[str], rng: random.Random, temperature: float = 1.0) -> List[str]:
        team = list(core)
        while len(team) < TEAM_SIZE:
            scores = self.log_scores(team, MIN_SHARE)
            best = max(scores.values())
            team.append(weighted_choice(rng, {species: math.exp((score - best) / temperature)
                                              for species, score in scores.items()}))
        return team

    # ---- sets
    def build_set(self, species: str, rng: random.Random, team_moves: set) -> dict:
        details = self.usage.details[species]
        analyses = self._usable_analyses(species)
        chosen = weighted_choice(rng, {name: self._analysis_weight(analysis, details)
                                       for name, analysis in analyses.items()})
        built = (self._from_analysis(analyses[chosen], details, rng, team_moves) if chosen
                 else self._from_usage(details, rng, team_moves))
        built["ability"] = built.get("ability") or weighted_choice(rng, details["abilities"])
        return self.finish_set(species, built)

    def finish_set(self, species: str, built: dict) -> dict:
        """A set in ids (moves, item, ability, tera, nature, evs, maybe ivs) as Showdown's validator reads it."""
        attack_stats = {self.dex.moves[move]["attackStat"] for move in built["moves"]}
        ivs = {stat: 31 for stat in STATS}
        if "atk" not in attack_stats:
            ivs["atk"] = 0  # less damage from Foul Play and confusion
        ivs.update(built.get("ivs") or {})
        event_ivs = self.dex.species[to_id(species)].get("eventIvs") or {}
        # Hyper Training makes any IV 31, but a lower one must be the event's
        ivs = {stat: value if value == 31 else event_ivs.get(stat, value) for stat, value in ivs.items()}
        return {
            "name": "", "species": species,
            "item": self.dex.items[built["item"]]["name"] if built["item"] else "",
            "ability": self.dex.abilities[built["ability"]]["name"],
            "moves": [self.dex.moves[move]["name"] for move in built["moves"]],
            "nature": built["nature"], "evs": built["evs"], "ivs": ivs,
            "teraType": built["tera"].capitalize(), "level": 100, "gender": "",
        }

    def _usable_analyses(self, species: str) -> Dict[str, dict]:
        """The species' analysis sets, as ids, without the options banned since they were written."""
        usable = {}
        for name, analysis in self.analysis_sets.get(species, {}).items():
            slots = [[move for move in map(to_id, as_list(slot)) if self._allowed(self.dex.moves, move)]
                     for slot in analysis.get("moves", [])]
            items = [item for item in map(to_id, as_list(analysis.get("item", [])))
                     if self._allowed(self.dex.items, item)]
            if slots and items and all(slots) and "evs" in analysis and "nature" in analysis:
                usable[name] = {**analysis, "moves": slots, "item": items}
        return usable

    @staticmethod
    def _allowed(table: Dict[str, dict], name: str) -> bool:
        return name in table and not table[name]["banned"]

    @staticmethod
    def _analysis_weight(analysis: dict, details: Dict[str, Dict[str, float]]) -> float:
        """How common the set looks: the share of its items times the mean share of its moves' slots."""
        total = sum(details["items"].values()) or 1.0
        items = sum(details["items"].get(item, 0.0) for item in analysis["item"]) / total
        slots = [min(1.0, sum(details["moves"].get(move, 0.0) for move in slot) / total)
                 for slot in analysis["moves"]]
        return (items + 1e-4) * math.exp(sum(math.log(slot + 1e-4) for slot in slots) / len(slots))

    @staticmethod
    def _by_usage(options: Sequence[str], counts: Dict[str, float]) -> Dict[str, float]:
        floor = 0.01 * (sum(counts.values()) or 1.0)
        return {option: counts.get(option, 0.0) + floor for option in options}

    @staticmethod
    def _team_weight(move: str, team_moves: set) -> float:
        return REPEATED_ROLE if move in ONE_PER_TEAM and move in team_moves else 1.0

    def _from_analysis(self, analysis: dict, details: dict, rng: random.Random, team_moves: set) -> dict:
        moves: List[str] = []
        for slot in sorted(analysis["moves"], key=len):  # a move fixed in one slot is no option in another
            weights = self._by_usage([move for move in slot if move not in moves], details["moves"])
            move = weighted_choice(rng, {option: weight * self._team_weight(option, team_moves)
                                         for option, weight in weights.items()})
            if move:
                moves.append(move)
        teras = [to_id(tera) for tera in as_list(analysis.get("teratypes", []))] or list(details["teras"])
        evs = rng.choice(as_list(analysis["evs"]))
        ability = [to_id(option) for option in as_list(analysis.get("ability", []))]
        return {
            "moves": moves,
            "item": weighted_choice(rng, self._by_usage(analysis["item"], details["items"])),
            "tera": weighted_choice(rng, self._by_usage(teras, details["teras"])),
            "ability": weighted_choice(rng, self._by_usage(ability, details["abilities"])),
            "nature": as_list(analysis["nature"])[0],
            "evs": {stat: evs.get(stat, 0) for stat in STATS},
            "ivs": as_list(analysis["ivs"])[0] if analysis.get("ivs") else None,
        }

    def _from_usage(self, details: dict, rng: random.Random, team_moves: set) -> dict:
        """The item first, then moves that make sense with it, then a spread that makes sense with both."""
        item = weighted_choice(rng, details["items"])
        moves: List[str] = []
        while len(moves) < 4:
            move = weighted_choice(rng, {
                option: weight * self._team_weight(option, team_moves)
                for option, weight in details["moves"].items()
                if option not in moves and self._fits_item(option, item)})
            if move is None:
                break
            moves.append(move)
        spreads = {spread: weight for spread, weight in details["spreads"].items() if self._fits_moves(spread, moves)}
        nature, evs = (weighted_choice(rng, spreads) or weighted_choice(rng, details["spreads"])).split(":")
        return {"moves": moves, "item": item, "tera": weighted_choice(rng, details["teras"]), "nature": nature,
                "evs": dict(zip(STATS, map(int, evs.split("/"))))}

    def _fits_item(self, move: str, item: Optional[str]) -> bool:
        return fits_item(self.dex, move, item)

    def _fits_moves(self, spread: str, moves: Sequence[str]) -> bool:
        nature_name, evs = spread.split(":")
        nature = self.dex.natures[to_id(nature_name)]
        values = dict(zip(STATS, map(int, evs.split("/"))))
        used = {self.dex.moves[move]["attackStat"] for move in moves}
        return all((nature.get("minus") != stat if stat in used
                    else nature.get("plus") != stat and values[stat] < 100) for stat in ("atk", "spa"))

    # ---- teams
    def build(self, count: int, core: Sequence[str] = (), seed: Optional[int] = None,
              temperature: float = 1.0) -> List[List[dict]]:
        """`count` legal teams: the ones Showdown refuses are drawn again, a few times."""
        rng = random.Random(seed)
        teams: List[List[dict]] = []
        for _ in range(ATTEMPTS):
            drawn = [self._draw(core, rng, temperature) for _ in range(count - len(teams))]
            # the validator fills in and normalizes what it checks: it works on its own copy
            teams += [team for team, problems in zip(drawn, validate(drawn, self.fmt)) if not problems]
            if len(teams) == count:
                return teams
        raise RuntimeError(f"only {len(teams)} legal teams out of {count} after {ATTEMPTS} attempts")

    def _draw(self, core: Sequence[str], rng: random.Random, temperature: float) -> List[dict]:
        team: List[dict] = []
        team_moves: set = set()
        for species in self.complete_species(core, rng, temperature):
            built = self.build_set(species, rng, team_moves)
            team_moves.update(map(to_id, built["moves"]))
            team.append(built)
        return team

    def resolve_core(self, names: Sequence[str]) -> List[str]:
        core = []
        for name in names:
            species = self.dex.canonical(name)
            if species not in self.usage.share:
                raise ValueError(f"{name}: unknown, banned or never used in {self.fmt}")
            core.append(species)
        if len({self.usage.nums[species] for species in core}) < len(core):
            raise ValueError("the same species twice")
        if len(core) > TEAM_SIZE:
            raise ValueError(f"more than {TEAM_SIZE} species")
        return core


STAT_LABELS = dict(zip(STATS, ("HP", "Atk", "Def", "SpA", "SpD", "Spe")))


def export_team(team: Sequence[dict]) -> str:
    """The team as text, as Showdown's teambuilder imports it."""
    blocks = []
    for built in team:
        lines = [built["species"] + (f" @ {built['item']}" if built["item"] else ""),
                 f"Ability: {built['ability']}", f"Tera Type: {built['teraType']}"]
        evs = " / ".join(f"{value} {STAT_LABELS[stat]}" for stat, value in built["evs"].items() if value)
        if evs:
            lines.append(f"EVs: {evs}")
        lines.append(f"{built['nature']} Nature")
        ivs = " / ".join(f"{value} {STAT_LABELS[stat]}" for stat, value in built["ivs"].items() if value != 31)
        if ivs:
            lines.append(f"IVs: {ivs}")
        blocks.append("\n".join(lines + [f"- {move}" for move in built["moves"]]))
    return "\n\n".join(blocks)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("core", nargs="?", default="", help="species to build around, separated by commas")
    parser.add_argument("-n", "--count", type=int, default=1)
    parser.add_argument("--seed", type=int)
    parser.add_argument("--temperature", type=float, default=1.0, help="below 1: more standard, above: more original")
    parser.add_argument("--month", help="usage month, YYYY-MM (default: the last one published)")
    parser.add_argument("--cutoff", type=int, default=DEFAULT_CUTOFF, help="usage rating cutoff: 0, 1500, 1695 or 1825")
    args = parser.parse_args()
    dex = load_dex()
    builder = TeamBuilder(load_usage(dex, month=args.month, cutoff=args.cutoff), load_analysis_sets(), dex)
    try:
        core = builder.resolve_core([name.strip() for name in args.core.split(",") if name.strip()])
    except ValueError as error:
        parser.error(str(error))
    print("\n\n\n".join(export_team(team) for team in builder.build(args.count, core, args.seed, args.temperature)))


if __name__ == "__main__":
    main()
