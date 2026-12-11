#!/bin/bash
# Streams CAPTURE_URL to the Live Events ingest endpoint through live-ingest.sh.
#   CAPTURE_URL       the online audio source, e.g. https://.../stream.mp3
#   LIVE_INGEST_URL   the ingest endpoint (default: the local nginx, http://nginx:80/api/live/ingest);
#                     an OpenShift environment is https://<api host>/api/live/ingest
#   LIVE_INGEST_KEY   the live source's ingest key (Content Configuration > Live Sources)
set -euo pipefail
: "${CAPTURE_URL:?CAPTURE_URL is required}"
export LIVE_INGEST_URL="${LIVE_INGEST_URL:-http://nginx:80/api/live/ingest}"
: "${LIVE_INGEST_KEY:?LIVE_INGEST_KEY is required}"
case "$CAPTURE_URL" in
  *[[:space:]]*) echo "CAPTURE_URL must not contain spaces" >&2; exit 1 ;;
esac
echo "Capturing $CAPTURE_URL to $LIVE_INGEST_URL"

# A live stream already arrives in real time, so no -re. Reconnect when the stream drops;
# live-ingest.sh restarts FFmpeg if it exits anyway.
INPUT_ARGS="-reconnect 1 -reconnect_streamed 1 -reconnect_on_network_error 1 -reconnect_delay_max 10 -i $CAPTURE_URL" \
  exec /usr/local/bin/live-ingest.sh
