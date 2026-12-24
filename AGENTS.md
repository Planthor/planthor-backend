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
config table, and `deploy/k8s/overlays/production/config.env` (or
`deploy/k8s/scripts/create-secrets.sh` if it is secret).

## Deployment (do not break)

Target: Talos Kubernetes on Proxmox, deployed by Argo CD. All DevOps files live
under `deploy/`; see [`deploy/README.md`](deploy/README.md).

- `deploy/docker-compose/`: local dev infrastructure (Mongo, Quartz Postgres, Keycloak).
- `deploy/k8s/base/`: raw manifests with nothing cluster-specific (no namespace,
  hosts or env values). `deploy/k8s/overlays/production/` adds namespace,
  `config.env` (ConfigMap), Ingress and monitoring; Argo CD deploys the overlay. It is the
  only environment. Keep `namespace.yaml` in it, with its `Prune=false` annotation.
- `deploy/k8s/base/postgres/`: in-cluster Quartz PostgreSQL (StatefulSet,
  sync-wave -1). `quartz-schema.sql` must stay byte-identical to
  `deploy/docker-compose/quartz/tables_postgres.sql` (CI checks with `cmp`).
- `deploy/k8s/argocd/application.yaml`: the Argo CD Application (upserted by
  `cd-develop.yml` with the commit SHA filled in), **not** part of any kustomization.
- `deploy/k8s/bootstrap/`: one-time admin setup, **not** synced by Argo CD.
- Secrets are never in git; they are created by
  `deploy/k8s/scripts/create-secrets.sh`, run by hand (no workflow does it).
- Image: `ghcr.io/planthor/webapi`, tag = commit SHA.
- Pods run under Pod Security `restricted`: keep non-root, read-only root FS,
  dropped capabilities, seccomp `RuntimeDefault`.
- Health endpoint is `/v1/healthz` (port 8080).

Workflows (`.github/workflows/`):

| File | Trigger | Does |
|---|---|---|
| `ci-build-test.yml` | PR, push to `main`, manual, `workflow_call` | build + test, validate manifests; on PRs, jobs the PR cannot affect are skipped; `CI passed` is the check to require |
| `qac.yml` | PR, push to `main` / `develop` | coverage + SonarCloud, .NET projects only; skipped when no .NET code changed |
| `security-scan.yml` | PR, push to `main` / `develop` | gitleaks |
| `docker-build.yml` | PR, push to `main`, version tags | Docker build; pushes to Google Artifact Registry, Docker Hub and GHCR except on PRs; skipped on PRs that do not change the image |
| `cd-develop.yml` | push to `develop`, manual (rollback) | checks, push `ghcr.io/planthor/webapi:<sha>`, then Argo CD deploy pinned to that SHA; skipped when neither image nor manifests changed since the last successful push run |

The path rules for all of these live in `.github/scripts/detect-changes.sh`. Update it when a
folder is added that needs no tests or is not part of the image.

The deploy job of `cd-develop.yml` is skipped unless the repository variable
`ARGOCD_DEPLOY_ENABLED` is `true`. Until then production is deployed from
`devops-self-training/planthor-backend`. **Never turn it on while that repo still
deploys**: both would overwrite the same Argo CD app. See `deploy/README.md`,
"Switching production to this repo".

All jobs run on `ubuntu-latest`. The deploy only calls Argo CD (`argocd` CLI); it has no
Kubernetes credentials.

## Agent etiquette

- Keep changes scoped to the request; no drive-by refactors.
- Add or update tests with behavior changes; run the affected test project.
- Do not commit, push, or apply anything to the cluster unless asked.
- Do not edit `deploy/k8s/bootstrap/` or Argo CD / cluster settings without
  explicit approval: they affect the shared homelab cluster.
- Commit messages: Conventional Commits (`feat:`, `fix:`, `chore:`, ...).
- Never mention Claude or any AI tool in commit messages, including
  `Co-Authored-By` trailers. Same for pull request titles and descriptions.
