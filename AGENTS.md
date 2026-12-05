# AGENTS.md

Guidance for AI coding agents (Claude Code, Codex, Copilot, ...) working in
`planthor-backend`. Humans should start with [README.md](README.md).

## Project

Planthor Web API: fitness planning + activity sync (Strava, Facebook).
.NET 10 / C# 14, ASP.NET Core, Clean Architecture + DDD, CQRS via MediatR.

| Layer | Path | May depend on |
|---|---|---|
| Domain | `src/Domain` | nothing |
| Application | `src/Application` | Domain |
| Infrastructure | `src/Infrastructure` | Application, Domain |
| Adapters | `src/Adapters` | Application, Domain |
| Api | `src/Api` | all (composition root: `Program.cs`) |

Dependencies point inward. Never reference Infrastructure/Adapters/Api from
Domain or Application. Define interfaces in Application (e.g.
`Application/Shared/IAvatarStorageService.cs`) and implement them outward.

Runtime dependencies: MongoDB (data), PostgreSQL (Quartz job store, required at
startup), Keycloak (JWT auth), object storage (`Storage:Provider` =
`Google` | `Azure` | `S3`).

## Detailed rules (read before writing code)

Project skills live in `.agents/skills/<name>/SKILL.md` (the only location; do
not create tool-specific copies such as `.claude/`). Before starting a task,
**read the matching skill file(s) with your file-read tool and follow them**:

| When the task involves | Read |
|---|---|
| Any C# code | `.agents/skills/dotnet/SKILL.md` |
| New types, layers, aggregates, dependencies between projects | `.agents/skills/dotnet-architecture/SKILL.md` |
| Writing or changing tests | `.agents/skills/dotnet-test/SKILL.md` |

When adding a new skill, create `.agents/skills/<name>/SKILL.md` and add a row here.

Highlights:
- Use `ToUpperInvariant()`, never `ToLowerInvariant()` (Sonar S4040).
- xUnit only, AAA pattern with blank lines between phases, NSubstitute for mocks.
- Prefer API tests (`tests/ApiTests`, Testcontainers) for Application,
  Infrastructure and Adapters; keep unit tests for pure Domain logic.
- Public types/members in `src/` need XML doc comments (`GenerateDocumentationFile`).
- Logging via `[LoggerMessage]` source-generated partial methods.
- Package versions live only in `Directory.Packages.props` (central package
  management); `.csproj` files use `<PackageReference Include="X" />` without a version.
- `.cs` files: 4-space indent, LF, max line 100 (see `.editorconfig`).

## Commands

```bash
dotnet restore
dotnet build -c Release
dotnet test -c Release                                  # needs Docker (Testcontainers)
dotnet test tests/UnitTests/Infrastructure.Tests        # single project, no Docker

docker compose -f deploy/docker-compose/compose.yaml up -d   # local Mongo, Postgres, Keycloak
dotnet run --project src/Api                             # https://localhost:7259, http://localhost:5008
```

Local config: copy `.env.example` or use `dotnet user-secrets`. Never commit
real secrets. Gitleaks config is in `.gitleaks.toml`.

Configuration keys use `Section:Key` in JSON and `Section__Key` as env vars.
When adding a setting, update `appsettings.json`, `.env.example`, the README
config table, and `deploy/k8s/overlays/homelab/configmap.yaml` (or
`deploy/k8s/scripts/create-secrets.sh` +
the workflow env if it is secret).

## Deployment (do not break)

Target: Talos Kubernetes on Proxmox, deployed by Argo CD. All DevOps files live
under `deploy/`; see [`deploy/README.md`](deploy/README.md).

- `deploy/docker-compose/`: local dev infrastructure (Mongo, Quartz Postgres, Keycloak).
- `deploy/k8s/base/`: raw manifests with nothing cluster-specific (no namespace,
  hosts or env values). `deploy/k8s/overlays/homelab/` adds namespace, ConfigMap,
  Ingress and the image tag; Argo CD deploys the overlay.
- `deploy/k8s/base/postgres/`: in-cluster Quartz PostgreSQL (StatefulSet,
  sync-wave -1). `quartz-schema.sql` must stay byte-identical to
  `deploy/docker-compose/quartz/tables_postgres.sql` (CI checks with `cmp`).
- `deploy/k8s/argocd/application.yaml`: the Argo CD Application (applied by
  Pre-deploy with `argocd app create --upsert -f`), **not** part of any kustomization.
- `deploy/k8s/bootstrap/`: one-time admin setup, **not** synced by Argo CD.
- Secrets are never in git; they are created by
  `deploy/k8s/scripts/create-secrets.sh`.
- Image: private `ghcr.io/devops-self-training/planthor-backend`, pulled via `ghcr-pull-secret`.
- Pods run under Pod Security `restricted`: keep non-root, read-only root FS,
  dropped capabilities, seccomp `RuntimeDefault`.
- Health endpoint is `/v1/healthz` (port 8080).

Workflows (`.github/workflows/`):

| File | Trigger | Does |
|---|---|---|
| `ci-build-test.yml` | PR, manual, `workflow_call` | build + test only |
| `ci-docker-build.yml` | PR | Docker build via `build-image.yml`, no push |
| `build-image.yml` | `workflow_call` only | Docker build, `push: false` (cache warm-up) or `push: true` |
| `cd-pre-deploy.yml` | push to `main` | test ∥ image cache warm-up, validate manifests, push image (`<sha>`, `latest`) after tests; no cluster access |
| `cd-release.yml` | push tag `vX.Y.Z` (on `main`) | verify tag, retag image `<sha>` → `vX.Y.Z`, GitHub Release, call Deploy |
| `cd-deploy.yml` | called by Release / manual (rollback) | **`production` approval** → secrets, upsert app, pin revision + image to tag → sync → wait healthy |

Production deploys only happen from release tags and wait for a required reviewer
on the `production` GitHub environment. Never move or delete a pushed release tag.
Release process: [`deploy/RELEASING.md`](deploy/RELEASING.md).

Cluster jobs run on the self-hosted ARC runner `homelab-runner`; image
build/test jobs run on `ubuntu-latest` (ARC runners have no Docker daemon).

## Agent etiquette

- Keep changes scoped to the request; no drive-by refactors.
- Add or update tests with behavior changes; run the affected test project.
- Do not commit, push, or apply anything to the cluster unless asked.
- Do not edit `deploy/k8s/bootstrap/` or Argo CD / cluster settings without
  explicit approval: they affect the shared homelab cluster.
- Commit messages: Conventional Commits (`feat:`, `fix:`, `chore:`, ...).
