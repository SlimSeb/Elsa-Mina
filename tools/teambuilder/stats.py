"""
Smogon's monthly usage statistics and analysis sets, downloaded once into data/.

- Usage ("chaos" files): how often each species is used, with whom, and how often each has each move,
  item, ability, Tera type and spread. Separate frequencies: they don't say which go together.
- Analysis sets (data.pkmn.cc): the sets Smogon's analyses recommend, which do go together, for the
  species that have an analysis.
"""

from __future__ import annotations

import json
import time
import urllib.error
import urllib.request
from datetime import date
from pathlib import Path
from typing import Dict, List, Optional

from showdown import DATA, DEFAULT_FORMAT, Dex

USAGE_URL = "https://www.smogon.com/stats/{month}/chaos/{fmt}-{cutoff}.json"
SETS_URL = "https://pkmn.github.io/smogon/data/sets/{fmt}.json"
USER_AGENT = "teambuilder/1.0"
DEFAULT_CUTOFF = 1695
SETS_MAX_AGE = 7 * 86400  # analyses are edited, a month's usage never changes


def _download(url: str, path: Path, max_age: Optional[float] = None) -> dict:
    fresh = path.exists() and (max_age is None or time.time() - path.stat().st_mtime < max_age)
    if not fresh:
        request = urllib.request.Request(url, headers={"User-Agent": USER_AGENT})
        with urllib.request.urlopen(request, timeout=60) as response:
            content = response.read()
        json.loads(content)  # never cache an error page
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(content)
    return json.loads(path.read_text())


def previous_months(today: date, count: int = 2) -> List[str]:
    months = []
    year, month = today.year, today.month
    for _ in range(count):
        year, month = (year - 1, 12) if month == 1 else (year, month - 1)
        months.append(f"{year}-{month:02d}")
    return months


def load_usage(dex: Dex, fmt: str = DEFAULT_FORMAT, month: Optional[str] = None,
               cutoff: int = DEFAULT_CUTOFF) -> "Usage":
    """One month's usage; without `month`, the last one published (it comes out early the next month)."""
    months = [month] if month else previous_months(date.today())
    for candidate in months:
        url = USAGE_URL.format(month=candidate, fmt=fmt, cutoff=cutoff)
        try:
            return Usage(_download(url, DATA / "stats" / f"{candidate}-{fmt}-{cutoff}.json"), dex, candidate)
        except urllib.error.HTTPError as error:
            if error.code != 404:
                raise
    raise SystemExit(f"no {fmt} usage at cutoff {cutoff} for {' or '.join(months)}")


def load_analysis_sets(fmt: str = DEFAULT_FORMAT) -> Dict[str, Dict[str, dict]]:
    return _download(SETS_URL.format(fmt=fmt), DATA / "stats" / f"sets-{fmt}.json", SETS_MAX_AGE)


class Usage:
    """A month of usage, without what the format bans today (it can be banned since)."""

    def __init__(self, chaos: dict, dex: Dex, month: str = "") -> None:
        self.month = month
        self.share: Dict[str, float] = {}      # species -> share of teams using it
        self.teammates: Dict[str, Dict[str, float]] = {}  # species -> teammate -> P(teammate | species)
        self.weight: Dict[str, float] = {}     # species -> (rating weighted) number of sets seen
        self.details: Dict[str, Dict[str, Dict[str, float]]] = {}
        self.nums: Dict[str, int] = {}
        by_name = {entry["name"]: entry for entry in dex.species.values()}
        for name, entry in chaos["data"].items():
            species = by_name.get(name)
            weight = sum(entry["Abilities"].values())
            if species is None or species["banned"] or weight <= 0 or entry["usage"] <= 0:
                continue
            self.share[name] = entry["usage"]
            self.weight[name] = weight
            self.nums[name] = species["num"]
            self.teammates[name] = {mate: count / weight for mate, count in entry["Teammates"].items()}
            self.details[name] = {
                "moves": self._known(entry["Moves"], dex.moves),
                "items": self._known(entry["Items"], dex.items),
                "abilities": self._known(entry["Abilities"], dex.abilities),
                "teras": {tera: count for tera, count in entry["Tera Types"].items() if tera and tera != "nothing"},
                "spreads": entry["Spreads"],
            }

    @staticmethod
    def _known(counts: Dict[str, float], table: Dict[str, dict]) -> Dict[str, float]:
        return {name: count for name, count in counts.items()
                if count > 0 and name in table and not table[name]["banned"]}
