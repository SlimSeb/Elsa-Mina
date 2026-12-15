#!/usr/bin/env bash
# Writes the notes of a release/vX.Y.Z tag's GitHub release (.github/workflows/deploy.yml): the Docker image it
# deployed, then the commits since the previous release tag, by type (feat, fix, perf, the rest). Needs the history
# and the tags (a full clone).
#   release_notes.sh <tag> <image> <digest> <repository URL>
set -euo pipefail

tag="$1"
image="$2"
digest="$3"
repository_url="$4"

cat <<EOF
## Docker image

\`\`\`bash
docker pull $image
\`\`\`

Digest: \`$digest\`
EOF

previous_tag="$(git describe --tags --abbrev=0 --match 'release/v*' "$tag^" 2> /dev/null || true)"
if [[ -z "$previous_tag" ]]; then
  printf '\nThe first release deployed from a tag.\n'
  exit 0
fi

commits="$(git log --no-merges --format='%s (%h)' "$previous_tag..$tag")"

# Prints the commits that grep selects (its options and pattern follow the heading), under the heading
print_commits() {
  local heading="$1" matches commit
  shift
  matches="$(grep "$@" <<< "$commits" || true)"
  if [[ -n "$matches" ]]; then
    printf '\n### %s\n\n' "$heading"
    while IFS= read -r commit; do
      printf -- '- %s\n' "$commit"
    done <<< "$matches"
  fi
}

# Conventional commit types: type, type(scope) or type!, then a colon
printf '\n## Changes since %s\n' "${previous_tag#release/}"
if [[ -z "$commits" ]]; then
  printf '\nNo new commits.\n'
else
  print_commits "Features" -E '^feat(\(|!|:)'
  print_commits "Fixes" -E '^fix(\(|!|:)'
  print_commits "Performance" -E '^perf(\(|!|:)'
  print_commits "Other changes" -E -v '^(feat|fix|perf)(\(|!|:)'
fi

printf '\n**Full changelog**: %s/compare/%s...%s\n' "$repository_url" "$previous_tag" "$tag"
