# Roadmap

## Planned

- **Gladion-guided search**: a deeper battle search guided by the Gladion model, using its policy to pick which
  options to explore and its value to score the positions reached, beyond today's one-turn search.
- **Command hot reload**: reload commands without restarting the bot, if it turns out to be possible.
- **Chemin glacé**
- Firebase Config

## Ideas

### Ladder graphs

- **Peak Elo annotation**: mark the highest Elo point on the graph.
- **Moving average**: overlay a rolling average on the scatter, more honest than a linear trend for volatile curves.
- **Elo distribution histogram**: show whether a player clusters around a rating or swings widely.
- **Multi-user comparison**: overlay several players' curves on one graph.
- **Format comparison**: overlay one player's curves across several formats.
- **Session detection**: group snapshots into sessions (gaps over N hours) and shade them.
- **Elo percentile over time**: rank players of the same format against each other at each point.
- **Momentum indicator**: recent Elo change against the long-term average.
- **Streak alerts**: flag a recent Elo that is an unlikely outlier against the player's history.

### Ladder data

These need new data collection:

- **Win rate tracker**: store win/loss counts from the Showdown user stats over time and graph the win rate.
- **Games heatmap**: games played per day of week and hour of day.
- **Format popularity**: track the number of active ladder players per format.
- **Leaderboard snapshots**: store the top N players per format periodically and graph how it shifts.

### AI actions

`-ask` can call actions (`IBotAction`, in `ElsaMina.Core/Services/BotActions`, registered with
`builder.RegisterBotAction<T>()`). The model only sees the ones the sender's rank and the room's feature switches
allow, and the runner checks them again before running one. There are two kinds:

- **Lookups** return data the model answers from, so that it stops making up stats and ratings.
- **Effects** change something or post in the room. ✔ marks the ones that should wait for `-confirm`.

Done: `pokemon_info`, `usage_stats`, `damage_calc`, `find_command`, `challenge_user`, `list_games`, `start_game`,
`set_timer`, `edit_my_profile`, `create_tournament` ✔.

The candidates below group related commands into one action when they share arguments (one `start_game` with a
`game` enum, not one action per game). The rank is the matching command's unless the row says otherwise, and **new**
means no command does it today, though the service may exist.

#### Pokémon knowledge (lookups)

| Action | Built on | Rank | Notes |
|---|---|---|---|
| `move_info(move)` | `IDexManager` (moves.json) | Regular | **new** |
| `type_matchup(pokemon or types)` | dex types and a type chart | Regular | **new**: weaknesses, resistances, immunities |
| `usage_history(pokemon, format)` | usagehistory | Regular | |
| `translate_pokemon_name(name, language)` | ptranslate | Regular | Useful in FR/ES/IT rooms |
| `showdown_search(kind, query)` | **new**: broadcasts `!dexsearch`, `!movesearch`, `!learn`, `!weakness`, `!randbats` | Regular | The model writes Showdown's search syntax ("fire types faster than 100 in OU"). Allowlist the commands and let the model fill only the arguments. The bot needs voice in the room |

#### Players, ladder, replays (lookups)

| Action | Built on | Rank | Notes |
|---|---|---|---|
| `ladder_rating(user, format)` | rank | Regular | |
| `ladder_top(format)` | ladder | Regular | |
| `elo_history(user, format)` | ladderhistory, listelo | Regular | |
| `user_details(user)` | `IUserDetailsManager` | Regular | **new**: online status, rooms, group (all public on Showdown) |
| `current_battles(user)` | userdetails battle rooms | Regular | **new**: "what is X playing right now?", with spectate links |
| `show_avatar(user)` | showavy | Regular | |
| `user_replays(user, format)` | replay search API | Regular | **new** |
| `replay_summary(url)` | `ReplaysHelper` | Regular | **new**: fetch the log and let the model sum up the key turns |
| `track_ladder_battles(user, format)` / `track_elo(user)` | starttracking, trackeloprogression | Voiced | Effect |

#### The bot's battle account

| Action | Built on | Rank | Notes |
|---|---|---|---|
| `cancel_challenge()` | **new**: `/cancelchallenge` | Driver | |
| `bot_battle_status()` | battlestatus | Whitelist, Regular as an action | Worth opening up read-only: "are you laddering? what's your rating?" |
| `start_laddering(format, until)` / `stop_laddering()` | laddering, ladderinguntil | Whitelist | |
| `set_battle_strategy(strategy)` | battlestrategy | Whitelist | The strategies as an `enum` |
| `use_team(format, team)` | useteam | Whitelist | |
| `set_save_replays(on)` / `set_battle_chat(on)` | savereplays, battlechat | Whitelist | |
| `join_tournament()` / `leave_tournament()` | jointour, leavetour | Driver | |

#### Tournaments

| Action | Built on | Rank | Notes |
|---|---|---|---|
| `launch_saved_tour(name)` | launchtour (TourConfigurator) | Driver | |
| `random_tour()` | randtour | Driver | |
| `weekly_tour(format)` | hebdo* (22 commands, one enum) | Admin ✔ | |
| `tour_history()` / `tour_leaderboard()` | tourhistory, tourtop | Regular | |
| `bet(player, amount)` / `cancel_bet()` | Betting | Regular ✔ | Spends money |
| `bet_leaderboard()` | betleaderboard | Regular | |
| `trade_points(...)` / `request_trade(...)` / `leaderboard_points(user)` | Trade | Voiced/Driver ✔ | |

#### Games

| Action | Built on | Rank | Notes |
|---|---|---|---|
| `end_game(game)` | each game's end command | Voiced | |
| `game_leaderboard(game)` / `game_stats(user, game)` | the leaderboard, elo and stats commands | Regular | |
| `join_game(game)` / `arcade_signup()` / `arcade_leave()` | racejoin, rpsjoin, `in`, `leave` | Regular | The game services' join commands are Admin rank because users click them from HTML buttons, so the action calls the service directly |
| `play_slots(bet)` | slots | Regular ✔ | |
| `mute_games()` / `unmute_games()` | mutegames | Voiced | |
| `arcade_leaderboard()` / `arcade_points(user)` / `arcade_levels()` | classement, arcadehof, arcadepoints, displaypaliers | Voiced/Regular | |
| `add_arcade_points(user, points)` | addp, addpoints, addcaapoints | Voiced/Driver ✔ | |

Moves inside a game ("knight to f3", Wordle guesses) stay out: `-ask` answers a few seconds later, in the background,
and would race with players clicking buttons.

#### Profiles, badges, economy

| Action | Built on | Rank | Notes |
|---|---|---|---|
| `show_profile(user)` | profile | Regular | |
| `set_title(user, title)` / `set_avatar(user, url)` | title, avatar | Voiced/Driver ✔ | |
| `name_color(user)` / `set_name_color(user, color)` | namecolor, setcolor | Regular/Driver | |
| `badge_info(badge)` / `badge_holders(badge)` / `user_badges(user)` / `hall_of_fame()` | Badges | Regular/Driver | |
| `give_badge(user, badge)` / `take_badge(user, badge)` | givebadge, takebadge | Driver ✔ | |
| `list_dolls()` / `give_doll(...)` / `take_doll(...)` | Dolls | Voiced/Driver ✔ | |
| `balance(user)` / `richest()` | money, richest | Regular | |
| `transfer(user, amount)` | transfer | Regular ✔ | Only from the sender's own money |
| `show_shop()` | displayshop | Voiced | |
| `set_join_phrase(user, phrase)` | setjoinphrase | Driver ✔ | |

#### Room activity (lookups)

| Action | Built on | Rank | Notes |
|---|---|---|---|
| `line_count(user)` / `top_users(period)` | linecount, topusers | Driver | |
| `play_time(user)` / `top_play_times()` | playtime | Regular | |
| `streak(user)` / `streak_board()` | streak | Regular | |
| `day_line_count()` / `activity_heatmap()` | | Whitelist/Admin | Keep restricted |

#### Room management (staff)

| Action | Built on | Rank | Notes |
|---|---|---|---|
| `add_alert(platform, channel)` / `remove_alert(...)` / `list_alerts()` | Alerts | Driver/Voiced | "Tell us when X goes live on Twitch" |
| `create_repeat(message, interval)` / `list_repeats()` / `stop_repeat(id)` | Repeats | Driver/Admin ✔ | |
| `create_poll(question, options)` | **new**: `/poll create` | Driver ✔ | |
| `suggest_poll(text)` / `show_polls()` | pollsuggest, showpolls | Voiced/Regular | |
| `custom_command_list()` / `random_custom_command()` | Custom commands | Voiced | |
| `add_custom_command(name, content)` / `edit...` / `delete...` | Custom commands | Driver ✔ | The model writes content that others will see again and again |
| `add_team(link, format)` / `team_list(format)` / `team_showcase(team)` / `delete_team(team)` | Teams/Samples | Voiced/Regular ✔ | "Add this pokepaste for gen9ou" |
| `watchlist_add(user, rank)` / `watchlist_remove(user)` | Watchlist | Driver ✔ | |
| `configure_event_roles(...)` | configeventroles | Driver ✔ | |
| `set_room_locale(locale)` / room parameters | set-locale, room-config | RoomOwner ✔ | Leave out at first |

#### Utilities (lookups)

All of these already exist as commands:

- `wiki(source, query)`: wikipedia, bulbapedia, pokepedia
- `dictionary(word)`: dicoenglish
- `translate(text, language)`: googletranslate
- `youtube_search(query)`, `dailymotion_search(query)`
- `gif_search(query)`: klipysearch, klipygif
- `random_animal(animal)`: about 25 rand* commands, one enum; most are Admin today, so keep their ranks
- `song_lyrics(song)`: genius
- `fuel_prices(place)`: fuel, France only
- `crypto_price(coin)`: Admin today
- `recipe(dish)` and the random food commands
- `lol_rank(summoner)`, `lol_history(summoner)`
- `random_fact()`
- `speak(text)`: TTS, Voiced

#### Fun

These already exist too: `ship(user1, user2)`, `pairings(players)`, `election(candidates)`, `weebify(text)` /
`debilify(text)`, `afd_sprite(pokemon)`, `walk(image)`, `markov(user)` (Admin).

#### About the bot

| Action | Built on | Rank | Notes |
|---|---|---|---|
| `report_bug(description)` | bugreport, submitbugreport | Regular | |
| `whats_new()` | changelog | Voiced | |
| `bot_uptime()` / `memory_usage()` | uptime, memusage | Voiced | |
| `set_personality(personality)` | personality | Driver | |

#### Bigger ideas

- **`analyze_replay(url)`**: run Gladion's value head over each turn of a replay, find where the win chance dropped
  most, and have the model explain it. `ElsaMina.BattleAssistant` already runs a battle's lines through the encoders.
- **`build_team(format, style)`**: the model drafts a team from Smogon usage data, and `ITeamValidator` checks it
  with `/vtm`. Showdown allows 12 validations every 3 minutes.
- **`rate_team(paste)`**: common threats and type coverage, from usage data.
- **`remember(fact)` / `forget(fact)`**: per-user preferences (usual format, time zone), so that "challenge me" can
  pick their format. Needs a new table.
- **`commentate_battle(room)`**: the bot spectates a battle and posts commentary. Costs a model call per turn.
- **`relay_message(user, text)`**: "tell Bob I'll be late". Open to spam and harassment: Driver only, or left out.

#### Never expose

- **Development commands** (kill, mayday, stop-connection, featureswitch, togglehandler, cancel-command,
  makelogroom, templates, fail): the model could stop or break the bot.
- **say**, and any raw command passthrough: the model could make the bot post anything, with the bot's rank. For
  the same reason the model's answers go through `ToSafeChatMessage`.
- **alts and seen**: account linking and tracking where someone was.
- **givemoney, deleteallteams, deletebadge, clearpoints**: they create money out of nothing or destroy data.
- **Moderation** (warn, mute, ban): the model must never make moderation decisions.

Past about 20 actions, models pick less accurately. When there are that many, group them by topic and add a first
step where the model picks the topic before it sees that topic's actions.
