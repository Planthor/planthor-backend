# Deployment

Everything needed to run the Planthor Web API: local Docker Compose
infrastructure and the homelab Kubernetes deployment (Talos on Proxmox, Argo CD).

| | |
|---|---|
| Namespace | `planthor-backend` (Pod Security: `restricted`) |
| Image | `ghcr.io/planthor/webapi:<commit SHA>` |
| Ingress | `api.planthor.space` (legacy `planthor-api.honle.fun` during cutover) → ingress-nginx (MetalLB `192.168.1.250`) |
| Argo CD app | `planthor-backend` (project `planthor`, path `deploy/k8s/overlays/production`, revision = commit SHA on `develop`) |
| Avatar storage | In-cluster MinIO, bucket `planthor-avatars` |
| Quartz job store | In-cluster PostgreSQL 16 `quartz-postgres` (StatefulSet, Longhorn 5Gi) |

## Layout

```
deploy/
├── README.md                    # this file
├── docker-compose/              # local dev infra (Mongo, Quartz Postgres, Keycloak, pgAdmin)
│   ├── compose.yaml             # see docker-compose/README.md
│   ├── keycloak/realms/
│   ├── mongodb/
│   └── quartz/tables_postgres.sql
├── k8s/
│   ├── base/                    # raw manifests, nothing specific to one cluster
│   │   ├── kustomization.yaml
│   │   ├── serviceaccount.yaml  # app SA, references ghcr-pull-secret
│   │   ├── deployment.yaml      # 2 replicas, probes on /v1/healthz, non-root, read-only FS
│   │   ├── service.yaml         # ClusterIP :80 → :8080
│   │   ├── pdb.yaml             # minAvailable: 1
│   │   └── postgres/            # Quartz PostgreSQL, sync-wave -1 (ready before the API)
│   │       ├── statefulset.yaml # postgres:16-alpine, uid 70, Longhorn PVC
│   │       ├── service.yaml     # quartz-postgres:5432
│   │       ├── networkpolicy.yaml
│   │       └── quartz-schema.sql  # byte-identical copy of docker-compose/quartz/tables_postgres.sql
│   ├── overlays/
│   │   └── production/          # what Argo CD deploys
│   │       ├── kustomization.yaml  # namespace, ../../base, generated ConfigMaps
│   │       ├── namespace.yaml
│   │       ├── config.env       # cluster-specific settings (env vars)
│   │       ├── servicemonitor.yaml, dashboards/  # Prometheus scrape, Grafana dashboard
│   │       └── ingress.yaml     # nginx, HTTP only (no cert-manager in the cluster)
│   ├── argocd/
│   │   ├── appproject.yaml      # AppProject `planthor` (applied once by an admin)
│   │   └── application.yaml     # Argo CD Application → deploy/k8s/overlays/production (revision pinned per deploy)
│   ├── bootstrap/               # one-time admin setup, NOT synced by Argo CD
│   │   ├── README.md
│   │   └── deployer-rbac.yaml
│   └── scripts/
│       └── create-secrets.sh    # ghcr-pull-secret, quartz-postgres, planthor-backend-secrets
```

Only `k8s/overlays/production` (and the `base` it includes) is synced by Argo CD;
`k8s/argocd`, `k8s/bootstrap` and `k8s/scripts` sit next to it but are applied
or run by hand / by CI.

Manifests are plain YAML; kustomize only stitches base + overlay and lets Argo CD
set the image tag. Production is the only environment; there is no staging.

## Local development (Docker Compose)

```bash
docker compose -f deploy/docker-compose/compose.yaml up -d
# or, with Keycloak secrets templated from Azure Key Vault:
./start-infra.sh
```

Details: [`docker-compose/README.md`](docker-compose/README.md).

## First-time setup

Follow [`k8s/bootstrap/README.md`](k8s/bootstrap/README.md). In short:

1. `kubectl apply -f deploy/k8s/bootstrap/deployer-rbac.yaml`: creates the namespace and a
   `planthor-deployer` ServiceAccount that can only manage the app secrets.
2. Create the Argo CD CI account `planthor-ci` and generate its API token.
3. Create the MinIO bucket, public-read on `avatars/`, and a scoped MinIO user.
4. Create the Kubernetes secrets: see [Creating secrets](#creating-secrets).
5. Configure GitHub: see [Switching production to this repo](#switching-production-to-this-repo).

## Configuration

Settings are passed to the app as environment variables (`Section__Key` form).

**Not secret.** These are in `k8s/overlays/production/config.env` (ConfigMap
`planthor-backend-config-<hash>`; a change restarts the pods). Edit them and merge to `develop`:

| Key | Value |
|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Production` |
| `Authentication__Keycloak__Authority` | `https://auth.planthor.space/realms/planthor` |
| `Storage__Provider` | `S3` |
| `Storage__S3__ServiceUrl` | `http://minio.minio.svc.cluster.local:9000` (uploads, in-cluster) |
| `Storage__S3__PublicBaseUrl` | `http://s3.honle.fun` (URLs returned to clients) |
| `Storage__S3__BucketName` | `planthor-avatars` |
| `Strava__RedirectUri` | `https://api.planthor.space/v1/strava/callback` |

**Secret.** These go in the `planthor-backend-secrets` Secret, which is never committed. It is
created by running `k8s/scripts/create-secrets.sh` by hand:

| Env var in pod | Source |
|---|---|
| `ConnectionStrings__PlanthorDbContext` | MongoDB Atlas |
| `ConnectionStrings__Quartz` | built from `QUARTZ_DB_PASSWORD` → `Host=quartz-postgres;Database=quartz;Username=quartz;...` |
| `MediatR__LicenseKey` | MediatR licence |
| `Authentication__Keycloak__ClientSecret` | Keycloak client `planthor-backend` |
| `Storage__S3__AccessKey` / `Storage__S3__SecretKey` | MinIO user (`k8s/bootstrap/README.md`, step 3) |
| `Strava__ClientId`, `Strava__ClientSecret`, `Strava__WebhookVerifyToken`, `Strava__StateEncryptionKey` | Strava API application; the last two are generated |

The image pull secret `ghcr-pull-secret` comes from `GHCR_USERNAME` /
`GHCR_TOKEN` (PAT with `read:packages`). The image is public today, so it is only a safeguard.

`QUARTZ_DB_PASSWORD` also fills the `quartz-postgres` Secret used by the
database itself. PostgreSQL only reads it when the volume is first initialised;
to rotate it later, run `ALTER USER quartz PASSWORD '...'` in the pod as well.

MongoDB and Keycloak are **not** deployed by these manifests. They must already
exist and be reachable from the cluster.

### Creating secrets

No workflow has access to the cluster, so secrets are created and changed by hand. Put the
values in
`deploy/k8s/scripts/.env`. It is git-ignored; keep it `chmod 600`. The keys are
the env var names from the script header:

```bash
NAMESPACE=planthor-backend
GHCR_USERNAME=...
GHCR_TOKEN=...                       # PAT with read:packages
QUARTZ_DB_PASSWORD=...               # letters/digits; must match the live database
ConnectionStrings__PlanthorDbContext=...
MediatR__LicenseKey=...
Authentication__Keycloak__ClientSecret=...
Strava__ClientId=...
Strava__ClientSecret=...
Strava__WebhookVerifyToken=...       # openssl rand -hex 24
Strava__StateEncryptionKey=...       # openssl rand -base64 32
Storage__S3__AccessKey=...
Storage__S3__SecretKey=...
```

Only secrets go here; non-secret settings stay in the ConfigMap. Then, from the
repo root with a kube context that can write to `planthor-backend`:

```bash
( set -a; source deploy/k8s/scripts/.env; set +a; ./deploy/k8s/scripts/create-secrets.sh )
kubectl -n planthor-backend get secrets
```

The subshell `( ... )` keeps the values out of your interactive shell, and
`set -a` exports them so the script can see them. Pods read secrets only at startup, so
restart them after a change:

```bash
kubectl -n planthor-backend rollout restart deploy/planthor-backend
```

## Quartz PostgreSQL

- Schema `k8s/base/postgres/quartz-schema.sql` is a byte-identical copy of
  `docker-compose/quartz/tables_postgres.sql` (kustomize cannot read files
  outside its folder). Update both when upgrading Quartz; PR checks fail
  (`cmp`) if they differ.
- It runs only on an empty volume. For schema changes on an existing database,
  apply the migration manually:
  `kubectl -n planthor-backend exec -it quartz-postgres-0 -- psql -U quartz -d quartz`
- Data lives in PVC `data-quartz-postgres-0` (Longhorn). It survives syncs,
  pod restarts and deleting the Argo CD Application; delete the PVC to reset.
- Backup: `kubectl -n planthor-backend exec quartz-postgres-0 -- pg_dump -U quartz quartz > quartz.sql`

## Argo CD Application

`k8s/argocd/application.yaml` is the single definition of the app. Each deploy
fills in the commit SHA (revision and image) and upserts it in one step, so the app
never points at a branch or `latest`. Sync is manual (driven by `cd-develop.yml`). An admin applies the AppProject once:

```bash
kubectl apply -n argocd -f deploy/k8s/argocd/appproject.yaml
```

The namespace is annotated `Prune=false,Delete=false`: Argo CD must never delete it,
because it holds the Quartz volume and the secrets. Keep `namespace.yaml` in the overlay.

The app lives in AppProject `planthor` (`k8s/argocd/appproject.yaml`): source
limited to this repo and, until the switch, `devops-self-training/planthor-backend`; destination limited to the `planthor-backend` namespace,
only `Namespace` allowed at cluster scope. An admin applies it once; `planthor-ci`
cannot manage projects.

## CI/CD flow

```
PR to main / develop ─► ci-build-test.yml   build + test, validate manifests (skips what the PR cannot affect)
                        qac.yml, docker-build.yml (no push; same skipping), security-scan.yml

push to main ─────────► same checks; docker-build.yml pushes :<sha> and :latest
                        (nothing is deployed)

push to develop ──────► cd-develop.yml   (security-scan.yml, and qac.yml if .NET code changed, run next to it)
                          ├─ detect changes since the last successful push run;
                          │    docs only: stop here, tests only: stop after the checks
                          ├─ ci-build-test.yml (reused)
                          ├─ push ghcr.io/planthor/webapi:{<sha>,develop}
                          └─ deploy, only if ARGOCD_DEPLOY_ENABLED is `true`   [environment: production]
                               argocd app create --upsert, pinned to <sha> (revision + image)
                               argocd app sync --prune, then wait for healthy
                               smoke test the public URL (warning only)
```

The deploy runs on a GitHub-hosted runner and calls Argo CD at `https://k8s-argocd.honle.fun`
with the `planthor-ci` token. It has no Kubernetes credentials.

**Rollback:** run the workflow with an earlier `develop` commit. A run waiting for approval
blocks the queue, so reject it first.

```bash
gh workflow run cd-develop.yml --ref develop -f sha=<full commit SHA>
```

This works only for `develop` commits that already contain this setup and have an image
(docs-only and test-only pushes have none). After a rollback, a docs-only push does not roll
forward again; push a fix or run the workflow with the newer SHA.

## Switching production to this repo

Today production is deployed from `devops-self-training/planthor-backend` (release tags).
Both repos define the same Argo CD app, so **only one may deploy at a time**. To switch:

1. Stop the other repo from deploying:
   ```bash
   gh workflow disable cd-release.yml -R devops-self-training/planthor-backend
   gh workflow disable cd-deploy.yml -R devops-self-training/planthor-backend
   ```
2. Check that `develop` contains everything the live release has.
3. Allow this repo in the AppProject (cluster admin):
   `kubectl apply -n argocd -f deploy/k8s/argocd/appproject.yaml`
4. In this repo, create the GitHub environment `production`: deployment branch `develop`
   only, required reviewers, secret `ARGOCD_AUTH_TOKEN` (`k8s/bootstrap/README.md`, step 2).
5. Turn the deploy on, then push a code or manifest change to `develop` (a docs-only push
   deploys nothing), or run the workflow by hand with a `develop` SHA that has an image:
   `gh variable set ARGOCD_DEPLOY_ENABLED --body true -R Planthor/planthor-backend`

The namespace, database volume and secrets stay as they are. To go back, set
`ARGOCD_DEPLOY_ENABLED` to `false`, enable the two workflows again and run the other
repo's Deploy with its last release tag.

## Manual operations

```bash
# Render exactly what Argo CD applies
kubectl kustomize deploy/k8s/overlays/production

# Status
argocd app get planthor-backend
kubectl -n planthor-backend get pods,svc,ingress

# Logs
kubectl -n planthor-backend logs deploy/planthor-backend -f

# Roll out a specific commit by hand (prefer the workflow)
argocd app set planthor-backend --revision <sha> --kustomize-image ghcr.io/planthor/webapi:<sha>
argocd app sync planthor-backend && argocd app wait planthor-backend --health

# Recreate secrets (see "Creating secrets")
( set -a; source deploy/k8s/scripts/.env; set +a; ./deploy/k8s/scripts/create-secrets.sh )
```

## Troubleshooting

| Symptom | Check |
|---|---|
| `ImagePullBackOff` | `ghcr.io/planthor/webapi:<sha>` exists; if the package became private, `ghcr-pull-secret` has a PAT with `read:packages` |
| `CreateContainerConfigError` | `planthor-backend-secrets` missing → run `create-secrets.sh` |
| Pod crash: `ConnectionStrings:Quartz is required` | `planthor-backend-secrets` missing → run `create-secrets.sh` |
| API logs `password authentication failed for user "quartz"` | `QUARTZ_DB_PASSWORD` changed after first init → `ALTER USER` (see above) |
| `quartz-postgres-0` Pending | Longhorn PVC not bound: `kubectl -n planthor-backend describe pvc data-quartz-postgres-0` |
| Pod crash: `Storage:S3:... is not configured` | MinIO keys missing, or ConfigMap S3 values wrong |
| Avatar upload `AccessDenied` | MinIO user policy covers `planthor-avatars/*` |
| Avatar URL 403 in clients | `mc anonymous set download lab/planthor-avatars/avatars` |
| Pod rejected by admission | Pod Security `restricted`: keep `runAsNonRoot`, drop capabilities, seccomp |
| Argo CD `PermissionDenied` in workflow | `planthor-ci` RBAC in `argocd-rbac-cm`, token not expired |
