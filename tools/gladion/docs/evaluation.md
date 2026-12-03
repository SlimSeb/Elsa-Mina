# Evaluation: measuring models, and the search

Two kinds of measurement: agreement with humans on the dataset's test battles (`offline-eval`), and
strength in games on a local Showdown (`eval`, `elo`). Agreement with humans is not strength: confirm in
games, and on the ladder.

Code: `offline.py` (the offline metrics, `OnnxPolicy`: a released model as a policy), `players.py`
(`InferenceBatcher` batches the decisions of concurrent battles, `ModelPlayer` plays a model greedily),
`matches.py` (scripted players, matches with a watchdog), `paired.py` (paired teams), `elo.py` (the
round-robin fit), `search.py` and `search_sim.js` (the one-turn search).

## On the human test battles: `offline-eval`

```bash
python train.py offline-eval --ckpt checkpoints/<run-a>/offline.pt checkpoints/<run-b>/offline.pt \
    ../../src/ElsaMina.Battles/Models/GladionV1_1_22M --data data/<name> --out runs/<run>/offline.json
```

It measures checkpoints, or released models' folders (their ONNX, through `offline.OnnxPolicy`), on one
split (`--split`, default `test`: the newest battles): top-1 agreement and NLL against players rated
`--min-rating` (1700) or more and against all, the value's AUC at telling won from lost battles' decisions,
its MSE to the return, and its calibration (by value bin: mean value, mean return, win rate). For a
checkpoint with opponent heads, on a dataset with their targets, it adds their metrics
(`offline.opp_metrics`, see [model.md](model.md#opponent-heads)).

NLL cannot fall below how unpredictable humans are, while strength can keep improving: small top-1 and NLL
gains can hide large gains in games.

## In games: `eval` and `elo`

```bash
M=../../src/ElsaMina.Battles/Models
python train.py eval --ckpt A --battles 4000 --processes 4                               # vs the heuristic
python train.py eval --ckpt A --vs-ckpt $M/GladionV1_1_22M --battles 4000 --processes 4
python train.py eval --ckpt A --vs-ckpt A --search --processes 4                        # A searching vs A
python train.py eval --ckpt A --vs-ckpt $M/GladionV1_1_22M --search --vs-search-depth 1   # both sides search
python train.py eval --ckpt A --vs-ckpt A --no-tera-before 5                             # A without tera before turn 5 vs A
python train.py elo --ckpts A B $M/GladionV1_1_22M --scripted heuristic maxpower random --processes 4 --out runs/elo.json
```

Models play greedy (the most likely legal action), each with its own encoder. `--ckpt`, `--vs-ckpt` and
`elo --ckpts` take checkpoints or released model folders; `elo --search-ckpts` adds players that search
(as `<name>+search`).

**Paired teams** (`paired.py`). `eval` and `elo` play each team pair from Showdown's own random battle
generator twice, the teams swapped the second time, and the 95% interval comes from the spread of the pair
scores. Showdown's random battle format generates its own teams, so these games are challenged as Anything
Goes with custom rules that make it a random battle (no team preview, HP in percent, Sleep Clause...), not as
Custom Game, which reports exact HP to both sides. `--team-seed` picks the teams, the same ones for every
match of a round-robin; `--unpaired` plays independent random battles. A tie (Showdown's turn 1000 auto-tie,
when two greedy models loop) counts as half a win.

| Option | Default | |
|---|---|---|
| `--battles` | 1000 (`eval`), 200 per pair (`elo`) | |
| `--opponent` | `heuristic` | `eval`'s scripted opponent without `--vs-ckpt`: `heuristic`, `maxpower` or `random` |
| `--processes` | 1 | split the team pairs (`eval`) or the matches (`elo`) over P processes on the same server |
| `--concurrency` | 32 | concurrent battles per seat pair |
| `--stall-timeout` | 180 | end a match when no battle finishes for this long (s) |
| `--infer-device` | `cpu` | the players' inference device, in every process |
| `--showdown-cmd`, `--showdown-cwd`, `--showdown-port` | none, `pokemon-showdown`, 8000 | (re)start the server when it is down |
| `--team-seed`, `--unpaired` | `--seed`, else 0 | |

With many battles at once, raise `exports.subprocesses` in Showdown's `config/config.js`. A match also
stops at 10 s per battle it plays (at least 10 minutes), and only complete team pairs count. With search on
both sides a battle takes minutes: lower `--concurrency` (4) and raise `--stall-timeout` (1800), or no
battle finishes before the stall timeout, and expect each process to stop at its time limit before playing
all its battles.

### Elo

`elo` fits Bradley-Terry ratings by maximum likelihood, the scripted players fixed as anchors so ratings
compare across round-robins (`--anchors`, e.g. `random=0`, overrides them):

| Anchor | Rating |
|---|---|
| `random` (RandomPlayer) | 0 |
| `maxpower` (MaxBasePowerPlayer) | 410 |
| `heuristic` (SimpleHeuristicsPlayer) | 780 |

They were fitted over 2,500 battles per pair on a local Showdown ([results.md](results.md#elo-anchors)).
Refit them after a Showdown update.

### Rules of thumb

- **Compare on 4,000 games or more** (about +-1.5 points) before acting on gaps of a few points: two
  independent 1,500-game runs of the same pair once differed by 5.8 points.
- **Pairing helps less than expected between models**: the pair scores' spread is about 0.9 of independent
  games' (random battle outcomes depend more on the game than on the teams).
- **Seats don't matter**: a model against itself scored 50.2% over 3,000 games as the challenger.
- **Use the current release, with search, as the reference opponent** (`--vs-ckpt` its folder,
  `--vs-search-depth 1`). The heuristic and the scripted players are far weaker than any released model.
- **The ladder is the final judge.**

## The one-turn search

`search.py` (`eval --search`) plays a model with a one-turn lookahead on Showdown's own simulator, scored by
the model's value head. At a turn with two or more legal actions:

1. our candidates are the model's `--search-top-k` (3) most likely actions, however unlikely
   (`--search-min-prob` 0): a model sure of a bad move still gets alternatives;
2. `search_sim.js` (Node, `--search-workers` processes, 2) rebuilds the position in Showdown's simulator
   `--search-determinizations` times (2). Our team comes from the request: sets, exact HP, stats, PP,
   disabled moves. Each rebuild guesses the opponent's hidden sets with Showdown's random battle generator,
   made to agree with what was revealed (moves, ability, item, tera type). HP, status, boosts, tera, a few
   volatiles, Encore and Disable with their move and turns left (`move_locks`, read from the log), the
   protect-like moves used in a row (so the next one fails as often as in the battle),
   hazards, screens, weather and terrain are written onto the battle, after undoing what the battle's start
   did to the leads (switch-in abilities' boosts and volatiles, items used up, Slow Start's turns: before
   December 2026 an Intimidate lead left -1 Attack on every determinization). The opponent's unrevealed
   Pokémon are random sets it never switches to;
3. for each candidate and each of the opponent's actions (the moves Showdown lets it select, Encore, Disable,
   Taunt, a choice lock or Assault Vest applied, with and without tera, and switches to its revealed
   Pokémon), one turn is played from that state (`--search-samples` times, 1);
4. each simulated turn is replayed into a copy of our poke-env battle and scored like the returns the value
   learned: the turn's faint reward (`--search-faint-reward`, 0.1, the dataset's `--faint-reward`) plus
   0.995 x the model's value of the new state, or +-1 when the battle ended;
5. per guess, the turn is a simultaneous zero-sum game: regret matching finds the opponent's equilibrium mix,
   blended with what it chose at its earlier turns with the same two Pokémon facing each other
   (`opponent_history`: after n such turns, n / (n + 2) of the predicted mix, `history_pseudo_count`), and
   each candidate scores its expected value against that;
6. with such history, the scores are averaged over the guesses and the best candidate is played (0.02 x log
   policy probability breaks near ties). Without, we play from our own equilibrium mix of the game (that
   prior bonus added to each candidate's row, so exact ties go to the model's choice), averaged over the
   guesses, candidates under 0.1 left out (`play_mix`, `mix_floor`): a bot that always answers a position
   the same way can be read, as a human did by switching Giratina and Terapagos every turn for 24 turns
   against Lunala (gen9randombattle-2722374516).

`--search-depth 2` adds one more decision after the opponent's likeliest replies; `--vs-search-depth N`
makes `--vs-ckpt` search too, with the same settings. Forced switches and turns with a single legal action
use the model alone, as does any turn whose search fails. A search simulates about 40 to 50 turns, under a
second: use `--processes`.

ElsaMina runs a C# port of this search, which must stay in step with `search.py`
([elsamina.md](elsamina.md#the-search-in-elsamina)). What the search gained, and with which settings, is in
[results.md](results.md#search).
