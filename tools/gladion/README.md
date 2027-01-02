# Gladion: battle models for ElsaMina

Gladion is a family of small transformers that play gen 9 random battles in ElsaMina. They learn offline
from human ladder games: a public Showdown replay holds the battle's input log, so re-simulating it
rebuilds what each player saw, and the model is trained on the choices of players rated 1500+ by
behavioural cloning (BC) or advantage-weighted BC (AWBC), as Metamon did (Grigsby et al., RLC 2025,
[arXiv:2504.04395](https://arxiv.org/abs/2504.04395): offline RL on human replays beat imitating them).
Models are exported to ONNX, and at decision time ElsaMina can also search one turn ahead on Showdown's
simulator.

| Released model | Strategies | |
|---|---|---|
| `GladionV1_1_22M` | `gladionv1.1-22m`, `gladionv1.1-22m+search`, `gladionv1.1-22m+deep` | the bot's default, with the deep search |
| `GladionV1_22M` | `gladionv1-22m`, `gladionv1-22m+search`, `gladionv1-22m+deep` | |

`-strategy gladion` picks the latest model, `-strategy calc` the damage calc strategy the models fall back
on. Gladion was called minipoke until Nov 2026: Gladion v1 is minipoke v3 (`MiniPokeV3_22M`), same weights.

## The pipeline

| Step | Script | Output |
|---|---|---|
| 1. Download public replays rated 1500+, with their input logs | `collect_replays.py` | `replays/human/<format>/<UTC day>/<id>.json.gz` |
| 2. Re-simulate each on its own server version, check it against the replay | `resim.py check` | `showdown-versions/` (one checkout per version) |
| 3. Encode each player's states, choices and returns | `human_data.py` | `data/<name>/{train,val,test}` |
| 4. Train | `train.py offline --algo bc\|awbc` | `checkpoints/<run>/offline.pt` |
| 5. Measure on the human test battles, then in games | `train.py offline-eval`, `train.py eval`, `train.py elo` | `runs/<run>/` |
| 6. Release into ElsaMina | `export_onnx.py`, `make_fixtures.py` | `src/ElsaMina.Battles/Models/GladionVN_SIZE/` |
| 7. Analyze the bot's own ladder games | `analyze_replays.py` | `replays/analysis/report.md` |

Formats with player-built teams (gen9ou) have no input log: `spectator.py` replaces step 2, with teams completed
by the team builder ([docs/data.md](docs/data.md#battles-without-an-input-log-gen9ou)). No model is trained on them yet.

`replays/`, `data/`, `checkpoints/`, `runs/`, `export/`, `showdown-versions/` and the Showdown clone
(`pokemon-showdown/`) stay in this directory, ignored by git.

## Setup

```bash
cd tools/gladion
python3 -m venv .venv && source .venv/bin/activate
pip install -r requirements.txt
pip install -r requirements-dev.txt      # + pytest, matplotlib, psutil

# One local Showdown server (Node 22+), for eval, elo, the search, the parity fixtures and the set priors
git clone https://github.com/smogon/pokemon-showdown.git
cd pokemon-showdown && npm install && cp config/config-example.js config/config.js
node pokemon-showdown start --no-security   # leave running, port 8000
```

The deep search (`eval --search --search-engine mcts`, [docs/evaluation.md](docs/evaluation.md#the-deep-search))
also needs its engine, built with Rust (cargo 1.93 or newer): `cd mcts && cargo build --release`.

`eval` and `elo` can start it themselves (`--showdown-cmd "node pokemon-showdown start --no-security"`,
the clone in `--showdown-cwd`, default `pokemon-showdown`). Re-simulation does not use this clone: it
builds one checkout per server version ([docs/data.md](docs/data.md#re-simulation)).

poke-env is pinned to 0.16.1 on purpose: ElsaMina's battle tracker is a port of that exact version, and a
model only plays well on the state it was trained on.

## Releasing a model

A model is named `GladionVN_SIZE` after its version and size (strategy `gladionvN-size`: `GladionV1_1_22M`
is `gladionv1.1-22m`). To release a new one:

1. Export it: `python export_onnx.py --ckpt checkpoints/<run>/offline.pt --out ../../src/ElsaMina.Battles/Models/GladionVN_SIZE`.
2. Record its parity fixtures, Showdown running: `python make_fixtures.py --version N_SIZE --battles 20`.
3. In C#, add `GladionVN_SIZE` and `GladionVN_SIZE_Search` to `BattleDecisionStrategy`, one
   `RegisterGladion<...>` line to `BattlesModule` (with its observation's encoder), and the model to
   `MODELS` in `GladionEncoderV2ParityTest`.
4. Run the tests: the parity test must pass for the new model.

[docs/elsamina.md](docs/elsamina.md#releasing-a-new-model-n_size) has the details, and how to replace a
released model's weights instead.

## Tests

```bash
python -m pytest -q                      # from tools/gladion
(cd mcts && cargo test --release)        # the deep search's engine
dotnet test ../../ElsaMina.slnx --filter "FullyQualifiedName~GladionEncoderV2ParityTest"
```

The Python tests cover the export contract, the encoders, the model, its opponent heads and its memory
(training's windows against a cache carried decision by decision, in PyTorch and ONNX Runtime, and the int8
graph), the dataset, offline RL, paired teams, the search and the deep search, re-simulation and parity on committed fixtures,
replay collection and analysis. The re-simulation tests skip without the Showdown version they need, the
deep search's without its engine, the CUDA tests without a GPU.

## Docs

- [docs/data.md](docs/data.md): collecting replays, re-simulating them, building the dataset.
- [docs/model.md](docs/model.md): the observation, the network (three diagrams of it, from simple to complete) and its sizes,
  the export contract, offline training.
- [docs/evaluation.md](docs/evaluation.md): measuring models on human test battles and in games, Elo, the search
  and the deep search (poke-engine's MCTS on Gladion's candidates, `deep_search.py` and `mcts/`).
- [docs/elsamina.md](docs/elsamina.md): the C# port and its parity rules, the guard, the search and the deep search,
  releasing, the tools.
- [docs/results.md](docs/results.md): the lab notebook: every measurement, the datasets, the minipoke-to-Gladion history.
- [docs/ubuntu.md](docs/ubuntu.md): the pipeline as run on the maintainer's machines.
- [docs/vastai.md](docs/vastai.md): training on a GPU rented by the hour, as Gladion v1.1 was.
