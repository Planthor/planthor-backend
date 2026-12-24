#!/usr/bin/env bash
# Pushes deploy/env/<environment>.env to the secrets of that GitHub environment.
#
#   ./deploy/k8s/scripts/sync-github-env.sh production [path/to/file.env]
#
# Every key of deploy/env/<environment>.env.example must be present and non-empty.
# Keys in GitHub that are not in the file are left untouched. Needs `gh` logged in
# with admin rights on the repo. Values are never printed.
set -euo pipefail

env_name="${1:?usage: $0 <environment> [file]}"
root="$(git rev-parse --show-toplevel)"
file="${2:-$root/deploy/env/$env_name.env}"
example="$root/deploy/env/$env_name.env.example"
repo="${GH_REPO:-Planthor/planthor-backend}"

[[ -f "$file" ]] || { echo "Not found: $file (copy $example)" >&2; exit 1; }

keys() { grep -E '^[A-Za-z_][A-Za-z0-9_]*=' "$1" | cut -d= -f1; }

missing=()
if [[ -f "$example" ]]; then
  for k in $(keys "$example"); do
    if ! grep -qE "^${k}=.+" "$file"; then
      missing+=("$k")
    fi
  done
fi
if (( ${#missing[@]} )); then
  echo "Missing or empty in $file: ${missing[*]}" >&2
  exit 1
fi

gh secret set --repo "$repo" --env "$env_name" --env-file "$file"
echo "Synced $(keys "$file" | wc -l) secrets to $repo environment '$env_name'."
