#!/bin/bash
# Streams live audio to the MMI API, for the Live Events feature.
# On the Mac Mini it captures the audio input (avfoundation); the local simulator overrides INPUT_ARGS.
#
# Configuration (environment, or a file named by LIVE_INGEST_CONFIG with KEY=value lines):
#   LIVE_INGEST_URL     https://<host>/api/live/ingest
#   LIVE_INGEST_KEY     the live source's ingest key (Editor > Admin > Live Sources); keep it out of the command line
#   AUDIO_DEVICE        avfoundation audio device index (list with: ffmpeg -f avfoundation -list_devices true -i "")
#   SEGMENT_SECONDS     segment length (default 2)
#   INPUT_ARGS          FFmpeg input arguments (default: the avfoundation audio device)
#   HTTP_PERSISTENT     0 for a new HTTPS connection per upload (default; OpenShift drops reused ones), 1 to reuse one
set -euo pipefail
if [ -n "${LIVE_INGEST_CONFIG:-}" ] && [ -f "$LIVE_INGEST_CONFIG" ]; then
  set -a
  # shellcheck disable=SC1090 # the configuration file is chosen at run time
  . "$LIVE_INGEST_CONFIG"
  set +a
fi
: "${LIVE_INGEST_URL:?LIVE_INGEST_URL is required}"
: "${LIVE_INGEST_KEY:?LIVE_INGEST_KEY is required}"
SEGMENT_SECONDS="${SEGMENT_SECONDS:-2}"
INPUT_ARGS="${INPUT_ARGS:--f avfoundation -i :${AUDIO_DEVICE:-0}}"
HTTP_PERSISTENT="${HTTP_PERSISTENT:-0}"
URL="${LIVE_INGEST_URL%/}"

while true; do
  # epoch numbering keeps segment numbers increasing across restarts, so the server sees the gap.
  # shellcheck disable=SC2086
  ffmpeg -hide_banner -loglevel warning $INPUT_ARGS \
    -vn -ac 1 -ar 48000 -c:a aac -b:a 64k \
    -f hls -hls_time "$SEGMENT_SECONDS" -hls_list_size 5 -hls_segment_type mpegts \
    -hls_start_number_source epoch -hls_flags omit_endlist \
    -method PUT -http_persistent "$HTTP_PERSISTENT" -ignore_io_errors 1 \
    -headers "X-Live-Ingest-Key: ${LIVE_INGEST_KEY}"$'\r\n' \
    -hls_segment_filename "${URL}/segments/%d.ts" \
    "${URL}/playlist.m3u8" || true
  echo "ffmpeg stopped; restarting in 5 seconds"
  sleep 5
done
