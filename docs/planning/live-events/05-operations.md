# Phase 5 — Operations and documentation

Make the Mac Mini a dependable, documented capture station and record the new service and topic.

## Mac Mini package (`src/tools/live-ingest/`)

- `live-ingest.sh`: reads the ingest key and host from a local config file (not the command line),
  starts the confirmed FFmpeg command from phase 0, restarts with backoff.
- `ca.bcgov.mmi.live-ingest.plist`: `launchd` agent with `KeepAlive`, log paths, run at login of the
  capture user (needed for microphone permission).
- `README.md` runbook:
  - Hardware: model, audio interface (a 2018+ Mac Mini has no analog input), input level check.
  - macOS: disable sleep, restart after power loss, automatic login of the capture user, grant
    microphone access to the terminal/ffmpeg once.
  - Install FFmpeg (minimum version from phase 0), list devices
    (`ffmpeg -f avfoundation -list_devices true -i ""`), pick the index.
  - Key rotation from the editor admin page.
  - Troubleshooting: source shows offline (`LastAudioOn`), 401 (key), no transcript (service logs).

## Repository documentation

- `CLAUDE.md`: the `live-transcription` service, `live-audio` topic, ingest endpoint and that its key
  is header-only.
- `src/services/live-transcription/README.md`: configuration and local run.
- Update [README.md](README.md) status as phases land.

## Tasks

| Task | Rating |
| --- | --- |
| Wrapper script, plist, runbook | standard |
| Documentation updates | simple |
