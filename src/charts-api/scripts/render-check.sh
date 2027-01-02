#!/usr/bin/env bash
# Start a charts-api image and check that it draws charts for a caller with the key.
#
# Usage: render-check.sh <image>
#
# Requires bash, curl, docker and python3.
#
# Environment:
#   CHARTS_API_KEY        the caller key given to the container and sent as the X-Charts-Key
#                         header (at least 32 characters). When not set, a random key is made for
#                         this run. The key is never printed.
#   RENDER_CHECK_TIMEOUT  seconds to wait for the container (default 60).
#   RENDER_CHECK_OUTPUT   directory to keep the rendered PNG files in (default: not kept).
#
# Checks:
#   - the image does not start without CHARTS_API_KEY;
#   - GET /health answers 200 without the key;
#   - POST /base64/bar?width=600&height=400 with a labelled bar chart and the key answers 200 with
#     a data:image/png;base64 body, the PNG is 600x400, and the same chart with empty label text
#     gives a different image, so text is drawn;
#   - POST /base64/bar/?... (with a slash after the type) answers the same chart;
#   - a request without the key, or with another key, answers 401;
#   - any other path or method answers 404 with the key;
#   - a request over a limit answers 400 with a JSON body that names the limit.

set -euo pipefail

if [ $# -ne 1 ] || [ -z "$1" ]; then
  echo "Usage: $0 <image>" >&2
  exit 2
fi

IMAGE=$1
SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
FIXTURES="$SCRIPT_DIR/fixtures"
TIMEOUT=${RENDER_CHECK_TIMEOUT:-60}
WIDTH=600
HEIGHT=400

for tool in curl docker python3; do
  if ! command -v "$tool" >/dev/null 2>&1; then
    echo "FAIL: '$tool' is required." >&2
    exit 2
  fi
done

WORK_DIR="$(mktemp -d)"
CONTAINER="charts-render-check-$$-$(date +%s)"
NO_KEY_CONTAINER="$CONTAINER-no-key"
STARTED=false
NO_KEY_STARTED=false

cleanup() {
  if [ "$STARTED" = true ]; then
    docker rm -f "$CONTAINER" >/dev/null 2>&1 || true
  fi
  if [ "$NO_KEY_STARTED" = true ]; then
    docker rm -f "$NO_KEY_CONTAINER" >/dev/null 2>&1 || true
  fi
  rm -rf "$WORK_DIR"
}
trap cleanup EXIT

fail() {
  echo "FAIL: $*" >&2
  if [ "$STARTED" = true ]; then
    echo "--- container logs ($CONTAINER) ---" >&2
    docker logs "$CONTAINER" 2>&1 | tail -n 50 >&2 || true
  fi
  exit 1
}

pass() {
  echo "PASS: $*"
}

# The caller key of this run. A key that is not given is made here and kept out of the output.
if [ -z "${CHARTS_API_KEY:-}" ]; then
  CHARTS_API_KEY="$(python3 -c 'import secrets; print(secrets.token_urlsafe(48))')"
fi
export CHARTS_API_KEY

# Curl arguments for the caller key. The key goes through a file so it is not in the process list.
(umask 077 && printf 'X-Charts-Key: %s\n' "$CHARTS_API_KEY" >"$WORK_DIR/key-header")
KEY_ARGS=(-H "@$WORK_DIR/key-header")

# A key of the same form that is not the key of the container.
(umask 077 && python3 -c 'import secrets; print("X-Charts-Key: " + secrets.token_urlsafe(48))' >"$WORK_DIR/other-key-header")
OTHER_KEY_ARGS=(-H "@$WORK_DIR/other-key-header")

# The image must not start without the caller key.
echo "Starting $IMAGE as $NO_KEY_CONTAINER without CHARTS_API_KEY"
docker run -d --name "$NO_KEY_CONTAINER" -e PORT=8080 "$IMAGE" >/dev/null || fail "the container without a key could not be created."
NO_KEY_STARTED=true
deadline=$((SECONDS + TIMEOUT))
until [ "$(docker inspect -f '{{.State.Status}}' "$NO_KEY_CONTAINER" 2>/dev/null || echo unknown)" = "exited" ]; do
  if [ $SECONDS -ge $deadline ]; then
    fail "the container without CHARTS_API_KEY was still running after ${TIMEOUT}s."
  fi
  sleep 1
done
exit_code="$(docker inspect -f '{{.State.ExitCode}}' "$NO_KEY_CONTAINER")"
no_key_logs="$(docker logs "$NO_KEY_CONTAINER" 2>&1 || true)"
[ "$exit_code" != "0" ] || fail "the container without CHARTS_API_KEY exited with status 0."
case "$no_key_logs" in
  *"CHARTS_API_KEY is not set"*) ;;
  *) fail "the container without CHARTS_API_KEY did not say that the key is not set: $(printf '%s\n' "$no_key_logs" | tail -n 5)" ;;
esac
docker rm -f "$NO_KEY_CONTAINER" >/dev/null 2>&1 || true
NO_KEY_STARTED=false
pass "the image does not start without CHARTS_API_KEY (exit status $exit_code)"

PORT="$(python3 -c 'import socket; s = socket.socket(); s.bind(("127.0.0.1", 0)); print(s.getsockname()[1]); s.close()')"
BASE_URL="http://127.0.0.1:$PORT"

# The key is passed by name so the value is read from this environment, not the command line.
RUN_ARGS=(-d --name "$CONTAINER" -e PORT=8080 -e CHARTS_API_KEY -p "127.0.0.1:$PORT:8080")

echo "Starting $IMAGE as $CONTAINER on port $PORT"
docker run "${RUN_ARGS[@]}" "$IMAGE" >/dev/null || fail "the container did not start."
STARTED=true

# Wait for /health. The request carries no key.
deadline=$((SECONDS + TIMEOUT))
until [ "$(curl -s -o /dev/null -w '%{http_code}' "$BASE_URL/health" || true)" = "200" ]; do
  if [ "$(docker inspect -f '{{.State.Running}}' "$CONTAINER" 2>/dev/null || echo false)" != "true" ]; then
    fail "the container stopped before /health answered."
  fi
  if [ $SECONDS -ge $deadline ]; then
    fail "/health did not answer 200 within ${TIMEOUT}s."
  fi
  sleep 1
done
pass "/health answered 200 without the key"

# render <name> <type> <body file> [options file]
# Posts a chart with the key and writes the response to $WORK_DIR/<name>.txt; prints the HTTP status.
render() {
  local name=$1 type=$2 body=$3 options=${4:-}
  local url="$BASE_URL/base64/$type?width=$WIDTH&height=$HEIGHT"
  if [ -n "$options" ]; then
    url="$url&options=$(python3 -c 'import base64, sys, urllib.parse; print(urllib.parse.quote(base64.b64encode(open(sys.argv[1], "rb").read()).decode(), safe=""))' "$options")"
  fi
  curl -s -o "$WORK_DIR/$name.txt" -w '%{http_code}' \
    -H 'Content-Type: application/json' "${KEY_ARGS[@]}" \
    --data-binary "@$body" "$url" || true
}

# request <name> <method> <path and query> <key: with|without|other> [body file]
# Sends a request and writes the response to $WORK_DIR/<name>.txt; prints the HTTP status.
request() {
  local name=$1 method=$2 path=$3 key=$4 body=${5:-}
  local args=(-s -o "$WORK_DIR/$name.txt" -w '%{http_code}' -X "$method")
  case "$key" in
    with) args+=("${KEY_ARGS[@]}") ;;
    other) args+=("${OTHER_KEY_ARGS[@]}") ;;
    without) ;;
    *) echo "request: unknown key mode '$key'" >&2; return 2 ;;
  esac
  if [ -n "$body" ]; then
    args+=(-H 'Content-Type: application/json' --data-binary "@$body")
  fi
  curl "${args[@]}" "$BASE_URL$path" || true
}

# check_png <name>
# Checks the data URL prefix, decodes the PNG to $WORK_DIR/<name>.png and checks its dimensions.
check_png() {
  local name=$1
  python3 - "$WORK_DIR/$name.txt" "$WORK_DIR/$name.png" "$WIDTH" "$HEIGHT" <<'PY'
import base64, struct, sys

source, target, width, height = sys.argv[1], sys.argv[2], int(sys.argv[3]), int(sys.argv[4])
prefix = "data:image/png;base64,"
text = open(source, "r", encoding="utf-8", errors="replace").read().strip()
if not text.startswith(prefix):
    sys.exit(f"the body does not start with '{prefix}' (starts with {text[:60]!r}).")
try:
    data = base64.b64decode(text[len(prefix):], validate=True)
except Exception as error:
    sys.exit(f"the body is not valid base64: {error}.")
if data[:8] != b"\x89PNG\r\n\x1a\n" or data[12:16] != b"IHDR":
    sys.exit("the decoded body is not a PNG.")
w, h = struct.unpack(">II", data[16:24])
if (w, h) != (width, height):
    sys.exit(f"the PNG is {w}x{h}, expected {width}x{height}.")
open(target, "wb").write(data)
print(f"{w}x{h}, {len(data)} bytes")
PY
}

# check_error <name> <expected JSON>
# Checks that the response is exactly the JSON object given: an error body holds "error" and,
# when a value is named, "field", and nothing else.
check_error() {
  local name=$1 expected=$2
  python3 - "$WORK_DIR/$name.txt" "$expected" <<'PY'
import json, sys

text = open(sys.argv[1], "r", encoding="utf-8", errors="replace").read()
try:
    body = json.loads(text)
except Exception:
    sys.exit(f"the body is not JSON (starts with {text[:120]!r}).")
expected = json.loads(sys.argv[2])
if body != expected:
    sys.exit(f"the body is {json.dumps(body)[:300]}, expected {json.dumps(expected)}.")
print(json.dumps(body))
PY
}

# expect_error <description> <name> <expected status> <expected JSON> <request arguments...>
expect_error() {
  local description=$1 name=$2 expected_status=$3 expected_body=$4
  shift 4
  local status info
  status="$(request "$name" "$@")"
  [ "$status" = "$expected_status" ] || fail "$description answered HTTP $status, expected $expected_status: $(head -c 300 "$WORK_DIR/$name.txt" 2>/dev/null)"
  info="$(check_error "$name" "$expected_body" 2>&1)" || fail "$description: $info"
  pass "$description answered $expected_status $info"
}

BAR="$FIXTURES/bar-with-labels.json"
SIZE="width=$WIDTH&height=$HEIGHT"
UNAUTHORIZED='{"error": "unauthorized"}'
NOT_FOUND='{"error": "not found"}'

status="$(render bar-with-labels bar "$BAR")"
[ "$status" = "200" ] || fail "bar chart with labels answered HTTP $status, expected 200: $(head -c 300 "$WORK_DIR/bar-with-labels.txt" 2>/dev/null)"
pass "bar chart with labels and the key answered 200"
info="$(check_png bar-with-labels 2>&1)" || fail "bar chart with labels: $info"
pass "bar chart with labels is a PNG data URL, $info"

status="$(render bar-without-labels bar "$FIXTURES/bar-without-labels.json")"
[ "$status" = "200" ] || fail "bar chart without labels answered HTTP $status, expected 200: $(head -c 300 "$WORK_DIR/bar-without-labels.txt" 2>/dev/null)"
info="$(check_png bar-without-labels 2>&1)" || fail "bar chart without labels: $info"
pass "bar chart without labels is a PNG data URL, $info"

if cmp -s "$WORK_DIR/bar-with-labels.png" "$WORK_DIR/bar-without-labels.png"; then
  fail "the chart with labels and the chart without labels are the same image, so no text was drawn."
fi
pass "label text changes the image"

# The path with a slash after the type draws the same chart.
status="$(render bar-with-slash "bar/" "$BAR")"
[ "$status" = "200" ] || fail "POST /base64/bar/ answered HTTP $status, expected 200: $(head -c 300 "$WORK_DIR/bar-with-slash.txt" 2>/dev/null)"
info="$(check_png bar-with-slash 2>&1)" || fail "POST /base64/bar/: $info"
cmp -s "$WORK_DIR/bar-with-labels.png" "$WORK_DIR/bar-with-slash.png" \
  || fail "POST /base64/bar/ and POST /base64/bar drew different images."
pass "POST /base64/bar/ (with a slash after the type) answered the same chart, $info"

# The caller key is required for everything but /health.
expect_error "a chart request without the key" no-key 401 "$UNAUTHORIZED" POST "/base64/bar?$SIZE" without "$BAR"
expect_error "a chart request with another key" other-key 401 "$UNAUTHORIZED" POST "/base64/bar?$SIZE" other "$BAR"
expect_error "a chart request with a slash and no key" no-key-with-slash 401 "$UNAUTHORIZED" POST "/base64/bar/?$SIZE" without "$BAR"
expect_error "GET / without the key" no-key-root 401 "$UNAUTHORIZED" GET "/" without

# Only GET /health and POST /base64/:type are served.
expect_error "GET /base64/bar with the key" get-base64 404 "$NOT_FOUND" GET "/base64/bar?$SIZE" with
expect_error "POST /base64 with the key" post-base64 404 "$NOT_FOUND" POST "/base64?$SIZE" with "$BAR"
expect_error "POST /graph/bar with the key" post-graph 404 "$NOT_FOUND" POST "/graph/bar?$SIZE" with "$BAR"
expect_error "GET /graph with the key" get-graph 404 "$NOT_FOUND" GET "/graph?$SIZE" with
expect_error "POST /data with the key" post-data 404 "$NOT_FOUND" POST "/data" with "$BAR"

# A request over a limit, or one that cannot be read, is answered with a JSON body and no detail.
expect_error "a chart wider than the limit" over-width 400 \
  '{"error": "width: must be 4000 or less (limit maxWidth)", "field": "width"}' \
  POST "/base64/bar?width=4001&height=$HEIGHT" with "$BAR"
expect_error "a chart type that is not served" other-type 400 \
  '{"error": "type: must be one of: bar, bubble, doughnut, line, pie, polarArea, radar, scatter", "field": "type"}' \
  POST "/base64/table?$SIZE" with "$BAR"
expect_error "a body that is not JSON" not-json 400 \
  '{"error": "data: must be valid JSON", "field": "data"}' \
  POST "/base64/bar?$SIZE" with "$FIXTURES/not-json.txt"

[ "$(docker inspect -f '{{.State.Running}}' "$CONTAINER" 2>/dev/null || echo false)" = "true" ] \
  || fail "the container stopped during the checks."

if [ -n "${RENDER_CHECK_OUTPUT:-}" ]; then
  mkdir -p "$RENDER_CHECK_OUTPUT"
  cp "$WORK_DIR"/*.png "$RENDER_CHECK_OUTPUT"/
  echo "Saved the PNG files in $RENDER_CHECK_OUTPUT"
fi

echo "Render check passed for $IMAGE"
