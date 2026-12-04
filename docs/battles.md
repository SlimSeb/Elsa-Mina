# Battles

The bot plays Pokémon Showdown battles on its own. **Only generation 9 is supported**: its models are trained on
gen 9 random battles and its damage calculations use gen 9 data. Singles play best; doubles fall back on a simple
damage-based choice.

- **Challenges**: accepts any user's challenge. Random battles need no team; other formats use the team picked with
  `-useteam`, or else a saved team the server validates. Without one, the bot rejects the challenge and says why.
  While laddering, it rejects every challenge.
- **Laddering**: `-laddering <format>` searches a new battle after each one ends, staying under Showdown's search
  rate limit (`-laddering off` stops it). `-ladderinguntil <elo>, <format>` does the same until the bot's Elo in that
  format reaches the target, checked after each battle. `-search <format>` starts a single search.
  `-ladderbots on|off` sets the account's "allow ladder bots" setting (`/allowbots`, `/blockbots`), without an
  argument it switches it, `-ladderbots status` shows it. It only concerns accounts registered as bots: one running a
  bot without being registered is matched either way.
- **Tournaments**: `-jointour` makes the bot join the room's tournament and play its matches, `-leavetour` takes
  it out (it forfeits once the tournament has started). The room parameter `AutoJoinTournaments` makes it join
  every tournament created in the room. Only [Gen 9] Random Battle tournaments are supported.
- **Gladion strategies**: small transformer models (~22M parameters) trained in [`tools/gladion`](../tools/gladion/README.md)
  on human gen9randombattle replays (players rated 1500+, advantage-weighted behavioural cloning) and exported to
  ONNX, run inside the bot:
  - `gladionv1.1-22m`: Gladion v1.1, trained on 454k replays; it wins 59% of its games against v1 (55% with
    search on both sides)
  - `gladionv1.1-22m+search`: the same model, looking one turn ahead on Showdown's simulator and playing
    the option its value head scores best (needs `ShowdownDirectory` and Node.js); it peaked around 2200 on the
    gen9randombattle ladder (rank 130)
  - `gladionv1.1-22m+deep` (default): the same search, with poke-engine's MCTS looking many turns ahead from its
    candidates, 1 s per guess of the opponent's sets (also needs `MctsEnginePath`, else the default is
    `gladionv1.1-22m+search`)
  - `gladionv1-22m`, `gladionv1-22m+search` and `gladionv1-22m+deep`: Gladion v1, trained on 258k replays; 1800+
    with search on the gen9randombattle ladder
  - `damagecalc`: a damage-calc search of the turn, also what the models fall back on
- **Action guard**: vetoes moves that are sure to be wasted (healing at full HP, a maxed hazard, a move that already
  failed on the same target...)
- **Battle chat**: greets the opponent and now and then reacts to crits, hax and the result
- **Replay saving**: on by default, each battle's log and replay are saved when it ends (`-savereplays off` stops it,
  `-savereplays on` resumes). They are used to check the models (the
  re-simulation parity check, the ladder analysis report), not to train them.
- **Status**: `-battlestatus` shows the laddering state, rating and record per format and strategy; `-strategy`
  shows or switches the strategy
- **Battle assistant**: [`tools/showdown-assistant`](../tools/showdown-assistant/README.md) shows, during your own
  battles, what the Gladion strategies would play (the deep search, the one-turn search, each model alone, one tab
  each), through a Firefox extension and a local server running the bot's battle code

Battle commands are restricted to whitelisted users, except `-jointour` and `-leavetour`, which room staff from
driver up can use.
