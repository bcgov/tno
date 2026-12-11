#!/bin/bash
# Streams live audio to the MMI API, for the Live Events feature.
# On the Mac Mini it captures the audio input (avfoundation); the local simulator overrides INPUT_ARGS.
#
# Configuration (environment, or a file named by LIVE_INGEST_CONFIG with KEY=value lines):
#   LIVE_INGEST_URL     https://<host>/api/live/ingest
#   LIVE_INGEST_KEY     the live source's ingest key (Editor > Admin > Live Sources); keep it out of the command line
#   AUDIO_DEVICE        avfoundation audio device index (list with: ffmpeg -f avfoundation -list_devices true -i "")
#   SOX_DEVICE          Core Audio device name to record with sox instead (older macOS, whose FFmpeg has no
#                       avfoundation input); sox's raw audio is piped into FFmpeg
#   SEGMENT_SECONDS     segment length (default 2)
#   INPUT_ARGS          FFmpeg input arguments (default: the avfoundation audio device)
#   HTTP_PERSISTENT     1 to reuse one connection for the uploads (default), 0 for a new one each time. With 0
#                       FFmpeg closes without waiting for the reply: nginx then drops the upload (499), so use 0
#                       only when the route reaches the API directly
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
HTTP_PERSISTENT="${HTTP_PERSISTENT:-1}"
URL="${LIVE_INGEST_URL%/}"
# FFmpeg verifies the server's certificate. A statically linked FFmpeg (the macOS package) has its
# own OpenSSL, which looks for CA certificates where they were on the build machine; point it at
# the system bundle (macOS: /etc/ssl/cert.pem). SSL_CERT_FILE in the configuration overrides this.
if [ -z "${SSL_CERT_FILE:-}" ] && [ -f /etc/ssl/cert.pem ]; then
  export SSL_CERT_FILE=/etc/ssl/cert.pem
fi

# stream <ffmpeg input arguments...> - encodes the input and uploads it as HLS segments.
stream() {
  # epoch numbering keeps segment numbers increasing across restarts, so the server sees the gap.
  ffmpeg -hide_banner -loglevel warning "$@" \
    -vn -ac 1 -ar 48000 -c:a aac -b:a 64k \
    -f hls -hls_time "$SEGMENT_SECONDS" -hls_list_size 5 -hls_segment_type mpegts \
    -hls_start_number_source epoch -hls_flags omit_endlist \
    -method PUT -http_persistent "$HTTP_PERSISTENT" -ignore_io_errors 1 \
    -headers "X-Live-Ingest-Key: ${LIVE_INGEST_KEY}"$'\r\n' \
    -hls_segment_filename "${URL}/segments/%d.ts" \
    "${URL}/playlist.m3u8"
}

# Ctrl-C or a stop request ends the capture. FFmpeg handles SIGINT itself and exits normally, so
# without this the loop below would just restart it.
trap 'echo "capture stopped"; exit 0' INT TERM

while true; do
  if [ -n "${SOX_DEVICE:-}" ]; then
    # 48 kHz mono 16-bit PCM from Core Audio. When either side stops, the other gets EOF or SIGPIPE.
    sox -q -t coreaudio "$SOX_DEVICE" -t raw -r 48000 -c 1 -b 16 -e signed-integer - |
      stream -f s16le -ar 48000 -ac 1 -i pipe:0 || true
  else
    # shellcheck disable=SC2086 # INPUT_ARGS is a list of arguments
    stream $INPUT_ARGS || true
  fi
  echo "ffmpeg stopped; restarting in 5 seconds"
  sleep 5
done
