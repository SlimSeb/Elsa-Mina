# Roadmap

## Planned

- **Deployment rework**:
  - **Docker-based deployment**: ship and run the bot as a Docker image, replacing the current publish scripts.
  - **Release branches**: run the tests on every commit, and deploy only from `release/vX.Y.Z` branches instead of
    on every commit to `main`.
  - **Versioning from the release branch**: read the version from the `release/vX.Y.Z` branch name to stamp the
    assemblies and feed the version provider.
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
