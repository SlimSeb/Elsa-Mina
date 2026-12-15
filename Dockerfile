# The Gladion search simulates turns on Showdown's own simulator (ShowdownDirectory in config.json:
# /opt/showdown/node_modules/pokemon-showdown); the version tools/gladion trains and measures with
FROM node:22-bookworm-slim AS showdown
WORKDIR /opt/showdown
RUN npm install --omit=dev --no-audit --no-fund pokemon-showdown@0.11.11

# The deep search's engine (MctsEnginePath in config.json: Search/gladion-mcts): poke-engine's MCTS, built from
# tools/gladion/mcts with the toolchain it is developed with
FROM rust:1.93-slim-bookworm AS engine
WORKDIR /src/mcts
COPY tools/gladion/mcts/Cargo.toml tools/gladion/mcts/Cargo.lock ./
COPY tools/gladion/mcts/src/ src/
RUN cargo build --release --locked

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /app
# The version to stamp the assemblies with (X.Y.Z, from the release/vX.Y.Z tag): build.sh reads it.
# Without it, the image is a development build
ARG RELEASE_VERSION=""

COPY ElsaMina.slnx .
COPY Directory.Build.props .
COPY Directory.Packages.props .
COPY scripts/Build/*.sh /app/scripts/Build/
RUN chmod +x /app/scripts/Build/*.sh

COPY src/ElsaMina.Battles/*.csproj src/ElsaMina.Battles/
COPY src/ElsaMina.Commands/*.csproj src/ElsaMina.Commands/
COPY src/ElsaMina.Console/*.csproj src/ElsaMina.Console/
COPY src/ElsaMina.Core/*.csproj src/ElsaMina.Core/
COPY src/ElsaMina.DataAccess/*.csproj src/ElsaMina.DataAccess/
COPY src/ElsaMina.Cloud/*.csproj src/ElsaMina.Cloud/
COPY src/ElsaMina.Logging/*.csproj src/ElsaMina.Logging/
COPY test/ElsaMina.UnitTests/*.csproj test/ElsaMina.UnitTests/
COPY test/ElsaMina.IntegrationTests/*.csproj test/ElsaMina.IntegrationTests/

RUN /app/scripts/Build/restore.sh

COPY src/ElsaMina.Battles/ src/ElsaMina.Battles/
COPY src/ElsaMina.Commands/ src/ElsaMina.Commands/
COPY src/ElsaMina.Console/ src/ElsaMina.Console/
COPY src/ElsaMina.Core/ src/ElsaMina.Core/
COPY src/ElsaMina.DataAccess/ src/ElsaMina.DataAccess/
COPY src/ElsaMina.Cloud/ src/ElsaMina.Cloud/
COPY src/ElsaMina.Logging/ src/ElsaMina.Logging/
COPY test/ElsaMina.UnitTests/ test/ElsaMina.UnitTests/
COPY test/ElsaMina.IntegrationTests/ test/ElsaMina.IntegrationTests/
# The search's simulation script, shared with tools/gladion (ElsaMina.Battles copies it next to the bot)
COPY tools/gladion/search_sim.js tools/gladion/search_sim.js
# The changelog command's recent commits: the build has no git history, so deploy.yml writes them to changelog.txt
# first (ElsaMina.Commands.csproj). Without it, as in a local build, the changelog is empty
COPY changelog.tx[t] ./

RUN /app/scripts/Build/build.sh
# The models are set apart to get their own layer (below)
RUN /app/scripts/Build/publish.sh && mv /app/output/Models /app/models

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS final
# Links the image to the repository on GitHub's registry; the deployment's cleanup picks the bot's images with it
LABEL org.opencontainers.image.source="https://github.com/SlimSeb/Elsa-Mina"

# Kerberos for Npgsql. DejaVu for the graphs: SkiaSharp's NoDependencies build reads the fonts in /usr/share/fonts
RUN apt-get update \
    && apt-get install -y --no-install-recommends \
       libkrb5-3 \
       libgssapi-krb5-2 \
       fonts-dejavu-core \
    && rm -rf /var/lib/apt/lists/*

# Node where config.json's NodePath expects it (it is on the PATH too)
COPY --from=showdown /usr/local/bin/node /usr/bin/node
COPY --from=showdown /opt/showdown /opt/showdown

WORKDIR /app
# The models (most of the image) change less often than the code: a release that keeps them reuses their layer,
# which the server then doesn't download again
COPY --from=build /app/models ./Models
COPY --from=build /app/output .
COPY --from=engine /src/mcts/target/release/gladion-mcts ./Search/gladion-mcts

# The bot reads config.json and writes its logs and chat logs in its working directory, and its replays in
# /app/replays: the deployment mounts its data directory on both (scripts/Deploy/deploy_remote.sh). They belong to
# the .NET images' non-root user for a run without them
RUN install -d -o "$APP_UID" -g "$APP_UID" /data /app/replays
WORKDIR /data

# The .NET images' non-root user; the deployment runs the bot as its own user instead, who owns the data directory
USER $APP_UID

ENTRYPOINT ["dotnet", "/app/ElsaMina.Console.dll"]
