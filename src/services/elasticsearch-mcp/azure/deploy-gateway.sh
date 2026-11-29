#!/usr/bin/env bash
# Adds (or updates) the gateway sidecar on the elasticsearch-mcp Azure Container App and moves
# ingress to it. Idempotent: run it again to roll out a new gateway image or a new API key.
#
#   MCP_API_KEY=<key> ./deploy-gateway.sh            # apply
#   MCP_API_KEY=<key> ./deploy-gateway.sh --dry-run  # print the change only
#
# Requires `az login` with Contributor (or Container Apps Contributor) on the resource group.
# See ../README.md for the full procedure, including the Foundry connection that must carry the
# same key (foundry-connection.sh).
set -euo pipefail

SUBSCRIPTION="${SUBSCRIPTION:-cfaa6c38-0df0-4a7d-bb3a-ddebabb11188}"
RESOURCE_GROUP="${RESOURCE_GROUP:-Media-Monitoring-Insights}"
APP_NAME="${APP_NAME:-elasticsearch-mcp}"
GATEWAY_IMAGE="${GATEWAY_IMAGE:-bcgov-c4awhwfpcremdbga.azurecr.io/elasticsearch-mcp:gateway-1.0.0}"
API_VERSION="2025-01-01"
DRY_RUN=false
[[ "${1:-}" == "--dry-run" ]] && DRY_RUN=true

if [[ -z "${MCP_API_KEY:-}" ]]; then
    echo "MCP_API_KEY is required (generate one with: openssl rand -hex 32)." >&2
    exit 1
fi
if [[ ! "$MCP_API_KEY" =~ ^[A-Za-z0-9._~-]{32,}$ ]]; then
    echo "MCP_API_KEY must be at least 32 characters of [A-Za-z0-9._~-] (openssl rand -hex 32)." >&2
    exit 1
fi

APP_ID="/subscriptions/$SUBSCRIPTION/resourceGroups/$RESOURCE_GROUP/providers/Microsoft.App/containerApps/$APP_NAME"
URL="https://management.azure.com$APP_ID?api-version=$API_VERSION"

current="$(az rest --method get --url "$URL")"

# The patch keeps the Elastic server container as it is (image, command, ES_URL, ES_API_KEY),
# binds it to localhost so only the gateway can reach it, adds the gateway container, and points
# ingress at the gateway. Secrets and registries are not part of the patch and stay as they are.
patch="$(CURRENT="$current" GATEWAY_IMAGE="$GATEWAY_IMAGE" python3 - <<'EOF'
import json, os
app = json.loads(os.environ["CURRENT"])
containers = app["properties"]["template"]["containers"]
server = next(c for c in containers if c["name"] != "gateway")
env = [e for e in server.get("env", []) if e["name"] != "HTTP_ADDRESS"]
env.append({"name": "HTTP_ADDRESS", "value": "127.0.0.1:8080"})
server["env"] = env
gateway = {
    "name": "gateway",
    "image": os.environ["GATEWAY_IMAGE"],
    "env": [
        {"name": "MCP_UPSTREAM", "value": "localhost:8080"},
        {"name": "MCP_API_KEY", "secretRef": "mcpapikey"},
    ],
    "resources": {"cpu": 0.25, "memory": "0.5Gi"},
    "probes": [
        {"type": "Liveness", "httpGet": {"path": "/ping", "port": 8081}, "periodSeconds": 30},
        {"type": "Readiness", "httpGet": {"path": "/ping", "port": 8081}, "periodSeconds": 10},
    ],
}
ingress = app["properties"]["configuration"]["ingress"]
ingress["targetPort"] = 8081
print(json.dumps({
    "properties": {
        "configuration": {"ingress": ingress},
        "template": {"containers": [server, gateway]},
    }
}))
EOF
)"

echo "Ingress target port: $(echo "$current" | python3 -c 'import sys,json;print(json.load(sys.stdin)["properties"]["configuration"]["ingress"]["targetPort"])') -> 8081"
echo "Containers after the change:"
echo "$patch" | python3 -c '
import sys, json
for c in json.load(sys.stdin)["properties"]["template"]["containers"]:
    print("  -", c["name"], c["image"], [e["name"] for e in c.get("env", [])])'

if $DRY_RUN; then
    echo "Dry run: nothing changed."
    exit 0
fi

# The secret first, so the new revision can read it. Container Apps keeps existing secrets.
az containerapp secret set --name "$APP_NAME" --resource-group "$RESOURCE_GROUP" \
    --subscription "$SUBSCRIPTION" --secrets "mcpapikey=$MCP_API_KEY" --output none

az rest --method patch --url "$URL" --body "$patch" --output none

echo "Waiting for the new revision..."
for _ in $(seq 1 60); do
    sleep 5
    app="$(az containerapp show --name "$APP_NAME" --resource-group "$RESOURCE_GROUP" \
        --subscription "$SUBSCRIPTION" --output json)"
    state="$(echo "$app" | python3 -c '
import sys, json
p = json.load(sys.stdin)["properties"]
ready = p.get("latestRevisionName") == p.get("latestReadyRevisionName")
print("Ready" if p["provisioningState"] == "Succeeded" and ready else p["provisioningState"])')"
    [[ "$state" == "Ready" ]] && break
    [[ "$state" == "Failed" ]] && { echo "Provisioning failed." >&2; exit 1; }
done

fqdn="$(az containerapp show --name "$APP_NAME" --resource-group "$RESOURCE_GROUP" \
    --subscription "$SUBSCRIPTION" --query properties.configuration.ingress.fqdn -o tsv)"
echo "Deployed. Verify with: MCP_URL=https://$fqdn/mcp MCP_API_KEY=... ./verify.sh"
