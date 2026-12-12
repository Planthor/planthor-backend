# Planthor Backend

[![Code Smells](https://sonarcloud.io/api/project_badges/measure?project=Planthor_PlanthorWebApi&metric=code_smells)](https://sonarcloud.io/summary/new_code?id=Planthor_PlanthorWebApi)
[![Security Rating](https://sonarcloud.io/api/project_badges/measure?project=Planthor_PlanthorWebApi&metric=security_rating)](https://sonarcloud.io/summary/new_code?id=Planthor_PlanthorWebApi)
[![Bugs](https://sonarcloud.io/api/project_badges/measure?project=Planthor_PlanthorWebApi&metric=bugs)](https://sonarcloud.io/summary/new_code?id=Planthor_PlanthorWebApi)
[![Vulnerabilities](https://sonarcloud.io/api/project_badges/measure?project=Planthor_PlanthorWebApi&metric=vulnerabilities)](https://sonarcloud.io/summary/new_code?id=Planthor_PlanthorWebApi)
[![Coverage](https://sonarcloud.io/api/project_badges/measure?project=Planthor_PlanthorWebApi&metric=coverage)](https://sonarcloud.io/summary/new_code?id=Planthor_PlanthorWebApi)
[![Quality Gate Status](https://sonarcloud.io/api/project_badges/measure?project=Planthor_PlanthorWebApi&metric=alert_status)](https://sonarcloud.io/summary/new_code?id=Planthor_PlanthorWebApi)

> Product requirements, system architecture, roadmaps, and ADRs are maintained in
> the canonical [Planthor Wiki](https://github.com/Planthor/planthor-documentation/wiki).
> This README is authoritative for backend setup and implementation workflows.

## 📋 Table of Contents

- [About Planthor](#about-planthor)
- [Architecture](#architecture)
- [Requirements](#requirements)
- [Getting Started](#getting-started)
  - [Windows](#windows)
  - [macOS & Linux](#macos--linux)
- [Running the Application](#running-the-application)
- [API Documentation](#api-documentation)
- [Running Tests](#running-tests)
- [External Integrations](#external-integrations)
- [Deployment](#deployment)
- [DevOps & CI/CD](#devops--cicd)
- [Contributing](#contributing)
- [Troubleshooting](#troubleshooting)
- [Resources](#resources)

---

## About Planthor

**Planthor** is a fitness planning and activity tracking backend API that enables users to create personalized training plans integrated with external fitness platforms. Users can synchronize their activities from popular fitness services like Strava and manage comprehensive training regimens.

### Key Features

- **User & Member Management** — Create and manage user profiles with role-based access
- **Training Plans** — Design personalized and sport-specific training plans
- **Activity Synchronization** — Sync activities from Strava and other fitness platforms
- **Social Integration** — Connect Facebook profiles and other social networks
- **Real-time Webhooks** — Receive real-time notifications from external services (e.g., Strava activity events)
- **JWT Authentication** — Secure API access with token-based authentication via Keycloak

For accepted features and requirements, see [Planthor Wiki — Features](https://github.com/Planthor/planthor-documentation/wiki/Features) and [Use cases](https://github.com/Planthor/planthor-documentation/wiki/Use-Case).

---

## Architecture

Planthor follows a **Clean Architecture** pattern with clear separation of concerns across five layers:

### Architecture Layers

| Layer | Responsibility | Location |
| ------- | --- | --- |
| **API** | HTTP controllers, request/response handling, JWT authentication | `src/Api/Controllers/` |
| **Application** | Business logic using CQRS pattern (Commands/Queries via MediatR) | `src/Application/` |
| **Domain** | Core entities, domain events, value objects, business rules | `src/Domain/` |
| **Infrastructure** | MongoDB repositories, Quartz PostgreSQL persistence, external service clients | `src/Infrastructure/` |
| **Adapters** | Third-party integrations (Strava, Facebook, activity sync) | `src/Adapters/` |

### Technology Stack

| Component | Technology |
| --- | --- |
| **Framework** | .NET 10 with ASP.NET Core |
| **Database** | MongoDB 8.2 with ReplicaSet |
| **Authentication** | Keycloak 26.5 + JWT |
| **Identity DB** | PostgreSQL 16 |
| **Background Jobs** | Quartz.NET with a dedicated PostgreSQL 16 persistent store |
| **Patterns** | CQRS (MediatR), Clean Architecture, Domain-Driven Design |
| **Logging** | Serilog (structured logging) |
| **API Documentation** | OpenAPI 3.0 + Scalar UI |
| **Validation** | FluentValidation |

### Project Structure

```
src/
├── Api/                    # REST API controllers (v1 endpoints)
├── Application/            # CQRS commands, queries, DTOs
├── Domain/                 # Core domain entities & business logic
├── Infrastructure/         # MongoDB repositories, Quartz persistence, services
└── Adapters/               # External integrations (Strava, Facebook)

tests/
├── UnitTests/              # Domain & Application layer tests
└── ApiTests/               # API tests with MongoDB and PostgreSQL Testcontainers

deploy/                     # all DevOps files — see deploy/README.md
├── README.md               # deployment overview, CI/CD flow, operations
├── RELEASING.md            # release + approval process
├── docker-compose/         # local infra: compose.yaml, keycloak/realms, quartz schema
└── k8s/
    ├── base/               # raw Kubernetes manifests (+ Quartz PostgreSQL)
    ├── overlays/homelab/   # what Argo CD deploys (ConfigMap, Ingress, ServiceMonitor, dashboard)
    ├── argocd/             # Argo CD AppProject + Application
    ├── bootstrap/          # one-time cluster admin setup
    ├── scripts/            # create-secrets.sh
    └── tools/grafana/      # Grafana dashboard generator

.github/workflows/          # CI/CD pipelines — see DevOps & CI/CD below
```

---

## Requirements

### Prerequisites

- **.NET 10 SDK** or higher ([download](https://dotnet.microsoft.com/download))
- **Docker & Docker Compose** ([install](https://docs.docker.com/get-docker/))
- **Git**
- **Terminal/Command Prompt** (PowerShell on Windows, bash on macOS/Linux)

### Optional

- **MongoDB Compass** — GUI for MongoDB administration
- **pgAdmin Web UI** — Included in Docker Compose (port 5050)

---

## Getting Started

### Clone the Repository

```bash
git clone https://github.com/Planthor/planthor-backend.git
cd planthor-backend
```

#### Step 1: Start Infrastructure Services

Open **PowerShell** or **Bash** and navigate to the project directory:

```powershell
az login
./start-infra.sh
```

This starts:

- **MongoDB** (port 27017)
- **Keycloak** (port 8180) — authentication server
- **PostgreSQL** (port 5432) — Keycloak database
- **Quartz PostgreSQL** (port 5433) — persistent background jobs and triggers
- **pgAdmin** (port 5050) — PostgreSQL UI

#### Step 2: Set Dotnet Secret to replace appsetting.json value

In PowerShell, set the connection string environment variable:

```powershell
dotnet user-secrets init
dotnet user-secrets set "Storage:Azure:ConnectionString" "[INPUT Azure Primary Url]"
dotnet user-secrets set "MediatR:LicenseKey" "[INPUT License Key for MediatR]"
```

Please do not push User Secret in .csproj

Quartz requires `ConnectionStrings:Quartz` in every environment. The checked-in
[Development settings](src/Api/appsettings.Development.json) include the connection
for the default Compose service at `localhost:5433`. If you override Compose's
`QUARTZ_DB_*` values, also update the API connection string. Missing, empty, or
whitespace values cause startup to fail; there is no in-memory fallback.
See the [Quartz PostgreSQL setup guide](deploy/docker-compose/README.md#quartz-postgresql).

#### Step 3: Build & Run the Application

```powershell
dotnet build
dotnet run --project src/Api/Api.csproj
```

The API will start at `https://localhost:5001`.

#### Step 4: Access the API

- **Scalar UI (API Docs):** `https://localhost:5001/scalar/v1` *(development only)*
- **OpenAPI JSON:** `https://localhost:5001/openapi/v1.json`

## Running the Application

### Development Mode with Hot-Reload

For rapid development iterations with automatic reloading on file changes:

#### Windows (PowerShell)

```powershell
$env:ConnectionStrings__PlanthorDbContext = "mongodb://admin:Planthor_123@localhost:27017/"
$env:ConnectionStrings__Quartz = "Host=localhost;Port=5433;Database=quartz;Username=quartz;Password=Planthor_Quartz_123"
dotnet watch run --project src/Api/Api.csproj
```

#### macOS & Linux

```bash
export ConnectionStrings__PlanthorDbContext="mongodb://admin:Planthor_123@localhost:27017/"
export ConnectionStrings__Quartz="Host=localhost;Port=5433;Database=quartz;Username=quartz;Password=Planthor_Quartz_123"
dotnet watch run --project src/Api/Api.csproj
```

### Production Mode

Build an optimized release build:

```bash
dotnet publish src/Api/Api.csproj -c Release -o out
dotnet out/PlanthorBackend.dll
```

### Configuration via Environment Variables

The application is designed to be cloud-native and can be fully configured via environment variables. This is the recommended approach for production deployments.

| Variable | Description | Example |
| --- | --- | --- |
| `ConnectionStrings__PlanthorDbContext` | MongoDB connection string | `mongodb://admin:pass@localhost:27017/` |
| `ConnectionStrings__Quartz` | Required Quartz PostgreSQL connection string | `Host=localhost;Port=5433;Database=quartz;Username=quartz;Password=Planthor_Quartz_123` (local Compose defaults only) |
| `Authentication__Keycloak__Authority` | Keycloak issuer URL | `https://auth.example.com/realms/planthor-realm` |
| `Authentication__Keycloak__Audience` | Token audience | `planthor-backend` |
| `Authentication__Keycloak__RequireHttpsMetadata` | Require HTTPS for metadata | `true` (prod), `false` (dev) |
| `Storage__Provider` | Avatar storage provider | `Google` (Cloud Run), `Azure` (local default) |
| `Storage__Gcs__BucketName` | Google Cloud Storage avatar bucket | `planthor-prod-avatars` |
| `Storage__S3__ServiceUrl` | S3-compatible API endpoint (when `Storage__Provider=S3`) | `http://minio.minio.svc.cluster.local:9000` |
| `Storage__S3__PublicBaseUrl` | Public base URL used in returned avatar links (defaults to `ServiceUrl`) | `http://s3.honle.fun` |
| `Storage__S3__BucketName` | S3 avatar bucket | `planthor-avatars` |
| `Storage__S3__AccessKey` / `Storage__S3__SecretKey` | S3 credentials | — |
| `Storage__S3__Region` / `Storage__S3__ForcePathStyle` | Signing region / path-style addressing | `us-east-1` / `true` |
| `Strava__ClientId` | Strava application client ID | `123456` |
| `Strava__ClientSecret` | Strava application client secret | Secret Manager reference |
| `Strava__RedirectUri` | Strava OAuth callback URL | `https://api.example.com/v1/strava/callback` |
| `Strava__FrontendSuccessUrl` | Client redirect after successful connection | `https://app.example.com/settings/connections?status=success` |
| `Strava__FrontendErrorUrl` | Client redirect after failed connection | `https://app.example.com/settings/connections?status=error` |
| `Strava__WebhookVerifyToken` | Strava webhook verification token | Secret Manager reference |
| `Strava__StateEncryptionKey` | Base64-encoded 32-byte OAuth state encryption key | Secret Manager reference |
| `Strava__Scopes` | Strava OAuth scopes | `activity:read_all,profile:read_all` |
| `ASPNETCORE_ENVIRONMENT` | Application Environment | `Production`, `Development` |
| `ASPNETCORE_URLS` | Binding URLs | `http://+:8080` |
| `Telemetry__MetricsPort` | Prometheus `/metrics`: unset/`-1` disabled (default), `0` any port (dev), `>0` only that port (serves nothing else) | `9464` (homelab, with `ASPNETCORE_HTTP_PORTS=8080;9464`) |
| `OTEL_EXPORTER_OTLP_TRACES_ENDPOINT` / `OTEL_EXPORTER_OTLP_METRICS_ENDPOINT` | Per-signal OTLP endpoints; either one enables that signal | `http://otel-collector:4318/v1/traces` |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | OTLP collector; enables trace + OTLP metric export when set | `http://otel-collector:4317` |
| `OTEL_SERVICE_NAME` | Telemetry `service.name` (default `planthor-backend`) | `planthor-backend` |

---

## API Documentation

### Authentication

The API uses **JWT Bearer tokens** from Keycloak. All endpoints (except health checks) require authentication.

**Add a Bearer token to requests:**

```bash
curl -H "Authorization: Bearer <your-jwt-token>" https://localhost:5001/v1/members
```

### Main API Endpoints

#### Members

- `GET /v1/members/{id}` — Get member profile
- `POST /v1/members` — Create new member
- `PUT /v1/members/{id}` — Update member profile

#### Personal Plans

- `GET /v1/members/{memberId}/personal-plans` — List member's training plans
- `POST /v1/members/{memberId}/personal-plans` — Create new training plan
- `GET /v1/members/{memberId}/personal-plans/{planId}` — Get specific plan
- `PUT /v1/members/{memberId}/personal-plans/{planId}` — Update training plan
- `POST /v1/members/{memberId}/personal-plans/{planId}:cancel` — Cancel training plan
- `POST /v1/members/{memberId}/personal-plans/{planId}:activate` — Activate training plan

#### Sport Types

- `GET /v1/sport-types` — List supported Planthor sport types (e.g. ALL, RUN, WALK, HIKE, RIDE, SWIM)
- [Strava sport-type normalization](src/Adapters/Strava/README.md#sport-type-normalization) — Provider mappings, wildcard semantics, and unsupported activity behavior

### Interactive API Documentation

**Scalar UI** (development environment only):

1. Navigate to `https://localhost:5001/scalar/v1`
2. Log in with Keycloak credentials (default: `admin` / `Planthor_123`)
3. Authorize the Scalar interface to obtain a JWT token
4. Test endpoints directly from the UI

**OpenAPI Specification:**

- JSON format: `https://localhost:5001/openapi/v1.json`
- Use with Postman, Insomnia, or other OpenAPI clients

---

## Running Tests

### Unit & Integration Tests

Run the complete test suite with code coverage:

Docker must be running. API tests create isolated MongoDB and PostgreSQL containers
and initialize Quartz with the same schema used by Compose. They do not require
the local Compose services. See [API test setup](tests/ApiTests/README.md#quartz-persistence-tests).

```bash
dotnet test --results-directory ./tests/CodeCoverageResults --collect:"XPlat Code Coverage;Format=lcov,opencover"
```

### Test Structure

- **UnitTests/** — Domain & Application layer tests (fast, isolated)
  - `Domain.Tests/` — Domain entity and business logic tests
  - `Application.Tests/` — CQRS command/query handler tests
- **ApiTests/Api.Tests/** — Full API tests, including Quartz startup and PostgreSQL persistence

### Code Coverage Report

After running tests, view the coverage report:

- **Summary:** `./tests/CodeCoverageResults/Summary.md`
- **Detailed Reports:** `./tests/CodeCoverageResults/`

---

## External Integrations

### Strava Integration

The Strava adapter syncs activities and processes webhook events in real-time.

**Local Development Note:** Strava webhooks require a publicly accessible URL. For localhost development:

1. Use **Cloudflare Tunnel** to expose your local API:

   ```bash
   cloudflared tunnel run --url http://localhost:5001
   ```

2. Register the tunnel URL with Strava as the webhook callback:
   `https://<tunnel-id>.trycloudflare.com/v1/webhooks/strava`

#### Authentication Architecture (BFF Pattern)

To ensure high security and cross-platform reusability, Planthor uses a **Backend-For-Frontend (BFF)** pattern for all third-party OAuth connections (Strava, Facebook, etc.).

Mobile and Web clients **must not** initiate the Strava OAuth flow directly (e.g., no PKCE from the client). Instead:
1. **Initiate:** The client calls `GET /v1/Strava/authorize` to retrieve a secure, state-protected authorization URL.
2. **Authorize:** The client opens this URL in a secure web view (e.g., `ASWebAuthenticationSession` on iOS).
3. **Callback:** The backend handles the Strava callback at `/v1/Strava/callback`, securely exchanges the token using the `client_secret`, saves the connection in the database, and redirects control back to the client via a deep link.

### Facebook Integration

The Facebook adapter connects user social profiles. Requires:

- Facebook App ID and Secret (in `appsettings.json`)
- User authorization via OAuth 2.0 flow

See [Adapters README](src/Adapters/README.md) for detailed setup.

---

## Deployment

### Docker Build & Run

Build a production-ready Docker image:

```bash
docker build -t planthor-backend:latest .
```

Run the container using environment variables. You can pass them directly or use an `.env` file:

```bash
# Using direct environment variables
docker run -d \
  --name planthor-api \
  -e ConnectionStrings__PlanthorDbContext="mongodb://admin:Planthor_123@mongodb:27017/" \
  -e ConnectionStrings__Quartz="Host=<postgres-host>;Port=5432;Database=quartz;Username=<user>;Password=<password>" \
  -e Authentication__Authority="https://auth.example.com/realms/planthor-realm" \
  -e Authentication__Audience="planthor-backend" \
  -e Authentication__RequireHttpsMetadata="true" \
  -p 8080:8080 \
  planthor-backend:latest

# Using an .env file
docker run -d \
  --name planthor-api \
  --env-file .env \
  -p 8080:8080 \
  planthor-backend:latest
```

Replace the PostgreSQL placeholders with a database reachable from the container
and provision the Quartz schema before starting the API. When attaching the API
to the Compose `app_network`, use `quartz-postgres:5432`; `localhost:5433` is for
an API running on the host. An `--env-file` deployment must also supply
`ConnectionStrings__Quartz`. See [connection settings](deploy/docker-compose/README.md#connection-settings).

### Cloud Service Configuration

To use hosted cloud services instead of local Docker services:

#### MongoDB (e.g., MongoDB Atlas)

```powershell
$env:ConnectionStrings__PlanthorDbContext = "mongodb+srv://username:password@cluster.mongodb.net/planthordb"
```

#### Keycloak (e.g., Keycloak Cloud or self-hosted)

```powershell
$env:Authentication__Keycloak__Authority = "https://auth.yourdomain.com/realms/planthor-realm"
$env:Authentication__Keycloak__Audience = "planthor-backend"
$env:Authentication__Keycloak__RequireHttpsMetadata = "true"
```

#### Google Cloud Run and Cloud Storage

For Cloud Run, configure Google as the avatar storage provider and supply the production bucket name:

```powershell
$env:Storage__Provider = "Google"
$env:Storage__Gcs__BucketName = "planthor-prod-avatars"
```

Do not set `GOOGLE_APPLICATION_CREDENTIALS` or store a Google service-account JSON key in an application environment file. Cloud Run obtains Application Default Credentials from its assigned runtime service account. Grant that service account the `roles/storage.objectUser` role on the avatar bucket so the API can upload and delete avatar objects.

#### Manual Cloud Run deployment

The **Deploy to Cloud Run** workflow can be started from the repository's **Actions** tab. Select the Cloud Run service and the Artifact Registry image tag to deploy (`latest` by default). It deploys images from:

```text
<GOOGLE_REGION>-docker.pkg.dev/<GOOGLE_PROJECT>/planthor-backend/planthor-backend:<image_tag>
```

Configure these repository secrets before running it:

| Secret | Description |
| --- | --- |
| `GOOGLE_CREDENTIALS` | JSON key for a deployment service account |
| `GOOGLE_PROJECT` | Google Cloud project ID |
| `GOOGLE_REGION` | Artifact Registry and Cloud Run region |

The deployment service account needs permission to deploy Cloud Run revisions (`roles/run.admin`) and permission to act as the Cloud Run runtime service account (`roles/iam.serviceAccountUser`).

#### Container image publishing

Images are published to GitHub Container Registry by the CI/CD pipelines; see
[DevOps & CI/CD](#devops--cicd).

#### Strava

Configure the non-secret Strava values as Cloud Run environment variables: `Strava__ClientId`, `Strava__RedirectUri`, `Strava__FrontendSuccessUrl`, `Strava__FrontendErrorUrl`, and optionally `Strava__Scopes`.

Create Secret Manager secrets for `Strava__ClientSecret`, `Strava__WebhookVerifyToken`, and `Strava__StateEncryptionKey`, then inject them into Cloud Run using those exact environment-variable names. Generate the state encryption key with `openssl rand -base64 32`. Never commit these values or place production values in `.env.example`.

### Environment-Specific Configuration

Create environment-specific `appsettings` files:

- `appsettings.json` — Default/production values
- `appsettings.Development.json` — Local development overrides
- `appsettings.Staging.json` — Staging environment
- `appsettings.Production.json` — Production hardened config

Set the environment:

```bash
# Windows
$env:ASPNETCORE_ENVIRONMENT = "Production"

# macOS / Linux
export ASPNETCORE_ENVIRONMENT=Production
```

### Runtime Dependencies

Ensure these libraries are available in your deployment environment:

- ca-certificates
- libc6
- libgcc-s1
- libicu74
- liblttng-ust1
- libssl3
- libstdc++6
- libunwind8
- zlib1g

For Debian/Ubuntu:

```bash
sudo apt install ca-certificates libc6 libgcc-s1 libicu74 liblttng-ust1 libssl3 libstdc++6 libunwind8 zlib1g
```

---

## DevOps & CI/CD

The API runs on a homelab **Talos Kubernetes** cluster (Proxmox), deployed by
**Argo CD** from the manifests in [`deploy/`](deploy/). Pipelines are GitHub Actions.
Production is only deployed from a **release tag** (`vX.Y.Z`) and every deploy
waits for **approval** on the `production` GitHub environment.

| Item | Value |
| --- | --- |
| Image | `ghcr.io/devops-self-training/planthor-backend` (private GHCR) |
| Cluster | Talos on Proxmox, namespace `planthor-backend` (Pod Security `restricted`) |
| GitOps | Argo CD app `planthor-backend`, project `planthor`, path `deploy/k8s/overlays/homelab` |
| Ingress | `backend-api.planthor.space` (ingress-nginx; legacy `planthor-api.honle.fun` during cutover) |
| Health | `/v1/healthz` on port 8080 (liveness, readiness, startup probes) |
| Metrics | Prometheus `/metrics` on port 9464, scraped via `ServiceMonitor`; Grafana dashboard ConfigMap |
| Secrets | Never in git; created in-cluster by `deploy/k8s/scripts/create-secrets.sh` from `production` environment secrets |

### Pipeline flow

```text
PR to main ───────► Build and test (ci-build-test.yml)      dotnet build + test (Testcontainers)
                  ∥ Docker build   (ci-docker-build.yml)    image build check, no push

push to main ─────► Pre-deploy (cd-pre-deploy.yml)          nothing is deployed
                      ├─ build + test        ─┐ in parallel
                      ├─ image cache warm-up ─┘
                      ├─ push image :<sha>, :sha-<short>, :main, :latest   (only if tests pass)
                      └─ validate manifests (kustomize + kubeconform, Quartz schema cmp)

push tag vX.Y.Z ──► Release (cd-release.yml)
                      ├─ verify SemVer tag, commit is on main
                      ├─ build + test + push image, only if :<sha> is missing
                      ├─ retag :<sha> → :vX.Y.Z  (same digest, immutable)
                      ├─ GitHub Release with generated notes
                      └─ Deploy (cd-deploy.yml)   [self-hosted homelab-runner]
                           ⏸ approval on `production` environment
                           create secrets → upsert Argo CD app
                           pin revision + image to vX.Y.Z → sync → wait healthy
```

| Workflow | Trigger | Purpose |
| --- | --- | --- |
| `ci-build-test.yml` | PR, manual, reused | Build and test |
| `ci-docker-build.yml` | PR | Docker build check (no push) |
| `build-image.yml` | reused only | Shared image build (`push: false` cache warm-up / `push: true`) |
| `cd-pre-deploy.yml` | push to `main` | Test, publish `:<sha>` image, validate manifests |
| `cd-release.yml` | tag `vX.Y.Z` | Version the image, GitHub Release, call Deploy |
| `cd-deploy.yml` | called by Release, manual | Approved rollout through Argo CD; manual run = rollback |

Image build jobs run on `ubuntu-latest`; cluster jobs run on the self-hosted ARC
runner `homelab-runner` inside the cluster, so the API server and Argo CD are never
exposed publicly.

### Releasing

```bash
git switch main && git pull
git tag -a v1.0.0 -m "v1.0.0"
git push origin v1.0.0
```

Then approve the **Deploy** job in **Actions > Release**. A release pins both the
image and the Kubernetes manifests (Argo CD `targetRevision`) to the tag.

**Rollback:** run **Actions > Deploy** from `main` with `version` set to an earlier
tag (also needs approval):

```bash
gh workflow run cd-deploy.yml --ref main -f version=v0.9.0
```

Full guide (versioning, approval, hotfix, one-time GitHub setup, troubleshooting):
[`deploy/RELEASING.md`](deploy/RELEASING.md).

### Local infrastructure and cluster docs

- Local Mongo, Quartz PostgreSQL and Keycloak: `docker compose -f deploy/docker-compose/compose.yaml up -d`
- Deployment overview, configuration, manual operations: [`deploy/README.md`](deploy/README.md)
- First-time cluster setup (RBAC, Argo CD account, MinIO, GitHub secrets): [`deploy/k8s/bootstrap/README.md`](deploy/k8s/bootstrap/README.md)

---

## Contributing

### Development Workflow

1. **Create a feature branch:**

   ```bash
   git checkout -b feature/my-feature
   ```

2. **Make changes following Clean Architecture patterns:**
   - Domain changes go in `src/Domain/`
   - Business logic in `src/Application/`
   - API endpoints in `src/Api/Controllers/`
   - Data access in `src/Infrastructure/Repositories/`

3. **Write unit tests** for domain and application logic
4. **Write integration tests** for API endpoints

5. **Run tests locally:**

   ```bash
   dotnet test
   ```

6. **Push your branch and create a Pull Request.** PR checks: *Build and test* and
   *Docker build*. Merging to `main` publishes an image but does not deploy;
   production ships with the next release tag (see [Releasing](#releasing)).

### Code Quality Standards

- **Architecture:** Follow Clean Architecture with CQRS pattern
- **Testing:** All public methods should have corresponding unit tests
- **Code Coverage:** Maintain SonarCloud quality gates (see badges above)
- **Naming:** Use clear, descriptive names for classes, methods, and variables
- **Comments:** Document complex business logic and assumptions
- **Security:** No hardcoded secrets; use configuration/environment variables

### Build Tasks

VS Code includes pre-configured tasks:

```bash
# Build solution
dotnet build

# Publish for release
dotnet publish -c Release

# Watch mode (auto-rebuild on changes)
dotnet watch run
```

---

## Troubleshooting

### Quartz Startup or Persistence Failure

`ConnectionStrings:Quartz is required` means the API has no usable PostgreSQL
connection string. Check JSON settings and environment overrides, then restart
the API. The default host endpoint is `localhost:5433`; containers on the Compose
network use `quartz-postgres:5432`. See the
[Quartz troubleshooting guide](deploy/docker-compose/README.md#troubleshooting) for
schema checks and why completed triggers may no longer have rows.

### MongoDB Connection Failed

**Error:** `Unable to connect to MongoDB`

**Solution:**

1. Verify Docker containers are running: `docker ps`
2. Check MongoDB is healthy: `docker logs mongodb`
3. Verify connection string: `ConnectionStrings__PlanthorDbContext`
4. Ensure port 27017 is not blocked by firewall

### Keycloak Authentication Issues

**Error:** `Invalid Authority or Audience`

**Solution:**

1. Verify Keycloak is running: `http://localhost:8180`
2. Check realm configuration: `deploy/docker-compose/keycloak/realms/planthor-realm.json`
3. Ensure `Authentication:Authority` and `Authentication:Audience` are correct
4. For development, set `Authentication:RequireHttpsMetadata` to `false`

### Strava Webhook Not Receiving Events

**Error:** `Webhook callback not responding`

**Solution:**

1. Localhost is not publicly accessible; use Cloudflare Tunnel
2. Verify tunnel is running: `cloudflared tunnel run --url http://localhost:5001`
3. Register tunnel URL with Strava webhook configuration
4. Check API logs for webhook errors: `dotnet run` (verbose output)

### Port Already in Use

**Error:** `Address already in use`

**Solution:**

1. Find process using the port (Windows):

   ```powershell
   netstat -ano | findstr :5001
   taskkill /PID <pid> /F
   ```

2. macOS/Linux:

   ```bash
   lsof -i :5001
   kill -9 <pid>
   ```

3. Or change the port in `launchSettings.json`

---

## Resources

### Documentation

- **[Planthor Wiki](https://github.com/Planthor/planthor-documentation/wiki)** — Canonical requirements, architecture, roadmaps, and ADRs
- **[Clean Architecture](https://blog.cleancoder.com/uncle-bob/2012/08/13/the-clean-architecture.html)** — Architectural pattern reference
- **[CQRS Pattern](https://martinfowler.com/bliki/CQRS.html)** — Command Query Responsibility Segregation
- **[MediatR Documentation](https://github.com/jbogard/MediatR)** — In-process mediator library

### Project READMEs

- [Deployment README](deploy/README.md) and [Release guide](deploy/RELEASING.md)

Each layer includes detailed documentation:

- [Domain README](src/Domain/README.md)
- [Application README](src/Application/README.md)
- [Infrastructure README](src/Infrastructure/README.md)
- [Adapters README](src/Adapters/README.md)
- [API README](src/Api/README.md)

### External Services

- **[.NET Documentation](https://learn.microsoft.com/en-us/dotnet/)**
- **[Keycloak Documentation](https://www.keycloak.org/documentation.html)**
- **[MongoDB Documentation](https://docs.mongodb.com/)**
- **[Strava API Documentation](https://developers.strava.com/)**

### Code Quality

- **[SonarCloud Project](https://sonarcloud.io/project/overview?id=Planthor_PlanthorWebApi)** — Code quality metrics and analysis
- **Current Code Coverage:** See badge at top of this README
