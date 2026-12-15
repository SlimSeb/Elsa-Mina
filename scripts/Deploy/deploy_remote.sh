#!/usr/bin/env bash
# Runs on the server as the deployment user (.github/workflows/deploy.yml, through ssh): pulls the release's image and
# replaces the bot's container with one running it. The user must be able to run docker (the docker group).
#   IMAGE           the image to run: ghcr.io/slimseb/elsa-mina:X.Y.Z
#   CONFIG_FILE     config.json's content
#   REGISTRY_USER   who pulls the image, with REGISTRY_TOKEN (the deployment job's token, valid until the job ends)
set -euo pipefail
: "${IMAGE:?}" "${CONFIG_FILE:?}" "${REGISTRY_USER:?}" "${REGISTRY_TOKEN:?}"

# Docker is a snap on the server: its commands live in /snap/bin
export PATH="$PATH:/snap/bin"

CONTAINER=elsa-mina
# The bot's state, mounted in the container: config.json, its logs (log*.txt), chat logs and replays
DATA_DIR="$HOME/ElsaV2/data"
# Where the publish deployment ran the bot from, before Docker
LEGACY_DIR="$HOME/ElsaV2/output"
REGISTRY="${IMAGE%%/*}"

trap 'docker logout "$REGISTRY" > /dev/null 2>&1 || true' EXIT

# Pulled first: the running bot stays up during the download
echo "Pulling $IMAGE"
printf '%s' "$REGISTRY_TOKEN" | docker login "$REGISTRY" --username "$REGISTRY_USER" --password-stdin > /dev/null
docker pull --quiet "$IMAGE" > /dev/null
docker logout "$REGISTRY" > /dev/null

previous_image=""
if docker container inspect "$CONTAINER" > /dev/null 2>&1; then
  previous_image="$(docker container inspect --format '{{.Config.Image}}' "$CONTAINER")"
  echo "Stopping the bot ($previous_image)"
  docker stop "$CONTAINER" > /dev/null
  docker rm "$CONTAINER" > /dev/null
fi

# First Docker deployment: stop the bot the publish deployment started and move its state to the data directory.
# Its files are left in output-publish, to delete once the bot runs well in Docker
if [[ -d "$LEGACY_DIR" ]]; then
  if pgrep -u "$(id -u)" -x ElsaMina.Consol > /dev/null; then
    echo "Stopping the bot started by the publish deployment"
    pkill -TERM -u "$(id -u)" -x ElsaMina.Consol || true
    for _ in $(seq 40); do
      pgrep -u "$(id -u)" -x ElsaMina.Consol > /dev/null || break
      sleep 0.5
    done
    pkill -KILL -u "$(id -u)" -x ElsaMina.Consol || true
  fi
  # Its search workers, in case it was killed before it stopped them
  pkill -KILL -u "$(id -u)" -f "$LEGACY_DIR/Search/" || true

  echo "Moving the bot's state from $LEGACY_DIR to $DATA_DIR"
  mkdir -p "$DATA_DIR"
  for directory in replays chatlogs; do
    if [[ -d "$LEGACY_DIR/$directory" && ! -e "$DATA_DIR/$directory" ]]; then
      mv "$LEGACY_DIR/$directory" "$DATA_DIR/$directory"
    fi
  done
  find "$LEGACY_DIR" -maxdepth 1 -type f \( -name 'log*.txt' -o -name 'elsa.log' \) -exec mv {} "$DATA_DIR" \;
  mv "$LEGACY_DIR" "$HOME/ElsaV2/output-publish"
fi

echo "Writing config file"
mkdir -p "$DATA_DIR/replays" "$DATA_DIR/chatlogs"
new_config="$(mktemp "$DATA_DIR/config.json.XXXXXX")"
printf '%s' "$CONFIG_FILE" > "$new_config"
mv "$new_config" "$DATA_DIR/config.json"

# The bot runs as the deployment user, who owns the data directory, and on the host's network, as it did before
# Docker (the Loki logs' host label is its hostname). It restarts when it crashes and when the server reboots.
# glibc creates up to 8 malloc arenas per core, each holding on to freed native memory: two are plenty for the bot
# and keep native heap fragmentation low. Docker's own log (the console) is capped at 5 x 20 MB
start_bot() {
  docker run --detach --name "$CONTAINER" \
    --restart unless-stopped \
    --init \
    --network host \
    --user "$(id -u):$(id -g)" \
    --stop-timeout 20 \
    --env MALLOC_ARENA_MAX=2 \
    --log-opt max-size=20m --log-opt max-file=5 \
    --volume "$DATA_DIR:/data" \
    --volume "$DATA_DIR/replays:/app/replays" \
    "$1" > /dev/null
}

echo "Starting $IMAGE"
start_bot "$IMAGE"
sleep 10
if [[ "$(docker container inspect --format '{{.State.Running}} {{.RestartCount}}' "$CONTAINER")" != "true 0" ]]; then
  echo "The bot did not start. Its last lines:"
  docker logs --tail 30 "$CONTAINER" 2>&1
  docker rm --force "$CONTAINER" > /dev/null
  if [[ -n "$previous_image" ]]; then
    echo "Starting the previous release again ($previous_image)"
    start_bot "$previous_image"
  fi
  exit 1
fi
echo "The bot is running"

# The previous release's image is kept to go back to it; older ones go
repository="${IMAGE%:*}"
docker image ls --format '{{.Repository}}:{{.Tag}}' "$repository" | while read -r release_image; do
  if [[ "$release_image" != "$IMAGE" && "$release_image" != "$previous_image" ]]; then
    docker image rm "$release_image" > /dev/null || true
  fi
done
docker image prune --force --filter "label=org.opencontainers.image.source=https://github.com/SlimSeb/Elsa-Mina" \
  > /dev/null
