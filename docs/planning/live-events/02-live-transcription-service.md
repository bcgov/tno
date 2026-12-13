# Phase 2 — Live-transcription service

A new service consumes `live-audio`, transcribes each Live event with Azure Speech, maintains the HLS
playlist, posts transcript lines to the API, and turns the finished event into Content.

Depends on phase 1. No migration.

## Behaviour

Per Live event, one session:

1. On `EventStarted` (or the first segment of a Live event after a restart) open a session: spawn
   `ffmpeg -f mpegts -i pipe:0 -ac 1 -ar 16000 -f s16le pipe:1`, create a `PushAudioInputStream` with
   `AudioStreamFormat.GetWaveFormatPCM(16000, 16, 1)`, start continuous recognition with the source's
   language.
2. For each segment: S3 get → write to the ffmpeg child; PCM output → push stream. Append to the
   playlist (`live/{eventId}/index.m3u8`: sliding window, `EXT-X-PROGRAM-DATE-TIME`, discontinuity on a
   sequence gap). Skip segments older than the configured maximum lag.
3. `Recognizing` → throttled `POST api/services/live-events/{id}/interim` (hub only).
   `Recognized` → `POST .../transcripts` with the wall-clock time from `AudioTimeline`.
4. Auto-stop on silence (no segments, or no speech) or maximum duration → `POST .../end` with a reason.
5. On `EventStopped` / end: flush, write `ENDLIST`, then concatenate the segments into one file, upload
   it, and produce a `SourceContent` with the event's Source, MediaType and License and the final
   transcript as the body. Set `LiveEvent.ContentId`. Verify the content service's per-source topic
   contract in `src/services/content` first.
6. Retention: delete `live/{eventId}/` after `ReplayUntil` (service config, or an S3 lifecycle rule).

Transient Azure errors reconnect with backoff and must not count toward `MaxFailureLimit`.

## Configuration

Own options class and `appsettings.json` / `.Development.json` / `.env`: Kafka topic and consumer group,
`AzureCognitiveServicesKey`, `AzureRegion`, default `Language`, max lag, silence threshold, max
duration, interim throttle, replay days, S3 settings.

## Tasks

| Task | Files | Rating |
| --- | --- | --- |
| Services endpoints: get event, post transcript (persist + hub), post interim (hub only), end, set content, last sequence; `IApiService` methods | `src/api/Areas/Services/Controllers/LiveEventController.cs`, `src/libs/services/Helpers/{I,}ApiService.cs` | standard |
| `HlsPlaylistBuilder` (window, discontinuity, program date-time, end list) + tests | `src/libs/services/Live/HlsPlaylistBuilder.cs` | simple |
| `AudioTimeline` (recognizer offset → wall clock from per-segment anchors, gaps) + tests | `src/libs/services/Live/AudioTimeline.cs` | simple |
| Service skeleton modelled on `src/services/transcription` (Dockerfile with ffmpeg, options, appsettings, solution, compose entry, `.vscode/launch.json`, env generation) | `src/services/live-transcription/**`, `src/services/docker-compose.yml` | standard |
| Session pipeline (steps 1–4) | `src/services/live-transcription/{LiveTranscriptionManager,Sessions/**}` | complex |
| End-of-event Content creation (step 5) and retention (step 6) | `src/services/live-transcription/**` | complex |
| OpenShift manifests: base + overlays, 1 replica, ACR image, Azure and S3 secrets, no Route, limits from phase 0; CI build | `openshift/kustomize/services/live-transcription/**` | standard |

## Verification

- Unit tests for the playlist builder and timeline (libs tests cannot reference services).
- Local: `make up n=live-transcription`; simulated FFmpeg stream; transcript rows appear in
  `live_transcript`, playlist in S3, stopping the event produces a Content item with audio and
  transcript.
