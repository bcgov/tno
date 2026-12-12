# Live Events capture (Mac Mini)

Streams the audio of BC Legislature sittings, scrums and other official events to MMI for
[Live Events](../../../docs/planning/live-events/README.md). FFmpeg captures the Mac's audio input
into 2-second AAC segments in a local spool folder, and `curl` uploads each over HTTPS (port 443)
to the API, authenticated by the live source's ingest key. A failed upload is retried, in order,
until the API accepts it; while MMI cannot be reached, up to 2 minutes of audio wait (then the
oldest is dropped so the live transcript catches up). The server decides what is used: audio is only stored and transcribed while
an editor has a live event running for the source.

| File | Purpose |
| --- | --- |
| `live-ingest.sh` | Runs FFmpeg (restarted if it stops) and the uploader that retries each segment |
| `live-ingest.conf.example` | Configuration (URL, key, audio device) |
| `ca.bcgov.mmi.live-ingest.plist` | launchd agent that keeps it running |
| `simulator/` | Local development stand-in for the Mac (Docker), see below |

## Client package (recommended)

`package/build-package.sh` builds `dist/live-ingest/MMI-Live-Ingest-<date>-<commit>.zip`, a package
to hand to the client. It contains a double-clickable `Install MMI Live Ingest.command`, this
`live-ingest.sh`, FFmpeg for Apple Silicon and Intel (Martin Riedl's signed static builds, pinned by
URL and SHA-256), a client `README.txt` and the FFmpeg GPLv3 licence and source notice.

The installer needs no administrator password and macOS 12 or later. It checks the Mac,
installs FFmpeg and the capture script under `~/Library/Application Support/MMI Live Ingest`
(after verifying FFmpeg's checksum and Developer ID signature), and asks for:

1. the environment (production, test, development or another address);
2. the ingest key, which it checks with a playlist upload the API authenticates and ignores;
3. the audio input, from the list FFmpeg reports.

It then records five seconds (which triggers the microphone permission prompt and reports the
level), writes the configuration (mode 600) and a launch agent that runs the capture under
`caffeinate -i`, and starts it. Running the installer again shows the status and offers to
reconfigure, update, restart, stop or uninstall.

To update FFmpeg, change the URLs and the four SHA-256 values at the top of `build-package.sh`.

## Package for older Macs (OS X 10.7 to macOS 11)

The standard package's FFmpeg needs macOS 12. `package-legacy/build-package.sh` builds
`MMI-Live-Ingest-Older-Mac-<date>-<commit>.zip` for Macs that cannot be upgraded. Those macOS
versions cannot reach MMI with their own TLS, and MacPorts' FFmpeg has no avfoundation input on
Lion, so its installer:

1. requires Apple's Command Line Tools (10.7/10.8: a manual download with an Apple ID);
2. installs the bundled MacPorts installer for that macOS version (pinned SHA-256), then
   `port install ffmpeg sox curl curl-ca-bundle` (administrator password; MacPorts needs rsync,
   TCP 873, for `selfupdate`);
3. configures the environment, key and a Core Audio input listed by `sox`, which records it
   (`SOX_DEVICE`); `live-ingest.sh` pipes sox's raw PCM into FFmpeg;
4. optionally turns off sleep and turns on restart after a power failure (`pmset`), then
   installs the launch agent with `launchctl load`.

These macOS versions get no security updates; replace the Mac when possible.

## Set up the Mac Mini by hand

1. **Hardware.** Connect the feed (mixer / line out) to the audio input. Mac Minis from 2018 on
   have no analog input; use a USB audio interface.
2. **macOS.**
   - Energy: never sleep, start up automatically after a power failure.
   - Create a standard user for capture and turn on automatic login for it.
3. **FFmpeg.** `brew install ffmpeg` (version 4.3 or later; check with `ffmpeg -version`).
4. **Files.** Copy this folder to `/usr/local/mmi-live-ingest`, create `logs/`, then
   `cp live-ingest.conf.example live-ingest.conf && chmod 600 live-ingest.conf`.
5. **Ingest key.** In the editor: *Content Configuration > Live Sources*, add a source for this
   Mac. The key is shown once; put it in `live-ingest.conf`. Use *Replace ingest key* if it is lost
   or exposed (the old key stops working immediately).
6. **Audio device.** `ffmpeg -f avfoundation -list_devices true -i ""` and set `AUDIO_DEVICE`.
7. **Microphone permission.** Run `LIVE_INGEST_CONFIG=/usr/local/mmi-live-ingest/live-ingest.conf
   /usr/local/mmi-live-ingest/live-ingest.sh` once from Terminal as the capture user and allow
   microphone access when macOS asks.
8. **Start it.** Install the launchd agent (instructions at the top of the plist).

The Mac streams continuously. Editors start and stop events in *Content > Live Events*; the
source's *Last audio* time on the Live Sources page shows whether the Mac is sending.

## Troubleshooting

| Symptom | Check |
| --- | --- |
| Last audio is old | `logs/live-ingest.log`; network/proxy to the MMI host on 443 |
| `upload of segment … failed` in the log | Brief ones are normal (the router closes connections); `uploads resumed` follows. Repeated `no response`: network/proxy to the MMI host |
| `dropped N segments` in the log | MMI was unreachable for more than `MAX_BACKLOG_SECONDS` (default 120) |
| HTTP 401 in the log | The key is wrong or was replaced; the source is disabled |
| HTTP 429 | More uploads than `LiveEvents:MaxSegmentsPerMinute` (check `SEGMENT_SECONDS`) |
| Audio plays but no transcript | `live-transcription-service` logs; Azure Speech key and region |
| Event stopped by itself | The service stops an event after `SilenceTimeoutSeconds` without audio or after `MaxDurationMinutes` |

## Local development (no Mac)

The `live-ingest-simulator` compose service builds `simulator/`: it generates speech from
`simulator/sample.txt` (or streams `SAMPLE_FILE`) and runs `live-ingest.sh` against the local
nginx, exactly as the Mac would.

```bash
# 1. Add a live source in the editor (Content Configuration > Live Sources) and copy its key.
echo "LIVE_INGEST_KEY=<key>" > src/tools/live-ingest/simulator/.env
# 2. Start it (profile live-simulator).
docker compose -f docker-compose.yml -f docker-compose.override.yml \
  -f dependencies/kafka/docker-compose.yml -f src/services/docker-compose.yml \
  --profile live-simulator up -d --build live-ingest-simulator
```

To stream a real online station instead of generated speech, use the `capture` service
([`src/services/capture`](../../services/capture/README.md)).

Locally the `live-transcription` service recognizes speech offline with Vosk
(`Service__Recognizer=Vosk`) because there is no Azure Speech key, and audio is stored in the
`tno-live-data` volume because there is no S3.
