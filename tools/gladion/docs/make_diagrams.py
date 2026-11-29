#!/usr/bin/env python3
"""Draws the three diagrams of Gladion v1.1's network that docs/model.md shows, into this folder:

    python3 docs/make_diagrams.py        # from tools/gladion, standard library only

- gladion-architecture-simple.svg: what goes in, what comes out
- gladion-architecture-detailed.svg: the tokens, the transformer and the heads
- gladion-architecture-complete.svg: every input, layer size and parameter count

The sizes and parameter counts are GladionV1_1_22M's (preset `large`, V2.1 observation, `meanmax`
move pooling, opponent heads). When the released model changes, count them again from model.py
(`named_parameters()` grouped by their first name) and update the texts below.
"""

from pathlib import Path
from xml.sax.saxutils import escape

OUT_DIR = Path(__file__).resolve().parent
SANS = "-apple-system, BlinkMacSystemFont, 'Segoe UI', Helvetica, Arial, sans-serif"
MONO = "ui-monospace, SFMono-Regular, Menlo, Consolas, monospace"
INK, MUTED, ARROW = "#1f2328", "#59636e", "#8c959f"

# (fill, stroke) of each kind of box
SEEN = ("#ddf4ff", "#54aeff")      # what the bot observes
PRIOR = ("#fff8c5", "#d4a72c")     # guessed from gen 9 random battle sets
MLP = ("#f6f8fa", "#afb8c1")       # embeddings, input MLPs, pooling
FIELD = ("#eaeef2", "#afb8c1")     # the field token
CORE = ("#fbefff", "#c297ff")      # tokens and the transformer
BLOCK = ("#ffffff", "#c297ff")     # the blocks inside a layer
PLAY = ("#dafbe1", "#4ac26b")      # what ElsaMina plays with
TRAIN = ("#fff1e5", "#fb8f44")     # training only
THEIRS = ("#ffebe9", "#ff8182")    # the opponent's Pokémon tokens
NOTE = ("#f6f8fa", "#d1d9e0")      # footnotes
# The 14 actions: switches, moves, tera + moves
ACTION_COLORS = [("#dafbe1", "#4ac26b")] * 6 + [("#aceebb", "#2da44e")] * 4 + [("#6fdd8b", "#1a7f37")] * 4
ACTION_LABELS = [f"S{i}" for i in range(1, 7)] + [f"M{i}" for i in range(1, 5)] + [f"T{i}" for i in range(1, 5)]

LEGEND = [
    (SEEN, "what the bot sees", False),
    (PRIOR, "guessed from random battle sets", False),
    (MLP, "embeddings and input MLPs", False),
    (CORE, "tokens and transformer", False),
    (PLAY, "what ElsaMina plays with", False),
    (TRAIN, "training only", True),
]


class Svg:
    def __init__(self, width: int, height: int):
        self.width, self.height = width, height
        self.parts: list[str] = []

    def rect(self, left, top, width, height, colors, radius=8, dash=False, stroke_width=1.2):
        fill, stroke = colors
        extra = ' stroke-dasharray="6 4"' if dash else ""
        self.parts.append(f'<rect x="{left}" y="{top}" width="{width}" height="{height}" rx="{radius}" '
                          f'fill="{fill}" stroke="{stroke}" stroke-width="{stroke_width}"{extra}/>')

    def text(self, left, baseline, content, size=12.0, weight=400, color=MUTED, anchor="start", mono=False,
             spacing=None):
        family = MONO if mono else SANS
        extra = f' letter-spacing="{spacing}"' if spacing else ""
        self.parts.append(f'<text x="{left}" y="{baseline}" font-family="{family}" font-size="{size}" '
                          f'font-weight="{weight}" fill="{color}" text-anchor="{anchor}"{extra}>'
                          f'{escape(content)}</text>')

    def lines(self, left, baseline, rows, step=16, **style):
        for index, row in enumerate(rows):
            self.text(left, baseline + index * step, row, **style)
        return baseline + len(rows) * step

    def arrow(self, *points, dash=False, head=True):
        path = " ".join(f"{left},{top}" for left, top in points)
        extra = (' stroke-dasharray="5 4"' if dash else "") + (' marker-end="url(#arrow)"' if head else "")
        self.parts.append(f'<polyline points="{path}" fill="none" stroke="{ARROW}" stroke-width="1.5" '
                          f'stroke-linejoin="round"{extra}/>')

    def circle(self, center_x, center_y, radius, colors):
        fill, stroke = colors
        self.parts.append(f'<circle cx="{center_x}" cy="{center_y}" r="{radius}" fill="{fill}" stroke="{stroke}" '
                          f'stroke-width="1.2"/>')

    def save(self, name: str) -> None:
        defs = (
            '<defs><marker id="arrow" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" '
            f'orient="auto-start-reverse"><path d="M0,0 L10,5 L0,10 z" fill="{ARROW}"/></marker>'
            '<linearGradient id="value" x1="0" x2="1" y1="0" y2="0"><stop offset="0" stop-color="#ff8182"/>'
            '<stop offset="0.5" stop-color="#d1d9e0"/><stop offset="1" stop-color="#4ac26b"/></linearGradient>'
            '</defs>'
        )
        document = [
            '<?xml version="1.0" encoding="UTF-8"?>',
            f'<svg xmlns="http://www.w3.org/2000/svg" width="{self.width}" height="{self.height}" '
            f'viewBox="0 0 {self.width} {self.height}">',
            defs,
            f'<rect width="{self.width}" height="{self.height}" rx="14" fill="#ffffff"/>',
            *self.parts,
            "</svg>",
        ]
        (OUT_DIR / name).write_text("\n".join(document) + "\n", encoding="utf-8")


def text_width(content: str, size: float) -> float:
    """A rough width of sans-serif text, enough to lay out a legend."""
    return len(content) * size * 0.55


def box(svg, left, top, width, height, colors, title, number=None, dash=False, title_size=15.0):
    svg.rect(left, top, width, height, colors, dash=dash)
    svg.text(left + 16, top + 26, title, size=title_size, weight=700, color=INK)
    if number:
        svg.text(left + width - 16, top + 26, number, size=12, anchor="end", mono=True)


def header(svg, title, subtitle, legend=True, connector=False):
    svg.text(30, 48, title, size=26, weight=700, color=INK)
    svg.text(30, 74, subtitle, size=14)
    if not legend:
        return
    left = 30
    for colors, label, dash in LEGEND:
        svg.rect(left, 89, 13, 13, colors, radius=3, dash=dash)
        svg.text(left + 19, 100, label, size=12)
        left += 19 + text_width(label, 12) + 16
    if connector:
        connector_mark(svg, left + 9, 95)
        svg.text(left + 25, 100, "move vectors, skipping the transformer", size=12)


def section(svg, left, baseline, content):
    svg.text(left, baseline, content.upper(), size=11, weight=600, spacing=1.2)


def connector_mark(svg, center_x, center_y):
    """M: the move vectors the move head reads straight from the move MLP."""
    svg.circle(center_x, center_y, 10, ("#ffffff", INK))
    svg.text(center_x, center_y + 4, "M", size=11, weight=700, color=INK, anchor="middle")


def token_kinds():
    return ([(CORE, "actor"), (CORE, "critic"), (FIELD, "field")]
            + [(SEEN, str(i)) for i in range(1, 7)] + [(THEIRS, str(i)) for i in range(1, 7)])


def token_row(svg, left, top, width, height, step, size=12.0):
    for index, (colors, label) in enumerate(token_kinds()):
        token_left = left + index * step
        svg.rect(token_left, top, width, height, colors, radius=6)
        svg.text(token_left + width / 2, top + height / 2 + size * 0.35, label, size=size, weight=600,
                 color=INK, anchor="middle")


def bracket(svg, left, right, top, tick=8):
    svg.parts.append(f'<polyline points="{left},{top + tick} {left},{top} {right},{top} {right},{top + tick}" '
                     f'fill="none" stroke="{ARROW}" stroke-width="1.5"/>')


def mask_grid(svg, left, top, cell, label_size):
    """The attention mask: row token reads column token. Actor and critic read the state tokens and
    themselves; the field and the 12 Pokémon read each other."""
    for row in range(15):
        for column in range(15):
            allowed = column >= 2 or column == row     # the state tokens, or itself
            fill = "#8250df" if allowed else "#ffffff"
            svg.rect(left + column * cell, top + row * cell, cell, cell, (fill, "#d8b9ff"), radius=0,
                     stroke_width=0.6)
    for boundary in (2, 3, 9):
        offset = boundary * cell
        svg.parts.append(f'<line x1="{left + offset}" y1="{top}" x2="{left + offset}" y2="{top + 15 * cell}" '
                         f'stroke="#c297ff" stroke-width="1.2"/>')
        svg.parts.append(f'<line x1="{left}" y1="{top + offset}" x2="{left + 15 * cell}" y2="{top + offset}" '
                         f'stroke="#c297ff" stroke-width="1.2"/>')
    rows = [("actor", 0.5), ("critic", 1.5), ("field", 2.5), ("ours", 6), ("theirs", 12)]
    for label, middle in rows:
        svg.text(left - 6, top + middle * cell + label_size * 0.35, label, size=label_size, anchor="end")


def action_strip(svg, left, top, width, height, step, size):
    for index, colors in enumerate(ACTION_COLORS):
        cell_left = left + index * step
        svg.rect(cell_left, top, width, height, colors, radius=3)
        if size:
            svg.text(cell_left + width / 2, top + height / 2 + size * 0.35, ACTION_LABELS[index], size=size,
                     weight=600, color=INK, anchor="middle")


# --------------------------------------------------------------------------------------------------
# 1. The simple view
# --------------------------------------------------------------------------------------------------
def simple() -> None:
    svg = Svg(1120, 490)
    header(svg, "Gladion v1.1, the simple view",
           "GladionV1_1_22M · a transformer of 21.4M parameters · one forward pass per decision", legend=False)
    top, height, middle = 104, 290, 249

    box(svg, 30, top, 270, height, SEEN, "What the bot sees")
    svg.lines(46, 158, ["Our 6 Pokémon, and theirs as far",
                        "as they are revealed",
                        "HP, status, boosts, types, moves",
                        "Weather, terrain, hazards, screens",
                        "What happened last turn"], step=22, size=13)
    svg.rect(46, 338, 238, 40, PRIOR, radius=6)
    svg.text(58, 354, "Guesses of their hidden sets", size=12.5, weight=600, color=INK)
    svg.text(58, 370, "from gen 9 random battle sets", size=12)

    box(svg, 350, top, 230, height, MLP, "Embedding")
    svg.lines(366, 158, ["Turns each part into a", "vector of 512 numbers"], step=22, size=13)
    svg.text(366, 226, "15 tokens", size=13, weight=700, color=INK)
    for index, (colors, _) in enumerate(token_kinds()):
        svg.rect(368 + index * 13, 240, 11, 12, colors, radius=2, stroke_width=1)
    svg.lines(366, 274, ["actor, critic, field,", "our 6 and their 6 Pokémon"], step=16, size=12)
    svg.lines(366, 330, ["Names (species, items, abilities,", "moves) are looked up in tables",
                         "learned with the rest"], step=16, size=12)

    box(svg, 630, top, 230, height, CORE, "Transformer")
    svg.lines(646, 158, ["At each layer, every token reads", "the others, so each Pokémon's",
                         "vector takes in the whole", "position"], step=18, size=13)
    for layer in range(5):
        layer_top = 262 + layer * 22
        svg.rect(655, layer_top, 180, 16, BLOCK, radius=4)
        svg.text(745, layer_top + 12, f"layer {layer + 1}", size=10.5, color=INK, anchor="middle")

    box(svg, 890, top, 200, 150, PLAY, "Policy")
    svg.lines(906, 152, ["A probability for each", "of the 14 actions:"], step=18, size=13)
    action_strip(svg, 906, 184, 10, 12, 12, size=0)
    svg.lines(906, 218, ["6 switches, 4 moves,", "4 moves with tera"], step=16, size=12)

    box(svg, 890, 274, 200, 120, PLAY, "Value")
    svg.lines(906, 322, ["How well the battle is", "going for us"], step=18, size=13)
    svg.parts.append('<rect x="906" y="354" width="168" height="8" rx="4" fill="url(#value)"/>')
    svg.text(906, 380, "losing", size=11)
    svg.text(1074, 380, "winning", size=11, anchor="end")

    svg.arrow((300, middle), (348, middle))
    svg.arrow((580, middle), (628, middle))
    svg.arrow((860, middle), (875, middle), (875, 179), (888, 179))
    svg.arrow((860, middle), (875, middle), (875, 334), (888, 334))

    svg.rect(30, 414, 1060, 56, NOTE)
    svg.lines(46, 437, [
        "In ElsaMina, the guard vetoes moves sure to be wasted, then the search tries the policy's 3 likeliest "
        "actions one turn ahead",
        "on Showdown's simulator and plays the one the value scores best against the opponent's replies. "
        "Trained on 454k human battles.",
    ], step=20, size=12.5)
    svg.save("gladion-architecture-simple.svg")


# --------------------------------------------------------------------------------------------------
# 2. The detailed view: tokens, transformer, heads
# --------------------------------------------------------------------------------------------------
def detailed() -> None:
    svg = Svg(1180, 1120)
    header(svg, "Gladion v1.1, tokens and heads",
           "GladionV1_1_22M · d_model 512 · 5 layers · 8 attention heads · 21.4M parameters exported")

    # Inputs
    body = {"size": 12, "step": 18}
    box(svg, 30, 118, 260, 140, SEEN, "Field & history")
    svg.lines(46, 166, ["weather, terrain, hazards, screens,", "turn, tera used, Pokémon left",
                        "last move of each active Pokémon", "switches, protect counters",
                        "turns on the field"], **body)
    box(svg, 310, 118, 260, 140, SEEN, "Moves")
    svg.lines(326, 166, ["4 per Pokémon, for all 12", "power, accuracy, PP, type,", "category, effectiveness",
                         "immunities and earlier failures"], **body)
    box(svg, 590, 118, 300, 140, PRIOR, "Set priors")
    svg.lines(606, 166, ["their 6, from gen 9 random battle sets", "8 likeliest moves not revealed yet",
                         "ability and item weights", "tera type weights", "Choice item possible"], **body)
    box(svg, 910, 118, 240, 140, SEEN, "Pokémon")
    svg.lines(926, 166, ["our 6, then their 6", "species, item, ability", "HP, status, boosts, types,",
                         "tera, base stats, level,", "volatile effects"], **body)

    # Input MLPs
    box(svg, 30, 300, 260, 62, MLP, "Field MLP", title_size=14)
    svg.text(46, 346, "→ 1 field token", size=12)
    box(svg, 310, 300, 450, 62, MLP, "Move MLP", title_size=14)
    svg.text(326, 346, "each known move, and each candidate move → a vector of 512", size=12)
    connector_mark(svg, 744, 316)
    box(svg, 310, 404, 840, 66, MLP, "Pokémon MLP", title_size=14)
    svg.lines(326, 448, [
        "species, item, ability embeddings, features, and the mean and max of its move vectors;",
        "theirs add their set priors → 12 Pokémon tokens, plus an ours / theirs embedding",
    ], step=16, size=12)

    svg.arrow((160, 258), (160, 298))
    svg.arrow((440, 258), (440, 298))
    svg.text(448, 284, "moves", size=11.5)
    svg.arrow((680, 258), (680, 298))
    svg.text(688, 284, "candidate moves", size=11.5)
    svg.arrow((535, 362), (535, 402))
    svg.text(543, 388, "mean & max per Pokémon", size=11.5)
    svg.arrow((840, 258), (840, 402))
    svg.text(848, 336, "priors", size=11.5)
    svg.arrow((1030, 258), (1030, 402))
    svg.lines(1022, 328, ["species, item,", "ability, features"], step=16, size=11.5, anchor="end")

    # Tokens
    token_row(svg, 113, 530, 58, 40, 64, size=13)
    svg.text(174, 522, "learned", size=11, anchor="middle")
    svg.text(494, 590, "our 6 Pokémon", size=12, anchor="middle")
    svg.text(878, 590, "their 6 Pokémon", size=12, anchor="middle")
    svg.text(1080, 555, "15 × 512", size=12, mono=True)
    svg.arrow((270, 362), (270, 528))
    svg.arrow((686, 470), (686, 514))
    bracket(svg, 305, 1067, 516, tick=8)

    # Transformer
    svg.arrow((590, 600), (590, 620))
    box(svg, 30, 622, 1120, 168, CORE, "Transformer")
    svg.text(50, 670, "5 layers · d_model 512 · 8 attention heads · 15.8M parameters", size=12)
    svg.rect(50, 690, 240, 50, BLOCK, radius=6)
    svg.text(66, 711, "Attention", size=13, weight=700, color=INK)
    svg.text(66, 729, "each token reads the others", size=12)
    svg.rect(310, 690, 240, 50, BLOCK, radius=6)
    svg.text(326, 711, "Feed-forward", size=13, weight=700, color=INK)
    svg.text(326, 729, "512 → 2048 → 512, per token", size=12)
    svg.arrow((290, 715), (308, 715))
    svg.text(568, 724, "× 5", size=22, weight=700, color=INK)
    svg.text(50, 766, "LayerNorm before each, a residual connection around each", size=12)
    svg.text(950, 694, "Attention mask (row reads column):", size=12, weight=600, color=INK, anchor="end")
    svg.lines(950, 712, ["the field and the 12 Pokémon read each other;",
                         "actor and critic read them, not each other"], step=18, size=12, anchor="end")
    mask_grid(svg, 1000, 632, 10, label_size=9)

    # Heads
    body = {"size": 12, "step": 16}
    for center, label in ((165, "critic"), (465, "final tokens"), (750, "actor, our 6"), (1020, "actor, active")):
        svg.arrow((center, 790), (center, 830))
        svg.text(center + 8, 814, label, size=11.5)
    box(svg, 30, 832, 270, 120, PLAY, "Value head")
    svg.lines(46, 878, ["critic token", "→ 51 bins over [−1.6, 1.6]", "→ the expected return"], **body)
    box(svg, 320, 832, 290, 120, TRAIN, "Opponent heads", dash=True)
    svg.lines(336, 878, ["training only, not exported", "their choice and tera,", "their real items, abilities,",
                         "tera types and moves"], **body)
    box(svg, 630, 832, 240, 120, PLAY, "Switch head")
    svg.lines(646, 878, ["actor + each of our", "6 Pokémon tokens", "→ 6 switch scores"], **body)
    box(svg, 890, 832, 260, 120, PLAY, "Move head")
    svg.lines(906, 878, ["actor + the active Pokémon", "+ each of its 4 move vectors", "→ 4 move + 4 tera scores"],
              **body)
    connector_mark(svg, 1134, 848)

    # Outputs
    svg.arrow((165, 952), (165, 990))
    svg.rect(30, 992, 270, 60, PLAY)
    svg.text(46, 1016, "value", size=13, weight=700, color=INK, mono=True)
    svg.text(46, 1036, "a scalar: the expected return", size=12)
    svg.arrow((750, 952), (750, 990))
    svg.arrow((1020, 952), (1020, 990))
    svg.rect(630, 992, 520, 60, PLAY)
    svg.text(646, 1012, "logits: 14 actions, masked to the legal ones", size=12, weight=600, color=INK)
    action_strip(svg, 652, 1020, 30, 24, 34, size=10)

    svg.lines(30, 1082, [
        "21.4M parameters exported: embeddings 0.2M, input MLPs 3.9M, transformer 15.8M, heads 1.6M. "
        "The opponent heads add 4.6M in training.",
        "S = switch, M = move, T = tera + move. M (circled): the move head reads the active Pokémon's 4 move "
        "vectors straight from the move MLP.",
    ], step=20, size=12.5)
    svg.save("gladion-architecture-detailed.svg")


# --------------------------------------------------------------------------------------------------
# 3. The complete view: every input, size and parameter count
# --------------------------------------------------------------------------------------------------
def array(svg, left, baseline, width, name, shape, description):
    """One ONNX input: its name and shape, then what it holds. Returns the next entry's baseline."""
    svg.text(left, baseline, name, size=12.5, weight=600, color=INK, mono=True)
    svg.text(left + width, baseline, shape, size=12, anchor="end", mono=True)
    return svg.lines(left, baseline + 17, description, step=16, size=12) + 10


def complete() -> None:
    svg = Svg(1400, 1880)
    header(svg, "Gladion v1.1, the complete network",
           "GladionV1_1_22M (gladionv1.1-22m) · preset large, V2.1 observation, meanmax move pooling · "
           "21,446,262 parameters exported, 26,053,007 in training", connector=True)

    # Inputs
    section(svg, 30, 146, "Inputs · encoder_v2.py · the 15 ONNX inputs (batch dimension left out)")
    top = 158
    box(svg, 30, top, 300, 322, SEEN, "Field & history")
    svg.text(46, top + 45, "the field token", size=12)
    baseline = array(svg, 46, top + 72, 268, "field", "[81]", [
        "weather, terrain, both sides' conditions,", "turn, tera flags, forced switch,",
        "trapped, Pokémon alive, revealed"])
    baseline = array(svg, 46, baseline, 268, "hist_ids", "[2]", ["last move of our active, of theirs"])
    baseline = array(svg, 46, baseline, 268, "hist_feats", "[8]", [
        "turns since each active came in,", "switched by choice last turn, protect",
        "counters, same move twice (+ Choice)"])
    array(svg, 46, baseline, 268, "mask", "[14]", ["legal actions, applied to the logits"])

    box(svg, 350, top, 330, 322, SEEN, "Moves")
    svg.text(366, top + 45, "4 per Pokémon, for all 12", size=12)
    baseline = array(svg, 366, top + 72, 298, "move_ids", "[12, 4]", ["move vocabulary ids (PAD: no move)"])
    baseline = array(svg, 366, baseline, 298, "move_feats", "[12, 4, 39]", [
        "present, base power, accuracy, PP,", "priority, category (3), type (20),",
        "effectiveness vs their active, immune,", "STAB, 8 flags (heal, drain, recoil,",
        "protect, pivot, hazard, status, phaze)"])
    array(svg, 366, baseline, 298, "effect_feats", "[12, 4, 6]", [
        "against their active: no effect, ability", "blocks, status fails, immune before,",
        "failed last time, failed twice"])

    box(svg, 700, top, 330, 322, PRIOR, "Set priors")
    svg.text(716, top + 45, "their 6 · gen 9 random battle sets", size=12)
    baseline = array(svg, 716, top + 72, 298, "cand_ids", "[6, 8]", ["8 likeliest moves not revealed yet"])
    baseline = array(svg, 716, baseline, 298, "cand_feats", "[6, 8, 40]", [
        "the 39 move features + the share of", "consistent sets having the move"])
    baseline = array(svg, 716, baseline, 298, "cand_effect_feats", "[6, 8, 6]",
                     ["the same effects, against our active"])
    baseline = array(svg, 716, baseline, 298, "prior_ids, prior_w", "[6, 2, 4]",
                     ["4 abilities and 4 items, with weights"])
    array(svg, 716, baseline, 298, "prior_feats", "[6, 24]", [
        "tera type weights (20), has sets, sets", "left, fallback, Choice item possible"])

    box(svg, 1050, top, 320, 322, SEEN, "Pokémon")
    svg.text(1066, top + 45, "12 slots: our 6, then their 6", size=12)
    baseline = array(svg, 1066, top + 72, 288, "mon_ids", "[12, 3]",
                     ["species, item (1,024 hash buckets), ability"])
    array(svg, 1066, baseline, 288, "mon_feats", "[12, 84]", [
        "present, placeholder, mine, active,", "fainted, HP, status (7), boosts (7),",
        "types (20), tera type (20), terastallized,", "base stats (6), level, item and ability",
        "known, volatiles (10), recharge, first", "turn, charging, known moves / 4"])

    # Embeddings and input MLPs
    section(svg, 30, 512, "Input MLPs · 3,862,016 parameters")
    svg.arrow((315, 480), (315, 522))
    svg.arrow((515, 480), (515, 522))
    svg.text(523, 506, "moves", size=11.5)
    svg.arrow((780, 480), (780, 522))
    svg.text(788, 506, "candidates", size=11.5)
    svg.arrow((960, 480), (960, 522))
    svg.text(968, 506, "priors", size=11.5)
    svg.arrow((1280, 480), (1280, 682))
    svg.text(1272, 506, "mon_ids, mon_feats", size=11.5, anchor="end")

    box(svg, 30, 524, 300, 120, MLP, "Field MLP", "749,056", title_size=14)
    svg.lines(46, 570, ["field 81 + last moves 2 × 64", "(move embedding) + hist_feats 8"], step=16, size=12)
    svg.text(46, 606, "217 → 1024 → 512", size=12, color=INK, mono=True)
    svg.text(46, 622, "GELU between, LayerNorm after", size=12)

    box(svg, 350, 524, 530, 120, MLP, "Move MLP", "640,512", title_size=14)
    svg.lines(366, 570, ["shared by every known move (12 × 4) and candidate move (6 × 8)",
                         "move embedding 64 + features 39 + known 1 + share 1 + effects 6 = 111"],
              step=16, size=12)
    svg.text(366, 606, "111 → 1024 → 512", size=12, color=INK, mono=True)
    svg.text(366, 622, "zeroed in empty slots → move vectors [12, 4, 512], candidates [6, 8, 512]", size=12)
    connector_mark(svg, 790, 541)

    box(svg, 900, 524, 280, 120, MLP, "Prior inputs", "no weights", title_size=14)
    svg.lines(916, 570, ["their 6 only:", "Σ weight × ability embedding → 64", "Σ weight × item embedding → 32",
                         "+ prior_feats 24"], step=16, size=12)

    svg.arrow((320, 644), (320, 850))
    svg.arrow((495, 644), (495, 682))
    svg.arrow((1040, 644), (1040, 682))

    box(svg, 30, 684, 270, 120, MLP, "Embeddings", "217,152", title_size=14)
    svg.lines(46, 730, ["species 1,602 × 64", "item 1,026 × 32 (hashed)", "ability 322 × 64", "move 956 × 64"],
              step=16, size=12, mono=True)

    box(svg, 350, 684, 290, 120, MLP, "Move pooling", "meanmax", title_size=14)
    svg.lines(366, 730, ["each Pokémon: mean and max of the", "vectors of its known moves → 1,024",
                         "(zeros when none is known)", "their 6: candidates' share-weighted",
                         "mean → 512"], step=16, size=12)
    svg.arrow((640, 744), (668, 744))

    box(svg, 670, 684, 700, 120, MLP, "Pokémon MLP", "2,472,448", title_size=14)
    svg.lines(686, 732, [
        "species 64 + item 32 + ability 64 + mon_feats 84 + pooled moves 1,024",
        "+ their 6 only (zeros for ours): candidates 512 + ability prior 64 + item prior 32 + prior_feats 24",
    ], step=16, size=12)
    svg.text(686, 768, "1,900 → 1024 → 512", size=12, color=INK, mono=True)
    svg.text(686, 784, "GELU between, LayerNorm after, then + a side embedding (ours / theirs, 2 × 512)", size=12)

    # Tokens
    section(svg, 30, 838, "Tokens · 15 × 512")
    svg.arrow((808, 804), (808, 834))
    bracket(svg, 380, 1236, 836, tick=10)
    svg.text(232, 846, "learned", size=11, anchor="middle")
    token_row(svg, 164, 852, 64, 48, 72, size=12)
    svg.text(592, 918, "our 6 Pokémon", size=12, anchor="middle")
    svg.text(1024, 918, "their 6 Pokémon", size=12, anchor="middle")

    # Transformer
    section(svg, 30, 956, "Transformer · 15,762,944 parameters")
    svg.arrow((800, 926), (800, 966))
    box(svg, 30, 968, 1340, 240, CORE, "One layer, × 5")
    chain_top, chain_middle = 1040, 1065
    svg.text(52, chain_middle + 4, "x", size=13, weight=700, color=INK, mono=True)
    svg.arrow((64, chain_middle), (78, chain_middle))
    svg.rect(80, chain_top, 80, 50, BLOCK, radius=6)
    svg.text(120, chain_middle + 4, "LayerNorm", size=12, color=INK, anchor="middle")
    svg.arrow((160, chain_middle), (178, chain_middle))
    svg.rect(180, chain_top, 290, 50, BLOCK, radius=6)
    svg.text(196, chain_top + 21, "Multi-head attention", size=13, weight=700, color=INK)
    svg.text(196, chain_top + 39, "qkv 512 → 1536 · 8 heads × 64 · the mask", size=12)
    svg.arrow((470, chain_middle), (488, chain_middle))
    svg.rect(490, chain_top, 110, 50, BLOCK, radius=6)
    svg.text(545, chain_top + 21, "Linear", size=13, weight=700, color=INK, anchor="middle")
    svg.text(545, chain_top + 39, "512 → 512", size=12, anchor="middle")
    svg.arrow((600, chain_middle), (612, chain_middle))
    svg.circle(625, chain_middle, 11, BLOCK)
    svg.text(625, chain_middle + 5, "+", size=15, weight=700, color=INK, anchor="middle")
    svg.arrow((636, chain_middle), (658, chain_middle))
    svg.rect(660, chain_top, 80, 50, BLOCK, radius=6)
    svg.text(700, chain_middle + 4, "LayerNorm", size=12, color=INK, anchor="middle")
    svg.arrow((740, chain_middle), (758, chain_middle))
    svg.rect(760, chain_top, 250, 50, BLOCK, radius=6)
    svg.text(776, chain_top + 21, "Feed-forward", size=13, weight=700, color=INK)
    svg.text(776, chain_top + 39, "512 → 2048, GELU, 2048 → 512", size=12)
    svg.arrow((1010, chain_middle), (1022, chain_middle))
    svg.circle(1035, chain_middle, 11, BLOCK)
    svg.text(1035, chain_middle + 5, "+", size=15, weight=700, color=INK, anchor="middle")
    svg.arrow((1046, chain_middle), (1066, chain_middle))
    svg.text(1070, chain_middle + 4, "x", size=13, weight=700, color=INK, mono=True)
    svg.arrow((70, chain_middle), (70, 1022), (625, 1022), (625, 1052))
    svg.arrow((646, chain_middle), (646, 1022), (1035, 1022), (1035, 1052))
    svg.lines(50, 1124, [
        "Pre-LayerNorm blocks: x + Linear(Attention(LN(x))), then x + FFN(LN(x)). 3,152,384 parameters per "
        "layer, then a final LayerNorm (1,024).",
        "Attention is PyTorch's scaled_dot_product_attention with a boolean mask, the same in training, on the "
        "CPU and in the ONNX export.",
        "No dropout in the released model. The field and the 12 Pokémon read each other; actor and critic read "
        "them and themselves, not each other.",
    ], step=20, size=12)
    svg.text(1350, 1000, "Attention mask: row reads column", size=12, weight=600, color=INK, anchor="end")
    mask_grid(svg, 1170, 1012, 12, label_size=10)

    # Heads
    for center, label in ((165, "critic"), (440, "actor, our 6"), (740, "actor, active"), (1145, "all final tokens")):
        svg.arrow((center, 1208), (center, 1256))
        svg.text(center + 8, 1236, label, size=11.5)
    body = {"size": 12, "step": 16}
    box(svg, 30, 1258, 270, 170, PLAY, "Value head", "288,819", title_size=14)
    svg.lines(46, 1306, ["critic token, 512"], **body)
    svg.text(46, 1322, "512 → 512 → 51", size=12, color=INK, mono=True)
    svg.lines(46, 1338, ["GELU between", "softmax over 51 returns", "evenly spaced in [−1.6, 1.6]",
                         "→ their mean: the value"], **body)

    box(svg, 320, 1258, 240, 170, PLAY, "Switch head", "525,313", title_size=14)
    svg.lines(336, 1306, ["for each of our 6 slots:", "[actor ; its token] 1,024"], **body)
    svg.text(336, 1338, "1024 → 512 → 1", size=12, color=INK, mono=True)
    svg.lines(336, 1354, ["GELU between", "→ 6 switch logits"], **body)

    box(svg, 580, 1258, 320, 170, PLAY, "Move head", "787,970", title_size=14)
    svg.lines(596, 1306, ["for each of the active's 4 moves:", "[actor ; active token ; move vector] 1,536"],
              **body)
    svg.text(596, 1338, "1536 → 512 → 2", size=12, color=INK, mono=True)
    svg.lines(596, 1354, ["→ a move logit and a tera move logit", "M: the move vector comes straight from",
                          "the move MLP, skipping the transformer"], **body)
    connector_mark(svg, 800, 1275)

    box(svg, 920, 1258, 450, 170, TRAIN, "Opponent heads · training only", "4,606,745", dash=True,
        title_size=14)
    svg.lines(936, 1306, [
        "q = MLP([actor ; critic]): 1,024 → 1,024 → 512",
        "their choice, 20 classes: [q ; their token j] → 1 for 6 switches;",
        "q → a Pokémon not revealed yet, another move; [q ; their",
        "active ; move or candidate vector] → 1 for its 4 + 8 moves",
        "tera: [q ; their active] → 1 · per their token: item 1,026,",
        "ability 322, tera type 20, moves 956 · not in the export",
    ], **body)

    # Outputs
    svg.arrow((165, 1428), (165, 1466))
    svg.rect(30, 1468, 270, 84, PLAY)
    svg.text(46, 1490, "value [B]", size=13, weight=700, color=INK, mono=True)
    svg.text(284, 1490, "ONNX output", size=12, anchor="end")
    svg.lines(46, 1512, ["the expected return of the state:", "faint rewards and the result"], step=16, size=12)

    svg.arrow((440, 1428), (440, 1466))
    svg.arrow((740, 1428), (740, 1466))
    svg.rect(320, 1468, 580, 84, PLAY)
    svg.text(336, 1490, "logits [B, 14]", size=13, weight=700, color=INK, mono=True)
    svg.text(884, 1490, "ONNX output", size=12, anchor="end")
    action_strip(svg, 344, 1500, 34, 24, 38, size=10)
    svg.text(336, 1542, "illegal actions set to −1e9 by mask · S = switch, M = move, T = tera + move", size=12)

    svg.arrow((1145, 1428), (1145, 1466), dash=True)
    svg.rect(920, 1468, 450, 84, TRAIN, dash=True)
    svg.lines(936, 1490, ["opp_act [20] · opp_tera · opp_item, opp_ability,",
                          "opp_tera_type, opp_moves [6, vocabulary]",
                          "targets: both sides of the re-simulated human replays"], step=17, size=12)

    # Training, ElsaMina, parameters
    box(svg, 30, 1592, 870, 118, NOTE, "Training (offline.py)", title_size=14)
    svg.lines(46, 1638, [
        "policy: −w · log π(the human's action), w = 1 for BC; AWBC: w = min(exp(A / std(A) / β), 20), "
        "A by GAE (γ 0.995, λ 0.95)",
        "value: two-hot cross-entropy over the 51 bins ÷ log 51, × 0.5 (--vf-coef)",
        "opponent heads: the mean of their 6 cross-entropies, each ÷ log(classes), × 0.5 (--opp-coef)",
        "v1.1: AWBC on 454k battles of players rated 1500+, 8 epochs (the 7th kept), bf16 autocast, one RTX 3090",
    ], step=17, size=12)

    box(svg, 30, 1730, 870, 120, NOTE, "In ElsaMina (Strategies/Gladion)", title_size=14)
    svg.lines(46, 1776, [
        "GladionEncoderV2 builds the same 15 inputs from the battle's protocol lines, and onnxruntime runs "
        "gladion.onnx on the CPU.",
        "The guard vetoes actions sure to be wasted; the bot plays the likeliest legal action left.",
        "With +search, the 3 likeliest are played one turn ahead on Showdown's simulator against the opponent's "
        "replies,",
        "each outcome scored by the value; the best candidate is played.",
    ], step=17, size=12)

    box(svg, 920, 1592, 450, 258, NOTE, "Parameters", title_size=14)
    rows = [
        ("Embeddings", "217,152", False),
        ("Field MLP", "749,056", False),
        ("Move MLP", "640,512", False),
        ("Pokémon MLP", "2,472,448", False),
        ("Actor, critic, side embeddings", "2,048", False),
        ("Transformer (5 × 3,152,384 + LayerNorm)", "15,762,944", False),
        ("Switch head", "525,313", False),
        ("Move head", "787,970", False),
        ("Value head", "288,819", False),
        ("Exported (gladion.onnx)", "21,446,262", True),
        ("Opponent heads, training only", "4,606,745", False),
        ("In training", "26,053,007", True),
    ]
    for index, (label, count, total) in enumerate(rows):
        baseline = 1640 + index * 17.5
        weight, color = (700, INK) if total else (400, MUTED)
        svg.text(936, baseline, label, size=12, weight=weight, color=color)
        svg.text(1354, baseline, count, size=12, weight=weight, color=color, anchor="end", mono=True)
    svg.save("gladion-architecture-complete.svg")


if __name__ == "__main__":
    simple()
    detailed()
    complete()
    print("wrote", ", ".join(sorted(path.name for path in OUT_DIR.glob("gladion-architecture-*.svg"))))
