#!/usr/bin/env bash
# Points the Foundry project connection used by the agent at the gateway, with the API key, and
# limits the agent's MCP tools to the ones that work (get_mappings cannot decode the content
# index mapping; a failing tool call ends the whole response).
#
#   MCP_API_KEY=<key> ./foundry-connection.sh            # apply
#   MCP_API_KEY=<key> ./foundry-connection.sh --dry-run  # print the change only
#
# Requires `az login` with Azure AI Administrator (or Owner) on the Foundry account.
set -euo pipefail

SUBSCRIPTION="${SUBSCRIPTION:-cfaa6c38-0df0-4a7d-bb3a-ddebabb11188}"
RESOURCE_GROUP="${RESOURCE_GROUP:-Media-Monitoring-Insights}"
ACCOUNT="${ACCOUNT:-mmi-ai-foundry-east-us-2}"
PROJECT="${PROJECT:-mmi-ai-foundry}"
CONNECTION="${CONNECTION:-mmi-elasticsearch-prod}"
AGENT="${AGENT:-search}"
MCP_URL="${MCP_URL:-https://elasticsearch-mcp.delightfultree-da86a746.canadacentral.azurecontainerapps.io/mcp}"
ALLOWED_TOOLS="${ALLOWED_TOOLS:-list_indices,search,esql,get_shards}"
DRY_RUN=false
[[ "${1:-}" == "--dry-run" ]] && DRY_RUN=true

if [[ -z "${MCP_API_KEY:-}" ]]; then
    echo "MCP_API_KEY is required: the same key the gateway was deployed with." >&2
    exit 1
fi

ACCOUNT_ID="/subscriptions/$SUBSCRIPTION/resourceGroups/$RESOURCE_GROUP/providers/Microsoft.CognitiveServices/accounts/$ACCOUNT"
CONNECTION_URL="https://management.azure.com$ACCOUNT_ID/projects/$PROJECT/connections/$CONNECTION?api-version=2025-06-01"
PROJECT_ENDPOINT="https://$ACCOUNT.services.ai.azure.com/api/projects/$PROJECT"

connection="$(MCP_URL="$MCP_URL" MCP_API_KEY="$MCP_API_KEY" python3 -c '
import json, os
print(json.dumps({"properties": {
    "category": "RemoteTool",
    "authType": "CustomKeys",
    "target": os.environ["MCP_URL"],
    "metadata": {"type": "custom_MCP"},
    "credentials": {"keys": {"X-Api-Key": os.environ["MCP_API_KEY"]}},
}}))')"

# The agent's latest definition with only the MCP tool's allowed_tools changed.
token="$(az account get-access-token --resource https://ai.azure.com --query accessToken -o tsv)"
agent="$(curl -sf -H "Authorization: Bearer $token" "$PROJECT_ENDPOINT/agents/$AGENT?api-version=v1")"
version="$(AGENT_JSON="$agent" CONNECTION="$CONNECTION" ALLOWED_TOOLS="$ALLOWED_TOOLS" python3 -c '
import json, os
latest = json.loads(os.environ["AGENT_JSON"])["versions"]["latest"]
definition = latest["definition"]
for tool in definition.get("tools", []):
    if tool.get("type") == "mcp" and tool.get("project_connection_id") == os.environ["CONNECTION"]:
        tool["allowed_tools"] = os.environ["ALLOWED_TOOLS"].split(",")
        tool["require_approval"] = "never"
body = {"definition": definition}
if latest.get("description"): body["description"] = latest["description"]
if latest.get("metadata"): body["metadata"] = latest["metadata"]
print(json.dumps(body))')"

echo "Connection $CONNECTION -> CustomKeys (X-Api-Key), target $MCP_URL"
echo "Agent $AGENT: new version with MCP allowed_tools = $ALLOWED_TOOLS"
if $DRY_RUN; then
    echo "$version" | python3 -c 'import sys,json;d=json.load(sys.stdin)["definition"];print(json.dumps(d.get("tools"),indent=2))'
    echo "Dry run: nothing changed."
    exit 0
fi

az rest --method put --url "$CONNECTION_URL" --body "$connection" --output none
curl -sf -X POST -H "Authorization: Bearer $token" -H "Content-Type: application/json" \
    "$PROJECT_ENDPOINT/agents/$AGENT/versions?api-version=v1" --data "$version" \
    | python3 -c 'import sys,json;print("Agent version created:", json.load(sys.stdin)["id"])'
