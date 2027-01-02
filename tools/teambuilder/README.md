# Team builder

Generates Showdown teams (gen9ou): from usage statistics (the baseline, standard library only, Python
3.10+), or with a small transformer that fills in what is missing of a team (PyTorch, in tools/gladion's
venv). Both need Node, for Showdown's validator.

```bash
python showdown.py update                         # once, then after each OU ban: Showdown's current version
python baseline.py "Gholdengo, Great Tusk" -n 3   # legal teams around a core, ready to import

P=../gladion/.venv/bin/python
$P extract.py && $P splits.py                     # replays -> data/gen9ou/{sides,teams}.jsonl -> splits/
$P train.py --size base --out runs/base           # on a GPU: see "Training"
$P evaluate.py --ckpt runs/base/best.pt           # against the baselines, on October
$P generate.py "Gholdengo, Great Tusk" -n 3 --ckpt runs/base/best.pt
$P -m pytest tests
```

| File | |
|---|---|
| `showdown.py`, `showdown.js` | dex, bans, movepools and team validator, from a checkout built by `tools/gladion/showdown_versions.py` |
| `stats.py` | Smogon's monthly usage and analysis sets, cached in `data/stats` |
| `baseline.py` | teams from those statistics, no training |
| `extract.py` | teams from public replays' battle logs |
| `complete.py` | whole teams for every battle: what the logs revealed or imply, the rest filled in by the model |
| `set_priors.py` | what each species probably has, for `tools/gladion`: ladder sets with Smogon's frequencies |
| `splits.py` | the time split, for this model and the win predictor |
| `tokens.py` | a team as 48 tokens, the vocabulary and its JSON spec, legality masks |
| `counts.py` | the conditional counter, and the usage prior added to the model's logits |
| `model.py`, `masking.py`, `train.py` | the network, what training hides, the training loop |
| `predictors.py`, `evaluate.py` | every predictor on the same hidden fields |
| `generate.py`, `report.py` | teams from the model, and what they look like next to real ones |
| `export_onnx.py` | the network and its spec for ONNX Runtime |
| `docs/make_diagram.py` | the diagram below, to run again when the bot's networks change |

## Baseline

Species are drawn one at a time: log usage, plus `SYNERGY` times the log of how much more often than chance
the candidate is used with each Pokemon already there. A Pokemon then gets one of its Smogon analysis sets,
its options weighted by usage. Species without an analysis get an item, then moves and a spread that fit it,
from usage alone. A second Stealth Rock, removal, screens... is unlikely but not forbidden. Showdown
validates every team, and the refused ones are drawn again.

Usage is last month's and bans are today's: a Pokemon banned since is dropped, one just unbanned is missing.

## Model

Both networks are small transformer encoders (BERT's kind, not GPT's). The first is a masked model that fills in teams, the
second a classifier that compares two of them:

![The team builder's two networks](docs/teambuilder-architecture.svg)

A team is 48 tokens: 6 Pokemon x (species, item, ability, Tera, 4 moves). A field is a value, UNKNOWN (never
revealed, never asked) or MASK (to fill in). The month and a rating bucket condition the whole team. The
network is a plain bidirectional transformer, tokens in and logits out: no position tells the Pokemon or the
moves apart, only a bias in the attention between tokens of the same Pokemon. So their order changes
nothing, and the hidden moves of a Pokemon share one distribution, scored as a set.

- Training (`masking.py`) hides a few fields, a share of them, whole Pokemon or whole sets. A set of six
  played by n teams counts sqrt(n) times.
- Bans, the species clause and movepools are masks outside the network (`Legality`): after a ban, run
  `showdown.py update`, the weights stay. A month after the training data counts as its last one. A value
  seen in fewer than 3 teams is read as OTHER and never predicted.
- The usage prior (`UsagePrior`) adds log(last month's usage / training share) to the logits: it corrects the
  reveal bias, and follows the metagame after the training data.
- Abilities, EVs, natures and IVs are taken from the closest Smogon analysis set, else from usage.
- Each team comes with its log-likelihood: the sum of the log probabilities of what was drawn. It is a proxy
  (one filling order among many): only compare teams made from the same core.

## Training

```bash
$P train.py --size tiny --overfit 100 --epochs 1000 --batch 100 --lr 3e-3 --out runs/overfit  # a check, 1 minute
$P train.py --size small --epochs 25 --threads 4 --out runs/small                             # the Mac's CPU
python train.py --size base --epochs 60 --amp bf16 --out runs/base                            # an NVIDIA GPU
```

The best epoch on October is kept (`best.pt`: weights, vocabulary, training shares). A GPU box needs this
folder's code, `data/gen9ou/splits`, `data/showdown.json` and its checkout with Node (for the movepools).

## Results

The bot's model is `runs/base-full` (`base`, 60 epochs, about 1h20 on a Mac's GPU with `--device mps`), chosen on October. November and
December were used once, for this table (first guess right, or in the first four for the four moves; 95% intervals):

| | Usage baseline | Counting pairs | Model |
|---|---|---|---|
| Pokemon | 17.7% [16.8, 18.5] | | 27.9% [26.9, 28.9] |
| Pokemon, sixes never seen | 13.8% [13.0, 14.7] | | 21.9% [20.9, 22.8] |
| Item | 54.2% [53.0, 55.4] | 67.9% [66.9, 69.0] | 73.7% [72.7, 74.7] |
| Tera type | 46.8% [45.1, 48.5] | 53.8% [52.1, 55.5] | 53.8% [52.1, 55.4] |
| Four moves | 72.1% [71.6, 72.6] | 72.0% [71.5, 72.5] | 79.1% [78.6, 79.5] |
| Last move | 46.8% [45.8, 47.7] | 55.4% [54.5, 56.4] | 60.4% [59.4, 61.4] |

Hide unknown abilities as MASK when generating, as training does, never as UNKNOWN: that says the ability never showed in
battle, which rules out the Pokemon that announce theirs. Zamazenta was then in 3% of the teams instead of about 20%. The
prediction scores do not show such a mistake: check the species of generated teams too (`report.py`).

## Whole teams for every battle

    python complete.py --ckpt runs/base-full/best.pt        # -> data/gen9ou/complete.jsonl
    python complete.py --ckpt runs/base-full/best.pt --since 2026-12-05 --out data/gen9ou/recent.jsonl

`tools/gladion` learns to play from what each player saw, their own team in full included
([its docs](../gladion/docs/data.md#battles-without-an-input-log-gen9ou)). `complete.py` gives it both teams of each
battle. A player's battles with the same six are one team while they agree, and what none of them showed is drawn by the
model; `guessed` lists it. Unlike `teams.jsonl` for this model, merging leaks nothing: the player knew the whole team in
every one of these battles.

What a log implies is read too. Checked on 500 random battles, where the real items are known:

| The log shows | So | Checked |
|---|---|---|
| no damage from Stealth Rock on the way in | it holds Heavy-Duty Boots | right 135 times of 135 |
| a third of its HP back after a stay on the bench | it has Regenerator | right 68 times of 68 |
| two moves in one stay | no Choice item | never wrong (781 holders) |
| an attack without recoil, a turn without healing, hazard damage, a KO from full HP... | no Life Orb, Leftovers, Boots, Focus Sash... | never wrong on an item no log showed |

The model never draws an item refused this way (`TeamGenerator.fill(refused=...)`, which the bot does not need).

## Set priors for Gladion

    python set_priors.py                       # -> data/gen9ou/set_priors.json, from complete.jsonl
    python set_priors.py --check 2026-12-01    # measure them on the battles from that day on

Gladion's encoder is told what an opposing Pokemon probably has, given what it has shown. For random battles that comes
from Showdown's own sets; here a species gets 20 to 200 whole sets, as many of each as players use. Smogon's usage says
how often each move, item, ability and Tera type is played but not which ones go together, and ladder teams say the
opposite: so the sets are `complete.py`'s, weighted until their frequencies are Smogon's.

Measured on what December's battles revealed (775 teams), with priors made of the teams from before December and
November's usage. The encoder shows 8 moves and 4 items of each opposing Pokemon:

| | Random battle sets | Usage and analyses only | Teams fitted to usage |
|---|---|---|---|
| The next move is among the 8 shown | 76.8% | 89.1% | 94.8% |
| Its log loss | 2.97 | 2.10 | 1.78 |
| The item is among the 4 shown | 0% (they have none) | 85.4% | 91.3% |
| Tera type log loss | 4.11 | 2.16 | 1.51 |

Reveals are not what is played (Leftovers show more than they are used), so this compares ways to make priors: it is not
how often the model will be right.

A model keeps the priors it was trained with. New ones are for the next model.

## Win predictor

`win_data.py`, `win_model.py` and `train_win.py`: P(a team beats another one), from the completion model's encoder. A
team only shows what its player's earlier battles revealed, never what the battle to predict did (that would leak its
result). The rating gap is a control in training only: saved replays over-represent upsets (the higher rated player wins
49.1% of them), so predictions are made at equal ratings.

    python train_win.py --ckpt runs/small/best.pt --out runs/win --epochs 5

October (7,103 battles, 95% intervals), weights of `runs/small`:

| | Log loss | Accuracy | AUC |
|---|---|---|---|
| Coin flip | 0.6931 | 50.0% | 0.520 |
| Species only (logistic regression) | 0.6913 [0.6899, 0.6925] | 52.7% [51.6, 54.1] | 0.535 |
| Network | 0.6905 [0.6873, 0.6940] | 53.4% [52.3, 54.7] | 0.547 |
| Network, players never seen in training (862 battles) | 0.6933 [0.6851, 0.7021] | 53.6% [50.3, 56.6] | 0.542 |

November and December, used once (6,909 battles): log loss 0.6922 [0.6882, 0.6964], accuracy 52.2% [51.0, 54.5]. On the
2,205 battles between players never seen in training: 0.6950 [0.6869, 0.7025], 51.5% [49.2, 55.2]. Starting from the
`base` encoder instead (`runs/win-base`) did slightly better on October (0.6893) but worse on new players (0.6976): not kept.

It is a weak signal: its log loss is not surely better than a coin flip's, and on new players it is the same. So the bot
shows its estimate, but does not choose between generated teams with it.

## In the bot

`export_bot.py` writes what `src/ElsaMina.Commands/TeamBuilding` reads: the networks (ONNX), the token spec, and
`teambuilder_data.json` (what each species may hold, usage corrections, analysis sets, spreads, and 200 October teams to
measure a team against). It fails if ONNX Runtime does not answer like PyTorch. New weights:

    python export_bot.py --ckpt runs/base-full/best.pt --win runs/win/best.pt \
        --out ../../src/ElsaMina.Commands/Models/TeamBuilderV1 \
        --fixtures ../../test/ElsaMina.UnitTests/Commands/TeamBuilding/Fixtures/TeamBuilderV1.json

After a ban or a new month of usage, `python showdown.py update`, then the same command with `--data-only`: no retraining.
In between, the bot stays legal by asking the server (`/vtm`) about each team before showing it.

`TeamBuildingParityTest` checks that C# gives the same teams at temperature 0, spreads and win chances as the fixtures:
change `generate.py` and `TeamGenerator`/`SetFinisher` together, then export again.

## Replays

The collector runs on the server (`ssh elsa`, in `~/replays_collection`), and is still going. To refresh the
replays, copy them, and extract on the Mac: the server runs the production bot on one core.

```bash
rsync -a --exclude state.json elsa:replays_collection/replays/human/gen9ou ../gladion/replays/human/
python extract.py && python splits.py
```

Formats with player-built teams have no input log, so a team is what spectators saw: every species, and the
moves, items, abilities and Tera types that were revealed. **Null means unknown, not absent**: a model must
not be trained to predict it. Spreads are never shown. `extract.py` handles what would credit a reveal to the
wrong Pokemon: Trick and Knock Off, called moves (Sleep Talk, Dancer), Transform, Trace, a broken Illusion.
An Illusion that never breaks cannot be seen: teams with a Zoroark have `illusion: true`.

`teams.jsonl` puts together the battles a player had with the same six species, as long as they agree. Public
replays are a few players' many battles, so split training and validation by time and count each team once.

**Do not train on `teams.jsonl`**: it merges battles from every month, so 7,523 of its teams span several and
a September team can hold what a November battle revealed. `splits.py` merges inside each period instead:
train is before October 2026, val is October, test is November and December.

**What battles reveal is not what people play.** Abilities are the worst: a battle names Dragonite's Inner
Focus and never its Multiscale, and the revealed favourite is not the played one for 34% of usage. Leftovers
are 24% of revealed items and 15% of played ones, Heavy-Duty Boots 12.5% and 19%.
