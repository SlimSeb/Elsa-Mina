# Data: replays, re-simulation, the dataset

Steps 1 to 3 of the [pipeline](../README.md#the-pipeline): download public human replays, re-simulate each
on its own Showdown version, and encode every decision into the dataset `train.py offline` learns from.

Code: `collect_replays.py` (downloads), `showdown_versions.py` (a built Showdown checkout per server
version), `resim.js` (re-simulates input logs on one), `resim.py` (judges re-simulations, checks the bot's
own games), `human_data.py` (builds the dataset), `dataset.py` (the sharded on-disk format and its
streaming loader), `opp_targets.py` (the opponent heads' targets).

## Collecting replays

Every public replay's JSON (`https://replay.pokemonshowdown.com/<id>.json`) holds the battle's input log:
the server version (a git commit), the battle and team seeds, both players' ratings and every choice.
`collect_replays.py` downloads the ones rated `--min-rating` or more:

```bash
python collect_replays.py                                    # runs until stopped, resumes where it stopped
python collect_replays.py --min-rating 1600 --oldest-days 90
python collect_replays.py --skip-from replays/human/<archive> --skip-from <archive>.zip
python collect_replays.py --backfill-from "<UTC date>" --head-from "<UTC date>"
python collect_replays.py --summary                          # what is on disk: replays, sides by rating, versions
```

Only random formats have an input log: replays of formats where players bring their own teams (gen9ou...)
are served without one (checked 2026-12-13 on every gen9ou replay sampled, rated or not), presumably since it would
reveal both teams. The collector skips them as unusable unless given `--log-only`, which keeps their battle
log: what spectators saw, each player's rating on its `|player|` line. They cannot be re-simulated.

Two sweeps share the requests: the **head** fetches what was uploaded since the last head sweep, every
`--head-every` seconds, and the **backfill** pages back through older uploads in between, down to
`--oldest-days`. Each replay is saved once, as `<out>/<UTC upload day>/<id>.json.gz` (the JSON as served);
`<out>/state.json` holds both cursors.

| Option | Default | |
|---|---|---|
| `--format` | `gen9randombattle` | |
| `--min-rating` | 1500 | the replay's listed rating, close to the players' average |
| `--out` | `replays/human/<format>` | |
| `--oldest-days` | 365 | how far back the backfill goes |
| `--head-every` | 900 | seconds between head sweeps |
| `--delay` | 2 | seconds between requests, at least 1 |
| `--max-replays` | | stop after saving this many |
| `--max-blocks` | 4 | stop after this many 403s in a row |
| `--user-agent` | the script's own | |
| `--log-only` | | also keep replays without an input log (battle log only) |
| `--skip-from PATH` | | a folder (any depth) or a .zip of replays not to download again; repeatable |
| `--backfill-from`, `--head-from` | | the edges of a span collected elsewhere (below) |
| `--summary` | | print what is on disk and exit, no requests |

**Archiving.** The collector only knows the replays in its own folder. To archive some (move or zip day
folders), leave `state.json` in `<out>` and pass every archive with `--skip-from`, or the replays at the
edges of the moved ones are downloaded again.

**A span collected elsewhere** (another machine, a folder you don't have here): give its edges as UTC dates
(`"YYYY-MM-DD"` or `"YYYY-MM-DD HH:MM:SS"`) or unix times. `--backfill-from` starts the backfill there
(replays uploaded before it), `--head-from` starts the head there (replays uploaded from it on). Neither
moves a cursor back over what `<out>` already covered, so the same command line restarts the run. A dataset
build in progress refuses a replay folder whose files change: collect each new round into a new folder,
with one `--skip-from` per folder already collected.

**Rate limiting.** One request at a time, `--delay` apart, with its own User-Agent (Cloudflare refuses
Python's default one). It waits on 429 and 5xx (Retry-After, else 1 minute, doubling), slows down after a
429, and stops after `--max-blocks` refusals (403) in a row: wait a few hours, then run it again with a
longer `--delay`. At 2 s it saves about 1,500 replays an hour while paging back.

The listed rating is the replay's; the dataset filters on each player's own rating (its `>player` line).

## Re-simulation

Run through its server version's simulator, a replay's input log rebuilds what each player's client
received (a refused choice never reaches the input log).

- `showdown_versions.py` keeps one checkout per version under `showdown-versions/`: a blobless bare clone
  of smogon/pokemon-showdown, a worktree per commit, `node build`, and one `node_modules` per distinct
  `package-lock.json` (`npm ci --omit=dev`), shared through a symlink. A version builds in about 40 s the
  first time and a few seconds after. Failures are recorded in `failed.json`, their battles dropped, and
  not retried unless asked (`--retry-builds`).
- `resim.js` (Node, one process per version) writes the input log line by line into that version's own
  `BattleStream` (`_writeLine`, then `sendUpdates`, as the server does for each line), splits each update
  per player with the version's own `extractChannelMessages`, and records which input log choice answered
  each request. `>chat` lines are skipped.
- `resim.py` drives the workers and judges each re-simulation: every choice accepted, the battle ended, and
  its omniscient view (exact HP of both sides, which is what a public log is) equal to the replay's log line
  for line, once both are reduced to the simulator's lines (`battle_lines`: joins, chat, timers, `|raw|`
  and the like are left out).

```bash
python resim.py check replays/human/<folder> [more folders or files]   # drop rate per server version
python resim.py parity replays/replays                                  # the bot's own games against their .logs
```

Both take `--workers` (Node processes, default 4), `--limit N` and `--versions` (the checkouts folder);
`check` also takes `--retry-builds`, `parity` takes `--models` (the released models whose encoders are
compared, default `GladionV1_22M`).

**Parity.** The bot's own ladder games (`-savereplays` keeps the replay with its input log, and the `.log`
of every line ElsaMina received live) check the whole chain: the bot's side of the re-simulation must equal
the `.log`'s battle lines (requests and their rqid included), poke-env fed either one must make the same
decisions with the same encodings, and the re-simulation's choices must map to the same actions as
`analyze_replays.py`'s alignment of the `.log`. The one known difference: when Showdown refuses a switch
because the active Pokémon is trapped, the `.log` has the `|error|` and a second request, which the input
log cannot hold. `tests/test_resim.py` runs the check on three committed games (`tests/fixtures/resim`,
names anonymized).

Details for reading the code:
- `resim.js` adds the `rqid` the server adds to requests (`room-battle.ts`: one counter per battle, shared
  by both sides, the first request is 2).
- poke-env counts a battle at `|init|battle` and waits for that count at `|win|`, so `resim.side_decisions`
  prepends it; it reads the format from the room name, so the tag is `battle-<replay id>`.

## The dataset

```bash
python human_data.py replays/human/<folder> [more folders] \
    --encoder-from ../../src/ElsaMina.Battles/Models/GladionV1_1_22M --out data/<name>
```

In each battle, the sides whose player is rated `--min-player-rating` (1500) or more, by their own rating,
are fed to poke-env 0.16.1 (`analyze_replays.ReplayPlayer`) and encoded with the student's encoder
(`--encoder-from`: a checkpoint, or a released model's folder for its flags and set priors; V1 when
omitted). Each choice is mapped to the 14 actions (`analyze_replays.choice_to_action`). Battles forfeited
or timed out before turn `--min-turns` (3) are dropped. A decision without a usable label (an unanswered
last request, a choice outside poke-env's mask) keeps its step with action -1, so trajectories stay whole.

A dataset has one observation: to train a model on another, rebuild with `--encoder-from` a checkpoint or
model folder that has the flags wanted.

**Rewards.** `--faint-reward` (0.1) per faint difference (theirs minus ours) after each decision, +-1 at the
end, discounted by `--gamma` (0.995). The value head learns these returns, and the search adds the same
faint reward to each simulated turn (`--search-faint-reward`): keep them equal.

**Splits.** Battles are split whole by upload time: the newest `--test-frac` (10%) test, the `--val-frac`
(5%) before them validation (early stopping), the rest trains.

**Building.** Each chunk of `--chunk` (100) battles is a task for one of `--processes` (3) workers. A
worker takes about 0.6 GB plus a ~0.2 GB Node process: set `--processes` to fit your RAM, about 0.8 GB each.
`--out` must not hold a dataset already, so give each build its own. A stopped build resumes when run again
with the same command line (`<out>/chunks/`), as long as the replay folders don't change. Shards are
float16 features and int16 ids, about 170 bytes a decision. Workers are replaced every 25 chunks by a new
pool per round of processes x 25 chunks, because `max_tasks_per_child` hangs once every worker has retired
(CPython gh-115634).

### Shard fields

Besides the observation, each row has the policy target `probs` (float16 [14], the one-hot action),
`action` (int8, -1 = no label), `ret` (float16, the return) and `value` (0, unused here), plus the fields offline RL needs to
put rows back in trajectory order and the opponent heads' targets (`EXTRA` in `human_data.py`, stored by
`dataset.py`):

| Field | Shape, dtype | |
|---|---|---|
| `traj` | int32 | battle x 2 + side |
| `step` | int16 | the decision's index in its trajectory |
| `reward`, `done` | float16, uint8 | the step's reward, the last step of the trajectory |
| `rating`, `turn` | int16, int16 | the player's own rating, the battle turn |
| `label_ok` | uint8 | the action is a usable label |
| `result` | int8 | the battle's result for this side |
| `opp_act` | int16 | the opponent's choice from the same state, one of 12 + K classes in our view's terms |
| `opp_tera` | int8 | it terastallized (a move choice, when it could) |
| `opp_item` | int16 [6] | per opposing slot of our view: its real item, hashed like `encoder.item_id` |
| `opp_ability` | int16 [6] | its real base ability (`ABILITY_VOCAB`) |
| `opp_tera_type` | int8 [6] | its real tera type (an index into `encoder.TYPES`) |
| `opp_moves` | int16 [6, 4] | its real moves (`MOVE_VOCAB`, 0 = none) |

An `opp_*` target of -1 means none ([model.md](model.md#opponent-heads) describes the classes). Datasets
built before the opponent targets existed have no `opp_*` fields: they still train everything else, and
must be rebuilt to train the opponent heads.
