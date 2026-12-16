# Live Events

Status: **Implemented** on `feature/live-events` (2026-11-28) and verified in the local Docker
environment end to end (simulated Mac Mini → API → Kafka → live-transcription → transcript, alerts,
notification, replay and saved content). Not yet deployed to OpenShift. The differences from the plan
below are listed under "Implementation notes". Values still open are listed under "Still to confirm".

## Problem

Subscribers want to listen to special live audio — BC Legislature sittings, scrums and other official
political events — inside the subscriber app, read a live transcript, and be told when something they
care about is said.

- A Mac Mini running FFmpeg captures its microphone / line-in port and streams the audio to our API.
  OpenShift only exposes **443** externally.
- The audio is transcribed live by **Azure Speech**.
- Each user manages their own **keyword groups**. As the transcript arrives, keywords are matched; the
  UI highlights matches, and the **first** match in an event sends **one notification per keyword
  group** to everyone subscribed to it. The notification carries the relevant transcript excerpt and a
  link back to the Live Events page, encouraging the reader to listen live.
- One user configures the interests; the existing notification subscriptions let other users receive
  the alerts.

## What exists today

| Area | State | Where |
| --- | --- | --- |
| Live audio ingest | None. The old capture/clip services were removed in `82cc5c55e` | — |
| Azure Speech | File-based: whole MP3 pushed into a `PushAudioInputStream`, continuous recognition, `en-CA` hardcoded | `src/services/transcription/TranscriptionManager.cs` (~503) |
| Transcription scaling | Replicas sized for file throughput (2 DEV, 1 TEST, 6 PROD); handler failures count toward `MaxFailureLimit` and stop the service | `openshift/kustomize/services/transcription` |
| API ingress | route → nginx reverse proxy → `api-N` by `mmi_api` cookie hash; route timeout `2m`; nginx `proxy_read_timeout 300`, **no** `proxy_request_buffering off` | `dependencies/reverse-proxy/*/`, `openshift/kustomize/api/base/route-*.yaml` |
| API auth | JWT bearer only (`mmi-app`, `mmi-service-account`); `api/services/*` requires `ClientRole.Administrator` | `src/api/Program.cs` |
| Request logging | Logs path **and query string** — secrets must never go in URLs | `src/api/Middleware/LogRequestMiddleware.cs` |
| SignalR | `/hub` `MessageHub`, Kafka backplane over the `hub` topic, `JoinRoom`/`LeaveRoom` groups. **Has both `[AllowAnonymous]` and `[Authorize]` — anonymous wins**, and any room name can be joined | `src/api/SignalR/MessageHub.cs`, `src/libs/kafka/SignalR/` |
| Notifications | Entirely Content-centric: validator, `NotificationEngineContentModel`, `NotificationInstance.ContentId` non-nullable. A request with only `NotificationId` runs that notification's content query | `src/services/notification/NotificationManager.cs` (~358), `src/libs/template/NotificationEngine.cs` |
| Notification ownership | `Notification` already has `OwnerId`, `IsPublic`; `UserNotification` holds subscribers (`IsSubscribed`, distribution lists, vacation) | `src/libs/entities/Notification.cs`, `UserNotification.cs` |
| Owner-managed subscribers | Report pattern: owner-only `PUT {id}/subscribers`, lookup by email | `src/api/Areas/Subscriber/Controllers/ReportController.cs` (~370) |
| Object storage | `S3StorageService` used by transcription and auto-clipper | `src/libs/core/Storage/S3StorageService.cs` |
| Browser media | No player library; content audio downloads a whole blob into `<audio>` | `subscriber/features/content/view-content/ViewContent.tsx` |
| Deep links | `Reporting:SubscriberAppUrl` → `BaseTemplateModel.SubscriberAppUrl` | `src/libs/template/Models/BaseTemplateModel.cs` |

Naming: `EventSchedule`, the `event-handler` service and `event-of-the-day` already exist. Everything
here is prefixed `Live`.

## Decisions

The design was produced by two independent architects (Claude Fable and GPT via Codex, same brief) and
reconciled; the product owner chose where they differed.

| Decision | Choice | Why |
| --- | --- | --- |
| Where live transcription runs | **New dedicated service** `src/services/live-transcription` | See "Extend transcription or new service" |
| Ingest transport | FFmpeg writes **~2 s AAC/MPEG-TS segments** to a local spool; an uploader **PUTs each with curl, retrying** over 443 | Short requests survive route/nginx timeouts, any API pod can accept, segments are directly playable; retries survive the router's connection closes |
| Mac authentication | **Per-source ingest key** in an `X-Live-Ingest-Key` header, stored hashed, rotatable | FFmpeg cannot refresh a JWT; the service account carries Administrator; nothing extra to run on the Mac |
| Segment storage | **S3** (`S3StorageService`); Kafka carries metadata only | Lifecycle handled by storage; no RWX volume growth |
| Keyword group ↔ notification | **Reuse `Notification`**: each `LiveKeywordGroup` owns a 1:1 `Notification`; `UserNotification` rows are its subscribers | Distribution lists, vacation mode and admin tooling keep working; one subscription system |
| Who subscribes users to a group | **The owner (by email on the Live Events page) or an editor (live event page → Keyword groups tab, or Notifications → Subscribers)**; owners and editors can turn a group on or off (off = not matched, no alerts); groups stay private (`IsPublic = false`), no self-subscribe, users may unsubscribe themselves | Decided 2026-11-28; shared groups and Product publishing were considered and not chosen |
| Alert scope | **Once per keyword group per live event** | A reconnect stays within the same event |
| Lifecycle | **Admins define events** (optional schedule shown to users); **editor presses Start/Stop**; service auto-stops on silence or max duration | Controls Azure cost; audio received while no event is Live is discarded, never stored or transcribed |
| Access | **All subscribers** (`Claim.subscriber`); fix hub auth and authorize `live-event-*` room joins | — |
| After the event | **Replay for N days** on the Live Events page **and auto-save as Content** when the event ends; the editor sets Source, Media Type and License on the event when scheduling or starting it | Saving as content is optional per event (`save_as_content`, default on, decided 2026-11-28); Source, Media Type and License are still required to start |
| Admin notification page for a keyword group | **Notifications → a group's notification shows Notification, Template, Preview, Subscribers** (no Filter/Test Filter); the group's name, description, keywords and on/off are edited there and saved with the notification; the template is the shared live template (no picker); preview and test email use one of the group's past alerts or sample data; the test email goes through the notification service only to the typed address; deleting the notification deletes the group | Decided 2026-11-28 |
| Keyword group owner and color | **An administrator can give a group to any user** from its notification page (user search); the new owner is subscribed and the previous owner keeps their subscription. **Each group has one highlight color** (any `#rrggbb`, default `#fcba19`) chosen by its owner, an editor or an administrator; every subscriber sees the group's keywords in that color in transcripts (a keyword in two groups takes the first group's color) | Decided 2026-11-29 |
| Matching | Whole word/phrase, case- and accent-insensitive, punctuation ignored, no stemming, **ANY** term, on final transcript text with a rolling window so phrases can span lines | — |

### Ingest transports considered

| Transport | Through route + nginx on 443 | Verdict |
| --- | --- | --- |
| HLS segment PUT (`-f hls -method PUT`) | Short idempotent requests; request buffering irrelevant; any pod accepts. But FFmpeg uploads each segment once, and the OpenShift router closes connections every 15–30 s (router reloads): 3–6% of segments were lost in TEST (2026-12-12) | Replaced |
| One long chunked POST | Needs `proxy_request_buffering off`; one connection for hours pinned to one pod; any restart drops the stream; FFmpeg cannot resume | Rejected |
| WebSocket | FFmpeg cannot speak it, so the Mac needs a relay; still one pinned connection | Rejected |
| SRT / RTMP | Not HTTP; impossible on 443 without a tunnel and relay | Rejected |
| FFmpeg to disk + uploader wrapper | Same server side; adds a spool so short outages lose nothing, and allows a Keycloak device client | **Chosen** (2026-12-12): `live-ingest.sh` retries each segment in order, keeping up to 2 minutes of backlog |

### Extend transcription or new service

| Aspect | Extend `src/services/transcription` | New `live-transcription` (chosen) |
| --- | --- | --- |
| Scaling | Replicas sized for files (6 PROD); live needs one session per source, and every scale/rollout of file replicas rebalances the live consumer and gaps the transcript | One replica; its consumer group only changes when it is deployed |
| Isolation | Shares CPU/memory and `MaxFailureLimit`: a run of file failures stops the service, live session included | Own limits and failure policy; transient Azure errors reconnect instead of stopping |
| Config | Isolating live from files would need the same image deployed twice with a mode flag, which project rules discourage | Own options class and appsettings; may share the Azure Speech resource |
| Code | Manager is built around Content and work orders; live would be a parallel path sharing only speech-config setup | Built for sessions |

The audio path from the Mac is identical either way.

## Architecture

```
Mac Mini (launchd) ffmpeg -f avfoundation … -f hls → spool/{seq}.ts → curl PUT (retried, key on stdin)
   │ HTTPS 443  PUT /api/live/ingest/segments/{seq}.ts   (a playlist PUT is accepted and ignored)
   ▼
route → nginx reverse proxy → any api-N pod (stateless)
   │ key → LiveSource → Live event?  no → 202, discard
   │ yes → S3 put live/{eventId}/{seq}.ts → produce `live-audio` (key = sourceId) → 200 after ack
   ▼
Kafka `live-audio`   (+ EventStarted / EventStopped control messages, same key → ordered)
   ▼
live-transcription service (1 replica, own consumer group)
   ├ per event: S3 get → ffmpeg child (mpegts → 16 kHz mono s16le) → PushAudioInputStream → SpeechRecognizer
   ├ rolling HLS playlist live/{eventId}/index.m3u8 in S3 (discontinuity on gaps, ENDLIST on stop)
   ├ POST api/services/live-events/{id}/transcripts (final) and …/interim (throttled, hub only)
   ├ auto-stop on silence / max duration (service config)
   └ on end: concatenate → upload media → produce SourceContent (editor's Source / MediaType / License, transcript body)
   ▼
API on a final line: persist LiveTranscript → hub group `live-event-{id}` → keyword match
   → insert LiveKeywordAlert (unique group + event = the dedupe) → produce `notify` { LiveKeywordAlertId }
   ▼
notification service: live-alert branch → UserNotification recipients (distribution lists, vacation) → Razor → CHES
   ▼
Browser: hls.js plays api/subscriber/live-events/{id}/stream/index.m3u8 + {seq}.ts (bearer via xhrSetup)
         transcript via SignalR `live-transcript`; REST backfill ?afterSequence= on join / reconnect
```

Failure behaviour:

- **Route / nginx timeouts:** every request is short.
- **API pod restart or multiple replicas:** the next segment goes to another pod; no pod holds stream
  state. The uploader retries the segment that failed, so none is lost.
- **Router connection closes and network outages:** the uploader keeps each segment until the API
  accepts it, in order, for up to `MAX_BACKLOG_SECONDS` (120 s); beyond that it drops the oldest so
  the live transcript catches up. A retried segment the API had already taken is ignored by
  `live-transcription` (same sequence).
- **Service restart:** resumes from committed offsets, processes backlog up to a configured lag, drops
  older audio. Audio is perishable, so `live-audio` has no retry or DLQ topic; `notify` keeps its
  existing retry.

Expected latency: audio ~8–12 s behind real time; transcript lines ~3–6 s after speech. While playing,
the UI holds transcript lines until the player clock reaches them.

## Data model

One EF migration per PR, each derived from `SeedMigration`.

| Entity / table | Fields | Phase |
| --- | --- | --- |
| `LiveSource` / `live_source` (`BaseType<int>`) | `IngestKeyHash`, `Language` (default `en-CA`), `LastAudioOn` (throttled `ExecuteUpdate`, no version bump), `Settings` jsonb | 1 |
| `LiveEvent` / `live_event` (`BaseType<int>`) | `LiveSourceId`, `Status` (Scheduled, Live, Ended, Cancelled), `ScheduledStartOn`, `ScheduledEndOn`, `StartedOn`, `EndedOn`, `EndReason`, `SourceId`, `MediaTypeId`, `LicenseId` (all three required before Start), `ContentId?` (set after auto-save), `ReplayUntil`. Partial unique index on `live_source_id WHERE status = Live` | 1 |
| `LiveTranscript` / `live_transcript` (`AuditColumns`, long id) | `LiveEventId`, `Sequence` (unique per event), `StartedOn`, `OffsetMs`, `DurationMs`, `Text`, `Confidence`. Final lines only | 1 |
| `LiveKeywordGroup` / `live_keyword_group` (`BaseType<int>`) | `OwnerId`, `Keywords` (jsonb string array), `NotificationId` (unique FK, 1:1 to an owned `Notification` with `AlertOnIndex = false` and no `Query`) | 4 |
| `LiveKeywordAlert` / `live_keyword_alert` (`AuditColumns`, long id) | `LiveKeywordGroupId`, `LiveEventId`, `LiveTranscriptId`, `Keyword`, `Excerpt` (immutable). **Unique (group, event)** enforces the one-notification rule and is safe under Kafka redelivery | 4 |
| `NotificationInstance` change | `ContentId` becomes **nullable**; add `LiveKeywordAlertId?`; check constraint that exactly one is set | 4 |

## Notification integration

- `NotificationRequestModel` gains `LiveKeywordAlertId?`.
- `NotificationManager.ProcessNotificationAsync` gets a first branch for it: load the alert and its
  group's notification through a services endpoint → recipients from `GetNotificationSubscribersAsync`
  → render → CHES → `NotificationInstance` with `LiveKeywordAlertId`.
- Guards: the `NotificationId`-only branch skips notifications owned by a `LiveKeywordGroup`; those
  notifications never match indexed content.
- Template: `NotificationEngineLiveAlertModel` (event name, group, keyword, escaped excerpt = matching
  line plus the two preceding, `LiveEventUrl = {SubscriberAppUrl}live-events/{id}`). A default
  "Live keyword alert" `NotificationTemplate` is seeded (idempotent PostUp SQL) and referenced by a
  `Setting`, so admins can edit it.
- Stale alerts: service config `MaxAlertDelay`; no "listen live" email once the event has ended.
- Subscribers: owner manages them like report subscribers; self-unsubscribe sets `IsSubscribed = false`
  (rows are never deleted). No Product approval flow.

## Security

- **Hub:** remove `[AllowAnonymous]` from `MessageHub`; `JoinRoom` for `live-event-*` requires the
  subscriber or editor claim. Confirm the editor app still connects.
- **New hub targets** (`MessageTarget.cs` and `MessageTargetKey.ts`): `live-event-updated`,
  `live-transcript`, `live-transcript-interim`, `live-keyword-alert` (sent to the group's subscribers).
- **Ingest key:** 32 random bytes, SHA-256 hash stored, constant-time compare, shown once on create or
  rotate, its own authentication scheme applied only to the ingest controller, header only. Small body
  limit, numeric sequence, content-type check, per-key rate limit.
- **Playback:** the API proxies S3 reads; paths are built server-side from numeric sequences.
- **Privacy:** a hot microphone outside an event is the main risk. Audio is only stored and transcribed
  while an event is Live, and auto-stop bounds it.

## Cost and operations

- Azure Speech bills per audio hour processed — one recognizer per live event, independent of listener
  count, only while Live. Same Speech resource, separate config keys in the new service.
- 64 kbit/s AAC ≈ 29 MB per hour per event; 100 listeners ≈ 6.4 Mbit/s through the API.
- Mac Mini: `launchd` with `KeepAlive`, no sleep, restart after power loss, microphone permission for
  ffmpeg (macOS ≥ 10.14), FFmpeg ≥ ~4.3 (HLS `-headers`, `-ignore_io_errors`). A 2018+ Mac Mini has no
  analog audio input and needs a USB interface.
- Monitoring: time since last accepted segment (`LastAudioOn`), Kafka lag, transcript lag, Azure
  errors, CHES outcomes.
- PROD OpenShift changes are applied by the product owner.

## Phases

One PR per phase, at most one migration each.

| Phase | Plan | Migration |
| --- | --- | --- |
| 0 | [Spike: prove the ingest path](00-spike.md) | — |
| 1 | [Sources, events and ingest](01-sources-events-ingest.md) | A |
| 2 | [Live-transcription service](02-live-transcription-service.md) | — |
| 3 | [Subscriber page and hub fix](03-subscriber-page.md) | — |
| 4 | [Keyword groups and alerts](04-keyword-groups-alerts.md) | B |
| 5 | [Operations and documentation](05-operations.md) | — |

Complexity per task: *simple* (fully defined, one file), *standard* (settled design), *complex*
(concurrency, auth, external SDKs or shared paths).

## Implementation notes

What was built differs from the phases above in these ways:

- **One branch, one migration.** The feature was built as one change, so migration `1.5.17` holds all
  of migration A and B (`live_source`, `live_event`, `live_transcript`, `live_keyword_group`,
  `live_keyword_alert`, `notification_instance.content_id` nullable + `live_keyword_alert_id`, the
  "Live Keyword Alert" template and the `LiveKeywordAlertTemplateId` setting). Kafka topic migration
  `V1.0.2` adds `live-audio` (one hour retention).
- **Editors own events.** Editors create, schedule, start, stop and cancel events
  (*Content > Live Events*, `api/editor/live-events`), and choose the Source, Media Type and Licence
  there; administrators manage capture sources and their keys (*Content Configuration > Live
  Sources*, `api/admin/live-sources`).
- **Ingest authentication** is checked in `IngestController` (`api/live/ingest`, `[AllowAnonymous]`
  for Keycloak), not a separate ASP.NET authentication scheme. Uploads are rate limited per source.
- **Live media storage** is `ILiveMediaStore` (`src/libs/core/Storage/Live`): S3 when
  `LiveMedia:S3` (BucketName, ServiceUrl, AccessKey, SecretKey) is configured, otherwise the folder
  `LiveMedia:FilePath`. It has its own S3 section because the API's existing `S3_*` variables do not
  bind to `S3:*`. The API StatefulSet and the service deployment both bind `LiveMedia__S3__*` from
  the `s3-backup-credentials` secret, under the prefix `live/`.
- **Speech recognition** is `ILiveSpeechRecognizer`: Azure Speech (`Service:Recognizer=Azure`) in
  OpenShift, Vosk offline (`Recognizer=Vosk`, model baked into the image) locally where there is no
  Azure key. Each segment is decoded to 16 kHz PCM by its own short ffmpeg run.
- **Playlists.** The service writes `live.m3u8` (last six segments) while live and `replay.m3u8`
  (whole event, VOD) when it ends, plus `state.json` so a restarted service continues the playlists.
  The API serves them at `api/subscriber/live-events/{id}/stream/{live|replay}.m3u8`.
- **The recording** is saved as content when the event ends: the service joins the segments,
  encodes one m4a, adds the content (status `Service:ContentStatus`, default Draft, uid
  `live-event-{id}`) with the transcript as its body, uploads the file and records
  `live_event.content_id`.
- **Restarts.** Every minute the service asks the API for live events and opens a session for any it
  has not seen, so silence still stops an event after the service restarts.
- **Failures.** After `Service:MaxFailureLimit` sequential failures the service stops consuming and
  `/health` returns 503, so OpenShift replaces the pod. Failing to delete expired audio is logged,
  emailed and retried an hour later; it never counts as a service failure.
- **Hub.** `MessageHub` no longer allows anonymous connections; `live-event-*` rooms require a
  subscriber, editor or administrator role.
- **Local development** (see `src/tools/live-ingest/README.md`): the `live-ingest-simulator`
  compose service (profile `live-simulator`) stands in for the Mac Mini, and the `tno-live-data`
  volume (mounted at `/data/live` in `api` and `live-transcription`) stands in for S3. The API
  Dockerfile now sets `/data` ownership before `VOLUME`, where it takes effect.
- **Excerpts** are cut to about 400 characters around the keyword.

## Still to confirm

- Replay retention (days).
- Silence threshold and maximum event duration for auto-stop; `MaxAlertDelay`.
- Limits: keywords per group, groups per user.
- Mac Mini model, macOS version, audio interface, network egress or proxy.
- Concurrent sources and expected listeners (sets segment length).
- Azure Speech resource for cost tracking.
