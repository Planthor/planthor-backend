# Kubernetes deployment

Raw manifests for running the Planthor Web API on the homelab Kubernetes
cluster (Talos on Proxmox), deployed by Argo CD from this folder.

| | |
|---|---|
| Namespace | `planthor-backend` (Pod Security: `restricted`) |
| Image | `ghcr.io/devops-self-training/planthor-backend` (private, pulled with `ghcr-pull-secret`) |
| Ingress | `planthor-api.honle.fun` → ingress-nginx (MetalLB `192.168.1.250`) |
| Argo CD app | `planthor-backend` (project `default`, path `k8s`, revision `main`) |
| Avatar storage | In-cluster MinIO, bucket `planthor-avatars` |
| Quartz job store | In-cluster PostgreSQL 16 `quartz-postgres` (StatefulSet, Longhorn 5Gi) |

## Layout

```
k8s/
├── kustomization.yaml      # resource list + image tag (overridden by Argo CD on deploy)
├── namespace.yaml
├── serviceaccount.yaml     # app SA, references ghcr-pull-secret
├── configmap.yaml          # non-secret settings (env vars)
├── deployment.yaml         # 2 replicas, probes on /v1/healthz, non-root, read-only FS
├── service.yaml            # ClusterIP :80 → :8080
├── ingress.yaml            # nginx, HTTP only (no cert-manager in the cluster)
├── pdb.yaml                # minAvailable: 1
├── postgres/               # Quartz PostgreSQL, sync-wave -1 (ready before the API)
│   ├── statefulset.yaml    # postgres:16-alpine, uid 70, Longhorn PVC
│   ├── service.yaml        # quartz-postgres:5432
│   ├── networkpolicy.yaml  # only API pods may connect
│   └── quartz-schema.sql   # → ConfigMap quartz-postgres-initdb (runs on empty volume)
├── argocd/
│   └── application.yaml    # Argo CD Application, NOT in kustomization.yaml
├── bootstrap/              # one-time admin setup, NOT synced by Argo CD
│   ├── README.md
│   └── deployer-rbac.yaml
└── scripts/
    └── create-secrets.sh   # ghcr-pull-secret, quartz-postgres, planthor-backend-secrets
```

`kustomization.yaml` exists only so Argo CD can override the image tag
(`argocd app set --kustomize-image`). The manifests themselves are plain YAML.

## First-time setup

Follow [`bootstrap/README.md`](bootstrap/README.md). In short:

1. `kubectl apply -f k8s/bootstrap/deployer-rbac.yaml`: creates the namespace and a
   `planthor-deployer` ServiceAccount that can only manage the two app secrets.
2. Create the Argo CD CI account `planthor-ci` and generate its API token.
3. Create the MinIO bucket, public-read on `avatars/`, and a scoped MinIO user.
4. Add the GitHub secrets listed there to the `production` environment.

## Configuration

Settings are passed to the app as environment variables (`Section__Key` form).

**Not secret.** These are in `configmap.yaml`; edit them and push to `main`:

| Key | Value |
|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Production` |
| `Authentication__Keycloak__Authority` | `https://auth.planthor.space/realms/planthor` |
| `Storage__Provider` | `S3` |
| `Storage__S3__ServiceUrl` | `http://minio.minio.svc.cluster.local:9000` (uploads, in-cluster) |
| `Storage__S3__PublicBaseUrl` | `http://s3.honle.fun` (URLs returned to clients) |
| `Storage__S3__BucketName` | `planthor-avatars` |
| `Strava__RedirectUri` | `https://planthor-api.honle.fun/v1/strava/callback` |

**Secret.** These go in the `planthor-backend-secrets` Secret, which is never committed. It is
created by `scripts/create-secrets.sh` from GitHub secrets:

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

## Quartz PostgreSQL

- Schema `postgres/quartz-schema.sql` is a copy of
  `infrastructure/quartz/tables_postgres.sql` (kustomize cannot read files
  outside `k8s/`). Keep both in sync when upgrading Quartz.
- It runs only on an empty volume. For schema changes on an existing database,
  apply the migration manually:
  `kubectl -n planthor-backend exec -it quartz-postgres-0 -- psql -U quartz -d quartz`
- Data lives in PVC `data-quartz-postgres-0` (Longhorn). It survives syncs,
  pod restarts and deleting the Argo CD Application; delete the PVC to reset.
- Backup: `kubectl -n planthor-backend exec quartz-postgres-0 -- pg_dump -U quartz quartz > quartz.sql`

## Argo CD Application

`argocd/application.yaml` is the single definition of the app. Pre-deploy runs
`argocd app create --upsert -f k8s/argocd/application.yaml` on every push to
`main`, which resets the image to `latest`; Deploy then pins the commit SHA.
Sync is manual (driven by the Deploy workflow). To register it by hand:

```bash
kubectl apply -n argocd -f k8s/argocd/application.yaml
```

## CI/CD flow

```
PR / feature branch ──► build-test.yml        build + test only

push to main ─────────► pre-deploy.yml
                          ├─ build-test.yml (reused)
                          ├─ validate manifests (kustomize + kubeconform)
                          ├─ build & push ghcr.io/devops-self-training/planthor-backend:{sha,sha-<short>,main,latest}
                          └─ [homelab-runner] create secrets, argocd app create --upsert
                                   │ success
                                   ▼
                        deploy.yml   [homelab-runner]
                          argocd app set --kustomize-image planthor-backend:<sha>
                          argocd app sync --prune
                          argocd app wait --health
```

Jobs that touch the cluster run on the ARC scale set `homelab-runner` inside
the cluster. They reach `argocd-server.argocd.svc.cluster.local` and the API
server over cluster DNS, so nothing has to be exposed publicly.

Manual deploy or rollback: run the **Deploy** workflow with `image_tag` set to
a commit SHA (or `latest`, which also restarts the Deployment).

## Manual operations

```bash
# Render exactly what Argo CD applies
kubectl kustomize k8s

# Status
argocd app get planthor-backend
kubectl -n planthor-backend get pods,svc,ingress

# Logs
kubectl -n planthor-backend logs deploy/planthor-backend -f

# Roll out a specific image by hand
argocd app set planthor-backend --kustomize-image ghcr.io/devops-self-training/planthor-backend:<sha>
argocd app sync planthor-backend && argocd app wait planthor-backend --health

# Recreate secrets locally (needs the env vars listed in the script header)
NAMESPACE=planthor-backend ./k8s/scripts/create-secrets.sh
```

## Troubleshooting

| Symptom | Check |
|---|---|
| `ImagePullBackOff` | `ghcr-pull-secret` exists and the PAT has `read:packages` on `devops-self-training/planthor-backend` |
| `CreateContainerConfigError` | `planthor-backend-secrets` missing → re-run Pre-deploy or the script |
| Pod crash: `ConnectionStrings:Quartz is required` | `planthor-backend-secrets` missing → re-run Pre-deploy |
| API logs `password authentication failed for user "quartz"` | `QUARTZ_DB_PASSWORD` changed after first init → `ALTER USER` (see above) |
| `quartz-postgres-0` Pending | Longhorn PVC not bound: `kubectl -n planthor-backend describe pvc data-quartz-postgres-0` |
| Pod crash: `Storage:S3:... is not configured` | MinIO keys missing, or ConfigMap S3 values wrong |
| Avatar upload `AccessDenied` | MinIO user policy covers `planthor-avatars/*` |
| Avatar URL 403 in clients | `mc anonymous set download lab/planthor-avatars/avatars` |
| Pod rejected by admission | Pod Security `restricted`: keep `runAsNonRoot`, drop capabilities, seccomp |
| Argo CD `PermissionDenied` in workflow | `planthor-ci` RBAC in `argocd-rbac-cm`, token not expired |
