# Showdown battle assistant

A Firefox extension that shows, during your own Pokémon Showdown battles, what ElsaMina's Gladion strategies would
play, one tab each: Gladion v1.1 with the deep search (the default tab), with the one-turn search, and each model
alone (v1.1, v1.0). Each tab lists every legal choice with the strategy's spread over them, the model's evaluation of
the position, and outlines the Showdown button it recommends. A strategy only runs when its tab is shown.

```
play.pokemonshowdown.com                           your machine
┌───────────────────────────────────────┐          ┌────────────────────────────────────┐
│ hook.js        copies battle messages │  frames  │ ElsaMina.BattleAssistant (server/) │
│ background.js  calls the server       │  ─────►  │   BattleMessageParser              │
│ content.js     panel, tabs, outline   │  ◄─────  │   GladionEncoderV2                 │
└───────────────────────────────────────┘  advice  │   gladion.onnx (v1.1, v1.0)        │
                                                   │   GladionActionGuard               │
                                                   │   GladionTurnSearch                │
                                                   │   GladionDeepSearch (gladion-mcts) │
                                                   └────────────────────────────────────┘
```

The model doesn't run inside the extension. It runs in a small local server that references `ElsaMina.Battles` and
plays a battle's lines through the same code as the bot: the tracker, encoder, ONNX models, guard and searches. The
parity tests that keep the bot faithful to the Python encoder therefore cover the assistant too. Porting the
tracker and encoder (about 4,000 lines) to JavaScript would have meant a second copy to keep in step, and a
mismatch there would not show: the model still suggests legal moves, it just plays worse.

## Run it

1. **Server** (needs the .NET 11 SDK):

   ```bash
   cd tools/showdown-assistant/server
   dotnet run
   ```

   It listens on `http://127.0.0.1:7685` and logs each tab, `on` or why it is off. The searches need Showdown's
   simulator and, for the deep search, the gladion-mcts engine: the server uses the ones in `tools/gladion` when
   they are there (`tools/gladion/pokemon-showdown`, the clone `tools/gladion/README.md` sets up, and
   `tools/gladion/mcts/target/release/gladion-mcts`, from `cd tools/gladion/mcts && cargo build --release`), or the
   ones you name. To name them once on your machine, put them in `server/appsettings.Local.json` (ignored by git),
   for instance `{ "ShowdownDirectory": "/path/to/pokemon-showdown", "MctsMilliseconds": 3000 }`. Options (they override `appsettings.json`
   and `appsettings.Local.json`):

   | Option | Default | |
   |---|---|---|
   | `--ShowdownDirectory <dir>` | `tools/gladion/pokemon-showdown` | A pokemon-showdown package (its `dist/sim`, e.g. `node_modules/pokemon-showdown`). Turns on the searches, which the bot measured as stronger than the model alone. Needs Node. |
   | `--NodePath <path>` | `node` | The Node executable the searches run. |
   | `--MctsEnginePath <path>` | the binary built in `tools/gladion/mcts` | The gladion-mcts binary. Turns on the deep search: poke-engine's MCTS chooses among the one-turn search's candidates. |
   | `--MctsMilliseconds <ms>` | `1000` | How long the engine searches each of its 4 guesses of the opponent's sets: the longer, the deeper it looks. The bot uses 1000. The tree grows by about 200 MB a second per guess searched at once, so 5000 with 2 threads takes about 10 seconds and 2 GB a decision. The searches' timeout grows with it. |
   | `--MctsThreads <n>` | `2` | The guesses of the opponent's sets the engine searches at once, each on its own core: with 2, the deep search answers in about 2 × `MctsMilliseconds` plus a second, with 4 in about 1 ×. |
   | `--Model <name>` | `GladionV1_1_22M` | The model the searches play with: a folder of `src/ElsaMina.Battles/Models` played with the V2 encoder (`GladionV1_1_22M` or `GladionV1_22M`). Every model in `Models` also gets a tab of its own, without search. |
   | `--urls <url>` | `http://127.0.0.1:7685` | Where it listens. Change the extension's server address to match. |

2. **Extension** (Firefox 128 or later): open `about:debugging#/runtime/this-firefox`, click
   **Load Temporary Add-on…** and pick `tools/showdown-assistant/extension/manifest.json`. A temporary add-on stays
   until Firefox restarts. To keep it installed, sign it as an unlisted add-on (`web-ext sign`), or use Firefox
   Developer Edition or Nightly with `xpinstall.signatures.required` set to false.

3. Open (or reload) Showdown and start a **gen9randombattle**. Both clients work: the classic one
   (play.pokemonshowdown.com) and the new one (play.pokemonshowdown.com/preactalpha). If the toolbar popup shows
   **Allow access**, click it: the extension needs permission for Showdown and for the local server.

## What the panel shows

- **Tabs**, one per strategy, the first one available shown by default. Only the tab shown runs, once per decision:
  the deep search runs on every decision while its tab is shown, a model's tab only when you open it. The deep
  search runs the one-turn search first, so after it the one-turn tab shows at once. The tab you pick stays picked
  for the next decisions until the page reloads. A tab the server can't run (no simulator, no engine) is greyed
  out: hover it to see why.
  - **1.1 deep**: Gladion v1.1 with the deep search, the strongest strategy the bot measured. Bars: each choice's
    share of MCTS's visits. Scores: MCTS's, many turns ahead.
  - **1.1 search**: the one-turn search. Bars: our equilibrium mix in the turn's guessing game (the bot draws from
    it); once the opponent has chosen in the same matchup before, the search answers that, and its best answer gets
    the whole bar. Scores: the value one turn ahead.
  - **1.1 raw**, **1.0 raw**: each model alone, its policy's probabilities.
- **Eval**: the model's value of the position, from about -1 (losing) to +1 (winning).
- **Play ...**: what to play, and why, in words. The deep tab plays MCTS's best score, but scores within 0.02 of it
  are a tie, and among tied choices the one-turn score decides. So its choice is not always the one with the most
  visits or even the best MCTS score: the line then names the choices it is tied with. The one-turn tab plays its best
  score, a model's tab its likeliest choice. While the tab's search runs, it reads "For now ...": the model's pick.
- **One row per legal choice**: the tab's choice first, the matching Showdown button outlined in blue (with tera, the
  Terastallize checkbox too), then the others as the tab ranks them, by score on a search tab, by probability on a
  model's. The bot itself would sometimes draw from a search's spread instead of playing its best score, so that it
  can't be read. On the deep tab, the choices tied with the best carry a `tie` badge. On a search tab, the model's own
  choice gets a `model` badge when the search disagrees, and the choices the search didn't look at (it only searches
  the model's likeliest three) are greyed out. Hover a row for its numbers.
- **While a search runs** (about a second for the one-turn search, three for the deep search, more with a longer
  `--MctsMilliseconds`), the tab shows the model's probabilities and outlines its choice, then the search's. A search
  still running when the next decision comes is stopped, so it doesn't slow down the next one.
- **Struck-through rows**: choices the guard rules out because they are sure to be wasted (a move that already had
  no effect on this target, healing at full HP, a hazard already maxed, a switch while trapped). Hover a row to see
  why.

You can drag the panel by its header and collapse it. The popup turns advice on or off, lists the tabs the server
offers, and sets the server address.

## Limits

- The model learned gen9randombattle singles. In other singles formats the panel says its advice is a guess. It
  gives no advice at team preview or in doubles.
- The extension starts copying messages when the page loads. For a battle that was open before the extension was
  installed, reload the page: Showdown then sends the whole battle again. If the server restarts mid-battle, the
  extension sends it the battle from the start once it answers again.
- It reads the messages where each client receives them: the classic client's WebSocket (SockJS frames), and the
  new client's connection Worker (`/js/client-connection-worker.js`), or its WebSocket when the Worker fails. If
  SockJS falls back to another transport (rare, behind some proxies), no advice shows. The buttons are found from
  each client's markup (`chooseMove` / `chooseSwitch` buttons in the classic client, `data-cmd="/move 2"` and
  `data-cmd="/switch 3"` in the new one): a Showdown update that changes them stops the outline, not the panel.
- Play fair: getting move advice in rated battles against people is unfair to them. Use it to review your play,
  in unrated battles, or against friends who know about it.

## HTTP API

| Request | Body | Answer |
|---|---|---|
| `GET /status` | | `{ model, loaded, strategies, trainedFormat }`: `strategies` lists the tabs, each with its `name`, `label`, `description`, `kind` (`deep`, `search`, `model`), `available` and, when it isn't, a `message`, and for a search its `timeoutSeconds` (the extension waits a little longer). |
| `POST /battles/{roomId}/frames` | `{ frames: [">battle-…\n|…"], reset }` | The advice after applying the frames in order: `status` (`unchanged`, `advice`, `waiting`, `unsupported`, `over`, `closed`), `rqid`, `turn`, the first model's `value` and `best`, `actions` with each choice's `label`, `probability` (the first model's), `veto` and `choice` (`move 2 terastallize`), and `strategies`. `partial` means the server didn't see the battle's start. |
| `POST /battles/{roomId}/analysis` | `{ rqid, strategy }` | One tab: `status` (`analyzed`, `skipped` when there is nothing to search, `stale`, `unavailable`, `failed`), `best`, `value`, `kind` (what the rows' numbers are: `deep`, `search`, or `model` probabilities), `rows` (`{ action, share, score, oneTurnScore }`), for the deep search `tied` (the actions within `tieMargin` of MCTS's best score, when there are several), `legend` and `message`. The deep search's answer carries its one-turn search's as `oneTurn`. |
| `DELETE /battles/{roomId}` | | Forgets the room. |

The server only listens on 127.0.0.1, and it only answers cross-origin calls from `moz-extension://` origins.

## Development

- The server is not in `ElsaMina.slnx`: the Docker image restores the solution with only `src/` and `test/` copied.
  Build it after changing `ElsaMina.Battles`: `dotnet build tools/showdown-assistant/server`.
- `tests/replay_fixtures.py` replays the parity fixtures through the HTTP API and compares the advice with what
  Python recorded. On the 40 GladionV1_1_22M fixtures (1,252 decisions), the recommendation matches everywhere
  except the 5 decisions where the guard vetoes the model's pick. For the GladionV1_22M fixtures, start the server
  with `--Model GladionV1_22M`.
- `tests/extension_harness.mjs` runs `hook.js`, `background.js` and `content.js` in Node against a running server,
  in a fake page of either client (`new`, the default, or `classic` as its last argument). It checks the panel, the
  button outline, the tabs (only the tab shown runs, the deep search fills the one-turn tab), choices, a server
  outage and the battle's end.
- Both need a running server. See the comment at the top of each script.
