# Features

The battle bot has its own page: [Battles](battles.md).

## Games
Every game can be listed with `-games`, and room staff can mute them during events (`-mutegames`).

- **Solo puzzles** (playable in private messages, with leaderboards):
  - **Voltorb Flip**: Pokémon HGSS' Voltorb Flip with marks
  - **Lights Out**, **Flood It** and **2048**
  - **Wordle**: daily word in English or French, with a private guess input on the board
  - **Semantix**: daily French word to find by meaning, scored by word embeddings
  - **Blackjack**: hit/stand against the dealer
- **Board games** (2 players):
  - **Chess**, **Connect Four** and **Battleship**, each with an Elo rating and a leaderboard
  - **Rock Paper Scissors**
- **Card games** (multiplayer):
  - **Tarot** and **Belote**, French trick-taking games with full scoring, stats and leaderboards
  - **President**
  - Tarot, Belote, President and Liar's Poker let a substitute take the seat of a player who leaves
  - **Poker**: Texas hold'em, with a buy-in in room bucks when the economy is on
  - **Liar's Poker** (`liarspoker`, `pokermenteur`): five dice go around under a cup, announce higher, bluff or call the bluff
- **Room-wide games**:
  - **Guessing games**: Pokémon descriptions, cries, Who's That Pokémon, higher or lower, gatekeepers, countries,
    capital cities, and trivia (Open Trivia DB)
  - **Scattergories**: name as many Pokémon as possible starting with a given letter
  - **Poke Race**: multi-player racing mini-game
  - **Slots**: slot machine mini-game

## Tournaments
- **Weekly Tournament Templates**: 23+ pre-configured formats (OU, RU, BH, AAA, 1v1, ZU, and more)
- **Random Tournaments**: Create random tournaments (single elimination and round robin)
- **Tournament Configuration**: Save, edit, and launch custom tournament setups
- **Tournament Leaderboard & History**: Top tournament players per room and a history of past tournaments
- **Tournament Betting**: Place bets on tournament participants, with winner payouts and a bettor leaderboard
- **Wins Transfer**: Move tournament wins from one account to another, directly or through a request
- **Sample Teams on Tours**: Show the room's sample teams for the format when a tournament is created

## Arcade Commands
- **Event Registration**: Join/leave arcade events, manage participants
- **Points & Leaderboard**: Track scores across arcade events
- **Achievement Tiers**: Configurable level tiers with display
- **Hall of Fame**: Persistent records synced to Google Sheets
- **CAA Integration**: Dedicated CAA (Advent calendar) event tracking
- **Discord Event Alerts**: Announce arcade events on Discord, pinging the role mapped to each event

## User Profiles & Social
- **Profiles**: Display user profile with avatar, title, colors, text, and badge showcase, editable from a panel
- **Badges & Trophies**: Create, award, and revoke badges with a management panel
- **Dolls**: Collectible images stored on Google Drive, given to users and shown on a reorderable shelf in their profile
- **Economy**: Per-room currency (bucks) earned in tournaments, with balance, transfers, and a leaderboard
- **Custom Name Colors**: Per-user HTML color for display names
- **Seen**: Track when a user was last active
- **Playtime Tracking**: Per-user playtime with top leaderboard
- **Join Phrases**: Personalized greeting when entering a room
- **Alts Detection**: Display known alternate accounts
- **Streaks**: Track consecutive daily activity streaks with a top leaderboard

## AI & Media
- **AI Chat**: Conversational AI with multi-turn history and selectable personalities (OpenAI / Google / Mistral)
- **AI Damage Calc**: Describe a matchup in plain words and get a Smogon-style damage calculation
- **Text-to-Speech**: Generate audio responses from text (ElevenLabs)
- **YouTube / Dailymotion Search**: Embed video search results
- **Lyrics Search**: Look up song lyrics via Genius
- **Wikipedia / Bulbapedia / Pokepedia**: Inline wiki searches
- **Random Images**: Animal and themed image commands (cat, dog, bird, capybara, and 20+ more) via Unsplash
- **KLIPY GIF Search**: Search and display GIF mosaics from KLIPY, with per-user and per-room cooldowns and a room-level enable/disable toggle
- **URL Previews**: Automatic Open Graph-based link previews in chat
- **Recipe Search**: Random and keyword-based food recipe lookup via Spoonacular
- **Random Facts**: Fetch random trivia facts

## Alerts & Announcements
- **Stream & Social Alerts**: Announce in a room when a Twitch channel goes live, a YouTube channel posts or streams,
  or a Twitter account tweets
- **Cross-room Announcements**: Announce tournaments and games (hangman included) in linked rooms, with a cooldown
  and a per-room filter

## Pokémon Showdown Integration
- **Ladder Tracking**: Monitor and display ladder rankings in real time
- **Battle Tracking**: Subscribe to new battles from a subset of players
- **Rank Display**: Fetch and show player ELO/GXE per format with a visual showcase
- **ELO History & Graphs**: Track ELO progression over time and render trend-line ladder graphs with mean and standard deviation
- **Smogon Usage Stats**: Look up Pokémon usage statistics per tier and month, and graph a Pokémon's usage over time
- **Team Samples**: Add, showcase, and manage team lists per tier
- **Team Previews**: Automatic previews of Pokepaste, Coup Critique and Showdown team links
- **Replay Previews**: Automatic rich preview cards for Pokémon Showdown replay links

## Room Management
- **Room Dashboard**: Overview of room configuration, diagnostics, and quick-start games
- **Room Config**: Tune parameters: locale, timezone, auto-correct, error messages, preview toggles, bucks, streaks,
  joining tournaments with the battle bot
- **Custom Commands**: Add, edit, delete room-specific commands
- **Repeating Messages**: Schedule recurring announcements, persisted across restarts
- **Shop**: Virtual item shop with configurable listings
- **Polls**: Keep a history of created polls, and let users suggest polls (with bans for abuse)
- **Watchlist**: Per-room list of watched users, injected into the staff intro, with Discord alerts when one becomes active

## Chat Logs & Stats
- **Chat Logs**: Per-room message logging with S3 persistence
- **Activity Stats**: Line counts, daily activity graphs, activity heatmaps, and top-user leaderboards
- **Markov Sentences**: Generate sentences in the style of a room or a user from the logs

## Utilities
- **Timer / Reminder**: Set countdown timers in chat
- **Dictionary**: English word definitions
- **Crypto Prices**: Live price lookup for Bitcoin, Ethereum, and Dogecoin
- **Fuel Prices**: French fuel prices per city or area, from the government's open data
- **Pokémon Name Translation**: Cross-language Pokémon name lookup
- **Bug Report**: Report a bug from a panel, opened as a GitHub issue
- **Ship**: Compatibility score between two users
- **League of Legends**: Player rank lookup and recent match history via Riot Games API
- **Pairings**: Generate and display bracket pairings

## Internationalization
- **6 supported languages**: english, french, spanish, italian, portuguese, and german
- **Per-room locale**: each room can set its own language independently

## Command Engine
- **Ordered per-room dispatch**: each room's messages are handled in arrival order, rooms run concurrently, and slow
  commands run in the background without holding up their room
- **Fuzzy autocorrect**: Levenshtein distance matching suggests the closest command on typo (configurable per room)
- **Message throttling**: outgoing message queue with cooldown and length limits to respect server constraints
- **Cancellable commands**: long-running commands can be listed and cancelled at runtime
- **Feature switches**: turn a feature category on or off at runtime
- **Admin tools**: handler dashboard, lag test, memory and system diagnostics

## Resilience & Templating
- **WebSocket auto-reconnect**: automatic reconnection with configurable error and lost-connection timeouts
- **Graceful shutdown**: pending writes are flushed on SIGTERM or Ctrl+C
- **Razor component HTML templates**: `.razor` templates compiled at build time and rendered with `HtmlRenderer` for rich HTML responses

## Per-room Configuration
- **Configurable settings**: each room independently controls locale, timezone, command autocorrect, error message visibility, previews, economy, streaks, announcements, and whether the battle bot joins its tournaments
- **Persistent storage**: parameters are stored in the database via Entity Framework and applied at runtime

## Instrumentation & Observability
- **Structured logging**: Serilog with daily rolling file output and optional Grafana Loki sink
- **Metrics**: OpenTelemetry counters and histograms for messages received/sent, commands executed, errors, command duration, HTTP requests, WebSocket reconnections, message queues and handlers, language model requests and actions, the database, and battles (results, ladder rating, decision time, what each decision came from, and whether the search tools are on)
- **Traces**: OpenTelemetry spans for handlers, commands, HTTP requests (host only, never the URL), SQL commands, language model requests and actions, and battle decisions with their search requests
