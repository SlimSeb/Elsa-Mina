# The model: observation, network, training

What a model sees, how it is built, how it is trained, and what its export must hold for ElsaMina.

Code: `encoder.py` (V1) and `encoder_v2.py` (set priors, history, move effects, events, matchups, by flag);
`setpriors.py`, `history.py`, `effects.py`, `damage.py` (the matchup damage estimate); `model.py`
(`GladionTransformer`, `ModelConfig`, the size presets); `checkpoint.py` (weights, config, optimizer, set
priors); `offline.py` (BC, AWBC, the value loss, the offline metrics); `train.py` (the CLI: `offline`,
`offline-eval`, `eval`, `elo`); `runtime.py` (logging, the CUDA setup, the Showdown launcher, memory
reporting); `export_onnx.py`.

## The observation

### Encoders

`encoder.py` (V1) turns a poke-env `Battle` into 12 Pokémon tokens' ids and features, their moves, the
field, and the 14-action mask (6 switches, 4 moves, 4 moves with tera). Actions map onto poke-env's
`SinglesEnv` action space, so orders are always built by poke-env itself. `encoder_v2.py` keeps V1's six
arrays unchanged and adds arrays by flag (`encoder_for(cfg, priors)` picks a model's encoder):

| Array | Shape | |
|---|---|---|
| `cand_ids` | int64 [6, K] | candidate move ids per opponent slot (rows = V1's slots 6-11), PAD = none |
| `cand_feats` | f32 [6, K, 40] | V1's 39 move features + fraction |
| `prior_ids` | int64 [6, 2, 4] | row 0: ability ids, row 1: item ids (V1 hashing), by weight then id |
| `prior_w` | f32 [6, 2, 4] | their weights |
| `prior_feats` | f32 [6, 24] | tera weights (20 types), has sets, n consistent / n roles, fallback, Choice possible |
| `hist_ids` (`history`) | int64 [2] | last move used by our active, by theirs (poke-env `Pokemon.last_move`) |
| `hist_feats` (`history`) | f32 [8] | turns since their / our active came in, they / we switched by choice last turn, their / our protect counter, they chose the same move twice in a row, that and a Choice item possible |
| `effect_feats` (`move_effects`) | f32 [12, 4, 6] | per known move, against the opposing active: no effect, ability blocks, status fails, immune before, failed last time, failed the last two times |
| `cand_effect_feats` (`move_effects`) | f32 [6, K, 6] | the same per candidate move, against our active |
| `event_ids` (`history_tokens K`) | int64 [K, 2] | move id (PAD for an entrance), species id of the last K events, oldest first |
| `event_feats` (`history_tokens K`) | f32 [K, 14] | present, ours, move, entrance, dragged, called/locked, crit, miss, super effective, resisted, immune, failed, KO, turns ago |
| `matchup_feats` (`matchup_tokens`) | f32 [12, 16] | our mon i vs their active, our active vs their mon j: expected damage of each known move both ways (`damage.py`), max each way, KO flags, move order |

The released models read **V2.1**: V2 with `history` and `move_effects` (`encoder_v2.py --move-effects`),
the current turn plus the summaries above of the last turn or two. History and move effects read
poke-env's state (`last_move`, `_active_turns`, `protect_counter`) and the battle's protocol log
(`Battle._replay_data`, every parsed line but `|request|`), so the encoder stays a function of the battle:
re-encoding recorded fixtures from their lines reproduces every array.

`history_tokens` (the last K events as tokens) and `matchup_tokens` exist in Python only: ElsaMina's
encoder refuses a spec using them, so a model trained with them needs those arrays ported first. Neither
gained anything under self-play, and neither has been tried on human data.

### Set priors

`setpriors.py` loads Showdown's gen 9 random battle sets (`data/random-battles/gen9/sets.json` in the
clone). Each species has a few roles, each with a movepool, abilities and tera types; **the gen 9 file has
no items** (Showdown's `teams.ts` picks them in code), so the item prior is empty with it. For each revealed
opponent Pokémon:

- **Species**: its id, else its dex `battleOnly` form(s), then `baseSpecies` (Palafin-Hero → palafin).
- **Evidence**: revealed moves, its revealed base ability, revealed item, and its tera type once
  terastallized. Evidence outside the species' whole pool says nothing about its roles (Struggle, moves
  called by Sleep Talk, Trace, Illusion...) and is ignored. A role is consistent when it contains every
  remaining piece. No consistent role → every role of the species ("fallback").
- **Candidates**: moves of the consistent roles not revealed yet, ranked by the fraction of consistent roles
  containing them (descending), ties by move id (ascending), the first K = 8 kept. They go through the same
  move embedding and features as known moves, plus a known/candidate flag and that fraction.
- **Abilities, items, tera types**: weight of x = mean over consistent roles of [x in role] / |role's x| (a
  revealed one: 1), as a weighted embedding sum (abilities, items) and a weighted multi-hot (tera).
- **Choice item possible**: a revealed Choice item, or an unknown item, no revealed status move other than
  Trick / Switcheroo / Healing Wish, and a consistent role that can be dealt a set without status moves (as
  `teams.ts` hands out Choice items).

Checkpoints and datasets store the priors they were built with (Showdown's sets change over time), and
exports write them to `set_priors.json`. Every V2 model so far shares the same priors (f05fb3c538a6).

### Move effects

V1's move features read poke-env's type chart only, which ignores abilities (Earthquake into Levitate looks
super effective). `effects.py` adds, for each move against the opposing active: **no effect** (the type
chart, a revealed Air Balloon or Safety Goggles, or the target's types make it a sure miss), else **ability
blocks** (the probability that the target's ability stops it: its revealed one, else its set priors'
weights, else its possible abilities, times the probability that the owner is not a Mold Breaker);
**status fails** (a major status into a target that has one); and from the protocol log
(`history.move_outcomes`) **immune before**, **failed last time / twice**. Every rule is in the spec as
data.

## The network

Three diagrams of `GladionV1_1_22M`, from the simplest to every layer. `make_diagrams.py` in this folder
draws them (`python3 docs/make_diagrams.py` from `tools/gladion`, standard library only): update its numbers
when the released model changes.

**The simple view**: what goes in, what comes out.

![Gladion v1.1, the simple view](gladion-architecture-simple.svg)

**Tokens and heads**: how the inputs become 15 tokens, what the transformer does with them, and the heads
that read its output.

![Gladion v1.1, tokens and heads](gladion-architecture-detailed.svg)

**The complete network**: every ONNX input, layer size and parameter count, the training losses, and how
ElsaMina plays it.

![Gladion v1.1, the complete network](gladion-architecture-complete.svg)

`model.py`: tokens `[actor, critic, field, 6 ours, 6 theirs]`. State tokens attend to each other, actor and
critic to the state and themselves. With V2, each opponent's candidate moves go through the move MLP (with
a known/candidate flag and their fraction), and their fraction-weighted mean, the ability and item prior
embeddings and the prior features join its token. The policy head is a pointer head: switch logits from our
6 Pokémon tokens, move logits from the active Pokémon's 4 move vectors (normal and tera). The value head is
scalar or 51-bin distributional; `forward()` always returns its expected value. Attention is
`scaled_dot_product_attention` with a boolean mask (CUDA, CPU and ONNX export).

Two architecture options for a new model change no observation and gained nothing under self-play:
`--move-tokens` (one token per Pokémon and move slot; the move head reads our active's move tokens after the
transformer) and `--typed-ffn` (one feed-forward block per token type).

### Move pooling

Without move tokens, a Pokémon token reads its 4 known move vectors end to end (`--move-pool concat`, 4 x
d_model inputs: Gladion v1's). The slots follow poke-env's `mon.moves` order: the request's for our Pokémon,
the order they were revealed in for the opponent's, so the same set gives different tokens depending on the
order it was seen in. `meanmax` reads their mean and max over the slots that hold a move instead (2 x
d_model; zero for a Pokémon with no known move), the same in any order. The move head still scores each
slot, so the actions don't change, and `large` with the V2.1 observation has 1.05M fewer parameters. The
export's inputs, outputs and `encoder_spec.json` are the same either way. `--init` keeps its checkpoint's
pooling. Gladion v1.1 uses `meanmax`.

### Opponent heads

`--opp-heads` adds heads used in training only. A re-simulated replay holds both sides' requests and
choices, so each decision can also learn what its player could not see (`opp_targets.py`). Showdown sends
both sides a request in each batch (a `wait` one to the side with nothing to choose), so the k-th requests
of the two sides pair up; a battle whose sides have different counts gets no choice targets. The targets,
in our view's terms:

- the opponent's choice from the same state: switch to one of our view's 6 opposing slots (0-5), to a
  Pokémon not revealed yet (6), its active's known move j (7-10), candidate move k from the set priors (11
  to 10 + K; K = 0 in V1), or any other move (11 + K). None for a wait, a recharge, or a move while our view
  has no opposing active. And whether it terastallized, when it could;
- each revealed opposing Pokémon's real item (hashed as the encoder does), ability, tera type and moves,
  from the opponent's first request (items not consumed yet).

The heads read the final tokens: a query from the actor and critic tokens; a pointer over the 6 opposing
Pokémon tokens for switches, and over their active's known and candidate move vectors (before the
transformer) for moves, with the classes our view rules out masked; one linear for "a Pokémon not revealed
yet" and "another move"; and per opposing token, linear heads over items, abilities, tera types and moves.
The loss adds `--opp-coef` (0.5) x the mean of their six cross-entropies, each divided by log(classes)
(about 1 at init, like the value loss).

`forward()` never reads them: the export is the same model's without them (same ONNX inputs, outputs and
weights, same `encoder_spec.json`). `--init` adds fresh heads to a checkpoint that has none. Each epoch logs
their loss (`opp`) and the opponent's choice top-1 on validation; the test metrics and `offline-eval` add
the choice's top-1 and NLL, tera accuracy, top-1 on the items and abilities not revealed yet, tera type
top-1, and recall@4 of the moves not revealed yet (the 4 likeliest among those our view does not show).
They are not the auxiliary heads of the old self-play ablations, whose `aux_*` weights old checkpoints drop
when they load. Gladion v1.1 trained with them.

### Sizes

| `--size` | d_model / layers / heads | FFN | Value head | Parameters (V2.1 observation) |
|---|---|---|---|---|
| `small` | 128 / 3 / 4 | x2 | scalar | 0.98M |
| `medium` | 256 / 4 / 8 | x2 | 51-bin two-hot over [-1.6, 1.6] | 4.1M |
| `wide` | 256 / 3 / 8 | x4 | scalar | 4.4M |
| `wide-medium` | 256 / 3 / 8 | x4 | 51-bin | 4.4M |
| `large` | 512 / 5 / 8 | x4 | 51-bin | 22.5M (the released models) |

`large` fits an 8 GB GPU: training at `--minibatch` 512 holds about 3 GiB. What limits growth is git, not
memory: models are committed, and GitHub warns above 50 MiB and refuses files over 100 MiB. Measured shapes
(ONNX size, and what one decision costs ElsaMina on one CPU thread):

| d_model / layers | Parameters | ONNX | CPU per decision |
|---|---|---|---|
| 256 / 3 (`wide-medium`) | 4.4M | 17 MiB | 1.4 ms |
| 384 / 3 | 9.4M | 36 MiB | 3.2 ms |
| 512 / 3 | 16.2M | 62 MiB | 5.3 ms |
| 512 / 4 | 19.3M | 74 MiB | 6.3 ms |
| **512 / 5 (`large`)** | 22.5M | 86 MiB | 7.4 ms |
| 640 / 3 | 24.9M | 95 MiB | 8.1 ms |

## `encoder_spec.json` and the export contract

`export_onnx.py --ckpt <checkpoint> --out <folder>` writes `gladion.onnx`, `encoder_spec.json` and
`set_priors.json`. The spec holds everything the C# encoder needs: vocabularies, item hashing, one-hot
orderings, feature sizes, and for V2 `"encoder_version": 2`, every ONNX input in order with its shape, the
config fields that shape the observation, the set priors file and its sha256, and every rule of the history
and move effect features (including what the C# tracker must keep beyond poke-env's state). The outputs are
`logits [B, 14]` and `value [B]`. `tests/test_export_contract.py` checks the contract. Two models trained on
the same observation (same encoder flags and set priors) export the same `encoder_spec.json`.

## Offline training

```bash
python train.py offline --data data/<name> --size large --algo awbc --ckpt-dir checkpoints/<run>
python train.py offline --data data/<name> --size wide-medium --algo bc --ckpt-dir checkpoints/<run>   # quick baseline
python train.py offline --resume checkpoints/<run>/offline_last.pt --data data/<name>                 # after a stop
```

Both algorithms train the value head on the dataset's returns (`--vf-coef` 0.5 x the value loss: MSE for a
scalar head, the two-hot cross-entropy divided by log(bins) for a distributional one (`--value-ce-norm`), so
a fresh head scores about 1 either way). Steps without a label train the value head, never the actor.

- `bc`: -log pi(a|s) of the human's action.
- `awbc` (AWR / CRR): -w(A) log pi(a|s). A is GAE (gamma 0.995, lambda `--gae-lambda` 0.95) along each human
  trajectory with the value head as the critic, recomputed by an ordered pass over the training set at the
  start of each epoch. `--weight exp`: min(exp(A / std(A) / `--beta`), `--max-weight` 20); `--weight
  binary`: 1[A > 0]. The first `--warmup-epochs` (1) are plain BC while the critic learns.

A model with opponent heads also trains them (`--opp-coef` x their loss).

The labels are one-hot, so a big model memorizes them: every epoch is scored on the validation battles, the
best one (validation NLL) is `offline.pt`, `offline_last.pt` is the last epoch with what `--resume` needs,
and training stops after `--patience` (2) epochs without a better one. At the end the best epoch is
measured on the test battles (`offline_metrics.json`). The cosine LR schedule spans the `--epochs` asked
for, and `--resume` keeps the run's own, so settle the count at the start: asking for many more epochs than
early stopping will allow wastes the end of the schedule.

The log prints one line per epoch and nothing in between, so a long epoch can look like a hang. To stop a
run, press Ctrl-C about 30 s after an `epoch N/M` line, once its checkpoints are saved. `--resume` then
continues exactly: the optimizer, the LR schedule, early stopping and the shuffling. On a finished run it
only recomputes the test metrics. A new run in a folder that already holds one starts over and overwrites
its `offline.pt`, and by default appends to the same `runs/<folder name>/train.log`: give each run its own
`--ckpt-dir` and `--run`.

Training targets a CUDA GPU: `--device auto` picks it when PyTorch sees one (ROCm's PyTorch also calls its
GPU `cuda`), else the CPU. On the GPU, float32 matmuls use TF32 (NVIDIA Ampere and newer), batches are
copied through pinned memory, and nothing in an epoch waits for the GPU but the finite-loss check, so the
next batch is prepared while the GPU computes. Each epoch's log line gives the most GPU memory the run held
(`gpu_peak_mib` in the history). `--amp bf16` runs the training forward passes in bfloat16 autocast; the
weights, their gradients, the losses and the validation stay float32. Its losses stay within 0.3% of
float32's on the test datasets; no full run has been compared both ways. PyTorch's CPU threads are sized
from the CPU quota (`runtime.usable_cpus()`), not the host's core count, so a container does not throttle.

| Option | Default | |
|---|---|---|
| `--size` | `wide-medium` | a new model's architecture ([Sizes](#sizes)); it reads the dataset's observation (encoder flags, set priors) |
| `--init CKPT` | | start from a checkpoint instead (same observation as the dataset) |
| `--resume CKPT` | | continue a stopped run from its `offline_last.pt`, with its own model and settings |
| `--ckpt-dir`, `--run` | `checkpoints/human-<algo>`, the checkpoint folder's name | where `offline.pt` goes; `runs/<run>/train.log` |
| `--epochs`, `--patience` | 10, 2 | |
| `--lr`, `--lr-min-ratio`, `--warmup-steps` | 3e-4, 0.1, 200 | peak LR, cosine to that fraction of it |
| `--minibatch` | 512 | |
| `--dropout` | 0 | against memorization on a big new model (0.1 is a starting point) |
| `--train-min-rating` | 0 | train the actor only on players rated this or more (the dataset already starts at 1500) |
| `--min-rating` | 1700 | the metrics' strong players |
| `--move-tokens`, `--typed-ffn` | off | architecture options ([The network](#the-network)) |
| `--move-pool` | `concat` | `concat` or `meanmax` ([Move pooling](#move-pooling)); with `--init`, only the checkpoint's own |
| `--opp-heads` | off | training-only opponent heads, on a new model or added to `--init`'s; the dataset needs their targets |
| `--opp-coef` | 0.5 | x the opponent heads' loss (0: not trained) |
| `--algo`, `--weight`, `--beta`, `--max-weight` | `bc`, `exp`, 1, 20 | above |
| `--warmup-epochs`, `--gae-lambda`, `--vf-coef` | 1, 0.95, 0.5 | above |
| `--device` | `auto` | `auto`, `cuda`, `cuda:N` or `cpu` |
| `--amp` | `off` | `bf16`: bfloat16 autocast for the training forward passes (NVIDIA Ampere or newer); also applies to `--resume` |
