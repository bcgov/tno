# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What This Is

TNO / MMI (Media Monitoring Insights) — a BC Government news aggregation and media monitoring platform. Microservices architecture with a .NET 10 REST API, one React app with two designs (editor, subscriber), ~18 .NET background services, Kafka for inter-service messaging, PostgreSQL, and Elasticsearch.

## Build & Run Commands

### Docker (primary dev workflow)

All commands go through the root `do` script (there is no Makefile); `docs/DO.md` is the full reference.

```bash
bash do setup                  # Generate .env files and directories (first-time setup)
bash do docker up -p api       # Start a profile: all, main, api, editor, subscriber, kafka, service, ingest, utility
bash do docker up -n api       # Start a single service
bash do docker refresh -n api  # Stop → remove container → rebuild → start a single service
bash do docker down            # Stop and remove all containers (volumes/data are kept)
bash do docker down -v         # ...and delete the volumes — wipes the database (asks to confirm; -y skips)
bash do docker nuke            # Full reset: down -v + delete all config
```

Re-run `bash do setup` after pulling a change that adds settings: it adds missing keys to existing
`.env` files. It writes the charts key as `CHARTS_API_KEY` in `src/charts-api/.env` and as
`Charts__ApiKey` in `src/api/.env` and `src/services/reporting/.env`; the charts service does not
start without it (at least 32 characters).

All `bash do docker` stack commands use four compose files together:
`docker-compose.yml`, `docker-compose.override.yml`, `dependencies/kafka/docker-compose.yml`, `src/services/docker-compose.yml`

#### `-n` is one compose **service** name, never the container name

Containers are named `tno-<service>` (`api` → `tno-api`, `automation` → `tno-automation`), but
`-n` always takes the **service** name, and exactly one of them: `-n "editor subscriber"` is
passed to Compose as a single (nonexistent) service name. Run the command once per service, or
use `-p` for a profile. Make-style `n=api` arguments are rejected.

List the real service names rather than guessing them:

```bash
docker-compose -f docker-compose.yml -f docker-compose.override.yml \
  -f dependencies/kafka/docker-compose.yml -f src/services/docker-compose.yml \
  --profile all config --services | sort
```

#### Which containers a change requires you to rebuild

| Changed | Rebuild |
| --- | --- |
| `src/services/<name>/` | that service — `bash do docker refresh -n <name>` |
| `src/api/` | `bash do docker refresh -n api` (the local `api` image includes FFmpeg) |
| `src/libs/**` (shared) | every container that consumes it — always `api`, plus each service in the change's blast radius. `src/libs/models/Areas/Admin/**` in particular is served to the UIs *by the API*, so an editor-visible change there needs `api` rebuilt, not `editor`. |
| `src/app/src/`, `src/app/public/`, `src/app/*.html` | **nothing** — the `editor` and `subscriber` containers bind-mount them and Vite hot-reloads. Only a dependency (`package.json`), Dockerfile, or config change (`vite.config.mts`, `src/tools/`) needs `bash do docker refresh -n editor` / `-n subscriber`. |

Rebuilding `api` takes the whole platform's API down for the duration. The .NET services treat a
sustained API outage as a critical failure: they log `The service is stopping: 'RequestFailed'`
and back off (~120s) before restarting themselves. Those errors during an `api` rebuild are
expected — confirm the service logs a fresh `Subscribing to topics: …` afterwards rather than
assuming it died.

### Database

```bash
bash do docker db-apply         # Apply EF Core migrations in an SDK container
bash do docker db-refresh       # Revert all migrations, then apply latest (destroys migrated data)
bash do docker elastic-update   # Apply Elasticsearch migrations
bash do docker kafka-update     # Apply Kafka topic migrations (-n version, -r rollback -n, -d dry run)
```

`bash do oc kafka-update -e {dev,test,prod}` applies the same Kafka migrations to an OpenShift
environment (`oc login` first; `-d` dry run, `-y` skips the confirmation). It runs by hand: no
GitHub workflow applies Kafka migrations, so run it before deploying a service that needs a new
topic. The migrations use `ensure_topic`, so re-running them is safe. Partitions, replication
factor and per-topic settings are in `dependencies/kafka/environments/<environment>.conf`.

`db-apply` and `elastic-update` each build an image and run it as a one-shot container
**on `tno-net`**, reaching postgres and elasticsearch by their compose service names
(`database:5432`, `elastic:9200`). The containers must be up first, and a `.env` pointing at
`host.docker.internal` will not resolve from inside them.

### .NET (local, outside Docker)

```bash
dotnet restore
dotnet build
dotnet format --verify-no-changes   # Lint check (used in CI)
dotnet test                         # Run all tests
dotnet test src/tests/core/    # Run a specific test project
```

### React app (`src/app/`, editor and subscriber designs)

One Vite project on **Node 26 and npm** (no Yarn). Run commands from `src/app/`:

```bash
npm ci
npm run build         # both designs into dist/
npm run typecheck     # TypeScript 7
npm run lint          # Oxlint (zero warnings enforced)
npm run check         # Prettier (npm run format writes)
npm test              # Vitest (single run; projects shared, editor, subscriber)
npm run test:watch    # Vitest interactive
APP_MODE=editor npm run dev   # dev server on :3000; APP_MODE picks the design
```

Source lives in `src/app/src/{shared,editor,subscriber}`; imports use the `@/` alias (`@/shared`,
`@/editor/store`). `src/shared` (which replaced the old `tno-core` package) never imports a
design and the designs never import each other — Oxlint and the build both enforce it. A
deployment presents one design, chosen at container start by `APP_MODE`; one `app` image serves
both. See `src/app/README.md`.

### Charts service (`src/charts-api/`)

Node 26 and npm, like the app. Run from `src/charts-api/`:

```bash
npm ci
npm run lint          # Oxlint (zero warnings enforced)
npm run check         # Prettier (npm run format writes)
npm run typecheck
npm test              # Vitest (npm run test:unit skips the *.render.test.ts files)
npm run build
bash scripts/render-check.sh <image>   # start a built image and check that it draws charts
```

It serves `GET /health` and `POST /base64/:type`; the second requires the `X-Charts-Key` header.

### VS Code Debugging

`.vscode/launch.json` has named launch configs for every service (e.g., "Run API", "Run Syndication Service"). Each sets `cwd` and `envFile` to the service's own directory and `.env` file. Use these rather than `dotnet run` to ensure environment variables are loaded correctly.

## Architecture

### Service Communication

**Kafka is the backbone.** All service-to-service communication flows through Kafka topics defined in each service's `appsettings.json` (e.g., `index`, `transcribe`, `notify`, `hub`, `reporting`, `analysis`, `ffmpeg`). The API itself is a Kafka consumer — it uses the `hub` topic to deliver SignalR messages to connected browser clients via `KafkaHubLifetimeManager`.

**SignalR** hub is at `/hub`. Both React designs connect via SignalR for real-time updates. The API's `KafkaHubLifetimeManager` (in `src/libs/kafka/SignalR/`) consumes the `hub` Kafka topic and fans out messages to connected users.

### Key Components

| Path                   | Role                                                                                      |
| ---------------------- | ----------------------------------------------------------------------------------------- |
| `src/api/`             | ASP.NET Core 10 REST API — JWT auth, Swagger at `/api-docs`, versioned routes under `/api` |
| `src/app/src/editor/`      | React editor design — content creation, review, publishing                                |
| `src/app/src/subscriber/`  | React subscriber design — report consumption, alerts                                      |
| `src/app/src/shared/`      | Components, hooks, API clients and types shared by both designs                           |
| `src/services/{name}/` | ~18 console microservices, each a Kafka consumer/producer                                 |
| `src/tools/live-ingest/` | Live Events capture script for the Mac Mini, its launchd agent and the local simulator       |
| `src/libs/dal/`        | EF Core `TNOContext`, all 180+ migrations, entity configs                                 |
| `src/libs/entities/`   | Domain model entities                                                                     |
| `src/libs/models/`     | API DTOs / response models                                                                |
| `src/libs/kafka/`      | `IKafkaListener`, `IKafkaMessenger`, `KafkaHubLifetimeManager`                            |
| `src/libs/services/`   | Base class for all microservices (Serilog, health checks, service loop)                   |

### Live Events

Live audio (BC Legislature, scrums) streamed by a Mac Mini to `PUT /api/live/ingest/segments/{n}.ts`
(FFmpeg HLS muxer, `X-Live-Ingest-Key` header — never put the key in a URL, the API logs query
strings). The API stores each segment in `ILiveMediaStore` and produces it to the `live-audio` topic
keyed by source; `src/services/live-transcription` (one replica, `MaxThreads: 1`, ordered) transcribes
it, writes the HLS playlists and saves the recording as content when the event ends. Keyword matches
create a `live_keyword_alert` (unique per group and event) and a `notify` request with
`LiveKeywordAlertId`. Plan and decisions: `docs/planning/live-events/README.md`.

Locally there is no S3, Azure Speech key or Mac: live media goes to the `tno-live-data` volume
(`LiveMedia:FilePath`; S3 only when `LiveMedia:S3:*` is set), speech is recognized offline by Vosk
(`Service__Recognizer=Vosk`), and the `live-ingest-simulator` service (profile `live-simulator`,
`src/tools/live-ingest`) streams generated speech like the Mac does.
To test with real speech, the `capture` service (profile `capture`, `src/services/capture`) streams an
online radio station instead: `bash do docker up -n capture`.

### AI Analysis (subscriber `/ai`)

The chat goes `AIController` → `AIAgentService.ChatAsync`.
- **OpenShift/prod:** calls the Azure AI Foundry agent `search`, which searches through the Azure
  `elasticsearch-mcp` Container App (`src/services/elasticsearch-mcp/README.md`).
- **Locally:** when `Azure__AI__LocalAgent__Url` is set in `src/api/.env` (setup sets it), the API
  calls the `agent` compose service instead. That is an opencode server using the Azure model and
  the local `elasticsearch-mcp` → `elastic`.

`agent` is local only (no OpenShift manifests), sits on the private `tno-agent-net` with `api` and
`elasticsearch-mcp`, publishes no port, and may use only the `elastic_*` search tools. See
`src/services/agent/README.md`.

### .NET Configuration Pattern

- `appsettings.json` — production defaults (Kafka: `kafka-broker-0.kafka-headless:9092`)
- `appsettings.Development.json` — dev defaults (Kafka: `host.docker.internal:40102`)
- `.env` files — override via environment variables (`Kafka__Consumer__BootstrapServers=broker:29094`)

`WebApplication.CreateBuilder` adds `appsettings.json` and `appsettings.Development.json` as **default** providers. The explicit `builder.Configuration` chain in `Program.cs` only adds `connectionstrings.json`, then `AddEnvironmentVariables()` last (highest priority). Environment variables from `.env` (loaded by `docker-compose env_file` or VS Code `envFile`) therefore override appsettings values.

`DotNetEnv.Env.Load()` runs at startup to load `.env` from the working directory for local dev without Docker.

### Authentication

Keycloak (local: `host.docker.internal:40001/realms/mmi`, production: `loginproxy.gov.bc.ca`). The API validates JWT Bearer tokens and uses `KeycloakClientRoleHandler` for dynamic role-based authorization. Service accounts use a separate Keycloak client (`mmi-service-account`).

### Database

PostgreSQL via EF Core. Migrations live in `src/libs/dal/Migrations/`. Always run `bash do docker db-apply` after pulling changes that add migrations. The `TNOContext` in `src/libs/dal/` is the single EF context shared across API and all services.

Migrations derive from `SeedMigration`, not `Migration`. Each one may carry raw SQL beside its
generated DDL, in `Migrations/<version>/Up/{PreUp,PostUp}/*.sql` (and `Down/{PreDown,PostDown}/`),
run in filename order around the EF operations. Two consequences:

- Some migrations **depend** on their PreUp script — 1.0.5 converts `tag.id` from `varchar(6)`
  with an explicit `USING` cast, because EF's own `AlterColumn` emits a bare `ALTER COLUMN ...
  TYPE integer` that postgres rejects.
- `SeedMigration` resolves the scripts from `AppDomain.CurrentDomain.BaseDirectory/Migrations`
  at runtime and **skips them silently** when that folder is missing (a postgres `NOTICE`, no
  error). Anything that packages the migrations — `src/libs/Dockerfile` builds an `efbundle` —
  must copy the `.sql` files next to the executable.

Seed scripts are expected to be idempotent (`ON CONFLICT DO NOTHING`) and to guard on their
prerequisites, so they no-op rather than fail on a database that lacks them.

### Elasticsearch

Index migrations live in `src/tools/elastic/migration/Migrations/<version>/up/{pre,post}/*.json` and
create versioned indexes (`content_v1.0.10`) behind the aliases the API queries (`content`,
`unpublished_content`).

The mappings declare scalar fields only; the nested objects documents also carry (`source`,
`mediaType`, `owner`, `series`) arrive through **dynamic mapping** when content is first indexed.
A freshly migrated, empty index therefore has no mapping for them, and Elasticsearch answers any
**sort** on one with a `400 No mapping found for [...] in order to sort on` — which the API
surfaces as a 500.

### Docker Ports (local)

| Service                 | Port  |
| ----------------------- | ----- |
| PostgreSQL              | 40000 |
| Keycloak                | 40001 |
| Elasticsearch           | 40003 |
| API                     | 40010 |
| nginx (editor)          | 40080 |
| nginx (subscriber)      | 40081 |
| Kafka broker (external) | 40102 |
| Editor UI               | 40082 |
| Subscriber UI           | 40083 |

The browser apps call the API through nginx, not the API port directly — an editor request is
`http://localhost:40080/api/editor/...`.

## Code Style

`.editorconfig` enforces: 4-space indent for C# and TypeScript, 2-space for JSON/YAML/Markdown, LF line endings, final newline. `src/app/` has its own `.editorconfig` and Prettier config (2-space, single quotes, 100 columns, sorted imports). CI fails on `dotnet format` violations, Oxlint warnings (`--max-warnings 0`), Prettier differences and type errors.
The API workflow (`.github/workflows/api-services-cicd.yml`) also runs the API tests
(`dotnet test src/tests/api/TNO.Test.API.csproj`).

- The app renders HTML from content only through `SafeHtml` or `parseSafeHtml` from `@/shared`;
  Oxlint enforces it (`src/app/.oxlintrc.json`).
- FFmpeg and other programs are started through `TNO.Core.Processes.ProcessRunner`
  (`src/libs/core/Processes`) with an argument list, never a command string.
