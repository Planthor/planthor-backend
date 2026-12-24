#!/usr/bin/env bash
# Decides which CI/CD jobs a change needs. Used by the `changes` job of the workflows.
#
# Usage: detect-changes.sh [base-commit]
#   Compares base-commit with HEAD. Without a base, everything counts as changed.
#
# Outputs (true/false), written to $GITHUB_OUTPUT:
#   code       build + test
#   dotnet     .NET code: coverage and SonarCloud
#   image      the Docker image content (.dockerignore keeps the rest out)
#   manifests  Kubernetes manifests
set -euo pipefail

base="${1:-}"
code=false
dotnet=false
image=false
manifests=false

if [[ -z "$base" ]]; then
  code=true dotnet=true image=true manifests=true
else
  files="$(git diff --name-only --no-renames "$base" HEAD)"
  while IFS= read -r file; do
    case "$file" in
      *.cs | *.csproj | *.slnx | *.props | *.targets | .editorconfig | nuget.config) dotnet=true ;;
      .github/workflows/qac.yml | .github/scripts/detect-changes.sh) dotnet=true ;;
    esac
    case "$file" in
      "") ;;
      .github/workflows/* | .github/scripts/*) code=true image=true manifests=true ;;
      # The Quartz schema is used by the tests and copied into the manifests.
      deploy/docker-compose/quartz/*) code=true manifests=true ;;
      *.md | LICENSE | .agents/* | .vscode/* | .github/* | deploy/env/*) ;;
      deploy/k8s/*) manifests=true ;;
      # In the repo but not in the image.
      tests/* | deploy/* | .devcontainer/* | .config/*) code=true ;;
      # Anything not listed counts as code: a new folder is tested and built by default.
      *) code=true image=true ;;
    esac
  done <<< "$files"
fi

{
  echo "code=$code"
  echo "dotnet=$dotnet"
  echo "image=$image"
  echo "manifests=$manifests"
} >> "${GITHUB_OUTPUT:-/dev/stdout}"
echo "Changes since \`${base:-(no base: run everything)}\`: code=\`$code\`, dotnet=\`$dotnet\`, image=\`$image\`, manifests=\`$manifests\`" \
  >> "${GITHUB_STEP_SUMMARY:-/dev/stdout}"
