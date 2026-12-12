# Deployment

Everything this fork adds to run the Planthor Web API: local Docker Compose
infrastructure and the homelab Kubernetes deployment (Talos on Proxmox, Argo CD).

| | |
|---|---|
| Namespace | `planthor-backend` (Pod Security: `restricted`) |
| Image | `ghcr.io/devops-self-training/planthor-backend` (private, pulled with `ghcr-pull-secret`) |
| Ingress | `backend-api.planthor.space` (legacy `planthor-api.honle.fun` during cutover) → ingress-nginx (MetalLB `192.168.1.250`) |
| Argo CD app | `planthor-backend` (project `planthor`, path `deploy/k8s/overlays/homelab`, revision = release tag `vX.Y.Z`) |
| Avatar storage | In-cluster MinIO, bucket `planthor-avatars` |
| Quartz job store | In-cluster PostgreSQL 16 `quartz-postgres` (StatefulSet, Longhorn 5Gi) |

## Layout

```
deploy/
├── README.md                    # this file
├── RELEASING.md                 # release + approval process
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
│   │   └── homelab/             # what Argo CD deploys
│   │       ├── kustomization.yaml  # namespace, image tag, ../../base
│   │       ├── namespace.yaml
│   │       ├── configmap.yaml   # cluster-specific settings (env vars)
│   │       └── ingress.yaml     # nginx, HTTP only (no cert-manager in the cluster)
│   ├── argocd/
│   │   ├── appproject.yaml      # AppProject `planthor` (applied once by an admin)
│   │   └── application.yaml     # Argo CD Application → deploy/k8s/overlays/homelab (revision pinned per release)
│   ├── bootstrap/               # one-time admin setup, NOT synced by Argo CD
│   │   ├── README.md
│   │   └── deployer-rbac.yaml
│   └── scripts/
│       └── create-secrets.sh    # ghcr-pull-secret, quartz-postgres, planthor-backend-secrets
```

Only `k8s/overlays/homelab` (and the `base` it includes) is synced by Argo CD;
`k8s/argocd`, `k8s/bootstrap` and `k8s/scripts` sit next to it but are applied
or run by hand / by CI.

Manifests are plain YAML; kustomize only stitches base + overlay and lets Argo CD
override the image tag (`argocd app set --kustomize-image`). A new environment
(e.g. staging) is a new folder under `k8s/overlays/`.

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
4. Add the GitHub secrets listed there to the `production` environment.
5. Set required reviewers and tag rules on `production`: see
   [`RELEASING.md`](RELEASING.md#one-time-github-setup).

## Configuration

Settings are passed to the app as environment variables (`Section__Key` form).

**Not secret.** These are in `k8s/overlays/homelab/configmap.yaml`; edit them and push to `main`:

| Key | Value |
|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Production` |
| `Authentication__Keycloak__Authority` | `https://auth.planthor.space/realms/planthor` |
| `Storage__Provider` | `S3` |
| `Storage__S3__ServiceUrl` | `http://minio.minio.svc.cluster.local:9000` (uploads, in-cluster) |
| `Storage__S3__PublicBaseUrl` | `http://s3.honle.fun` (URLs returned to clients) |
| `Storage__S3__BucketName` | `planthor-avatars` |
| `Strava__RedirectUri` | `https://backend-api.planthor.space/v1/strava/callback` |

**Secret.** These go in the `planthor-backend-secrets` Secret, which is never committed. It is
created by `k8s/scripts/create-secrets.sh` from GitHub secrets:

| Env var in pod | GitHub secret |
|---|---|
| `ConnectionStrings__PlanthorDbContext` | `MONGODB_CONNECTION_STRING` |
| `ConnectionStrings__Quartz` | built from `QUARTZ_DB_PASSWORD` → `Host=quartz-postgres;Database=quartz;Username=quartz;...` |
| `MediatR__LicenseKey` | `MEDIATR_LICENSE_KEY` |
| `Authentication__Keycloak__ClientSecret` | `KEYCLOAK_CLIENT_SECRET` |
| `Storage__S3__AccessKey` / `Storage__S3__SecretKey` | `MINIO_ACCESS_KEY` / `MINIO_SECRET_KEY` |
| `Strava__ClientId`, `Strava__ClientSecret`, `Strava__WebhookVerifyToken`, `Strava__StateEncryptionKey` | `STRAVA_CLIENT_ID`, `STRAVA_CLIENT_SECRET`, `STRAVA_WEBHOOK_VERIFY_TOKEN`, `STRAVA_STATE_ENCRYPTION_KEY` |

The image pull secret `ghcr-pull-secret` comes from `GHCR_PULL_USERNAME` /
`GHCR_PULL_TOKEN` (PAT with `read:packages`).

`QUARTZ_DB_PASSWORD` also fills the `quartz-postgres` Secret used by the
database itself. PostgreSQL only reads it when the volume is first initialised;
to rotate it later, run `ALTER USER quartz PASSWORD '...'` in the pod as well.

MongoDB and Keycloak are **not** deployed by these manifests. They must already
exist and be reachable from the cluster.

### Creating secrets locally

The Deploy workflow creates the secrets on every approved release deploy. To create them by hand
(first install, or before the GitHub secrets exist), put the values in
`deploy/k8s/scripts/.env`. It is git-ignored; keep it `chmod 600`. The keys are
the env var names from the script header, not the GitHub secret names:

```bash
NAMESPACE=planthor-backend
GHCR_USERNAME=...
GHCR_TOKEN=...                       # PAT with read:packages
QUARTZ_DB_PASSWORD=...               # letters/digits; must match the GitHub secret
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
`set -a` exports them so the script can see them. Keep the GitHub secrets in
sync with `.env`: the next Deploy run overwrites the cluster secrets with
the GitHub values.

## Quartz PostgreSQL

- Schema `k8s/base/postgres/quartz-schema.sql` is a byte-identical copy of
  `docker-compose/quartz/tables_postgres.sql` (kustomize cannot read files
  outside its folder). Update both when upgrading Quartz; Pre-deploy fails
  (`cmp`) if they differ.
- It runs only on an empty volume. For schema changes on an existing database,
  apply the migration manually:
  `kubectl -n planthor-backend exec -it quartz-postgres-0 -- psql -U quartz -d quartz`
- Data lives in PVC `data-quartz-postgres-0` (Longhorn). It survives syncs,
  pod restarts and deleting the Argo CD Application; delete the PVC to reset.
- Backup: `kubectl -n planthor-backend exec quartz-postgres-0 -- pg_dump -U quartz quartz > quartz.sql`

## Argo CD Application

`k8s/argocd/application.yaml` is the single definition of the app. Each Deploy run
upserts it (`argocd app create --upsert -f deploy/k8s/argocd/application.yaml`),
which resets revision/image to `main`/`latest`, then pins both to the release tag.
Sync is manual (driven by the Deploy workflow). To register it by hand:

```bash
kubectl apply -n argocd -f deploy/k8s/argocd/appproject.yaml
kubectl apply -n argocd -f deploy/k8s/argocd/application.yaml
```

The app lives in AppProject `planthor` (`k8s/argocd/appproject.yaml`): source
limited to this repo, destination limited to the `planthor-backend` namespace,
only `Namespace` allowed at cluster scope. An admin applies it once; `planthor-ci`
cannot manage projects.

Moving an existing app from `default` to `planthor` (admin, once, before the
change reaches `main`; CI cannot do it because it needs rights on both projects):

```bash
kubectl apply -n argocd -f deploy/k8s/argocd/appproject.yaml
argocd app set planthor-backend --project planthor   # resources are not touched
# then update planthor-ci RBAC to planthor/planthor-backend (bootstrap/README.md, step 2)
```

## CI/CD flow

```
PR to main ───────────► ci-build-test.yml     build + test
                     ∥ ci-docker-build.yml   docker build (no push)

push to main ─────────► cd-pre-deploy.yml
                          ├─ ci-build-test.yml (reused) ─┐
                          ├─ build-image.yml push:false ─┤ in parallel (warms layer cache)
                          │                              ▼ tests passed
                          ├─ build-image.yml push:true   ghcr.io/devops-self-training/planthor-backend:{sha,sha-<short>,main,latest}
                          └─ validate manifests (schema cmp + kustomize + kubeconform)
                        (nothing is deployed)

push tag vX.Y.Z ──────► cd-release.yml
                          ├─ verify: SemVer tag, commit is on main
                          ├─ test ∥ build image, only if GHCR has none for the commit
                          ├─ retag :<sha> → :vX.Y.Z (same digest; existing tags never move)
                          ├─ GitHub Release with generated notes
                          └─ cd-deploy.yml   [homelab-runner, environment: production]
                               ⏸ waits for a required reviewer to approve
                               create secrets, argocd app create --upsert
                               argocd app set --revision vX.Y.Z --kustomize-image planthor-backend:vX.Y.Z
                               argocd app sync --prune
                               argocd app wait --health
```

A release pins both the image and the manifests (Argo CD `targetRevision`) to the
tag, so what runs in the cluster is exactly the tagged commit.

Full release guide (versioning, cutting a release, approving, rollback, hotfix,
one-time GitHub setup, troubleshooting): [`RELEASING.md`](RELEASING.md).

Jobs that touch the cluster run on the ARC scale set `homelab-runner` inside
the cluster. They reach `argocd-server.argocd.svc.cluster.local` and the API
server over cluster DNS, so nothing has to be exposed publicly.

## Manual operations

```bash
# Render exactly what Argo CD applies
kubectl kustomize deploy/k8s/overlays/homelab

# Status
argocd app get planthor-backend
kubectl -n planthor-backend get pods,svc,ingress

# Logs
kubectl -n planthor-backend logs deploy/planthor-backend -f

# Roll out a specific release by hand (prefer the Deploy workflow)
argocd app set planthor-backend --revision <vX.Y.Z> --kustomize-image ghcr.io/devops-self-training/planthor-backend:<vX.Y.Z>
argocd app sync planthor-backend && argocd app wait planthor-backend --health

# Recreate secrets locally (see "Creating secrets locally")
( set -a; source deploy/k8s/scripts/.env; set +a; ./deploy/k8s/scripts/create-secrets.sh )
```

## Troubleshooting

| Symptom | Check |
|---|---|
| `ImagePullBackOff` | `ghcr-pull-secret` exists and the PAT has `read:packages` on `devops-self-training/planthor-backend` |
| `CreateContainerConfigError` | `planthor-backend-secrets` missing → re-run Deploy or the script |
| Pod crash: `ConnectionStrings:Quartz is required` | `planthor-backend-secrets` missing → re-run Deploy |
| API logs `password authentication failed for user "quartz"` | `QUARTZ_DB_PASSWORD` changed after first init → `ALTER USER` (see above) |
| `quartz-postgres-0` Pending | Longhorn PVC not bound: `kubectl -n planthor-backend describe pvc data-quartz-postgres-0` |
| Pod crash: `Storage:S3:... is not configured` | MinIO keys missing, or ConfigMap S3 values wrong |
| Avatar upload `AccessDenied` | MinIO user policy covers `planthor-avatars/*` |
| Avatar URL 403 in clients | `mc anonymous set download lab/planthor-avatars/avatars` |
| Pod rejected by admission | Pod Security `restricted`: keep `runAsNonRoot`, drop capabilities, seccomp |
| Argo CD `PermissionDenied` in workflow | `planthor-ci` RBAC in `argocd-rbac-cm`, token not expired |
