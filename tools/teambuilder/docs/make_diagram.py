#!/usr/bin/env python3
"""Draws docs/teambuilder-architecture.svg, the two networks the README describes:

    python3 docs/make_diagram.py        # from tools/teambuilder, standard library only

The sizes and parameter counts are those of the bot's networks, `runs/base-full` and `runs/win`: update them when
the released models change. The drawing helpers are tools/gladion's.
"""

import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parents[1] / "gladion" / "docs"))

from make_diagrams import BLOCK, CORE, INK, MLP, NOTE, PLAY, PRIOR, SEEN, THEIRS, Svg, box, header  # noqa: E402

COLUMNS = (30, 330, 580, 840)       # left of each box
WIDTHS = (250, 200, 210, 250)
HEIGHT = 262
SLOTS = ("Sp", "It", "Ab", "Te", "M", "M", "M", "M")
ABILITY = 2


def grid(svg, left, top, cell_width, cell_height, colors_of, labels=True):
    """A team as its tokens: a row per Pokemon, a column per field."""
    for slot, label in enumerate(SLOTS):
        if labels:
            svg.text(left + slot * cell_width + (cell_width - 3) / 2, top - 6, label, size=10.5, anchor="middle")
        for pokemon in range(6):
            svg.rect(left + slot * cell_width, top + pokemon * cell_height, cell_width - 3, cell_height - 3,
                     colors_of(pokemon, slot), radius=3, stroke_width=1)


def layers(svg, left, top, width, count):
    for index in range(count):
        svg.rect(left, top + index * 20, width, 15, BLOCK, radius=4)
        svg.text(left + width / 2, top + index * 20 + 11, f"layer {index + 1}", size=10, color=INK, anchor="middle")


def between(svg, column, height):
    svg.arrow((COLUMNS[column] + WIDTHS[column], height), (COLUMNS[column + 1] - 2, height))


def row_title(svg, baseline, title, details):
    svg.text(30, baseline, title, size=17, weight=700, color=INK)
    svg.text(1090, baseline, details, size=12, anchor="end")


def completion(svg, top):
    row_title(svg, top - 14, "Team completion, for -buildteam", "teambuilder.onnx · 2.96M parameters")
    known = {(0, slot) for slot in range(8) if slot != ABILITY} | {(1, 0), (1, 1), (2, 0)}

    box(svg, COLUMNS[0], top, WIDTHS[0], HEIGHT, SEEN, "A partial team")
    grid(svg, 46, top + 58, 27.5, 20, lambda pokemon, slot: SEEN if (pokemon, slot) in known else PRIOR)
    svg.rect(46, top + 187, 12, 12, SEEN, radius=3)
    svg.text(64, top + 197, "known", size=12)
    svg.rect(116, top + 187, 12, 12, PRIOR, radius=3)
    svg.text(134, top + 197, "MASK, to fill in", size=12)
    svg.lines(46, top + 223, ["48 tokens: 6 Pokémon × species, item,", "ability, Tera type and 4 moves"], size=12)

    box(svg, COLUMNS[1], top, WIDTHS[1], HEIGHT, MLP, "Embedding")
    svg.lines(346, top + 54, ["Each token becomes a", "vector of 192 numbers,", "the sum of its:"], step=18, size=13)
    svg.lines(346, top + 118, ["value (1,120 in all)", "field", "Pokémon's species", "month and rating"], step=20,
              size=13, color=INK)
    svg.lines(346, top + 216, ["No positions: the order of", "Pokémon and moves", "does not matter"], size=12)

    box(svg, COLUMNS[2], top, WIDTHS[2], HEIGHT, CORE, "Transformer encoder")
    svg.lines(596, top + 54, ["Every token reads all the", "others, both ways"], step=18, size=13)
    layers(svg, 596, top + 90, 178, 6)
    svg.lines(596, top + 229, ["6 heads, with a learned bias", "within each Pokémon"], size=12)

    box(svg, COLUMNS[3], top, WIDTHS[3], HEIGHT, PLAY, "Fill in one field")
    svg.lines(856, top + 54, ["A score for each possible value,", "then outside the network:"], step=18, size=13)
    svg.lines(856, top + 104, ["1. correct sets with usage stats", "2. rule out what is not legal", "3. take the surest field",
                               "4. draw its value"], step=22, size=13, color=INK)
    svg.lines(856, top + 213, ["Once full: ability, EVs and nature", "from Smogon's data, then Showdown",
                               "validates the team"], size=12)

    for column in range(3):
        between(svg, column, top + 130)
    bottom = top + HEIGHT
    svg.arrow((965, bottom), (965, bottom + 26), (155, bottom + 26), (155, bottom + 2))
    svg.text(560, bottom + 44, "the drawn value becomes known: again, until only the abilities are masked", size=12.5, anchor="middle")


def win(svg, top):
    row_title(svg, top - 14, "Win prediction, for -winchance",
              "teambuilder_win_encoder.onnx + teambuilder_win_compare.onnx · 1.04M parameters")

    box(svg, COLUMNS[0], top, WIDTHS[0], HEIGHT, NOTE, "Two teams")
    for left, name, colors in ((46, "Team A", SEEN), (164, "Team B", THEIRS)):
        svg.text(left, top + 54, name, size=13, weight=600, color=INK)
        grid(svg, left, top + 64, 12.6, 19, lambda pokemon, slot, own=colors: MLP if slot == ABILITY else own,
             labels=False)
    svg.lines(46, top + 201, ["The same 48 tokens each. Grey:", "abilities, which the bot hides", "because battles misreport them"],
              size=12)

    box(svg, COLUMNS[1], top, WIDTHS[1], HEIGHT, CORE, "Shared encoder")
    svg.lines(346, top + 54, ["The same design, smaller:", "vectors of 128, 4 heads"], step=18, size=13)
    layers(svg, 346, top + 90, 168, 4)
    svg.lines(346, top + 191, ["Run on each team, then", "averaged per Pokémon:", "6 vectors per team"], size=12)

    box(svg, COLUMNS[2], top, WIDTHS[2], HEIGHT, MLP, "Comparison")
    svg.lines(596, top + 54, ["Each Pokémon looks at the", "opposing six (attention),", "then a small MLP scores it"], step=18,
              size=13)
    svg.lines(596, top + 122, ["f(A, B): average of A's six", "f(B, A): average of B's six"], step=20, size=13, color=INK)
    svg.rect(596, top + 160, 178, 30, BLOCK, radius=6)
    svg.text(685, top + 180, "f(A, B) − f(B, A)", size=13, weight=700, color=INK, anchor="middle")
    svg.lines(596, top + 213, ["So swapping the teams", "swaps the odds exactly"], size=12)

    box(svg, COLUMNS[3], top, WIDTHS[3], HEIGHT, PLAY, "Chance that A wins")
    svg.lines(856, top + 54, ["A sigmoid turns the difference", "into a probability"], step=18, size=13)
    svg.lines(856, top + 104, ["For one team alone, the bot", "averages its chances against", "200 real teams"], step=18,
              size=13, color=INK)
    svg.lines(856, top + 178, ["Right 52.2% of the time on the", "test battles, barely better than a", "coin flip: shown, never used to",
                               "choose a team"], size=12)

    for column in range(3):
        between(svg, column, top + 130)


def main() -> None:
    svg = Svg(1120, 862)
    header(svg, "The team builder's two networks",
           "Small transformer encoders for gen9ou teams, run by the bot with ONNX Runtime on the CPU", legend=False)
    completion(svg, 128)
    win(svg, 490)
    svg.rect(30, 776, 1060, 62, NOTE)
    svg.lines(46, 800, [
        "Training. Completion: fields of real teams are hidden and the network finds them again, like a masked language model.",
        "Win prediction: starts from the encoder of a small completion model, then learns from who won real battles."],
        step=22, size=13)
    svg.save(str(HERE / "teambuilder-architecture.svg"))


if __name__ == "__main__":
    main()
