#!/bin/bash
# Streams live audio to the MMI API, for the Live Events feature.
# On the Mac Mini it captures the audio input (avfoundation); the local simulator overrides INPUT_ARGS.
#
# FFmpeg writes ~2 s HLS segments to a local spool folder, and an uploader PUTs each finished segment
# to the API with curl, in order, retrying until it is accepted. FFmpeg's own HTTP output uploads a
# segment once and drops it on any connection error, and the OpenShift router closes connections
# every 15-30 s (each router reload), which lost 3-6% of the audio.
#
# Configuration (environment, or a file named by LIVE_INGEST_CONFIG with KEY=value lines):
#   LIVE_INGEST_URL     https://<host>/api/live/ingest
#   LIVE_INGEST_KEY     the live source's ingest key (Editor > Admin > Live Sources); kept out of every command line
#   AUDIO_DEVICE        avfoundation audio device index (list with: ffmpeg -f avfoundation -list_devices true -i "")
#   SOX_DEVICE          Core Audio device name to record with sox instead (older macOS, whose FFmpeg has no
#                       avfoundation input); sox's raw audio is piped into FFmpeg
#   SEGMENT_SECONDS     segment length (default 2)
#   INPUT_ARGS          FFmpeg input arguments (default: the avfoundation audio device)
#   LIVE_INGEST_SPOOL   folder for segments waiting to upload (default: a per-user folder in TMPDIR)
#   MAX_BACKLOG_SECONDS audio kept while MMI cannot be reached (default 120); beyond it the oldest segments
#                       are dropped so the live transcript catches up when the connection returns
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
MAX_BACKLOG_SECONDS="${MAX_BACKLOG_SECONDS:-120}"
MAX_BACKLOG=$(( MAX_BACKLOG_SECONDS / SEGMENT_SECONDS ))
[ "$MAX_BACKLOG" -ge 1 ] || MAX_BACKLOG=1
SPOOL="${LIVE_INGEST_SPOOL:-${TMPDIR:-/tmp}/mmi-live-ingest-$(id -u)}"
SPOOL="${SPOOL%/}"
URL="${LIVE_INGEST_URL%/}"
# FFmpeg verifies the server's certificate. A statically linked FFmpeg (the macOS package) has its
# own OpenSSL, which looks for CA certificates where they were on the build machine; point it at
# the system bundle (macOS: /etc/ssl/cert.pem). SSL_CERT_FILE in the configuration overrides this.
# Only FFmpeg gets it: curl keeps its own CA bundle (see upload).
if [ -z "${SSL_CERT_FILE:-}" ] && [ -f /etc/ssl/cert.pem ]; then
  SSL_CERT_FILE=/etc/ssl/cert.pem
fi

log() { echo "$(date '+%Y-%m-%d %H:%M:%S') $*"; }

# Segments left from an earlier run belong to another moment (or another event): start empty.
mkdir -p "$SPOOL"
chmod 700 "$SPOOL"
rm -f "$SPOOL"/*.ts "$SPOOL"/*.tmp "$SPOOL"/*.m3u8 2>/dev/null || true

# stream <ffmpeg input arguments...> - encodes the input into HLS segments in the spool folder.
stream() {
  # epoch numbering keeps segment numbers increasing across restarts, so the server sees the gap.
  # temp_file: a segment is written as N.ts.tmp and renamed to N.ts once complete.
  env ${SSL_CERT_FILE:+SSL_CERT_FILE="$SSL_CERT_FILE"} \
    ffmpeg -hide_banner -loglevel warning "$@" \
    -vn -ac 1 -ar 48000 -c:a aac -b:a 64k \
    -f hls -hls_time "$SEGMENT_SECONDS" -hls_list_size 5 -hls_segment_type mpegts \
    -hls_start_number_source epoch -hls_flags omit_endlist+temp_file \
    -hls_segment_filename "$SPOOL/%d.ts" \
    "$SPOOL/playlist.m3u8"
}

# upload <segment number> - PUTs one segment; prints the HTTP status (000 when no response came back).
upload() {
  # The key goes to curl on stdin (-K -), never on its command line. curl uses its own CA bundle,
  # the one the installers' key check already proved works.
  printf 'header = "X-Live-Ingest-Key: %s"\n' "$LIVE_INGEST_KEY" | (
    unset SSL_CERT_FILE
    curl -sS -K - -X PUT -H 'Content-Type: video/mp2t' \
      --data-binary "@$SPOOL/$1.ts" --connect-timeout 5 --max-time 20 \
      -o /dev/null -w '%{http_code}' "$URL/segments/$1.ts" 2>/dev/null
  ) || true
}

# segments - the numbers of the spooled segments, oldest first, newest (possibly in progress) last.
segments() {
  ls "$SPOOL" 2>/dev/null | sed -n -e 's/^\([0-9][0-9]*\)\.ts$/\1/p' -e 's/^\([0-9][0-9]*\)\.ts\.tmp$/\1/p' | sort -n -u
}

# uploader - uploads finished segments in order, retrying each until the API takes it.
uploader() {
  local backoff=1 failing=0 last_error=0 now numbers newest finished count n status
  while true; do
    numbers=$(segments)
    newest=$(echo "$numbers" | tail -n 1)
    # A segment is finished once a newer one exists (temp_file renames it at that moment; this also
    # holds for an FFmpeg without temp_file support for segments).
    finished=$(echo "$numbers" | awk -v newest="$newest" 'NF && $1 != newest')
    count=$(echo "$finished" | awk 'NF' | wc -l | tr -d ' ')
    if [ "$count" -gt "$MAX_BACKLOG" ]; then
      for n in $(echo "$finished" | head -n $(( count - MAX_BACKLOG ))); do rm -f "$SPOOL/$n.ts"; done
      log "dropped $(( count - MAX_BACKLOG )) segments: more than ${MAX_BACKLOG_SECONDS}s of audio waiting to upload"
      finished=$(echo "$finished" | tail -n "$MAX_BACKLOG")
    fi
    for n in $finished; do
      [ -f "$SPOOL/$n.ts" ] || continue
      status=$(upload "$n")
      case "$status" in
        2??)
          rm -f "$SPOOL/$n.ts"
          if [ "$failing" -gt 0 ]; then log "uploads resumed after $failing failed attempts"; fi
          backoff=1 failing=0
          ;;
        400|404|413)
          # The API will never take this segment: skip it rather than block the ones behind it.
          rm -f "$SPOOL/$n.ts"
          log "segment $n rejected by the server (HTTP $status); skipped"
          ;;
        *)
          # 000 (connection lost or no response), 401 (key replaced), 429, 5xx: keep it and retry.
          failing=$(( failing + 1 ))
          now=$(date +%s)
          if [ "$failing" -eq 1 ] || [ $(( now - last_error )) -ge 60 ]; then
            case "$status" in
              000) log "upload of segment $n failed (no response from $URL); retrying" ;;
              401) log "upload of segment $n failed: the server rejected the key (HTTP 401); retrying" ;;
              *) log "upload of segment $n failed (HTTP $status); retrying" ;;
            esac
            last_error=$now
          fi
          sleep "$backoff"
          [ "$backoff" -ge 4 ] || backoff=$(( backoff * 2 ))
          continue 2
          ;;
      esac
    done
    sleep 0.5
  done
}

uploader &
UPLOADER=$!

# Ctrl-C or a stop request ends the capture and the uploader. FFmpeg handles SIGINT itself and exits
# normally, so without this the loop below would just restart it.
trap 'kill "$UPLOADER" 2>/dev/null || true; echo "capture stopped"; exit 0' INT TERM

log "capturing to $URL (spool $SPOOL)"
while true; do
  if [ -n "${SOX_DEVICE:-}" ]; then
    # 48 kHz mono 16-bit PCM from Core Audio. When either side stops, the other gets EOF or SIGPIPE.
    sox -q -t coreaudio "$SOX_DEVICE" -t raw -r 48000 -c 1 -b 16 -e signed-integer - |
      stream -f s16le -ar 48000 -ac 1 -i pipe:0 || true
  else
    # shellcheck disable=SC2086 # INPUT_ARGS is a list of arguments
    stream $INPUT_ARGS || true
  fi
  kill -0 "$UPLOADER" 2>/dev/null || { uploader & UPLOADER=$!; }
  log "ffmpeg stopped; restarting in 5 seconds"
  sleep 5
done
