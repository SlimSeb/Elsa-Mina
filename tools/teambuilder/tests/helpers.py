"""A tiny dex, so that the tests need neither Node nor Showdown."""

from showdown import Dex, to_id

SPECIES = {
    "Gholdengo": ["Good as Gold"], "Great Tusk": ["Protosynthesis"], "Ferrothorn": ["Iron Barbs", "Anticipation"],
    "Zoroark-Hisui": ["Illusion"], "Porygon2": ["Trace", "Download"], "Ditto": ["Limber", "Imposter"],
    "Pelipper": ["Drizzle"], "Zapdos": ["Static", "Pressure"], "Kingambit": ["Supreme Overlord", "Defiant"],
    "Urshifu": ["Unseen Fist"], "Urshifu-Rapid-Strike": ["Unseen Fist"], "Keldeo": ["Justified"],
}
MOVES = {
    "Shadow Ball": "Special", "Trick": "Status", "Recover": "Status", "Make It Rain": "Special",
    "Headlong Rush": "Physical", "Rapid Spin": "Physical", "Ice Spinner": "Physical", "Stealth Rock": "Status",
    "Sleep Talk": "Status", "Poltergeist": "Physical", "Knock Off": "Physical", "Outrage": "Physical",
    "Swords Dance": "Status", "Surf": "Special", "Hurricane": "Special", "Body Press": "Physical",
    "Transform": "Status",
}
ITEMS = ["Leftovers", "Choice Scarf", "Choice Band", "Choice Specs", "Assault Vest", "Rocky Helmet", "Air Balloon"]


def make_dex() -> Dex:
    species = {to_id(name): {"name": name, "num": number, "canonical": name, "base": name.replace("-Rapid-Strike", ""),
                             "abilities": [to_id(ability) for ability in abilities], "banned": False,
                             "moves": ["transform"] if name == "Ditto" else [to_id(move) for move in MOVES],
                             "requiredItems": [], "requiredTera": None}
               for number, (name, abilities) in enumerate(SPECIES.items(), 1)}
    species["keldeoresolute"] = {**species["keldeo"], "name": "Keldeo-Resolute"}
    stats = {"Physical": "atk", "Special": "spa", "Status": None}
    moves = {to_id(name): {"name": name, "category": category, "banned": False,
                           "attackStat": "def" if name == "Body Press" else stats[category]}
             for name, category in MOVES.items()}
    return Dex({
        "species": species, "moves": moves,
        "items": {to_id(name): {"name": name, "banned": False, "choice": name.startswith("Choice")} for name in ITEMS},
        "abilities": {to_id(ability): {"name": ability, "banned": False}
                      for abilities in SPECIES.values() for ability in abilities},
        "natures": {"jolly": {"name": "Jolly", "plus": "spe", "minus": "spa"},
                    "timid": {"name": "Timid", "plus": "spe", "minus": "atk"},
                    "adamant": {"name": "Adamant", "plus": "atk", "minus": "spa"}},
    })


def make_team(*species: str, player: str = "ann", first: float = 1765000000.0, **details) -> dict:
    """A team as in teams.jsonl; `details` go to its first Pokemon."""
    slots = [{"species": name, "item": None, "ability": None, "tera": None, "moves": [], "seen": True} for name in species]
    slots[0].update(details)
    return {"player": player, "first": first, "last": first, "rating": 1700, "games": 1, "wins": 1,
            "illusion": False, "team": slots}
