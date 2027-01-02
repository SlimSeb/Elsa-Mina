# Results: the lab notebook

The numbers on this page are historical measurements, dated, taken with the data, code and Showdown of
their time: they are not re-run when the code changes.

## Where things stand (Nov 2026)

- `GladionV1_22M` (AWBC on 258k human battles, ~22M parameters) plays at 1800+ on the gen9randombattle
  ladder with search.
- `GladionV1_1_22M` (454k battles, order-free move pooling, trained with opponent heads) beat it 59.0% over
  4,000 games (54.9% with search on both sides) and is the bot's default. With search it peaked around 2200
  on the ladder (rank 130).
- Dec 2026: the deep search (poke-engine's MCTS choosing among the search's candidates, the one-turn scores
  breaking its ties) beat today's search 55.3% (51.5-59.2%) over 600 paired games
  ([below](#the-deep-search-dec-2026)). ElsaMina has it as `<model>+deep`, not the default yet.
- Dec 2026: Gladion v1.2, a memory of the battle's past decisions, is in development: the measurements it
  starts from and the bar of its first ablation are [below](#gladion-v12-memory-dec-2026-in-progress).
- The models before them, trained by self-play PPO up to `MiniPokeV2_1_22M`, stayed around 1300 on the
  ladder, and PPO fine-tuning made the human-data model worse ([below](#gladionv1_22m-minipoke-v3)), so the
  self-play training code and those models were removed in Nov 2026: git history has them.

## Datasets

| Dataset | Replays | Battles kept | Decisions | Train / val / test states | Splits (UTC) |
|---|---|---|---|---|---|
| The Mac's (Nov 13) | 9,368 | 9,259 | 554,196 | | |
| `data/human-v21` | 104,225 | 103,281 | 6.21M | 5.29M / 314k / 611k | train Jul 30 to Oct 16, val to Oct 20, test to Nov 15 |
| `data/human-v21b` | 260,972 | 258,474 | 15.40M | 13.05M / 793k / 1.56M | train Feb 14 to Sep 28, val to Oct 9, test to Nov 19 |
| `data/human-v21-20261128` | | 454k | | 24.2M train decisions | train to Sep 20, val to Oct 10, test Oct 10 to Nov 28 |

- The Mac's: 18,412 sides (106 under 1500), 548,042 decisions labelled (the rest are last requests nobody
  answered), 93 MB.
- `human-v21` takes 1.1 GB. `human-v21b` (both of the replay server's folders) trained `GladionV1_22M`.
  Both predate the opponent targets (Nov 22): they have no `opp_*` fields.
- `human-v21-20261128` (about 4.6 GB uploaded) trained `GladionV1_1_22M`, with its opponent heads.

[ubuntu.md](ubuntu.md) has which replay folders and time spans each machine collected, and the build
timings.

## Replays and re-simulation

- Nov 2026: 75 to 280 public gen9randombattle replays were uploaded per hour, about a quarter of them rated
  1500+.
- The Mac's 9,368 human replays: **all 9,358 distinct ones replay exactly**, on 6 server versions. The
  replay server's first 104,225 replays (Jul 30 to Nov 15): **all replay exactly** too, on 29 server
  versions.
- Parity, on 561 of the bot's own ladder games: **558 identical** (12,271 decision points). The other 3 are
  games where Showdown refused the bot's switch while trapped.

## Elo anchors

Fitted over 2,500 battles per pair on a local Showdown (Oct 2026): the heuristic beat maxpower 89.0% and
random 99.1%, maxpower beat random 91.2%. That gave `random` 0, `maxpower` 410, `heuristic` 780. The rules
of thumb in [evaluation.md](evaluation.md#rules-of-thumb) were measured between the self-play models in Oct
2026.

## Search

Measured on `MiniPokeV2_1M` (self-play, since removed), 600 team pairs each (Oct 2026):

| | Without search | Search (top 3) | Search, only candidates with 2%+ |
|---|---|---|---|
| vs the same model without search | 50% | **61.9%** (59.5-64.4%) | 57.2% (54.7-59.8%) |
| vs SimpleHeuristicsPlayer | 65.8% (63.4-68.3%) | **73.5%** (71.1-75.9%) | 74.0% (71.6-76.4%) |

Searching more (`--search-top-k 4 --search-determinizations 3` with the 2% threshold) gained nothing then;
none of these settings were measured again on a Gladion model. In the v1.1 match with search on both sides
(Nov 2026), a search took about 1.5 s and changed 23% of the decisions.

### The deep search (Dec 2026)

`GladionV1_1_22M` with each search against itself with today's one-turn search (`--vs-ckpt` the release,
`--vs-search-depth 1`): 300 team pairs per arm, the same pairs for every arm (`--team-seed 1`), both sides
with the `search_sim.js` fix of Dec 2026 (the leads' switch-in effects undone). Time per decision is the
eval's: 2 processes of 4 battles on a 12-thread desktop, two engine workers per process; alone, 4 x 500 ms
takes about 2.6 s and today's search 0.45 s. The opponent's search took 0.6 s.

| Arm | Our search | Games | Win rate (95% CI) | Per decision |
|---|---|---|---|---|
| B | deep, `tiebreak`, 4 x 500 ms | 600 | **55.3%** (51.5-59.2%) | 4.1 s |
| D | deep, `tiebreak`, 4 x 1.5 s | 600 | **56.7%** (52.8-60.6%) | 12.5 s |
| A | Showdown, depth 2 (`--search-depth 2`) | 600 | 50.5% (46.8-54.2%) | 5.1 s |
| C | deep, `blend` w = 0.25, 4 x 500 ms | 600 | 50.0% (46.2-53.8%) | 4.2 s |
| pilot | deep, `blend` w = 0.25 / 0.5 / 0.75 | 200 each | 53.5% (47.7-59.3%) / 50.5% (43.5-57.5%) / 47.5% (41.2-53.8%) | 4.2 s |

- MCTS deciding, the one-turn scores only breaking its ties, is the one that wins: B's whole interval is
  above 50% at a time that fits the ladder (ElsaMina's cap is 8 s), and it changed the one-turn search's
  choice in 31% of its decisions.
- Blending the two scores gains nothing, the less so the more weight the deep score gets; C replayed the
  best pilot weight over 600 games and the pilot's 53.5% didn't hold.
- Depth 2 on Showdown gains nothing, at 5 s a decision.
- Three times the engine's time (D) gained 1.4 points, within the noise, at 12.5 s (6.6 s of engine time
  alone, past the cap on one core). Laplace saw the same: more time didn't help.
- The deep arms ran before gladion-mcts knew Light Clay: 5% of the states failed (9 in 10 on Light Clay,
  then Scope Lens and Leppa Berry) and 3.6% of the decisions fell back to the one-turn search.
- Memory: a gladion-mcts process peaks at 124 MB; an eval process with the model, its search_sim.js worker
  and two engines about 2.2 GB.

## First offline runs (Nov 13, the Mac's 9.4k battles)

`small` from scratch, 8 epochs; both runs were still improving at epoch 8. On the test battles (33,251
choices of 1700+ players, 55,743 of all), next to the self-play models released then:

| | top-1 (1700+) | NLL (1700+) | top-1 (all) | value AUC |
|---|---|---|---|---|
| MiniPokeV2_1_1M (self-play) | 36.6% | 4.75 | 36.6% | 0.668 |
| MiniPokeV2_1_22M (self-play) | 39.7% | 5.39 | 39.8% | 0.692 |
| BC, small | 46.0% | 1.42 | 46.5% | 0.620 |
| AWBC (exp, beta 1), small | **46.6%** | **1.41** | 47.0% | 0.615 |

Paired evals, 4,000 games on 2,000 team pairs each (95% intervals):

| | vs heuristic | vs MiniPokeV2_1_1M | vs BC |
|---|---|---|---|
| MiniPokeV2_1_1M | 67.3% (65.9-68.7) | | |
| BC, small | 59.5% (58.1-60.9) | 47.5% (46.1-49.0) | |
| AWBC, small | 64.0% (62.6-65.5) | **53.6% (52.1-55.1)** | **55.1% (53.7-56.5)** |

The self-play models put almost no probability on many human choices (NLL 4.7 to 5.4): they played another
game than the humans. Advantage weighting, on the same data, beat BC everywhere and beat the self-play model
its size head to head. The value head learns slowly from human results (every battle's ~60 states share one
result).

## `GladionV1_22M` (minipoke v3)

Released as minipoke v3 (`MiniPokeV3_22M`). Two rounds of `large` on the GPU box (Nov 15 to 21):

1. **`human-v21` (103k battles).** BC peaked at epoch 9 (val NLL 1.088, top-1 59.2%), then memorized and
   early stopping ended it at epoch 11. AWBC on the same data was stopped after epoch 6 (val NLL 1.139),
   still improving, when the second dataset was ready.
2. **`human-v21b` (258k battles).** AWBC, `--epochs 6`, the defaults otherwise
   (`checkpoints/v3/awbc-large-v21b/offline.pt`). The best epoch is 5 (val NLL 1.065); epoch 6 was slightly
   worse. On its own test battles (Oct 9 to Nov 19, 1.54M choices) it scores top-1 59.95% and NLL 1.071
   (1700+: 60.1%, 1.064), with value AUC 0.761.

On `human-v21`'s test battles (Oct 20 to Nov 15, 603,903 choices, 466,265 of them by 1700+ players), which
none of these models trained on:

| | top-1 (1700+) | NLL (1700+) | top-1 (all) | value AUC |
|---|---|---|---|---|
| MiniPokeV2_1_22M (self-play) | 39.8% | 5.28 | 40.2% | 0.723 |
| BC, `human-v21` | 59.4% | 1.079 | 59.2% | 0.752 |
| AWBC, `human-v21`, 6 epochs | 57.5% | 1.135 | 57.3% | 0.748 |
| **AWBC, `human-v21b` (`GladionV1_22M`)** | **60.0%** | **1.066** | **59.8%** | **0.757** |

2.5 times the battles moved top-1 by only 0.6 points. That figure undersells the gain: NLL cannot fall below
how unpredictable humans are, while strength can keep improving. Value AUC went from 0.62 (`small`, the
Mac's 9.4k battles) to 0.76 (`large`, 258k), on different test battles: a trend, not a measurement. In
games:
- Paired, 4,000 games on 2,000 team pairs (greedy), `GladionV1_22M` beat `MiniPokeV2_1_22M`, the best
  self-play model, **82.3%** (81.2-83.4%).
- Against SimpleHeuristicsPlayer, PPO's iteration 10 (107k states of PPO from it; the model itself was not
  measured alone) won 93.5% of 2,000 battles. `MiniPokeV2_1_22M` won 77.1% of 800.
- With search, `GladionV1_22M` plays at 1800+ on the ladder.

**Why self-play was dropped.** PPO from it (`--recipe v3`, still the provisional LR 2e-4, a reference KL of
0.05 to it, the BC model of `human-v21` as a fixed pool opponent) made it worse. In training it won 39%
against its starting point at iterations 10 and 20 (100 games each), and 45% at iteration 30. Its KL to the
starting point grew to 0.2 by iteration 30 and stayed there: the anchor did not hold it. The heuristic win
rate stayed flat (90.5-94.5%). Paired, its iteration 60 (636k states) won **44.7%** (43.3-46.2%) against
`GladionV1_22M`.

## `GladionV1_1_22M` (Gladion v1.1)

AWBC `large` on `human-v21-20261128` (Nov 28-29): 454k battles of players rated 1500+, 24.2M training
decisions up to Sep 20, validation to Oct 10, test battles from Oct 10 to Nov 28. Two runs trained side by
side on one rented RTX 3090 (`--epochs 8 --amp bf16`, about 13.5 hours for both, see
[vastai.md](vastai.md)): V1's recipe, and the same with `--move-pool meanmax --opp-heads`. Both peaked at
epoch 7 (val NLL 1.041 and 1.023) and were slightly worse at epoch 8. The second became v1.1
(`checkpoints/human-v21-20261128/awbc-large-oppmm/offline.pt`). On the test battles (1.65M choices, 1.27M of
them by 1700+ players), which none of these models trained on:

| | top-1 (1700+) | NLL (1700+) | top-1 (all) | value AUC |
|---|---|---|---|---|
| `GladionV1_22M` | 60.1% | 1.067 | 59.9% | 0.759 |
| AWBC, V1's recipe | 61.2% | 1.036 | 60.9% | 0.763 |
| **AWBC, meanmax and opponent heads (`GladionV1_1_22M`)** | **61.9%** | **1.014** | **61.6%** | **0.766** |

Its opponent heads, on the same battles: the opponent's choice top-1 57.2% (NLL 1.160), tera 96.0%, and
among what is not revealed yet, items 86.7%, abilities 96.3%, tera types 64.2%, moves recall@4 91.7%. In
games, against `GladionV1_22M` (its checkpoint `checkpoints/v3/awbc-large-v21b/offline.pt`, identical to the
export, so both played on the GPU):
- Paired, 4,000 games on 2,000 team pairs (greedy): **59.0%** (57.6-60.4%).
- With search on both sides (`--search --vs-search-depth 1`), paired: **54.9%** (51.2-58.6%) over 596 games.
  1,000 were asked for, but each process stops at its time limit, 10 s per battle it plays (2,500 s).

On the gen9randombattle ladder, with search (`gladionv1.1-22m+search`): a peak around 2200 (rank 130), and
on Nov 29 Elo 2146, GXE 80.6%, Glicko 1769 ± 25. `GladionV1_22M` with search had reached 1800+. The matches
above promised a much smaller gain than that: games between two models understate what a model gains
against humans (even though v1's 1800+ was a floor, and ladder Elo is not on the Bradley-Terry scale of
`elo`). Keep using them to pick candidates, and the ladder to judge them.

## Gladion v1.2: memory (Dec 2026, in progress)

v1.2 adds a memory of the battle's past decisions ([model.md](model.md#memory-gladion-v12-in-development)).
What it starts from, and the bar of its first ablation, written down before it ran.

**Trajectory lengths** (Dec 8, re-measured Dec 10 with `ShardDataset.trajectory_lengths`), the Mac's 9.4k
battles: decisions per battle side in the training split (15,639 sides), median 29, p90 45, p99 77, max
463. Share of the decisions that come more than K decisions into their side: 13.6% (K = 32), 1.6% (64),
0.5% (96), 0.2% (128); 0.5% (64) on the validation sides, 1.9% on the test sides. Every trajectory's rows
are contiguous and in step order, and none spans two chunk folders: training on whole battles regroups
the dataset as it is: no re-encoding (it would take about 4.2 hours for `human-v21-20261128`, at the
build's pace in [ubuntu.md](ubuntu.md)) and no extra disk. To
check on `human-v21-20261128` before training ([vastai.md](vastai.md#gladion-v12s-memory-ablation)).

**v1.1 in int8** (Dec 10, `bench_onnx.py` on the Mac's M3, Python ONNX Runtime 1.31, one thread, ElsaMina's
session options): `GladionV1_1_22M` on its 40 parity fixtures, 1,252 decisions.

| `GladionV1_1_22M` | File | Session memory | Per decision (median / p90) |
|---|---|---|---|
| float32 | 81.9 MiB | +114 MB, +123 MB after the runs | 8.45 / 8.53 ms |
| int8 (`export_onnx.py --int8`) | 21.4 MiB | +39 MB, +48 MB | 3.20 / 3.29 ms |

The int8 graph picks the same action on **97.4%** of the decisions (96.4-98.2%, a Wilson interval that
treats the decisions as independent), with a largest logit
difference of 0.46 and a mean value difference of 0.016. A first try (Dec 8) left the move MLP's second use
in float32 (its weights reached it through an Identity): 23.8 MiB, 4.1 ms, the same agreement. Not measured
in games yet, nor in ElsaMina's C# runtime.

**The server's budget** (Dec 6; 1 core, 1.9 GB, no swap; v1.1 with the deep search): ElsaMina 499 MB RSS
with both 22M models loaded (`BattleDecisionManager` builds every strategy), its two `search_sim.js` workers
164-168 MB each, its two gladion-mcts engines 133-135 MB each: about 130 MB left. One more 22M model in
float32 costs about 115 MB: v1.2 needs ElsaMina to load only the models it plays, or int8.

**Ablation A, the bar** (written Dec 10, before running). Does the memory help, all else equal? On
`human-v21-20261128` (v1.1's data): 50k training battles (`--train-battles 50000`, whole chunk folders drawn
with `--subset-seed 0`), the whole validation and test splits, `wide-medium`, v1.1's recipe (`--move-pool
meanmax --opp-heads --algo awbc --epochs 8 --amp bf16`):

| Arm | Minibatches | Memory | Seeds |
|---|---|---|---|
| A0 | rows (v1.1's) | none | 1 |
| A1, the control | whole battles | none | 1, 2 |
| A2 | whole battles | K = 64, 25% of the battles cut | 1, 2 |

Measured on the test battles with `offline-eval --contrast -0.5 -0.5 0.5 0.5` (A2's two seeds minus A1's,
95% intervals from 1,000 resamples of whole battles). The memory passes if all of these hold:

1. top-1 (1700+) +0.5 points or more, or NLL (1700+) -0.010 or less;
2. value AUC at least A1's - 0.002;
3. the gain's interval excludes 0, and the gain is larger than the gap between each arm's two seeds;
4. with an empty cache (`memory empty`), A2 loses at most 0.3 points of top-1 (1700+) to A1.

The opponent heads' metrics are reported, not judged. A0 against A1 measures what batching by battle costs
on its own. A gain between half the bar and the bar: decided with the maintainer before the full run. If
the memory passes, B: the full `large` run with v1.1's recipe and `--memory 64`, then C: `offline-eval`
against v1.1, paired games (greedy and with search on both sides), int8, and the server's memory and time.
If it fails, the result goes here and v1.2 stops there.

## History

What was tried, in order (Oct to Nov 2026), and what it gave. The code of the abandoned approaches is in git
history.

Until Nov 23 the project was **minipoke** (`tools/minipoke`, `MiniPoke*` classes, `minipoke.onnx`). Its
versions V1, V2 and V2.1 numbered the observation (the encoder; they still name it), its models were named
after them (`MiniPokeV2_1_22M`: observation V2.1, 22M parameters), and v3 numbered the switch to human
replays while keeping V2.1's observation. minipoke v3 is Gladion v1 (`MiniPokeV3_22M`, strategy
`minipokev3-22m`, became `GladionV1_22M`: same weights, same observation); no earlier minipoke model is still
released, and they keep their minipoke names on this page. Folders of the runs made before the rename keep
the old numbering (`checkpoints/v3/`, `runs/v3/`: Gladion v1's runs).
[minipoke-v2-architecture.svg](minipoke-v2-architecture.svg) draws the model of minipoke v2
(`MiniPokeV2_1M`).

| When | Approach | Result |
|---|---|---|
| Oct 20 | **minipoke V1**: ps-ppo, shrunk. BC on SimpleHeuristicsPlayer, then mirror self-play PPO (`MiniPokeV1_1M`, `V1_4M`) | about 61% vs the heuristic (small) |
| Oct 22-24 | **V2 ablations** on small at matched states: random battle set priors, history features, move tokens, history event tokens, matchup tokens, typed FFN, auxiliary heads, win/loss reward, bigger sizes, a longer recipe (opponent pool, LR schedule, 51-bin value) | set priors and history features beat V1_4M (53.9% over 1,000 team pairs); everything else added nothing |
| Oct 24 | `MiniPokeV2_1M` (set priors + history), first ladder run | 47.9% over 535 battles, performance rating 1109; value head 0.18 too optimistic against humans; moves repeated into revealed immunities |
| Oct 27 | **V2.1**: move effect features (ability, item and type immunities, earlier failures), and the guard | fewer wasted moves (not measured on the ladder alone) |
| Oct 28 | **One-turn search** on Showdown's simulator | +11.9 points against the same model (61.9%); 73.5% vs the heuristic (65.8% without) |
| Nov 4-11 | V2.1 at **22M** (`large`, distilled from the 4M, 10M PPO states on the GPU box) | 55.8% vs its 4M teacher, +5.8 points for 5x the parameters; 15M states no better (48.1%); about 1300 on the ladder |
| Nov 11 | Diagnosis of the plateau | PPO barely moved the policy (median KL 0.0027 per iteration, target 0.03) and the heuristic win rate was flat after 1M states: the training signal, not size or time, was the limit. Options ranked: training on the search's choices, bigger PPO steps, and human data as the long shot (Metamon: offline RL on human replays reached human-level play) |
| Nov 11-13 | **Human replays**: public replays carry input logs, re-simulated on their own server version | all 9,358 replays of the first batch replay exactly; 558 of 561 of the bot's games identical to what ElsaMina received |
| Nov 13 | **Offline RL**, small, 9.4k battles: BC, then AWBC (the plan: a Q head only if AWBC did not beat BC) | AWBC beat BC on every metric and beat the self-play `MiniPokeV2_1_1M` head to head (53.6%); BC lost to it (47.5%). The Q head was never needed |
| Nov 15-21 | `large` on the GPU box: BC and AWBC on 103k battles, then AWBC on 258k: **minipoke v3, `MiniPokeV3_22M`** (`minipokev3-22m`) | test top-1 59.95%; beat `MiniPokeV2_1_22M` 82.3%; PPO from it lost to it (44.7% at iteration 60); with search, 1800+ on the ladder |
| Nov 22 | Self-play PPO, the BC-from-heuristic and distillation commands, the Q head and the self-play models removed | |
| Nov 22 | **Move pooling that ignores slot order** (`--move-pool meanmax`) and **training-only opponent heads** (`--opp-heads`: the opponent's choice and real sets, from both sides of the re-simulations) | measured together in Gladion v1.1: +0.7 points of test top-1 and -0.022 NLL over V1's recipe on the same data |
| Nov 23 | **minipoke renamed Gladion**: minipoke v3 becomes Gladion v1 (`GladionV1_22M`, strategy `gladionv1-22m`, same weights), the code moves to `tools/gladion` and `Strategies/Gladion*` | |
| Nov 28-29 | **Gladion v1.1** (`GladionV1_1_22M`, strategy `gladionv1.1-22m`): v1's observation, meanmax and opponent heads, AWBC on 454k battles for 8 epochs on a rented RTX 3090 | test top-1 61.9% (v1: 60.1%); beat v1 59.0% over 4,000 games, 54.9% over 596 with search on both sides; the bot's default; with search, a peak around 2200 on the ladder (rank 130), 2146 and GXE 80.6% on Nov 29 |

Never tried: training the network on the search's choices (expert iteration), and the PPO step-size
ablation (bigger learning rate, more epochs, bigger batches) planned for minipoke v3 before the human data
made it moot.
