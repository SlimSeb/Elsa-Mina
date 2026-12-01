#!/usr/bin/env bash
# Plays on pkmn.bot (https://pkmn.bot), the bot arena, as the bot registered there, and starts the bot again whenever it
# crashes. Run it where it stays up (a tmux session, a service), and only once per bot: a second login closes the first.
#
# The bot's name and token come from the environment (ARENA_BOT_NAME, ARENA_BOT_TOKEN), or from the file ARENA_ENV_FILE
# (default ~/.config/elsamina/arena.env), never from a committed file:
#   ARENA_BOT_NAME="Gladion v1.1"
#   ARENA_BOT_TOKEN=pka_...
# The settings are in src/ElsaMina.Console/arena.config.json (git-ignored, like every *config.json), which needs
# "IsArena": true, and ShowdownDirectory and NodePath for the Gladion search.
#
# To take the bot offline: press Pause on its card at https://pkmn.bot/account, wait until the card says it has nothing
# left to play, then press Ctrl+C here (or send SIGTERM to the bot's process). Ctrl+C, SIGTERM, or another process
# logging in as the bot ends the loop; any other exit (a crash, a connection lost for good) starts the bot again.
set -uo pipefail

repository="$(cd "$(dirname "$0")/../.." && pwd)"
console_project="$repository/src/ElsaMina.Console"
output="$console_project/bin/Arena"
env_file="${ARENA_ENV_FILE:-$HOME/.config/elsamina/arena.env}"

if [[ -f "$env_file" ]]; then
  set -a
  # shellcheck source=/dev/null
  source "$env_file"
  set +a
fi
: "${ARENA_BOT_NAME:?ARENA_BOT_NAME is not set (environment or $env_file)}"
: "${ARENA_BOT_TOKEN:?ARENA_BOT_TOKEN is not set (environment or $env_file)}"
export ARENA_BOT_NAME ARENA_BOT_TOKEN

if [[ ! -f "$console_project/arena.config.json" ]]; then
  echo "Missing $console_project/arena.config.json (needs \"IsArena\": true)" >&2
  exit 1
fi

echo "Building into $output"
dotnet build "$console_project/ElsaMina.Console.csproj" -c Release -o "$output" -nologo -v q || exit 1

cd "$output" || exit 1
export ELSAMINA_CONFIG=arena.config.json

while true; do
  started=$SECONDS
  dotnet ElsaMina.Console.dll
  status=$?
  # 0: stopped on purpose, or another process logged in as the bot. 130 and 143: Ctrl+C and SIGTERM, which .NET
  # reports as killed by the signal once the bot has shut down
  if [[ $status -eq 0 || $status -eq 130 || $status -eq 143 ]]; then
    echo "The bot stopped (exit code $status)"
    break
  fi

  # Back within a decision's 45s after a crash, so its battles carry on; a minute after a quick exit, such as a login
  # refused for too many attempts from this address
  if (( SECONDS - started < 60 )); then
    delay=60
  else
    delay=5
  fi
  echo "The bot exited with code $status, starting it again in ${delay}s"
  sleep "$delay"
done
