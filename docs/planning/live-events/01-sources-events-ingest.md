# Phase 1 — Sources, events and ingest

Admins can register capture sources and define events; editors start and stop them; the Mac Mini's
segments are accepted, stored in S3 and published to Kafka while an event is Live.

Depends on phase 0.

## Scope

In: entities and **migration A**, DAL services, ingest key, Kafka contract and topic, ingest
authentication and controller, admin/editor API, editor admin pages, tests.

Out: transcription (phase 2), subscriber UI (phase 3), keywords (phase 4).

## Data

`live_source`, `live_event`, `live_transcript` as described in [README.md](README.md#data-model).
`live_transcript` is created here so the phase 2 service has nowhere new to migrate.

Event transitions: Scheduled → Live (Start; requires Source, MediaType, License; fails if the source
already has a Live event — partial unique index) → Ended (Stop or service auto-stop, with `EndReason`);
Scheduled → Cancelled.

## Ingest

`PUT /api/live/ingest/segments/{sequence}.ts`, authenticated by the `LiveIngest` scheme:

1. Resolve `LiveSource` from the hashed `X-Live-Ingest-Key`; update `LastAudioOn` (throttled).
2. Find the source's Live event (per-pod memory cache of ~5 s as an optimisation only).
3. None → `202`, discard.
4. Otherwise S3 put `live/{eventId}/{sequence}.ts`, produce `LiveAudioRequestModel` to `live-audio`
   keyed by source id, respond `200` only after the Kafka ack.

`PUT /api/live/ingest/playlist.m3u8` → `204`, ignored (the service owns the playlist).

Start/Stop produce `EventStarted`/`EventStopped` on the same topic and key, so they are ordered with the
audio, and send `live-event-updated` to the hub.

## Tasks

| Task | Files | Rating |
| --- | --- | --- |
| Entities, EF configuration, migration A; `db-apply` on a fresh and an existing database | `src/libs/entities/Live{Source,Event,Transcript,EventStatus}.cs`, `src/libs/dal/Configuration/Live*`, `TNOContext`, `src/libs/dal/Migrations/` | standard |
| `ILiveSourceService`, `ILiveEventService` (transitions, add transcript, list) and DTOs per area | `src/libs/dal/Services/Live*`, `src/libs/models/Areas/*/Models/Live*` | standard |
| `LiveIngestKey`: `Generate()`, `Hash(key)`, `Verify(key, hash)` (fixed time) + tests | `src/libs/core/Security/LiveIngestKey.cs` | simple |
| `LiveAudioRequestModel { Type, LiveSourceId, LiveEventId, Sequence, ObjectKey, ReceivedOn }`, topic option, Kafka topic migration (`ensure_topic live-audio`, short retention) and environment confs | `src/libs/kafka/Models/`, `dependencies/kafka/migrations/`, `dependencies/kafka/environments/*.conf` | simple |
| `LiveIngest` authentication scheme + handler, registered in `Program.cs`; key never logged | `src/api/Authentication/LiveIngest*`, `src/api/Program.cs` | complex |
| `IngestController` (flow above), body limit, numeric sequence, content-type check, per-key rate limit, tests | `src/api/Areas/Live/Controllers/IngestController.cs` | complex |
| Admin `LiveSourceController` (CRUD, rotate key — returned once); Editor `LiveEventController` (CRUD, Start, Stop) | `src/api/Areas/{Admin,Editor}/Controllers/Live*` | standard |
| Editor admin pages `live-sources` and `live-events` (List + Form like `admin/media-types`; Source/MediaType/License pickers; Start/Stop; online status from `LastAudioOn`) | `src/app/src/editor/features/admin/live-*`, `AdminRouter.tsx`, `Menu.tsx`, `src/app/src/shared/hooks/api/admin/useApiAdminLive*` | standard |

## Verification

- Unit tests for the key helper, transitions and the controller.
- Local: `bash do docker db-apply`, `make kafka-update`, `make refresh n=api`; create a source, start an
  event, PUT a segment with the key through `http://localhost:40080/api/live/ingest/...`; object in S3
  and message on `live-audio`. Without a Live event → `202` and nothing stored. Wrong key → `401`.
