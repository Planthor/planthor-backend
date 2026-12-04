#!/usr/bin/env bash
# Idempotently creates the GHCR image pull secret and the app secret.
# The namespace must already exist (k8s/bootstrap/deployer-rbac.yaml).
# Secrets are intentionally NOT tracked by Argo CD / git.
#
# Required env:
#   GHCR_USERNAME, GHCR_TOKEN   PAT with read:packages for ghcr.io/devops-self-training/planthor-backend
#   ConnectionStrings__PlanthorDbContext, ConnectionStrings__Quartz,
#   MediatR__LicenseKey, Authentication__Keycloak__ClientSecret,
#   Strava__ClientId, Strava__ClientSecret, Strava__WebhookVerifyToken,
#   Strava__StateEncryptionKey, Storage__S3__AccessKey, Storage__S3__SecretKey
# Optional env:
#   Storage__Azure__ConnectionString, NAMESPACE (default planthor-backend)
set -euo pipefail

NAMESPACE="${NAMESPACE:-planthor-backend}"

required=(
  GHCR_USERNAME GHCR_TOKEN
  ConnectionStrings__PlanthorDbContext ConnectionStrings__Quartz
  MediatR__LicenseKey Authentication__Keycloak__ClientSecret
  Strava__ClientId Strava__ClientSecret Strava__WebhookVerifyToken Strava__StateEncryptionKey
  Storage__S3__AccessKey Storage__S3__SecretKey
)
missing=()
for v in "${required[@]}"; do
  [[ -n "${!v:-}" ]] || missing+=("$v")
done
if (( ${#missing[@]} )); then
  echo "Missing required env: ${missing[*]}" >&2
  exit 1
fi

kubectl create secret docker-registry ghcr-pull-secret \
  --namespace "$NAMESPACE" \
  --docker-server=ghcr.io \
  --docker-username="$GHCR_USERNAME" \
  --docker-password="$GHCR_TOKEN" \
  --dry-run=client -o yaml | kubectl apply -f -

# Build an env file (mode 600) instead of passing values as CLI args.
umask 077
env_file="$(mktemp)"
trap 'rm -f "$env_file"' EXIT
app_keys=(
  ConnectionStrings__PlanthorDbContext ConnectionStrings__Quartz
  MediatR__LicenseKey Authentication__Keycloak__ClientSecret
  Strava__ClientId Strava__ClientSecret Strava__WebhookVerifyToken Strava__StateEncryptionKey
  Storage__S3__AccessKey Storage__S3__SecretKey
  Storage__Azure__ConnectionString
)
for k in "${app_keys[@]}"; do
  [[ -n "${!k:-}" ]] && printf '%s=%s\n' "$k" "${!k}" >> "$env_file"
done

kubectl create secret generic planthor-backend-secrets \
  --namespace "$NAMESPACE" \
  --from-env-file="$env_file" \
  --dry-run=client -o yaml | kubectl apply -f -

echo "Secrets applied in namespace $NAMESPACE."
