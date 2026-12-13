#!/bin/bash
# Usage (environment):
#   LIVE_INGEST_URL   base URL of the ingest endpoint, e.g. http://nginx:8080/api/live/ingest
#   LIVE_INGEST_KEY   the live source's ingest key
#   SAMPLE_FILE       optional audio file to stream; otherwise speech is generated from /sample/sample.txt
set -euo pipefail
: "${LIVE_INGEST_URL:?LIVE_INGEST_URL is required}"
: "${LIVE_INGEST_KEY:?LIVE_INGEST_KEY is required}"

SAMPLE="${SAMPLE_FILE:-}"
if [ -z "$SAMPLE" ] || [ ! -f "$SAMPLE" ]; then
  SAMPLE=/tmp/sample.wav
  # Generate speech with a short pause between sentences.
  espeak-ng -v en-us -s 150 -g 8 -f /sample/sample.txt -w "$SAMPLE"
fi
echo "Streaming $SAMPLE to $LIVE_INGEST_URL"

# Same muxer settings the Mac uses (see live-ingest.sh), with the file as the input instead of the microphone.
INPUT_ARGS="-re -stream_loop -1 -i $SAMPLE" exec /usr/local/bin/live-ingest.sh
