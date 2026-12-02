# Getting started

## Prerequisites
- .NET 11.0 or higher
- PostgreSQL 12 or higher
- Docker (optional, for containerized deployment)
- Node.js and a built [pokemon-showdown](https://github.com/smogon/pokemon-showdown) checkout (optional, only needed
  for the battle bot's one-turn search, see [Battles](battles.md))

## Quick Start
1. Clone the repository
```bash
git clone https://github.com/SlimSeb/Elsa-Mina.git
cd Elsa-Mina
```

2. Configure the application
```bash
cp src/ElsaMina.Console/example.config.json src/ElsaMina.Console/config.json
# Edit config.json with your Showdown credentials and database connection.
```

3. Restore dependencies and build
```bash
./scripts/Build/restore.sh
./scripts/Build/build.sh
```

4. Run the bot
```bash
cd src/ElsaMina.Console
dotnet run
```

## Docker
You can also run the bot in a Docker container.
```bash
docker build -t elsa-mina .
docker run -d \
  --name elsa-mina \
  -v $(pwd)/src/ElsaMina.Console/config.json:/app/config.json \
  elsa-mina
```

## Configuration
Config lives at `src/ElsaMina.Console/config.json`. Copy `example.config.json` and fill in the relevant values.

- **Required**: `Host`, `Port`, `Name`, `Password`, `Rooms`, `DefaultRoom`, `ConnectionString`.
- **Behaviour**: `Trigger` (command prefix, `-` by default), `Whitelist` (bot administrators), `DefaultLocaleCode`.
- **Optional API keys**: each one turns on the features that need it (YouTube, Genius, Riot, Mistral/OpenAI,
  ElevenLabs, KLIPY, Unsplash, Spoonacular, Twitch, Twitter, S3, Google service account...). Features whose key is
  missing stay off.
- **Battle bot**: `ShowdownDirectory` and `NodePath` enable the one-turn search, `ReplaysDirectory` sets where
  battles are saved (on by default, `-savereplays off` stops it).
- **Observability**: `LokiUrl`, `LokiUser`, `LokiApiKey` and `OtlpEndpoint` send logs and metrics to Grafana.

## Database
We use PostgreSQL for persistence. The database connection is managed by Entity Framework Core.
To update the database schema, run the following commands in the root directory:

```bash
dotnet ef migrations add <MigrationName> --project src/ElsaMina.DataAccess
dotnet ef database update --project src/ElsaMina.DataAccess
dotnet ef migrations remove --project src/ElsaMina.DataAccess
```
