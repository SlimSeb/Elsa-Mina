# The Gladion search simulates turns on Showdown's own simulator (ShowdownDirectory in config.json:
# /opt/showdown/node_modules/pokemon-showdown); the version tools/gladion trains and measures with
FROM node:22-bookworm-slim AS showdown
WORKDIR /opt/showdown
RUN npm install --omit=dev --no-audit --no-fund pokemon-showdown@0.11.11

# The deep search's engine (MctsEnginePath in config.json: /usr/local/bin/gladion-mcts): poke-engine's MCTS, built
# from tools/gladion/mcts with the toolchain it is developed with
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

RUN /app/scripts/Build/build.sh
RUN /app/scripts/Build/publish.sh

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS final

RUN apt-get update \
    && apt-get install -y --no-install-recommends \
       libkrb5-3 \
       libgssapi-krb5-2 \
    && rm -rf /var/lib/apt/lists/*

COPY --from=showdown /usr/local/bin/node /usr/local/bin/node
COPY --from=showdown /opt/showdown /opt/showdown
COPY --from=engine /src/mcts/target/release/gladion-mcts /usr/local/bin/gladion-mcts

WORKDIR /app
COPY --from=build --chown=$APP_UID:$APP_UID /app/output .

# Run as the non-root user shipped with the .NET runtime images instead of root.
USER $APP_UID

ENTRYPOINT ["dotnet", "ElsaMina.Console.dll"]
