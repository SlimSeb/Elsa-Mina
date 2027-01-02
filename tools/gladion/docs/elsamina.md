# Gladion in ElsaMina

How the bot plays an exported model, how to release one, and the tools that check it: the parity fixtures,
the ladder analysis and the playground.

Code: `export_onnx.py` (exports a checkpoint: ONNX, `encoder_spec.json`, `set_priors.json`),
`make_fixtures.py` (records battles for ElsaMina's parity tests), `analyze_replays.py` (analyzes the bot's
own ladder games), `playground/` (runs a released model in the browser).

## Versions and names

Each exported model is named after its **version** and its size in parameters: `GladionV1_22M`, strategy
`gladionv1-22m`. A Gladion version is a model generation: v1 is the first trained on human replays, a new
major version changes the training or the observation, and a minor version adds input flags to its
version's observation or improves the network or its data on the same observation (written `1_1` in names,
`gladionv1.1-...` as a strategy).

The observation has its own version, the encoder's: `encoder.py` is V1, `encoder_v2.py` V2, and
`encoder_v2.py --move-effects` V2.1, which Gladion v1 and v1.1 read. Models of one encoder share their C#
encoder: both play with `GladionEncoderV2`, which reads the flags from the spec. (minipoke numbered its
models after the observation, `MiniPokeV2_1_22M` for V2.1, until its v3 numbered a training change: see
[results.md](results.md#history).)

ElsaMina keeps the models worth playing ([README](../README.md)), each alone or `+search`. `-strategy
gladion` picks the latest model, and `-strategy calc` switches to the damage calc strategy the models fall
back on.

## The C# port

The C# side reproduces what the model sees in training:

| Python | C# |
|---|---|
| poke-env's battle tracking | `src/ElsaMina.Battles/Tracking` (shared by every version) |
| `encoder.py`: slots, ids, item hashing, action mask | `Strategies/Gladion/GladionEncoder.cs` (shared) |
| `encoder.py`: feature vectors | `Strategies/GladionObservationV1/GladionEncoderV1.cs` |
| `encoder_v2.py`: V1's arrays, then set priors and history | `Strategies/GladionObservationV2/GladionEncoderV2.cs` (extends V1's) |
| `setpriors.py`, `history.py` | `Strategies/GladionObservationV2/SetPriors.cs`, `ProtocolHistory.cs` |
| `effects.py`, `history.move_outcomes` | `Strategies/GladionObservationV2/MoveEffects.cs`, `MoveOutcomes.cs` |
| `export_onnx.py` outputs | `src/ElsaMina.Battles/Models/GladionVN_SIZE/` (one per model) |
| ONNX inference, action → `/choose` | `Strategies/Gladion/` (shared) |
| `search.py`, `search_sim.js` | `Strategies/GladionSearch/` |

**Parity rules.**
- Any difference between the two encoders is silent: the model still plays legal moves, just badly. The
  parity fixtures (`make_fixtures.py`, replayed by `GladionEncoderV2ParityTest`) catch it: run that test
  after touching the tracker or an encoder.
- The tracker must match poke-env 0.16.1, quirks included. Never "fix" a quirk toward Showdown's truth.
- Upgrading poke-env, or changing what an encoder reads from it, means checking the C# tracker against new
  fixtures too.
- The parity fixtures compare the model's own argmax, without the guard.

## Around the model

**The guard** (`Strategies/Gladion/GladionActionGuard.cs`). The bot plays the most likely legal action,
unless the guard vetoes it, then the most likely one left (each override is logged). It vetoes what is sure
to be wasted:
- a move our active Pokémon already used on the opposing active with no effect (`|-immune|`), while neither
  terastallized since (Tera Blast, Weather Ball, Endeavor and the like excepted);
- a move that only heals, at full HP; Sleep Talk and Snore while awake;
- a hazard the opponent's side already has every layer of;
- a status move that raises the user's stats, when every stat it raises is already at +6 (Charge and
  Defense Curl excepted: their volatile does more);
- Take Heart at +6 Sp. Atk and Sp. Def without a burn, paralysis or poison to cure (its boosts are in its
  code, not its data, so the rule above misses it; asleep or frozen, the status is gone before it moves);
- Substitute while ours is up;
- Wish while our side's Wish is still pending (used last turn, it heals at the end of this one): it fails
  (`PendingWishes`, `search.pending_wishes`);
- every switch after Showdown answered "Can't switch: The active Pokémon is trapped", until either active
  Pokémon changes.

`analyze_replays.py` applies the same rules (`guard_vetoes`) to check saved ladder games: change both
together. A battle whose own choices contradict a rule (an older build, or no guard) is checked without it.

**The value calibration** (`value_calibration.json` next to the model, optional).
`analyze_replays.py --write-calibration` fits expected return = scale x value + offset on the ladder battles
and writes it; ElsaMina logs the expected return next to the value. Nothing plays from it.

## The search in ElsaMina

Each model has a search variant, `-strategy <model>+search`: the same model and guard, plus the one-turn
search of [evaluation.md](evaluation.md#the-one-turn-search). Configuration (`config.json`):

| Setting | |
|---|---|
| `ShowdownDirectory` | a pokemon-showdown package: `npm install pokemon-showdown@0.11.11`, `/opt/showdown/node_modules/pokemon-showdown` in the Docker image, or a local clone. The search variants are only offered when it is set |
| `NodePath` | the Node executable, default `node` |

`Strategies/GladionSearch` ports `search.py`: `ShowdownSimulator` runs the same `search_sim.js` (copied next
to the bot), `SearchPositionBuilder` is `position_of`, and each simulated turn is scored by replaying the
battle's lines plus the turn's through ElsaMina's own tracker, so the model sees exactly the state it would
see live. The search chooses among the actions `GladionActionGuard` allows and takes about 0.5 s.
`MoveLocks` is `move_locks` (the Encore and Disable the tracker can't describe), `PendingWishes` is
`pending_wishes` (each side's pending Wish, written as Showdown's slot condition and passed on to the deep
search's engine), `OpponentHistory` is
`opponent_history`, and `GladionSearchOptions` holds `SearchConfig`'s settings:
`HistoryPseudoCount` (2; `double.PositiveInfinity` predicts the equilibrium alone) and `PlayMix` (true; false
always plays the best score, as before December 2026) are the ones to flip when measuring on the ladder.

Fallbacks: past 8 s, or if anything fails, the bot plays the model's choice; after 5 failures in a row the
simulator turns itself off until the bot restarts. With `LogLevel` Debug, the log shows every decision the
search changed. Keep `search.py` and the C# search in step: `search.py` is where the search is measured.

## The deep search in ElsaMina

Each model also has a deep search variant, `-strategy <model>+deep`: the search variant plus the deep search
of [evaluation.md](evaluation.md#the-deep-search), in its measured winner's settings (`tiebreak`, 4 x 500
ms). It isn't the default: the ladder decides. It is offered when the simulator is and:

| Setting | |
|---|---|
| `MctsEnginePath` | the gladion-mcts binary, a relative path being the bot's directory's: `Search/gladion-mcts` in the Docker image, which the server runs; locally, `cd tools/gladion/mcts && cargo build --release` gives `target/release/gladion-mcts` |

The Docker image builds it in a `rust:1.93-slim-bookworm` stage from `tools/gladion/mcts` (`--locked`: the
pinned poke-engine) and puts it in the bot's directory as `Search/gladion-mcts`, next to `search_sim.js`;
`.dockerignore` lets in only the engine's sources and `search_sim.js` from `tools/`. `ci.yml` and `deploy.yml` run
its `cargo test` with the same toolchain. To play `+deep` on the server, its `config.json` (the `CONFIG_FILE`
secret) needs `"MctsEnginePath": "Search/gladion-mcts"`.

`MctsEngine` runs the binary the way `ShowdownSimulator` runs Node (both are a `WorkerProcessPool`: 2
processes started by the first request, one that fails or misses its reply timeout replaced, off after 5
failures in a row until the bot restarts). `GladionTurnSearch.ChooseDeepAsync` asks `search_sim.js` for the
determinizations' states with the one-turn search's own request, then `GladionDeepSearch` sends them with
the candidates to the engine and chooses; `DeepSearchScores` ports `deep_search.py`'s `deep_scores`, `tied`,
and `combine` and `deep_mix` in `tiebreak` mode. `GladionSearchOptions` mirrors `SearchConfig`'s
`mcts_determinizations` (4), `mcts_ms` (500), `mcts_iterations`, `mcts_threads` (1), `mcts_tera_penalty` (0)
and `tie_margin` (0.02).

A decision takes the one-turn search's time plus about 2 s of engine time (3.1 s with `GladionV1_1_22M` on
a desktop). The engine searches by time: battles played at once on one core share it, each getting fewer
iterations. The deep step only starts when the decision's 8 s still hold the engine's budget plus 1 s, and
its reply timeout stays inside them; then, and on any failure (an item poke-engine doesn't know, a timeout,
the engine off), the one-turn search's choice is played. With `LogLevel` Debug, the log shows each deep
decision and each fallback's reason. Keep `deep_search.py` and `GladionDeepSearch` / `DeepSearchScores` in
step.

The battle assistant (`tools/showdown-assistant`) shows the deep search in its default tab, with the
gladion-mcts binary built in `tools/gladion/mcts` (or `--MctsEnginePath`). Its advice is the best score (no
draw), as with the one-turn search, and it shows the spread instead: MCTS's visit shares, the one-turn search's
equilibrium mix.

## Replacing a released model

A model trained on the same observation as a released one (same encoder flags and set priors) exports the
same `encoder_spec.json`, so only `gladion.onnx` changes:

```bash
python export_onnx.py --ckpt checkpoints/<run>/offline.pt --out export/<run>
cp export/<run>/gladion.onnx ../../src/ElsaMina.Battles/Models/GladionVN_SIZE/gladion.onnx
git diff --stat ../../src/ElsaMina.Battles/Models/GladionVN_SIZE/   # only gladion.onnx
python make_fixtures.py --version N_SIZE --battles 20                # Showdown running
```

The last step is required: the parity fixtures also store the logits of the model they were recorded with,
which `GladionEncoderV2ParityTest` compares with ElsaMina's onnxruntime. To keep the old model available
side by side instead, release the new one under its own name.

## Releasing a new model N_SIZE

`N_SIZE` is the version and the size: `1_4M` for a ~4M v1 model (strategy `gladionv1-4m`), `1_1_22M` for a
minor version of v1 (strategy `gladionv1.1-22m`), `2_22M` for the next generation (strategy
`gladionv2-22m`).

1. Export the checkpoint into its model directory:
   ```bash
   python export_onnx.py --ckpt checkpoints/<run>/offline.pt --out ../../src/ElsaMina.Battles/Models/GladionVN_SIZE
   ```
2. Record parity fixtures, Showdown running: `python make_fixtures.py --version N_SIZE --battles 20`.
3. On the C# side:
   - add `GladionVN_SIZE` to `BattleDecisionStrategy`, and `GladionVN_SIZE_Search` after the other search
     variants (`RegisterGladion` registers it with the model);
   - add `RegisterGladion<...>(builder, BattleDecisionStrategy.GladionVN_SIZE);` to `BattlesModule`, with the
     encoder of its observation (`GladionEncoderV2` for V2.1). New input arrays mean porting them to the
     encoder first;
   - add the model to `MODELS` in `GladionEncoderV2ParityTest` (or a new version's copy of it).
4. Run the tests. The parity test must pass for the model: every array equal to what the Python encoder
   produced, every action mapped to the order poke-env sent, and the same logits in Python's onnxruntime and
   ElsaMina's.

Not supported by ElsaMina yet (Gladion v1.2, in development): a model with memory, whose graph also takes
the battle's cache and returns the decision's token ([model.md](model.md#encoder_specjson-and-the-export-contract)),
and the int8 graph `export_onnx.py --int8` writes next to `gladion.onnx` (`gladion.int8.onnx`): leave it
out of the model folders until ElsaMina reads it.

## Ladder replays: `analyze_replays.py`

`-savereplays` keeps, for each ladder battle, every line the bot received (`<id>.log`) and Showdown's public
replay (`<id>.json`, with the input log). `analyze_replays.py` replays each log into poke-env, runs the
model on every decision point and writes a report:

```bash
python analyze_replays.py replays/replays --out replays/analysis      # ~20 s, cached after
python analyze_replays.py replays/replays --out replays/analysis --write-calibration
```

`report.md` has the key findings, results by opponent rating, how battles ended, the parity check (the
committed choices against the argmax of the model that played, with or without the guard, or among the
search's candidates), the value head and its calibration, and the bot's behavior next to the humans' (moves
into immunities, failed moves, tera timing...). `battles.csv`, `decisions.jsonl` and
`value_calibration.json` hold the numbers. The replay folder is only read. `PLAYED_BY` at the top of the
script names the model the report is about (set it to the model that played the games); `COMPARE_WITH`
names another released model to run on the same states, or none.

## The playground

`playground/` is a static page that runs a released model in the browser (onnxruntime-web 1.20.1 from
jsDelivr, wasm) on the battle states of its parity fixtures, and lets you edit them:

```bash
python3 -m http.server 8765        # from the repository root
open http://localhost:8765/tools/gladion/playground/
```

Pick a model and one of its fixtures, or drop any fixture `.json.gz` on the page. Step through the
decisions with the slider or the arrow keys: the page shows the battle log so far, the 12 Pokémon, the field
and the v2 inputs, the 14 action probabilities and the value (the expected return, not a win probability).
Edits (HP, status, boosts, weather, hazards, the action mask, any raw input cell) re-run the model at once;
an edited input is not re-encoded. The page never encodes a battle itself: every input comes from a fixture.
