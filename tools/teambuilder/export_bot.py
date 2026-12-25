"""
Everything the C# bot needs, in one folder: the two networks, the token spec, and the data around them.

    python export_bot.py --ckpt runs/base/best.pt --win runs/win/best.pt \\
        --out ../../src/ElsaMina.Commands/Models/TeamBuilderV1 [--fixtures ../../test/.../TeamBuilderV1.json]

- teambuilder.onnx, teambuilder_win_encoder.onnx (a team to 6 vectors), teambuilder_win_compare.onnx (two encoded
  teams to a logit, so that the reference teams are encoded once), teambuilder_spec.json: they only change with
  the weights.
- teambuilder_data.json: Showdown's rules and Smogon's last month, applied to the vocabulary (what each species
  may hold, the usage correction of each value, analysis sets, spreads), and real teams to measure a team
  against. After a ban or a new month: `showdown.py update`, then this with --data-only. No retraining.

--fixtures writes what Python answers at temperature 0, which the C# port must answer too.
"""

from __future__ import annotations

import argparse
import json
import random
from pathlib import Path
from typing import List

import numpy as np
import torch

from baseline import STATS, as_list
from export_onnx import OPSET, export, onnx_logits, session
from generate import Generator
from model import load_checkpoint
from showdown import DATA, DEFAULT_FORMAT, to_id
from splits import distinct_sixes, known_fields, load_split, six_of
from tokens import ITEM, MOVE, N_TOKENS, SPECIES, TERA
from win_model import WinModel, load_win_model

DATA_VERSION = 1
SPREADS = 12            # most used spreads kept per species
OPPONENTS = 200
MAX_DIFFERENCE = 1e-4     # logit, between PyTorch and ONNX Runtime
ENCODER_FILE, COMPARE_FILE = "teambuilder_win_encoder.onnx", "teambuilder_win_compare.onnx"


class WinEncoder(torch.nn.Module):
    def __init__(self, model: WinModel) -> None:
        super().__init__()
        self.model = model

    def forward(self, tokens: torch.Tensor) -> torch.Tensor:
        return self.model.encode(tokens)


def export_win(model: WinModel, out: Path) -> None:
    model = model.to("cpu").eval()
    tokens = torch.randint(0, model.encoder.cfg.vocab_size, (2, N_TOKENS))
    with torch.no_grad():
        encoded = model.encode(tokens)
    for file, network, example, inputs, output in (
            # eval() on the wrapper too: the export puts its mode back on the model when done, dropout included
            (ENCODER_FILE, WinEncoder(model).eval(), (tokens,), ["tokens"], "encoded"),
            (COMPARE_FILE, model, (encoded, encoded.flip(0)), ["one", "two"], "logit")):
        torch.onnx.export(network, example, str(out / file), input_names=inputs, output_names=[output],
                          dynamic_axes={name: {0: "batch"} for name in (*inputs, output)}, opset_version=OPSET, dynamo=False)


class WinSessions:
    """The two exported networks: P(first wins) for each pair, at equal ratings."""

    def __init__(self, folder: Path) -> None:
        self.encoder, self.compare = session(folder / ENCODER_FILE), session(folder / COMPARE_FILE)

    def logits(self, one: np.ndarray, two: np.ndarray) -> np.ndarray:
        encoded = [self.encoder.run(None, {"tokens": tokens})[0] for tokens in (one, two)]
        return self.compare.run(None, dict(zip(("one", "two"), encoded)))[0]


def species_data(generator: Generator, name: str) -> dict:
    """What the generation loop adds to each field's logits for a species (values absent are forbidden),
    and where its spread and ability come from."""
    vocab, dex, builder = generator.filler.vocab, generator.dex, generator.builder
    entry, scores = dex.species[to_id(name)], generator.filler._scores(name)
    allowed = lambda field: {str(vocab.ranges[field][0] + int(index)): round(float(scores[field][index]), 4)
                             for index in np.flatnonzero(np.isfinite(scores[field]))}
    details = builder.usage.details.get(name, {})
    total = sum(details.get("abilities", {}).values()) or 1.0
    analyses = []
    for analysis in builder._usable_analyses(name).values():
        ivs = as_list(analysis["ivs"])[0] if analysis.get("ivs") else None
        analyses.append({
            "moves": analysis["moves"], "items": analysis["item"],
            "teras": [to_id(tera) for tera in as_list(analysis.get("teratypes", []))],
            "abilities": [to_id(ability) for ability in as_list(analysis.get("ability", []))],
            "natures": as_list(analysis["nature"]),
            "evs": [[evs.get(stat, 0) for stat in STATS] for evs in as_list(analysis["evs"])],
            "ivs": [ivs.get(stat) for stat in STATS] if ivs else None})
    spreads = sorted(details.get("spreads", {}).items(), key=lambda pair: -pair[1])[:SPREADS]
    events = entry["eventIvs"]
    return {
        "name": entry["name"], "number": entry["num"], "token": vocab.id(SPECIES, name),
        "generated": bool(name in vocab.ids[SPECIES]),
        "items": allowed(ITEM), "teras": allowed(TERA), "moves": allowed(MOVE), "all_moves": entry["moves"],
        "required_item": next(iter(entry["requiredItems"]), None), "required_tera": entry["requiredTera"],
        "abilities": {ability: round(details.get("abilities", {}).get(ability, 0.0) / total, 4)
                      for ability in dict.fromkeys(entry["abilities"]) if not dex.abilities[ability]["banned"]},
        "analyses": analyses,
        "spreads": {spread: round(weight / total, 5) for spread, weight in spreads},
        "event_ivs": [events.get(stat, 31) for stat in STATS] if events else None}


def without_abilities(vocab, team: List[dict]) -> np.ndarray:
    """[48]: battles misreport abilities, so the bot never shows them to the win predictor, for either team."""
    return vocab.encode([{**slot, "ability": None} for slot in team]).reshape(-1)


def opponents(vocab, count: int) -> List[dict]:
    """Real teams from October, which are neither in the training period nor in the test's, mostly revealed. Drawn
    among all of them, so that a popular team comes as often as it is played."""
    teams = [team for team in load_split("val") if known_fields(team) >= 20]
    chosen = random.Random(0).sample(teams, min(count, len(teams)))
    return [{"species": list(six_of(team)), "tokens": without_abilities(vocab, team["team"]).tolist()} for team in chosen]


def add_win_chances(teams: List[dict], win: WinSessions) -> None:
    """Each reference team's own average against all of them: where a new team ranks."""
    tokens = np.array([team["tokens"] for team in teams], np.int64)
    encoded = win.encoder.run(None, {"tokens": tokens})[0]
    for team, own in zip(teams, encoded):
        logits = win.compare.run(None, {"one": np.repeat(own[None], len(teams), 0), "two": encoded})[0]
        team["win_chance"] = round(float(np.mean(1 / (1 + np.exp(-logits)))), 5)


def bot_data(generator: Generator, win: WinSessions) -> dict:
    dex, vocab = generator.dex, generator.filler.vocab
    commit = json.loads((DATA / "showdown.json").read_text())["commit"]
    against = opponents(vocab, OPPONENTS)
    add_win_chances(against, win)
    names = [entry["name"] for key, entry in dex.species.items()
             if not entry["banned"] and to_id(entry["canonical"]) == key]
    return {
        "data_version": DATA_VERSION, "format": DEFAULT_FORMAT, "usage_month": generator.month, "showdown": commit,
        "species": {to_id(name): species_data(generator, name) for name in names},
        "canonical": {key: to_id(entry["canonical"]) for key, entry in dex.species.items()
                      if not entry["banned"] and to_id(entry["canonical"]) != key},
        "banned_species": sorted(key for key, entry in dex.species.items() if entry["banned"] and key == to_id(entry["canonical"])),
        "moves": {key: {"name": move["name"], "category": move["category"], "attack_stat": move["attackStat"]}
                  for key, move in dex.moves.items() if not move["banned"]},
        "items": {key: {"name": item["name"], "choice": item["choice"]} for key, item in dex.items.items() if not item["banned"]},
        "abilities": {key: ability["name"] for key, ability in dex.abilities.items()},
        "natures": dex.natures,
        "opponents": against,
    }


def write_json(path: Path, content: dict, indent=None) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    with open(path, "w", encoding="utf-8", newline="\n") as file:
        json.dump(content, file, ensure_ascii=False, indent=indent, separators=None if indent else (",", ":"))


CORES = ([], ["Gholdengo"], ["Gholdengo", "Great Tusk"], ["Pelipper", "Barraskewda"], ["Ogerpon-Wellspring"], ["Ditto"],
         ["Venusaur"], ["Kingambit", "Dragapult", "Zamazenta", "Gliscor", "Slowking-Galar"])


def fixtures(generator: Generator, win: WinSessions) -> dict:
    empty = lambda name: {"species": name, "item": None, "ability": None, "tera": None, "moves": []}
    cases = []
    partials = [[empty(name) for name in core] for core in CORES
                if not any(generator.dex.species[to_id(name)]["banned"] for name in core)]
    partials.append([{**empty("Gholdengo"), "item": "choicescarf", "ability": "goodasgold", "tera": "steel", "moves": ["trick"]}])
    vocab = generator.filler.vocab
    for partial in partials:
        team, = generator.filler.fill([partial], np.random.default_rng(0), 0.0, generator.month)
        spreads = [generator.spreads._from_analysis(slot) for slot in team.slots]
        cases.append({"partial": partial, "slots": team.slots, "log_likelihood": team.log_likelihood,
                      "tokens": without_abilities(vocab, team.slots).tolist(),
                      "spreads": [spread and {"nature": spread["nature"], "evs": list(spread["evs"].values())} for spread in spreads]})
    against = np.array([opponent["tokens"] for opponent in opponents(vocab, OPPONENTS)], np.int64)
    for case in cases:
        own = np.tile(np.array(case["tokens"], np.int64), (len(against), 1))
        case["win_probability"] = float(np.mean(1 / (1 + np.exp(-win.logits(own, against)))))
    return {"month": generator.month, "cases": cases}


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--ckpt", type=Path, required=True)
    parser.add_argument("--win", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--data-only", action="store_true", help="keep the networks, refresh the rules and usage")
    parser.add_argument("--fixtures", type=Path)
    args = parser.parse_args()
    args.out.mkdir(parents=True, exist_ok=True)
    model, vocab, _, _ = load_checkpoint(args.ckpt)
    win, win_vocab, _ = load_win_model(args.win)
    if win_vocab.ids != vocab.ids:
        raise SystemExit("the win predictor was trained with another vocabulary: train it from this --ckpt")
    if not args.data_only:
        export(model, vocab, args.out)
        export_win(win, args.out)
        one, two = (torch.randint(0, vocab.size, (16, N_TOKENS)) for _ in range(2))
        with torch.no_grad():
            expected = win(win.encode(one), win.encode(two)).numpy()
        got = WinSessions(args.out).logits(one.numpy(), two.numpy())
        difference = np.abs(got - expected).max()
        print(f"win predictor: largest difference with PyTorch {difference:.1e}")
        if difference > MAX_DIFFERENCE:
            raise SystemExit("the exported win predictor does not answer like PyTorch's")
    generator = Generator(args.ckpt, network=onnx_logits(session(args.out / "teambuilder.onnx")))
    data = bot_data(generator, WinSessions(args.out))
    write_json(args.out / "teambuilder_data.json", data)
    print(f"{len(data['species'])} species, usage of {data['usage_month']}, {len(data['opponents'])} opponents")
    if args.fixtures:
        write_json(args.fixtures, fixtures(generator, WinSessions(args.out)), indent=1)
    for path in sorted(args.out.iterdir()):
        print(f"  {path.name}: {path.stat().st_size / 2**20:.1f} MiB")


if __name__ == "__main__":
    main()
