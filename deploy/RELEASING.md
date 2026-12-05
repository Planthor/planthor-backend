# Releasing

How a change gets from `main` to production. Production is only deployed from a
release tag (`vX.Y.Z`), and every deploy waits for a reviewer to approve it on the
`production` GitHub environment.

- [Overview](#overview)
- [Versioning](#versioning)
- [Cutting a release](#cutting-a-release)
- [Approving a deploy](#approving-a-deploy)
- [Rollback](#rollback)
- [Hotfix](#hotfix)
- [What a release produces](#what-a-release-produces)
- [One-time GitHub setup](#one-time-github-setup)
- [Workflow reference](#workflow-reference)
- [Troubleshooting](#troubleshooting)

## Overview

```
merge PR to main ──► Pre-deploy (cd-pre-deploy.yml)
                       test, validate manifests, push image :<sha>
                       nothing is deployed

push tag v1.4.0 ───► Release (cd-release.yml)
                       1. verify     tag is SemVer, commit is on main
                       2. build      only if GHCR has no :<sha> image for the commit
                       3. tag image  :<sha> → :v1.4.0 (same digest, no rebuild)
                       4. release    GitHub Release with generated notes
                       5. deploy ──► Deploy (cd-deploy.yml), environment `production`
                                       ⏸ waits for approval
                                       refresh secrets, upsert Argo CD app
                                       pin revision + image to v1.4.0
                                       sync, wait until healthy
```

A release pins **both** the container image and the Kubernetes manifests to the
tag: Argo CD `targetRevision` is set to `v1.4.0` and the image to
`ghcr.io/devops-self-training/planthor-backend:v1.4.0`. What runs in the cluster
is exactly the tagged commit. Changes merged to `main` after the tag (code or
`deploy/` manifests) reach production only with the next release.

## Versioning

Tags follow [Semantic Versioning](https://semver.org) with a `v` prefix:

| Tag | Meaning | GitHub Release |
|---|---|---|
| `v1.4.0` | normal release | latest release |
| `v1.4.0-rc.1`, `v2.0.0-beta.2` | pre-release (suffix after `-`) | marked *pre-release* |

Bump rules:

- **MAJOR**: breaking API change (removed/renamed endpoints, incompatible payloads).
- **MINOR**: new backward-compatible feature.
- **PATCH**: bug fix, config or manifest change only.

Pre-releases deploy to the same `production` environment; there is no staging
environment yet.

Rules enforced by the Release workflow:

- The tag must match `vMAJOR.MINOR.PATCH[-pre]` (no leading zeros).
- The tagged commit must be on `main`.
- A version image tag that already exists is never moved to another digest.

## Cutting a release

1. Make sure the commit you want to ship is merged to `main` and its
   **Pre-deploy** run is green.
2. Pick the next version (see [Versioning](#versioning)) and check it is unused:

   ```bash
   git fetch --tags
   git tag --list 'v*' --sort=-v:refname | head
   ```

3. Create and push an annotated tag on `main`:

   ```bash
   git switch main && git pull
   git tag -a v1.4.0 -m "v1.4.0"
   git push origin v1.4.0
   ```

   Alternative: in GitHub, **Releases > Draft a new release**, create the new tag
   `v1.4.0` targeting `main`, and publish it. Publishing pushes the tag, which
   starts the same workflow; the workflow keeps your release notes and does not
   create a second release.

4. Open **Actions > Release** and follow the run. When it reaches the **Deploy**
   job it pauses for approval (next section).

To release an older commit of `main` (not the tip), tag that commit:
`git tag -a v1.4.1 <sha> -m "v1.4.1"`.

## Approving a deploy

When the Deploy job starts, the run shows **Review deployments**. Required
reviewers also get a GitHub notification.

1. Open the run, click **Review deployments**.
2. Check the version, the GitHub Release notes and the diff since the previous tag:
   `https://github.com/devops-self-training/planthor-backend/compare/v1.3.2...v1.4.0`.
3. Select `production`, optionally leave a comment, then **Approve and deploy**
   (or **Reject**).

A rejected or never-approved deploy changes nothing in the cluster. The tag,
image and GitHub Release stay; to ship it later, re-run the Deploy workflow
manually with that version.

Pending approvals expire after 30 days (GitHub limit).

## Rollback

Run **Actions > Deploy > Run workflow**, keep **Use workflow from** on `main`, and
set `version` to an earlier release, e.g. `v1.3.2`. It needs approval like any
deploy.

CLI equivalent:

```bash
gh workflow run cd-deploy.yml --ref main -f version=v1.3.2
```

This redeploys the old image **and** the old manifests, and recreates secrets
from the current `production` environment values.

Things a rollback does not undo:

- **MongoDB data** written by the newer version. Code must tolerate data written
  by the next version, or you need a data fix.
- **Secrets** rotated in GitHub since the old release; the current values are used.
- **Quartz PostgreSQL schema** (only changes if `quartz-schema.sql` changed).

Do not delete or move the bad tag. Fix forward with a new patch version.

## Hotfix

Releases are cut from `main`, so a hotfix is a normal PR:

1. Branch from `main`, fix, open a PR, merge.
2. Tag the merge commit with the next patch version (`v1.4.1`).
3. Approve the deploy.

If `main` already holds unreleased changes you do not want to ship, either revert
them on `main` first, or tag the latest safe `main` commit after merging only the
fix on top of it. Tags on commits that are not on `main` are rejected.

## What a release produces

| Artifact | Where |
|---|---|
| Git tag `vX.Y.Z` | repository tags |
| Image `ghcr.io/devops-self-training/planthor-backend:vX.Y.Z` | GHCR, same digest as `:<commit-sha>` |
| GitHub Release with generated notes | **Releases** page |
| Deployment record | **Environments > production** (who approved, when, which run) |
| Argo CD app at `targetRevision: vX.Y.Z` | `argocd app get planthor-backend` |

Image tags overview:

| Tag | Pushed by | Mutable | Deployed |
|---|---|---|---|
| `<commit-sha>`, `sha-<short>` | Pre-deploy (or Release if missing) | no | no |
| `main`, `latest` | Pre-deploy | yes | no |
| `vX.Y.Z` | Release | no | yes |

## One-time GitHub setup

Done once by a repository admin. Without step 1 the Deploy job runs **without**
waiting for approval.

1. **Settings > Environments > production**
   - **Required reviewers**: add the people (or team) allowed to approve production
     deploys. Enable **Prevent self-review** if the person who pushes the tag must
     not approve their own release.
   - **Deployment branches and tags**: choose *Selected branches and tags* and add
     a **tag** rule `v*` (Release runs) and a **branch** rule `main` (manual
     rollbacks started from `main`). Other branches cannot use the environment or
     its secrets.
   - Secrets and variables stay as listed in
     [`k8s/bootstrap/README.md`](k8s/bootstrap/README.md#4-github-configuration-repo--settings--environments--production).
2. **Settings > Rules > Rulesets > New tag ruleset**
   - Target: tags matching `v*`.
   - Restrict creations to maintainers (bypass list), and enable **Restrict
     updates** and **Restrict deletions** so release tags are immutable.
3. (Optional) **Settings > Packages**: nothing to do; the workflow `GITHUB_TOKEN`
   already pushes and retags the GHCR image.

## Workflow reference

| File | Trigger | Runner | Cluster access |
|---|---|---|---|
| `ci-build-test.yml` | PR, manual, `workflow_call` | `ubuntu-latest` | no |
| `ci-docker-build.yml` | PR | `ubuntu-latest` | no |
| `build-image.yml` | `workflow_call` (Pre-deploy, Release, PR check) | `ubuntu-latest` | no |
| `cd-pre-deploy.yml` | push to `main`, manual | `ubuntu-latest` | no |
| `cd-release.yml` | push tag `v*.*.*` | `ubuntu-latest` | no (calls Deploy) |
| `cd-deploy.yml` | called by Release, manual (`version` input) | `homelab-runner` | yes, after approval |

`cd-deploy.yml` steps, in order:

1. Validate `version` format, check out `refs/tags/<version>`.
2. Check `ghcr.io/devops-self-training/planthor-backend:<version>` exists.
3. Run `deploy/k8s/scripts/create-secrets.sh` from the tag.
4. `argocd app create --upsert -f deploy/k8s/argocd/application.yaml`
   (sync is manual, so the upsert defaults are never rolled out).
5. `argocd app set planthor-backend --revision <version> --kustomize-image ...:<version>`
6. `argocd app sync --prune`, then `argocd app wait --sync --health`.

Only one deploy runs at a time (`concurrency: deploy-production`); later ones queue.

Image builds (`build-image.yml`) run twice per commit: once with `push: false` in
parallel with the tests to fill the GitHub Actions layer cache, then with
`push: true` after the tests pass, where every layer is a cache hit. So the build
no longer waits for the tests, and an image is never pushed for a commit whose
tests failed (Release treats an existing `:<sha>` image as "tested").

## Troubleshooting

| Symptom | Cause / fix |
|---|---|
| Release fails: `is not SemVer` | Tag format wrong. Nothing was released, so delete it (`git push origin :refs/tags/<tag>`, needs ruleset bypass) and tag correctly. |
| Release fails: `which is not on main` | Tagged a feature-branch commit. Merge first, then tag the `main` commit. |
| Release fails: `already exists with another digest` | Version reused for a different commit. Pick the next version. |
| Release workflow did not start | Tag does not match `v[0-9]+.[0-9]+.[0-9]+` or `v[0-9]+.[0-9]+.[0-9]+-*` (e.g. `1.4.0` without `v`). |
| Deploy never asks for approval | Required reviewers not set on `production` ([setup](#one-time-github-setup)). |
| Deploy fails: `Branch "..." is not allowed to deploy to production` | Manual Deploy started from a branch other than `main`. Pick `main` in **Use workflow from**. |
| Deploy fails: `not found in GHCR` | Rolling back to a version released before this process existed, or the Release run failed before tagging the image. Re-run the Release run, or cut a new version. |
| Deploy fails on checkout | The `version` tag does not exist in the repository. |
| `argocd app set` `PermissionDenied` | `planthor-ci` RBAC must allow `update` on `planthor/planthor-backend`. |
| Sync times out / `ImagePullBackOff` | See [deploy/README.md troubleshooting](README.md#troubleshooting). |
