# Gladion v2: one model for every generation, random battles and OU

Design for the first generalist Gladion: one network that plays random battles in gens 1 to 9 and OU,
conditioned on the format it is playing. It reads a new observation, **V3** (`encoder_v3.py`,
`GladionEncoderV3` in ElsaMina), so it is a new model generation, **Gladion v2** (`GladionV2_22M`, strategy
`gladionv2-22m`). Nothing is built yet: this page is the spec the code is written against, and the order to
build it in.

Status: draft (Dec 2026).

## Why one model

- **Shared mechanics transfer.** Damage, switching, hazards, status and prediction work the same way in most
  formats. A gen 3 random battle has a few thousand rated replays a month, which is too few to train a model
  on alone. Trained together with gen 9, it borrows from it.
- **One release path.** One encoder, one C# port, one parity test, one guard, one search integration,
  instead of a copy of each for every format.
- **The current pipeline is format-agnostic in most places.** `collect_replays.py` takes `--format`. `resim.py`
  re-simulates on each replay's own Showdown version. poke-env 0.16.1 tracks battles in every gen
  (`Battle.gen`, its type chart per gen, categories split by type in gens 1-3, mega / Z / Dynamax / tera
  state). The gen 9 random battle assumptions sit in the encoder, the set priors, the action mapping, the C#
  tracker and the search engines, which is what this page changes.

The risk is that a generalist can be worse than a specialist on the biggest format. The rule for the
release follows from that: **Gladion v2 replaces v1.1 only if it is at least as strong in gen 9 random
battles**. Otherwise it is offered for the other formats and v1.1 stays the gen 9 random battle default
(see [Evaluation](#evaluation)).

## Formats

| Kind | Formats | Team preview | Opponent sets come from |
|---|---|---|---|
| `randombattle` | `gen1randombattle` ... `gen9randombattle` | no | Showdown's random battle set files ([Set priors](#set-priors)) |
| `ou` | `gen9ou` first, then the other gens' OU | gen 5 and up | the teams of collected replays ([Set priors](#set-priors)) |

A format is a **(gen, kind)** pair. New kinds (`ubers`, `uu`, `monotype`...) are appended to the kind
vocabulary later, and never renumbered. Doubles is out of scope: it changes the action space and the token
layout.

## The V3 observation

V3 is V2.1 (V2 with `history` and `move_effects`, what v1 and v1.1 read), with these changes:

1. Every array is computed with **the battle's own gen data**, never gen 9's.
2. New features are **appended** to `mon_feats` and `field`. V1's blocks keep their offsets.
3. The vocabularies **do not change**.
4. A **format token** is added.
5. The action space becomes **poke-env's full 26 actions**, and team preview is one of its states.

Points 2 and 3 are what let Gladion v2 start from v1.1's weights ([Training](#training)).

### Vocabularies: unchanged

poke-env's gen 9 data is a superset of every earlier gen: each gen's pokedex and moves (`GenData.from_gen(g)`,
g = 1..9) are all in gen 9's (checked with poke-env 0.16.1: 0 species and 0 moves missing). V1's species,
move and ability vocabularies, and its 1024 item hash buckets, therefore already cover every format.
`encoder_spec.json`'s `vocab` stays as it is, and the embedding tables carry over unchanged.

### Arrays

| Array | Shape | Change from V2.1 |
|---|---|---|
| `format_ids` | int64 [2] | **new**: gen id (gen g → g + 1, so 2..10), kind id (`randombattle` 2, `ou` 3, appended after), 0 = PAD, 1 = UNK as everywhere |
| `mon_ids` | int64 [12, 3] | same |
| `move_ids` | int64 [12, 4] | same |
| `mon_feats` | f32 [12, 95] | V1's 84, computed with the battle's gen (see below), + 11 appended |
| `move_feats` | f32 [12, 4, 39] | same layout, computed with `Move(id, gen=battle.gen)` |
| `field` | f32 [94] | V1's 81 + 13 appended |
| `mask` | bool [26] | **poke-env's full action space** instead of V1's 14 |
| `cand_ids`, `cand_feats` | [6, K], [6, K, 40] | same layout; candidate moves built with the battle's gen (V2 used `Move(id, gen=9)`) |
| `prior_ids`, `prior_w` | [6, 2, 4] | same layout; the item row is filled when the prior source has items (OU) |
| `prior_feats` | f32 [6, 24] | same layout (the tera weights stay 0 outside gen 9) |
| `hist_ids`, `hist_feats` | [2], [8] | same |
| `effect_feats`, `cand_effect_feats` | [12, 4, 6], [6, K, 6] | same layout; `effects.py`'s rules gain a gen range |

Opponent rows 6-11 keep V1's order: the order in which poke-env's `opponent_team` met them. With team
preview, poke-env fills `opponent_team` only when a Pokémon is sent in, and the previewed ones are in
`teampreview_opponent_team`. V3 puts the revealed ones first in `opponent_team` order, then the previewed
ones not yet sent in, in preview order. These are marked `previewed` and have no moves, ability or item.

### What "the battle's gen" changes in V1's features

Nothing in V1's layout moves, but values differ outside gen 9:

- **Types and effectiveness**: `Pokemon.damage_multiplier` already reads the type chart of the Pokémon's gen
  (no Fairy before gen 6, Ghost into Psychic in gen 1, Steel resisting Ghost/Dark before gen 6).
- **Move data**: base power, accuracy, type and category per gen (`Move(id, gen=g)`). In gens 1-3 a damaging
  move's category is its type's, which poke-env already applies (`Move.category`): Crunch is special in gen 3.
- **Base stats**: the gen's dex (gen 1 has one Special: Spa = Spd).
- **Abilities and items**: none in gen 1, no abilities in gen 2. `ability_id` and `item_id` are PAD there,
  and the "known" flags are 1 so the model never waits for a reveal that cannot come.
- **Tera**: the tera slots stay 0 outside gen 9 (V1 already writes 0 when `tera_type` is unknown).

### `mon_feats`: 11 appended features (offsets 84-94)

| Offset | Feature |
|---|---|
| 84 | previewed: seen at team preview, not sent in yet |
| 85 | dynamaxed |
| 86 | mega evolved or primal (its species is a `battleOnly` Mega / Primal form) |
| 87 | stats exact: ours, read from the request (`Pokemon.stats`) |
| 88 | stats estimated: theirs, from the prior source ([Set priors](#set-priors)) |
| 89-94 | HP, Atk, Def, SpA, SpD, Spe / 500 (capped at 2), 0 when neither flag is set |

V1 only knows base stats and level. That is enough in random battles, where every set's spread follows
fixed rules. It is not enough in OU, where a Scarf Garchomp and a bulky one share base stats. Opponent
estimates:

- **Random battles**: the rules of the gen's `teams.ts`: the sets file's level, 84 EVs and 31 IVs in gens
  3-9, maximum DVs and stat experience in gens 1-2. This generalises `damage.random_battle_stat`.
- **OU**: the weighted mean of the consistent roles' stats, from their spreads.

### `field`: 13 appended features (offsets 81-93)

| Offset | Feature |
|---|---|
| 81-83 | `can_mega_evolve`, `used_mega_evolve`, `opponent_used_mega_evolve` |
| 84-86 | `can_z_move`, `used_z_move`, `opponent_used_z_move` |
| 87-89 | `can_dynamax`, `used_dynamax`, `opponent_used_dynamax` |
| 90-91 | `dynamax_turns_left` / 3, `opponent_dynamax_turns_left` / 3 (0 when not dynamaxed) |
| 92 | in team preview (the state is the team preview decision) |
| 93 | the battle had a team preview |

V1's `can_tera`, `used_tera` and `opponent_used_tera` (field offsets 73-75) stay where they are.

### Actions: poke-env's 26

V1 compacted poke-env's 26 gen 9 actions to 14 (switches, moves, tera + move). V3 uses the 26 as they are,
so the mapping onto poke-env is the identity (`SinglesEnv.action_to_order`):

| Actions | Meaning | Legal in |
|---|---|---|
| 0-5 | switch to team slot i, or at team preview: **lead with slot i** | every gen |
| 6-9 | use move j | every gen |
| 10-13 | mega evolve + move j | gens 6-7 |
| 14-17 | Z-move j | gen 7 |
| 18-21 | dynamax + move j | gen 8 (random battles; banned in OU) |
| 22-25 | terastallize + move j | gen 9 |

Indices mean the same in every gen. poke-env's mask is shorter in gens below 9 (10 actions in gens 1-5, 14
in gen 6, 18 in gen 7, 22 in gen 8), so V3 pads it with False to 26. Gen 7 has both mega and Z, so a single
generic "gimmick + move" block would not fit, which is why V3 keeps poke-env's full space. The four extra
logits cost nothing.

**Team preview.** At team preview the state is encoded like any other, with `field[92]` = 1 and only actions
0-5 legal. The chosen slot leads, and the others follow in team order (`/team i,...`). The rest of the order
does not matter in singles. In training the label is the first slot of the player's `team` choice in the
replay's input log. There is no extra head: the switch logits double as the lead choice.

## Set priors

`setpriors.py` becomes one interface with two sources. The encoder and the `MonPrior` it receives do not
change:

```
PriorSource.roles(species) -> [Role(weight, moves, abilities, items, tera_types, spreads, level)]
```

Inference is the same as today (consistent roles, fallback, candidates ranked by fraction, Choice possible),
with one change: role weights. V2 averages over consistent roles uniformly. V3 averages with the roles'
weights (all 1 for random battles, which gives back V2's numbers exactly).

### Random battles: Showdown's sets files

Read from the Showdown clone's `data/random-battles/genN/` (layout checked on Showdown's master in Dec 2026):

| Gen | File | Shape | Notes |
|---|---|---|---|
| 1 | `data.json` | per species: `level`, `moves`, `essentialMoves`, `exclusiveMoves`, `comboMoves` | no roles: one role with the union of the four lists; no abilities, no items |
| 2 | `sets.json` | `level`, `sets[]`: `role`, `movepool`, `preferredTypes` | no abilities |
| 3-7 | `sets.json` | `sets[]`: + `abilities` | move ids |
| 8 | `sets.json` | same as 3-7 | moves as display names (`"Giga Drain"`): normalise with `to_id_str` |
| 9 | `sets.json` | + `teraTypes` | today's source |

No gen's file has items, because `teams.ts` picks them in code, as in gen 9 today. A later improvement, not
needed for the first release: sample a few hundred thousand teams from Showdown's own generator for each gen
and build weighted roles from them. That gives the items, the exact levels and the role frequencies the
files do not hold.

### OU: the teams of collected replays

An OU replay's input log holds both players' full teams, packed (`>player p1 {..."team": "..."}`). Check this
on the first collected `gen9ou` replays, since it is what `resim.py` needs anyway. Every distinct set
(species, moves, ability, item, tera type, nature and EVs) seen in the collected teams is a role, weighted
by how many times it was seen. This is better than Smogon's usage statistics (`chaos` JSON), which only give
marginals per species: an empirical set keeps its moves, item and spread together, so the same
consistent-role inference works.

- **No leakage**: the priors of a dataset are built from its **train split only**, from replays dated before
  the split's window. Like today's set priors, they are stored in the checkpoint and exported as
  `set_priors.json`.
- **Rare species**: a species with fewer than N sets (N = 20 to start) falls back to its Smogon `chaos` usage
  marginals as independent roles, and is marked `fallback`.
- **The metagame moves**: build the OU priors per month, and give a model the priors of the window it was
  trained on. Updating them later, without retraining, is an open question.

### Data sizes

`set_priors.json` gains a `format` key and becomes one file per format, listed in `encoder_spec.json`
(`set_priors: {"gen9randombattle": {file, sha256}, ...}`). ElsaMina loads the file of the battle's format and
refuses to play a format its model has no priors for.

## The network

`GladionTransformer` changes in three places, all behind `ModelConfig.encoder_version = 3`:

- **Format token**: `format_ids` goes through a gen embedding and a kind embedding. Their sum is one extra
  token, next to the field token, so attention can condition everything on it.
- **Wider projections**: `mon_feats` 84 → 95 and `field` 81 → 94 inputs.
- **Policy head**: 14 → 26 logits.

`ModelConfig.formats` lists the formats a model was trained on. Encoding a battle of any other format is
refused.

## Data

- `collect_replays.py --format <f>` for each format, into `replays/human/<format>/`, as today. Rating
  thresholds per format: 1500 for gen 9 random battles and gen 9 OU. Smaller formats need a lower bar, set
  after looking at each format's rating distribution, and recorded in `data.md`.
- `resim.py` already uses each replay's Showdown version. The parity check (`resim.py parity`) needs fixtures
  for each format.
- `human_data.py` writes the format into every sample, adds the team preview decision as a sample in formats
  that have one, and writes one shard per format so they can be sampled separately.

## Training

- **Warm start from Gladion v1.1.** The vocabularies are the same and V1's feature offsets are kept, so
  v1.1's weights load into a V3 model:
  - The new input columns (`mon_feats` 84-94, `field` 81-93) start at 0.
  - The format embeddings start at 0.
  - Policy head rows: 0-9 copy v1.1's rows 0-9, rows 22-25 copy v1.1's tera rows 10-13, and rows 10-21
    (mega, Z, Dynamax) start as copies of the plain move rows 6-9.

  On gen 9 random battles, the model then starts out playing exactly like v1.1, and it learns the other
  formats from there.
- **Format sampling**: each batch draws formats with p(f) ∝ n(f)^0.5 (n = samples in the format's train
  split), so that gen 9 random battles do not drown out gen 3. The exponent is a flag (`--format-alpha`).
- **BC, then AWBC**, as for v1.1. The value head is shared, and the format token conditions it.
- **Baselines**: v1.1 is the gen 9 random battle specialist. Also train a `gen9ou` specialist on the same
  data and budget, to judge whether sharing helped.

## Evaluation

- `train.py offline-eval` reports every metric **per format** (policy loss, top-1 accuracy, value error) on
  each format's human test battles, next to the specialists' numbers.
- `train.py eval` / `elo` / `paired.py` take a format. `paired.py`'s `RULES` (`!Team Preview`...) become per
  format. For OU, both sides draw their teams from one pool sampled from the top-rated test-split teams, so
  that game k plays the same two teams for each model.
- **Release bar**:
  - Gen 9 random battles: not worse than v1.1 in paired games (the same test as the deep search, `results.md`).
  - Gen 9 OU: better than `calc`, and better than the OU specialist or within its noise.
  - The other formats: better than `calc`.

  Results go to `results.md`.

## ElsaMina

| Piece | Change |
|---|---|
| `Tracking/BattleLogTracker` | Today it skips team preview, Mega Evolution, Z-Moves and Dynamax (only other formats use them). Port poke-env 0.16.1's handling of `\|poke\|`, `\|teampreview\|`, `\|-mega\|`, `\|-primal\|`, `\|-zpower\|`, `\|-burst\|` and Dynamax's `\|-start\|`/`\|-end\|`, and the request's `canMegaEvo`, `canZMove`, `canDynamax`, quirks included |
| `Tracking/BattleDex` | Data per gen, like `GenData.from_gen(g)`: type chart, move data, base stats |
| `Strategies/GladionObservationV3` | `GladionEncoderV3`, extending V2's, with the spec's flags |
| `Strategies/Gladion` | 26-action mapping; answer the team preview request with the lead; load the priors of the battle's format |
| `GladionActionGuard` | Rules gated by gen (abilities do not exist before gen 3; Air Balloon from gen 5...), mirrored in `analyze_replays.py` |
| `GladionSearch` | `search_sim.js` takes the format, and the teams in OU |
| `GladionDeepSearch` | poke-engine picks the gen at build time (`features = ["gen9", "terastallization"]` today): one `gladion-mcts` binary per supported gen, `WorkerProcessPool` keyed by gen, and `+deep` falls back to `+search` in a gen without a binary |
| Parity | `GladionEncoderV3ParityTest`: `make_fixtures.py --format` records battles in each format, and the test replays them all |
| Challenges / ladder | `ChallengeService` and the ladder commands accept the formats the model lists |

## Milestones

| | Scope | Done when |
|---|---|---|
| M0 | `encoder_v3.py` and `setpriors.py`'s `PriorSource`, gen 9 random battles only | On gen 9 random battle fixtures, V3's V1 slices equal V2.1's arrays, its mask maps onto V2.1's, and the priors are V2's to the bit |
| M1 | Random battles gens 1-8: per-gen features, sets file readers, mega / Z / Dynamax state, 26 actions | V3 encodes re-simulated replays of every gen without error; per-gen unit tests for the type chart, categories and stats |
| M2 | Gen 9 OU: team preview, replay team priors, stat estimates, lead labels | A `gen9ou` dataset; offline metrics for an OU specialist |
| M3 | Gladion v2 training: warm start, format sampling, per-format metrics | `offline-eval` table against v1.1 and the OU specialist |
| M4 | Games: `eval`/`paired.py` per format, OU team pools | The release bar above |
| M5 | ElsaMina: tracker, dex per gen, `GladionEncoderV3`, preview, guard, search | Parity test green on every format; `ContainerBootstrapperTest` green |
| M6 | Deep search in other gens | One poke-engine binary per gen it supports, paired games per gen |

M0 changes nothing for the released models and can be merged on its own.

## Open questions

- **Which OU gens after gen 9.** Each one costs a replay collection and a priors build. Gens 1-4 have no team
  preview, so their opponent teams are as hidden as in random battles.
- **Updating OU priors without retraining.** Do priors from a later month than the training window help, or
  does the model expect the metagame it was trained on?
- **Generator-sampled random battle priors.** They give items, which no sets file has. Is that worth a V3.1?
- **Full team order at preview.** Only the lead is chosen. Does the rest of the order ever matter in
  singles (Illusion)?
- **poke-env 0.16.1 in old gens.** Its gen 1-4 handling is less used than gen 9's. ElsaMina ports its quirks
  either way, but a quirk that destroys information (a wrong category, a wrong type chart) would have to be
  fixed on both sides together, which means re-encoding.
- **Model size.** 22M was sized for one format. Compare a larger preset once M3 has numbers.
