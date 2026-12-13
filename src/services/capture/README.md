# Live Events capture (local)

**A local development tool** (never deployed). Streams an online audio source, such as an
internet radio station, to the [Live Events](../../../docs/planning/live-events/README.md) ingest
endpoint (local or an OpenShift environment) so you can test
live transcription, keyword alerts and the subscriber `/live-events/:id` page with real speech. In
production the Mac Mini does this from its audio input ([`src/tools/live-ingest`](../../tools/live-ingest/README.md)).

The image runs the Mac Mini's own `live-ingest.sh`, with FFmpeg reading `CAPTURE_URL` instead of
the microphone. It uploads 2-second AAC segments to `http://nginx:80/api/live/ingest` (or
`LIVE_INGEST_URL`), sending the key in the `X-Live-Ingest-Key` header, retries each failed upload,
and reconnects if the stream drops. Segments wait for upload in a `tmpfs` at `/tmp`.

It belongs to the `capture` profile only, so `main`, `all` and `service` never start it.

## Run it

1. In the editor, *Content Configuration > Live Sources*: add a source for the stream and copy its
   ingest key (it is shown once).
2. Create `src/services/capture/.env` (git-ignored):

   ```bash
   CAPTURE_URL=https://playerservices.streamtheworld.com/api/livestream-redirect/CBCVFM_CBC.mp3
   LIVE_INGEST_KEY=<the source's ingest key>
   ```

3. Start it, and check that the source's *Last audio* time updates:

   ```bash
   bash do docker up -n capture
   docker logs -f tno-capture
   ```

4. In the editor, *Content > Live Events*: create an event for the source and start it. Audio is
   only stored and transcribed while an event is live; the rest is discarded by the API.

Stop it with `bash do docker stop -n capture`. To capture a different station, change
`CAPTURE_URL` and run `bash do docker up -n capture` again. `CAPTURE_URL` can be any URL FFmpeg
reads (MP3/AAC stream, HLS playlist) but must not contain spaces.

`live-transcription` stops an event after 10 minutes without audio (`SilenceTimeoutSeconds`), so
stopping the capture eventually ends the event.

## Notes

- The container runs as uid 10001 with a read-only root filesystem and no capabilities.
- `LIVE_INGEST_URL` in `.env` sends the audio somewhere other than the local nginx, e.g. OpenShift
  DEV: `LIVE_INGEST_URL=https://tno-dev.apps.silver.devops.gov.bc.ca/api/live/ingest`. The key
  must then be one created in that environment (each environment has its own live sources).
- Respect the station's terms of use; this is for local testing only and is never deployed.
