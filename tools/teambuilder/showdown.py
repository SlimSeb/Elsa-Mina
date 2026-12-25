"""
Showdown's dex and team validator, through Node (showdown.js).

    python showdown.py update      # build Showdown's current version and use it from now on

The OU banlist changes with suspect tests, so an old checkout accepts banned teams: run `update` now
and then. Checkouts are the ones tools/gladion re-simulates replays on (showdown_versions.py).
"""

from __future__ import annotations

import json
import re
import subprocess
import sys
from functools import lru_cache
from pathlib import Path
from typing import Dict, List

HERE = Path(__file__).resolve().parent
DATA = HERE / "data"
SCRIPT = HERE / "showdown.js"
GLADION = HERE.parent / "gladion"
DEFAULT_FORMAT = "gen9ou"


def to_id(name: str) -> str:
    return re.sub(r"[^a-z0-9]", "", name.lower())


def checkout() -> Path:
    """The Showdown checkout `update` chose."""
    record = DATA / "showdown.json"
    if not record.exists():
        raise SystemExit("no Showdown checkout yet: run `python showdown.py update`")
    return Path(json.loads(record.read_text())["path"])


def update() -> Path:
    sys.path.insert(0, str(GLADION))
    from showdown_versions import REMOTE, ShowdownVersions

    listed = subprocess.run(["git", "ls-remote", REMOTE, "HEAD"], capture_output=True, text=True, check=True)
    commit = listed.stdout.split()[0]
    path = ShowdownVersions().ensure(commit)
    DATA.mkdir(exist_ok=True)
    (DATA / "showdown.json").write_text(json.dumps({"commit": commit, "path": str(path)}, indent=1))
    return path


def _node(command: str, fmt: str, stdin: str = "") -> object:
    done = subprocess.run(["node", str(SCRIPT), str(checkout()), command, fmt], input=stdin,
                          capture_output=True, text=True, timeout=300)
    if done.returncode != 0:
        raise RuntimeError(f"showdown.js {command} failed: {done.stderr.strip()[-2000:]}")
    return json.loads(done.stdout)


@lru_cache(maxsize=None)
def load_dex(fmt: str = DEFAULT_FORMAT) -> "Dex":
    return Dex(_node("dex", fmt))


def validate(teams: List[List[dict]], fmt: str = DEFAULT_FORMAT) -> List[List[str]]:
    """Each team's problems, as Showdown's teambuilder words them: an empty list is a legal team."""
    return _node("validate", fmt, json.dumps(teams)) if teams else []


class Dex:
    """Names, abilities, move categories and bans in one format, all by Showdown id."""

    def __init__(self, tables: Dict[str, dict]) -> None:
        self.species = tables["species"]
        self.moves = tables["moves"]
        self.items = tables["items"]
        self.abilities = tables["abilities"]
        self.natures = tables["natures"]

    def canonical(self, name: str) -> str:
        """The species a team slot counts as: team preview's "Zamazenta-*" is Zamazenta, and formes
        that only look different (Keldeo-Resolute) are their base."""
        entry = self.species.get(to_id(name.replace("-*", "")))
        return entry["canonical"] if entry else name

    def base(self, name: str) -> str:
        entry = self.species.get(to_id(name.replace("-*", "")))
        return entry["base"] if entry else name

    def can_have(self, species: str, ability: str) -> bool:
        entry = self.species.get(to_id(species))
        return entry is not None and to_id(ability) in entry["abilities"]


if __name__ == "__main__":
    if sys.argv[1:] != ["update"]:
        raise SystemExit(__doc__)
    print(update())
