<p align="center">
  <img src="https://play.pokemonshowdown.com/sprites/trainers/lusamine.png" alt="Lusamine" width="80" height="80">
</p>

<h1 align="center">Elsa-Mina</h1>

<p align="center">
  A chat bot for Pokémon Showdown: commands, games, tournaments, room tooling, and a battle bot driven by small neural networks.
</p>

<p align="center">
  <a href="https://github.com/SlimSeb/Elsa-Mina/actions/workflows/ci.yml"><img src="https://github.com/SlimSeb/Elsa-Mina/actions/workflows/ci.yml/badge.svg?branch=main" alt="ci"></a>
  <a href="https://github.com/SlimSeb/Elsa-Mina/actions/workflows/deploy.yml"><img src="https://github.com/SlimSeb/Elsa-Mina/actions/workflows/deploy.yml/badge.svg" alt="deploy"></a>
  <a href="https://sonarcloud.io/summary/new_code?id=slimf1_Elsa-Mina"><img src="https://sonarcloud.io/api/project_badges/measure?project=slimf1_Elsa-Mina&metric=alert_status" alt="Quality Gate Status"></a>
  <a href="https://sonarcloud.io/summary/new_code?id=slimf1_Elsa-Mina"><img src="https://sonarcloud.io/api/project_badges/measure?project=slimf1_Elsa-Mina&metric=coverage" alt="Coverage"></a>
</p>

<p align="center">
  <a href="https://psim.us/fr"><b>Live Demo</b></a> • <a href="https://github.com/SlimSeb/Elsa-Mina/issues"><b>Report Bug</b></a>
</p>

## Quick start

Needs .NET 11 and PostgreSQL.

```bash
git clone https://github.com/SlimSeb/Elsa-Mina.git && cd Elsa-Mina
cp src/ElsaMina.Console/example.config.json src/ElsaMina.Console/config.json  # then fill it in
./scripts/Build/restore.sh && ./scripts/Build/build.sh
cd src/ElsaMina.Console && dotnet run
```

## Documentation

- [Getting started](docs/getting-started.md): prerequisites, Docker, configuration, database
- [Features](docs/features.md): games, tournaments, profiles, AI, room management and more
- [Battles](docs/battles.md): the gen 9 battle bot and its Gladion models
- [Development](docs/development.md): project layout, tests, scripts
- [Contributing](CONTRIBUTING.md) • [Roadmap](ROADMAP.md)

## License

MIT, see [LICENSE](LICENSE).
