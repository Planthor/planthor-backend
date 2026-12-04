#!/usr/bin/env bash
# Idempotently creates the Secrets the planthor-backend namespace needs:
#   ghcr-pull-secret          image pull secret for GHCR
#   quartz-postgres           password of the in-cluster Quartz PostgreSQL
#   planthor-backend-secrets  app settings (env vars)
# The namespace must already exist (deploy/k8s/bootstrap/deployer-rbac.yaml).
# Secrets are intentionally NOT tracked by Argo CD / git.
#
# Required env:
#   GHCR_USERNAME, GHCR_TOKEN   PAT with read:packages for ghcr.io/devops-self-training/planthor-backend
#   QUARTZ_DB_PASSWORD          password for the in-cluster Quartz PostgreSQL
#                               (letters/digits recommended: it is embedded in a connection string)
#   ConnectionStrings__PlanthorDbContext,
#   MediatR__LicenseKey, Authentication__Keycloak__ClientSecret,
#   Strava__ClientId, Strava__ClientSecret, Strava__WebhookVerifyToken,
#   Strava__StateEncryptionKey, Storage__S3__AccessKey, Storage__S3__SecretKey
# Optional env:
#   ConnectionStrings__Quartz   override; default points at the in-cluster quartz-postgres
#   Storage__Azure__ConnectionString, NAMESPACE (default planthor-backend)
#
# NOTE: QUARTZ_DB_PASSWORD is applied by PostgreSQL only when its volume is first
# initialised. Changing it later requires ALTER USER inside the database too.
set -euo pipefail

NAMESPACE="${NAMESPACE:-planthor-backend}"

required=(
  GHCR_USERNAME GHCR_TOKEN QUARTZ_DB_PASSWORD
  ConnectionStrings__PlanthorDbContext
  MediatR__LicenseKey Authentication__Keycloak__ClientSecret
  Strava__ClientId Strava__ClientSecret Strava__WebhookVerifyToken Strava__StateEncryptionKey
  Storage__S3__AccessKey Storage__S3__SecretKey
)
missing=()
for v in "${required[@]}"; do
  if [[ -z "${!v:-}" ]]; then
    missing+=("$v")
  fi
done
if (( ${#missing[@]} )); then
  echo "Missing required env: ${missing[*]}" >&2
  exit 1
fi

# Default Quartz connection string -> in-cluster PostgreSQL (deploy/k8s/base/postgres/).
: "${ConnectionStrings__Quartz:=Host=quartz-postgres;Port=5432;Database=quartz;Username=quartz;Password=${QUARTZ_DB_PASSWORD}}"

kubectl create secret docker-registry ghcr-pull-secret \
  --namespace "$NAMESPACE" \
  --docker-server=ghcr.io \
  --docker-username="$GHCR_USERNAME" \
  --docker-password="$GHCR_TOKEN" \
  --dry-run=client -o yaml | kubectl apply -f -

# Build env files (mode 600) instead of passing values as CLI args.
umask 077
tmp_dir="$(mktemp -d)"
trap 'rm -rf "$tmp_dir"' EXIT

printf 'password=%s\n' "$QUARTZ_DB_PASSWORD" > "$tmp_dir/postgres.env"
kubectl create secret generic quartz-postgres \
  --namespace "$NAMESPACE" \
  --from-env-file="$tmp_dir/postgres.env" \
  --dry-run=client -o yaml | kubectl apply -f -

app_keys=(
  ConnectionStrings__PlanthorDbContext ConnectionStrings__Quartz
  MediatR__LicenseKey Authentication__Keycloak__ClientSecret
  Strava__ClientId Strava__ClientSecret Strava__WebhookVerifyToken Strava__StateEncryptionKey
  Storage__S3__AccessKey Storage__S3__SecretKey
  Storage__Azure__ConnectionString
)
: > "$tmp_dir/app.env"
for k in "${app_keys[@]}"; do
  if [[ -n "${!k:-}" ]]; then
    printf '%s=%s\n' "$k" "${!k}" >> "$tmp_dir/app.env"
  fi
done

kubectl create secret generic planthor-backend-secrets \
  --namespace "$NAMESPACE" \
  --from-env-file="$tmp_dir/app.env" \
  --dry-run=client -o yaml | kubectl apply -f -

echo "Secrets applied in namespace $NAMESPACE."
