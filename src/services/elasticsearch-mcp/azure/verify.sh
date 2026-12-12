#!/usr/bin/env bash
# Checks a gateway deployment the way Azure AI Foundry uses it.
#
#   MCP_URL=https://<fqdn>/mcp MCP_API_KEY=<key> ./verify.sh
#   MCP_URL=http://localhost:40038/mcp MCP_API_KEY=<key> ./verify.sh   # local docker
set -uo pipefail

: "${MCP_URL:?MCP_URL is required, e.g. http://localhost:40038/mcp}"
KEY="${MCP_API_KEY:-}"
BASE="${MCP_URL%/mcp}"
failures=0

check() { # name expected actual
    if [[ "$3" == "$2" ]]; then echo "ok    $1 ($3)"; else echo "FAIL  $1: expected $2, got $3"; failures=$((failures + 1)); fi
}
post() { # body [extra curl args...]
    local body="$1"; shift
    curl -s -o /tmp/mcp-verify.out -w '%{http_code}' --max-time 60 -X POST "$MCP_URL" \
        -H 'Content-Type: application/json' -H 'Accept: application/json, text/event-stream' "$@" -d "$body"
}
auth=()
[[ -n "$KEY" ]] && auth=(-H "X-Api-Key: $KEY")

check "ping" 200 "$(curl -s -o /dev/null -w '%{http_code}' --max-time 20 "$BASE/ping")"
if [[ -n "$KEY" ]]; then
    check "no key is rejected" 401 "$(post '{"jsonrpc":"2.0","id":1,"method":"tools/list"}')"
fi
check "GET /mcp is 405, not 401" 405 "$(curl -s -o /dev/null -w '%{http_code}' --max-time 20 "${auth[@]}" "$MCP_URL")"
check "server/discover answered" 200 "$(post '{"jsonrpc":"2.0","id":1,"method":"server/discover"}' "${auth[@]}" -H 'Mcp-Method: server/discover')"
grep -q '"code":-32601' /tmp/mcp-verify.out || { echo "FAIL  server/discover: no -32601 error"; failures=$((failures + 1)); }
check "initialize" 200 "$(post '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"verify","version":"1"}}}' "${auth[@]}")"
check "search content" 200 "$(post '{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"search","arguments":{"index":"content","query_body":{"size":1,"_source":["headline"],"query":{"match_all":{}}}}}}' "${auth[@]}")"
grep -q '"isError":false' /tmp/mcp-verify.out || { echo "FAIL  search: $(head -c 300 /tmp/mcp-verify.out)"; failures=$((failures + 1)); }

rm -f /tmp/mcp-verify.out
[[ $failures -eq 0 ]] && echo "All checks passed." || { echo "$failures check(s) failed."; exit 1; }
