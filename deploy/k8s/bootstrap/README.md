# Bootstrap (one-time, cluster admin)

Target: Talos Kubernetes cluster on Proxmox, Argo CD in `argocd`, ARC runner
scale set `homelab-runner` in `arc-runners`.

## 1. Namespace + deployer ServiceAccount

```bash
kubectl apply -f deploy/k8s/bootstrap/deployer-rbac.yaml

# GitHub secrets for the Pre-deploy workflow
kubectl -n planthor-backend get secret planthor-deployer-token -o jsonpath='{.data.token}' | base64 -d   # -> KUBE_TOKEN
kubectl -n planthor-backend get secret planthor-deployer-token -o jsonpath='{.data.ca\.crt}'             # -> KUBE_CA (keep base64)
```

## 2. Argo CD CI account (`planthor-ci`)

```bash
# AppProject the app belongs to (planthor-ci cannot create projects)
kubectl apply -n argocd -f deploy/k8s/argocd/appproject.yaml

kubectl -n argocd patch cm argocd-cm --type merge \
  -p '{"data":{"accounts.planthor-ci":"apiKey"}}'

# Append to the existing policy.csv (keep the current lines!)
kubectl -n argocd edit cm argocd-rbac-cm
#   p, role:planthor-ci, applications, *, planthor/planthor-backend, allow
#   p, role:planthor-ci, projects, get, planthor, allow
#   g, planthor-ci, role:planthor-ci

argocd account generate-token --account planthor-ci   # -> ARGOCD_AUTH_TOKEN
```

If Argo CD itself is managed from the `proxmox-lab` repo, put these changes
there instead of patching the cluster directly.

## 3. MinIO bucket + scoped user for avatars

```bash
mc alias set lab https://s3.honle.fun <root-user> <root-password>   # or port-forward svc/minio 9000
mc mb --ignore-existing lab/planthor-avatars
mc anonymous set download lab/planthor-avatars/avatars   # avatar URLs are public-read

cat > /tmp/planthor-avatars.json <<'JSON'
{"Version":"2012-10-17","Statement":[{"Effect":"Allow",
  "Action":["s3:GetObject","s3:PutObject","s3:DeleteObject"],
  "Resource":["arn:aws:s3:::planthor-avatars/*"]}]}
JSON
mc admin policy create lab planthor-avatars-rw /tmp/planthor-avatars.json
mc admin user add lab planthor-backend '<generated-secret>'          # -> MINIO_ACCESS_KEY / MINIO_SECRET_KEY
mc admin policy attach lab planthor-avatars-rw --user planthor-backend
```

## 4. GitHub configuration (repo → Settings → Environments → `production`)

| Name | Kind | Value |
|---|---|---|
| `KUBE_TOKEN`, `KUBE_CA` | secret | from step 1 |
| `ARGOCD_AUTH_TOKEN` | secret | from step 2 |
| `GHCR_PULL_USERNAME`, `GHCR_PULL_TOKEN` | secret | PAT with `read:packages` (cluster pulls `ghcr.io/devops-self-training/planthor-backend`; push uses the workflow `GITHUB_TOKEN`) |
| `MINIO_ACCESS_KEY`, `MINIO_SECRET_KEY` | secret | from step 3 |
| `QUARTZ_DB_PASSWORD` (letters/digits), `MONGODB_CONNECTION_STRING`, `MEDIATR_LICENSE_KEY`, `KEYCLOAK_CLIENT_SECRET`, `STRAVA_*` | secret | app config |
| `ARGOCD_SERVER` | variable (optional) | default `argocd-server.argocd.svc.cluster.local` |
