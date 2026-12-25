# Development

## Project Layout
| Project | Role |
|---|---|
| `ElsaMina.Console` | Entry point: reads `config.json`, builds the Autofac container, runs the bot |
| `ElsaMina.Core` | Bot runtime: connection, per-room message dispatch, handlers, commands, rooms, templates, shared services |
| `ElsaMina.Commands` | Every chat feature: commands, handlers and their services, one folder per feature |
| `ElsaMina.Battles` | Autonomous battle bot: protocol parsing, battle tracking, decision strategies (Gladion models) |
| `ElsaMina.DataAccess` | EF Core models, migrations and repositories (PostgreSQL) |
| `ElsaMina.Cloud` | S3 uploads, Google Drive and Google Sheets |
| `ElsaMina.Logging` | Logging abstraction over Serilog |
| `tools/gladion` | Python training code for the battle models (see [its README](../tools/gladion/README.md)) |
| `tools/teambuilder` | Python training code for the models that build gen9ou teams and estimate their win chance (see [its README](../tools/teambuilder/README.md)) |
| `tools/showdown-assistant` | Firefox extension and local server that show the Gladion strategies' advice in your own battles (see [its README](../tools/showdown-assistant/README.md)) |

Dependencies between projects are checked by a unit test: Core knows no feature or infrastructure project, and
`Commands` and `Battles` never reference each other. See [CLAUDE.md](../CLAUDE.md) and [CONTRIBUTING.md](../CONTRIBUTING.md)
for the architecture and conventions.

## Testing
The code is unit-tested with NUnit and NSubstitute. Two test projects are available:
- `ElsaMina.UnitTests` for unit tests, including architecture rules, a container smoke test that resolves every
  command and handler, and parity tests that replay recorded battles through the Gladion encoders.
- `ElsaMina.IntegrationTests` for more complex integration tests.

To run the tests, run the following command in the root directory:
```bash
./scripts/Build/test.sh
```

Every project builds with the SonarCloud analyzers. `./scripts/Build/code-analysis.sh` fails on any issue
SonarCloud would report, like the `code-analysis` CI job.

## Scripts
The following scripts are available:
```bash
./scripts/Build/restore.sh       # Restore NuGet packages
./scripts/Build/build.sh         # Build the solution
./scripts/Build/test.sh          # Run all tests
./scripts/Build/code-analysis.sh # Fail on any analyzer issue SonarCloud reports
./scripts/Build/publish.sh       # Publish for deployment
./scripts/Build/full_publish.sh  # Do a full restore, test, build and publish
```

## Releasing
CI (`.github/workflows/ci.yml`) tests every commit pushed to any branch. The bot is deployed only from a
`release/vX.Y.Z` tag: pushing one runs `.github/workflows/deploy.yml`, which tests the tagged commit, builds its
Docker image with version `X.Y.Z`, pushes it to `ghcr.io/slimseb/elsa-mina:X.Y.Z` and runs it on the server. Once
it runs, the tag gets its GitHub release (`scripts/Deploy/release_notes.sh`): the image to pull, with its digest, and
the commits since the previous release, by type.

```bash
git tag release/v7.4.0 && git push origin release/v7.4.0
```

The bot runs on the server with Docker Compose, from `~/ElsaV2`: `.github/workflows/server.yml` copies
`scripts/Deploy/compose.yaml` there, then runs `scripts/Deploy/deploy_remote.sh` through ssh as the deployment user
(who must be in the `docker` group). The script pulls the image, writes `config.json` from the `CONFIG_FILE` secret
and the image's name to `~/ElsaV2/.env`, which the compose file reads, and replaces the `elsa-mina` container. The
bot's state lives in `~/ElsaV2/data`, mounted in the container: `config.json`, the logs (`log*.txt`), the chat logs
and the replays. The container restarts when the bot crashes and when the server reboots. A release whose bot doesn't
start fails the deployment, and the previous release is started again.

```bash
cd ~/ElsaV2
docker compose logs -f            # the console
docker compose restart            # restart the bot, same release
docker compose ps                 # its state and image
```

### Rolling back
The `rollback` workflow (Actions tab > rollback > Run workflow) runs a release already in the registry, given its
version `X.Y.Z`, without building or testing it again: going back to an earlier release takes seconds. It also
restarts the current release with a new `CONFIG_FILE`. It runs the compose file and the script of the branch it is
started from, and leaves the GitHub releases as they are. The server keeps the previous release's image; older ones
are pulled again.

The version stamps every assembly and is what the bot reports (the help command). `RELEASE_VERSION=X.Y.Z` does the
same for a local `build.sh` or a Docker build (`--build-arg RELEASE_VERSION=X.Y.Z`); without it, the version is
`0.0.0-dev`.
