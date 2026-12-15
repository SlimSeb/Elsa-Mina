#!/usr/bin/env bash
# Runs on the server as the deployment user, through ssh (.github/workflows/server.yml, for deploy.yml and
# rollback.yml): pulls a release's image and runs it with ~/ElsaV2/compose.yaml, which the workflow copies there
# first. The user must be able to run docker (the docker group).
#   IMAGE           the image to run: ghcr.io/slimseb/elsa-mina:X.Y.Z
#   CONFIG_FILE     config.json's content
#   REGISTRY_USER   who pulls the image, with REGISTRY_TOKEN (the job's token, valid until the job ends)
set -euo pipefail
: "${IMAGE:?}" "${CONFIG_FILE:?}" "${REGISTRY_USER:?}" "${REGISTRY_TOKEN:?}"

# Docker is a snap on the server: its commands live in /snap/bin
export PATH="$PATH:/snap/bin"

# compose.yaml, the .env it reads, and the bot's state (data/: config.json, logs, chat logs, replays)
BOT_DIR="$HOME/ElsaV2"
CONTAINER=elsa-mina
REGISTRY="${IMAGE%%/*}"

cd "$BOT_DIR"
if [[ ! -f compose.yaml ]]; then
  echo "No compose.yaml in $BOT_DIR"
  exit 1
fi

trap 'docker logout "$REGISTRY" > /dev/null 2>&1 || true' EXIT

# Pulled first: the running bot stays up during the download
echo "Pulling $IMAGE"
printf '%s' "$REGISTRY_TOKEN" | docker login "$REGISTRY" --username "$REGISTRY_USER" --password-stdin > /dev/null
docker pull --quiet "$IMAGE" > /dev/null
docker logout "$REGISTRY" > /dev/null

# Removed by name rather than by compose: the container may predate compose (docker run), and compose would then
# refuse to create one with the same name
previous_image=""
if docker container inspect "$CONTAINER" > /dev/null 2>&1; then
  previous_image="$(docker container inspect --format '{{.Config.Image}}' "$CONTAINER")"
  echo "Stopping the bot ($previous_image)"
  docker stop "$CONTAINER" > /dev/null
  docker rm "$CONTAINER" > /dev/null
fi

echo "Writing config file"
mkdir -p data/replays data/chatlogs
new_config="$(mktemp data/config.json.XXXXXX)"
printf '%s' "$CONFIG_FILE" > "$new_config"
mv "$new_config" data/config.json

# Runs the bot from an image: compose.yaml reads it from .env, with the user that owns the data directory
run_bot() {
  printf 'ELSA_IMAGE=%s\nELSA_UID=%s\nELSA_GID=%s\n' "$1" "$(id -u)" "$(id -g)" > .env
  docker compose up --detach --pull never
}

# Any failure to start (compose's or the bot's) puts the previous release back, if there was one
echo "Starting $IMAGE"
if run_bot "$IMAGE" && sleep 10 \
  && [[ "$(docker container inspect --format '{{.State.Running}} {{.RestartCount}}' "$CONTAINER")" == "true 0" ]]; then
  echo "The bot is running"
else
  echo "The bot did not start. Its last lines:"
  docker logs --tail 30 "$CONTAINER" 2>&1 || true
  docker compose down || true
  if [[ -n "$previous_image" ]]; then
    echo "Starting the previous release again ($previous_image)"
    run_bot "$previous_image"
  fi
  exit 1
fi

# The previous release's image is kept to go back to it quickly; older ones go (a rollback pulls them again)
repository="${IMAGE%:*}"
docker image ls --format '{{.Repository}}:{{.Tag}}' "$repository" | while read -r release_image; do
  if [[ "$release_image" != "$IMAGE" && "$release_image" != "$previous_image" ]]; then
    docker image rm "$release_image" > /dev/null || true
  fi
done
docker image prune --force --filter "label=org.opencontainers.image.source=https://github.com/SlimSeb/Elsa-Mina" \
  > /dev/null
