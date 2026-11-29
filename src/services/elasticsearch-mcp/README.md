# Elasticsearch MCP Server

Gives the Azure AI Foundry `search` agent read access to the MMI Elasticsearch `content` index.
The subscriber app's `/ai` page sends prompts to the API (`POST /api/subscriber/ai/analyze`), the
API forwards them to the Foundry agent, and the agent queries Elasticsearch through this MCP server.

```
subscriber /ai ─► API AIController ─► Foundry agent "search" ─► gateway (nginx) ─► Elastic MCP server ─► Elasticsearch
                  (Azure__AI__* config)   project connection        :8081             localhost:8080
                                           mmi-elasticsearch-prod   API key check      (docker.elastic.co/mcp/elasticsearch)
```

Two containers make up the service:

| Container | Image | Role |
| --- | --- | --- |
| Elastic MCP server | `docker.elastic.co/mcp/elasticsearch:0.4.6` (ACR: `elasticsearch-mcp:0.4.6`) | Elastic's MCP server: `list_indices`, `search`, `esql`, `get_shards`, `get_mappings`. Deprecated by Elastic; 0.4.6 is the last release. |
| Gateway | `gateway/` (ACR: `elasticsearch-mcp:gateway-1.0.0`) | nginx in front of the server: makes it work with Foundry's MCP client and requires an API key. |

## Why the gateway exists

In November 2026 every `/ai` prompt started failing with
`HTTP 400 (invalid_request_error: tool_user_error)`. Foundry's MCP client had moved to a newer
handshake that Elastic's server (built on rmcp 0.2.1) does not understand:

1. Foundry first sends `POST /mcp` with `server/discover` (MCP protocol `2026-07-28`). The server
   cannot parse the unknown method and answers **HTTP 415** instead of a JSON-RPC
   "method not found" error.
2. Foundry then probes `GET /mcp` for a server-sent-events stream. The stateless server answers
   **HTTP 401** `Session ID is required`, which Foundry treats as fatal.

Foundry reports either failure only as `tool_user_error`, before any tool runs. The gateway answers
`server/discover` with JSON-RPC `-32601` and `GET`/`DELETE /mcp` with `405`, as the MCP
specification expects, and proxies everything else unchanged. Either answer alone is enough for
Foundry today; the gateway gives both.

The server also had no authentication: anyone with the URL could search production. The gateway
requires `X-Api-Key: <key>` (or `Authorization: Bearer <key>`) on `/mcp`, strips it before
proxying, and exposes only `/mcp` and `/ping`.

### Known limitation: `get_mappings`

`get_mappings` fails on the `content` index with JSON-RPC `-32603 error decoding response body`:
the server cannot parse an object field mapped with `"dynamic": "strict"` (the `analysis` field).
A failing tool call ends the whole Foundry response with `tool_user_error`, so the agent's MCP tool
is limited to `list_indices`, `search`, `esql` and `get_shards` (`allowed_tools`). The schema the
model needs is in `skills/mmi-search` (see [Agent instructions](#agent-instructions)).

Large `search` responses can fail the same way; the skill tells the model to keep `_source` and
`size` small.

## Run locally (docker)

The compose services are `elasticsearch-mcp` (port `40039`, the server itself) and
`elasticsearch-mcp-gateway` (port `40038`, what clients use).

1. Create `src/services/elasticsearch-mcp/.env` (git-ignored). For the local Elasticsearch use
   the credentials in `dependencies/elasticsearch/.env`:

   ```bash
   ES_URL=http://elastic:9200
   ES_USERNAME=<ELASTIC_USERNAME>
   ES_PASSWORD=<ELASTIC_PASSWORD>
   # Or an API key instead of username/password:
   # ES_API_KEY=<key>
   ```

   Pointing `ES_URL` at an Elastic Cloud deployment with `ES_API_KEY` works too, but that is
   production data: use it only when you mean to.

2. Optionally require a key on the local gateway by setting `ELASTICSEARCH_MCP_API_KEY` in the
   root `.env` (or the shell). Unset, the gateway accepts requests **without** a key and rejects
   requests that send one.

3. Start them:

   ```bash
   make up n="elastic elasticsearch-mcp elasticsearch-mcp-gateway"
   ```

4. Check them:

   ```bash
   MCP_URL=http://localhost:40038/mcp MCP_API_KEY=$ELASTICSEARCH_MCP_API_KEY \
     ./src/services/elasticsearch-mcp/azure/verify.sh
   ```

Foundry runs in Azure and cannot reach `localhost`. To test the whole `/ai` path against the local
stack, expose the gateway with a temporary tunnel (e.g. `cloudflared tunnel --url
http://127.0.0.1:40038`), create a temporary `CustomKeys` connection and agent version pointing
at the tunnel (same shape as [Configure Foundry](#4-configure-foundry)), set
`Azure__AI__DefaultAgentName` in `src/api/.env` to that agent, and recreate the API
(`make up n=api`). Delete the temporary agent and connection and restore the `.env` afterwards.

## Configuration

### Elastic MCP server

| Variable | Description |
| --- | --- |
| `ES_URL` | Elasticsearch URL. Production: `https://prod-mmi.es.ca-central-1.aws.elastic-cloud.com`. |
| `ES_API_KEY` | Elasticsearch API key (read-only role). Azure: secret `esapikey`. |
| `ES_USERNAME`, `ES_PASSWORD` | Basic auth, instead of `ES_API_KEY`. |
| `ES_SSL_SKIP_VERIFY` | `true` to skip TLS verification. Development only. |
| `HTTP_ADDRESS` | Listen address. The image's `CONTAINER_MODE=true` defaults to `0.0.0.0:8080`; Azure sets `127.0.0.1:8080` so only the gateway sidecar can reach it. |

The server takes no config file here (`--config` is not passed); everything is environment.

### Gateway

| Variable | Description |
| --- | --- |
| `MCP_UPSTREAM` | `host:port` of the server. Azure sidecar: `localhost:8080`. Compose: `elasticsearch-mcp:8080`. |
| `MCP_API_KEY` | Key callers must send. At least 32 characters of `[A-Za-z0-9._~-]` (`openssl rand -hex 32`). Empty disables the check (local only). Azure: secret `mcpapikey`. |

The gateway listens on `8081`. `/ping` needs no key (health probes).

### API (`src/api/.env`)

| Variable | Description |
| --- | --- |
| `Azure__AI__ProjectEndpoint` | `https://mmi-ai-foundry-east-us-2.services.ai.azure.com/api/projects/mmi-ai-foundry` |
| `Azure__AI__DefaultAgentName` | `search` |
| `Azure__AI__TenantId`, `Azure__AI__ClientId`, `Azure__AI__ClientSecret` | Service principal with **Azure AI User** (or Developer) on the Foundry project. See [Service principal](#service-principal-for-the-api). |
| `Azure__AI__DefaultSystemPrompt` | Prepended to every `/ai` prompt. |

## Deploy to Azure

Resources (subscription `cfaa6c38-0df0-4a7d-bb3a-ddebabb11188`, resource group
`Media-Monitoring-Insights`):

| Resource | Name |
| --- | --- |
| Container Apps environment | `elasticsearch-mcp-env` (canadacentral) |
| Container App | `elasticsearch-mcp` — `https://elasticsearch-mcp.delightfultree-da86a746.canadacentral.azurecontainerapps.io` |
| Container registry | `bcgov-c4awhwfpcremdbga.azurecr.io`, pull token `elasticsearch-mcp-pull` (scoped to the `elasticsearch-mcp` repository, so the gateway is published there as a tag) |
| Foundry account / project | `mmi-ai-foundry-east-us-2` / `mmi-ai-foundry` |
| Foundry connection | `mmi-elasticsearch-prod` |
| Foundry agent | `search` |

`az login` is required (Contributor on the resource group, Azure AI Administrator on the Foundry
account). If conditional access blocks `az login` on your machine, run the scripts from Azure
Cloud Shell.

### Update the existing deployment (adds the gateway)

Run these together: once the gateway is live it rejects Foundry until the connection carries the
key, so `/ai` is down between steps 2 and 3 (a minute or two).

```bash
cd src/services/elasticsearch-mcp

# 1. Build and push the gateway image (only when gateway/ changed; bump the tag).
az acr login --name bcgov
docker build -t bcgov-c4awhwfpcremdbga.azurecr.io/elasticsearch-mcp:gateway-1.0.0 gateway
docker push bcgov-c4awhwfpcremdbga.azurecr.io/elasticsearch-mcp:gateway-1.0.0

# Keep the key somewhere safe (e.g. the team's vault); both scripts need the same one.
export MCP_API_KEY=$(openssl rand -hex 32)

# 2. Add the gateway sidecar and move ingress to it (preview first).
./azure/deploy-gateway.sh --dry-run
./azure/deploy-gateway.sh

# 3. Put the key on the Foundry connection and limit the agent's MCP tools.
./azure/foundry-connection.sh --dry-run
./azure/foundry-connection.sh

# 4. Verify, then try a prompt on the subscriber /ai page.
MCP_URL=https://elasticsearch-mcp.delightfultree-da86a746.canadacentral.azurecontainerapps.io/mcp \
  ./azure/verify.sh
```

`deploy-gateway.sh` keeps the server container as it is (image, `ES_URL`, `ES_API_KEY` secret),
sets its `HTTP_ADDRESS` to `127.0.0.1:8080`, adds the `gateway` container with the `mcpapikey`
secret and `/ping` probes, and sets ingress `targetPort` to `8081`. Re-run it to roll out a new
gateway tag (`GATEWAY_IMAGE=...`) or rotate the key (then re-run `foundry-connection.sh` too).

`foundry-connection.sh` sets the connection to `CustomKeys` with header `X-Api-Key`, and creates a
new version of the `search` agent from its latest definition with the MCP tool's `allowed_tools`
set to `list_indices,search,esql,get_shards`. Foundry rejects keys placed in an agent's MCP
`headers`; they must come from a project connection.

### Deploy from scratch

1. **Images in ACR.**

   ```bash
   az acr login --name bcgov
   docker pull docker.elastic.co/mcp/elasticsearch:0.4.6
   docker tag docker.elastic.co/mcp/elasticsearch:0.4.6 bcgov-c4awhwfpcremdbga.azurecr.io/elasticsearch-mcp:0.4.6
   docker push bcgov-c4awhwfpcremdbga.azurecr.io/elasticsearch-mcp:0.4.6
   # Gateway: see step 1 above.
   ```

2. **Container Apps environment.**

   ```bash
   LAW_ID=$(az monitor log-analytics workspace show -g DefaultResourceGroup-CCA \
     --workspace-name log-analytic-workspace --query customerId -o tsv)
   LAW_KEY=$(az monitor log-analytics workspace get-shared-keys -g DefaultResourceGroup-CCA \
     --workspace-name log-analytic-workspace --query primarySharedKey -o tsv)

   az containerapp env create --name elasticsearch-mcp-env -g Media-Monitoring-Insights \
     --location canadacentral --logs-workspace-id "$LAW_ID" --logs-workspace-key "$LAW_KEY"
   ```

3. **ACR pull token** scoped to the `elasticsearch-mcp` repository.

   ```bash
   az acr token create --name elasticsearch-mcp-pull --registry bcgov \
     --repository elasticsearch-mcp content/read
   TOKEN_PASS=$(az acr token credential generate --name elasticsearch-mcp-pull --registry bcgov \
     --password1 --query "passwords[0].value" -o tsv)
   ```

4. **Container App with the server only**, then add the gateway with the update procedure above.
   `ES_API_KEY` is an Elasticsearch API key with read access to the content indices.

   ```bash
   az containerapp create \
     --name elasticsearch-mcp \
     --resource-group Media-Monitoring-Insights \
     --environment elasticsearch-mcp-env \
     --image bcgov-c4awhwfpcremdbga.azurecr.io/elasticsearch-mcp:0.4.6 \
     --registry-server bcgov-c4awhwfpcremdbga.azurecr.io \
     --registry-username elasticsearch-mcp-pull \
     --registry-password "$TOKEN_PASS" \
     --target-port 8080 \
     --ingress external \
     --command "/usr/local/bin/elasticsearch-core-mcp-server" \
     --args "http" \
     --secrets "esapikey=$ES_API_KEY" \
     --env-vars "ES_URL=https://prod-mmi.es.ca-central-1.aws.elastic-cloud.com" "ES_API_KEY=secretref:esapikey" \
     --min-replicas 1 --max-replicas 1

   export MCP_API_KEY=$(openssl rand -hex 32)
   ./azure/deploy-gateway.sh
   ```

5. **Foundry connection and agent** — see below, then `./azure/foundry-connection.sh`.

### 4. Configure Foundry

The agent reaches the server through a project connection, which holds the URL and the key:

- Foundry portal → project `mmi-ai-foundry` → **Management center → Connected resources** →
  connection `mmi-elasticsearch-prod`: type *Model Context Protocol*, endpoint
  `https://<fqdn>/mcp`, authentication **Key-based / Custom keys** with key name `X-Api-Key` and
  the gateway key. (`foundry-connection.sh` does this through ARM.)
- Agent `search` → tools → MCP tool `mmi-elasticsearch-prod`: connection
  `mmi-elasticsearch-prod`, approval **never**, allowed tools `list_indices`, `search`, `esql`,
  `get_shards`. (`foundry-connection.sh` does this by creating a new agent version.)

#### Agent instructions

The `search` agent currently has no instructions, so the model explores the index itself. Giving
it `skills/mmi-search/SKILL.md` plus `references/schema.md` and `references/recipes.md` as its
instructions (Foundry portal → agent → Instructions) gives it the field names, nested-query rules
and size limits without needing `get_mappings`. This was tested with the local stack and answered
correctly; it is a behaviour change, so apply it deliberately.

### Rollback

```bash
# Ingress back to the server, gateway removed (the API key secret can stay).
az containerapp show -n elasticsearch-mcp -g Media-Monitoring-Insights -o json > app.json
# Edit: properties.configuration.ingress.targetPort = 8080; remove the "gateway" container and
# the server's HTTP_ADDRESS env; then:
az rest --method patch \
  --url "https://management.azure.com$(az containerapp show -n elasticsearch-mcp -g Media-Monitoring-Insights --query id -o tsv)?api-version=2025-01-01" \
  --body @app.json
```

Or activate the previous revision: `az containerapp revision list` then
`az containerapp ingress traffic set --revision-weight <previous-revision>=100` (single revision
mode needs `az containerapp revision activate`). Set the Foundry connection back to
authentication *None*. Note that rolling back brings back the `/ai` failure.

## Troubleshooting

| Symptom | Cause / check |
| --- | --- |
| `/ai` returns 500, API log shows `HTTP 400 (invalid_request_error: tool_user_error)` | Foundry hides the real error. Run `azure/verify.sh` against the deployment. A `415` on `server/discover` or `401` on `GET` means traffic is reaching the server without the gateway. |
| `verify.sh`: "no key is rejected" fails | Gateway running without `MCP_API_KEY` (secret `mcpapikey` missing or empty). |
| Prompts fail only for some questions | A tool returned an error, which ends the response: usually `get_mappings` (exclude it) or a very large `search` response (`error decoding response body`). Container logs show the failing call: `az containerapp logs show -n elasticsearch-mcp -g Media-Monitoring-Insights --container elasticsearch-mcp --follow`. |
| Gateway logs show `401` for Foundry requests | The connection's key does not match `mcpapikey`, or the connection is not `CustomKeys` with `X-Api-Key`. |
| Agent creation fails: "Headers that can include sensitive information are not allowed" | Put the key on a project connection (`project_connection_id`), not in the tool's `headers`. |
| Call the agent without the app | `POST {ProjectEndpoint}/openai/v1/responses` with `{"input":"...","agent_reference":{"name":"search","type":"agent_reference"}}` and a token for `https://ai.azure.com/.default`. |

Gateway logs: `az containerapp logs show -n elasticsearch-mcp -g Media-Monitoring-Insights --container gateway --follow`.

## Service principal for the API

The API authenticates to Foundry with a service principal (`Azure__AI__ClientId`/`ClientSecret`).
It needs **Azure AI User** (or Azure AI Developer) on the Foundry project and nothing else.

```bash
az login

# Use the existing app registration, or create one.
az ad app list --display-name "GCPE - Media Monitoring Insights" \
  --query "[].{name:displayName, appId:appId}" -o table
# az ad sp create-for-rbac --name "foundry-agent-sp" --skip-assignment

# Add a secret (shown once; maximum 2 years).
az ad app credential reset --id "<appId>" --append --years 2

# Scope the role to the project.
ACCOUNT_ID=$(az cognitiveservices account show --name mmi-ai-foundry-east-us-2 \
  --resource-group Media-Monitoring-Insights --query id -o tsv)
az role assignment create --assignee "<appId>" --role "Azure AI User" \
  --scope "$ACCOUNT_ID/projects/mmi-ai-foundry"
```

`appId` → `Azure__AI__ClientId`, the secret → `Azure__AI__ClientSecret`, tenant →
`Azure__AI__TenantId`. Portal alternative: Entra ID → App registrations → the app →
Certificates & secrets → New client secret; then the Foundry project → Access control (IAM) →
Add role assignment → Azure AI User.

## Future

Elastic has replaced this server with the MCP server built into Elastic Agent Builder, which needs
Elasticsearch 9.2 or later. Production runs 8.19; after the upgrade, point the Foundry connection at
Agent Builder's MCP endpoint and retire both containers.
