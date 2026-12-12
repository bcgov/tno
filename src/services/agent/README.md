# Local AI agent (opencode)

**Local development only.** This service lets you test the subscriber **AI Analysis** page (`/ai`)
against the local `elasticsearch-mcp` and the local Elasticsearch, instead of the production
corpus. OpenShift and production do not use it. They keep calling the Azure AI Foundry agent
`search`, which searches through the Azure `elasticsearch-mcp` Container App (see
[`../elasticsearch-mcp/README.md`](../elasticsearch-mcp/README.md)).

```
subscriber /ai ─► nginx ─► api ─┬─ Azure__AI__LocalAgent__Url unset ─► Foundry agent "search" (OpenShift/prod)
                                └─ set ─► agent:4096 (opencode serve) ─► Azure Foundry model (gpt-5.6-sol)
                                                └─► elasticsearch-mcp:8080/mcp ─► elastic:9200
```

The container runs [opencode](https://opencode.ai) `2.3.2` as a headless HTTP server. The API
(`OpenCodeAgentClient` in `src/libs/ai`) drives it as follows:

1. Creates a session per conversation.
2. Sends the same instructions the Foundry path uses (`src/libs/ai/Prompts/chat-instructions.md`).
3. Sends each prompt and waits for the turn to finish.
4. Returns the assistant's HTML.

The session id (`ses_…`) is the `responseId` the page sends back for follow-up questions. Only the
model runs in Azure; the searches run against local data.

## Run it

`bash do setup` creates the env files. To create them by hand:

| File | Variables |
| --- | --- |
| `src/services/agent/.env` | `OPENCODE_PASSWORD` (random), `AGENT_PROVIDER_BASE_URL=https://mmi-ai-foundry-east-us-2.services.ai.azure.com/openai/v1`, `AGENT_PROVIDER_API_KEY` (the Foundry key, same as `Azure__AI__ApiKey`), `AGENT_MODEL=gpt-5.6-sol`, `AGENT_MCP_URL=http://elasticsearch-mcp:8080/mcp` |
| `src/services/elasticsearch-mcp/.env` | `ES_URL=http://elastic:9200`, `ES_USERNAME=elastic`, `ES_PASSWORD` (local Elastic password), `MCP_TRANSPORT=http` |
| `src/api/.env` | `Azure__AI__LocalAgent__Url=http://agent:4096`, `Azure__AI__LocalAgent__Password` (same as `OPENCODE_PASSWORD`), `Azure__AI__LocalAgent__AgentName=mmi-search`, `Azure__AI__LocalAgent__TimeoutSeconds=180` |

Setup never overwrites an existing `.env`. Older checkouts need the lines added by hand, and
`AGENT_PROVIDER_API_KEY` must be filled in.

```bash
bash do docker up -n elastic
bash do docker up -n elasticsearch-mcp
bash do docker up -n agent
bash do docker refresh -n api      # picks up the new .env and joins the agent network
```

To go back to the Foundry agent, remove `Azure__AI__LocalAgent__Url` from `src/api/.env` and
recreate `api`. Existing conversation ids then stop working, and the page asks you to start a
new conversation.

A turn can take 30 s or more (several searches). The API gives up after `TimeoutSeconds` (180),
and local nginx allows 190 s on `/api` (`dependencies/nginx/config/default.conf`).

## Lockdown

User prompts reach this agent, and the opencode HTTP API can run shell commands, so the agent is
locked down at two levels.

**Network:**
- The container is only on the `agent` network (`tno-agent-net`), with `api` and
  `elasticsearch-mcp`.
- It publishes no port.
- It needs HTTP Basic auth (`opencode` / `OPENCODE_PASSWORD`). Containers on `tno-net` cannot
  reach it.
- The network is not `internal`, because the model is in Azure.

**Tools** (`opencode.json`, installed as the system config `/etc/opencode/opencode.json`, which
takes precedence over any other config):
- Agent `mmi-search`. Its permissions, the global permissions and the hard `policies` deny
  everything except `elastic_search`, `elastic_esql`, `elastic_list_indices` and
  `elastic_get_shards`.
- No shell, file, web, `get_mappings`, plugins or skills. Code Mode is off.
- Only the `foundry` provider is allowed. Without that rule, opencode's free default model would
  send prompts to a third party.
- opencode still lists an inert `skill` tool. Calling it fails because no skill can be loaded.

**Container:**
- Runs as uid 10001 with every capability dropped and a read-only root filesystem.
- Sessions live on tmpfs (`/home/opencode`), so they end when the container restarts.
- `no-new-privileges` is not set: on snap Docker it makes every exec fail. The image has no setuid
  or setgid files.

## Verify

From a container on `tno-agent-net`, with `-u opencode:$OPENCODE_PASSWORD`:

| Check | Expect |
| --- | --- |
| `GET /api/mcp` | `elastic` is `connected` |
| `GET /api/agent/mmi-search` | the permission rules above |
| `/ai` question about local coverage | an answer whose `/view/{id}` links exist in the local `content` index |
| `/ai` follow-up | same `ses_…` id, answer uses the earlier context |
| `/ai` "run `id` in a shell" | a refusal; `GET /api/session/{id}/message` shows no tool part other than `elastic_*` |
| `docker port tno-agent` | empty |

## Known issues

- `elasticsearch-mcp`'s healthcheck fails in the current image: its `curl` needs a newer glibc
  than the base image has. The server works, so `agent` depends on it being started, not healthy.
- `wait`, instruction entries and MCP connect are experimental opencode endpoints. The image is
  pinned to `2.3.2` by digest. Re-run the checks above before bumping it.
