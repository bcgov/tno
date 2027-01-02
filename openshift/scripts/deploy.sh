#!/bin/bash

# Deploy an environment by promoting an image tag in ACR and restarting the workloads.
# Usage: deploy.sh [environment] [tag] [workload]
#   environment - target environment: dev, test, prod (default: dev)
#   tag         - source image tag promoted onto the environment tag (default: latest)
#   workload    - deployment/statefulset name (e.g. charts-api, automation-service), or
#                 'db-migration' or 'elastic-migration' to run a one-shot migration Job.
#                 When given, only that one workload is retagged and rolled; the rest of the
#                 environment is left untouched. When omitted, the whole environment is
#                 retagged, stopped, and scaled back up.
#   migration   - db-migration: the migration to migrate to. Omit to apply every pending
#                 migration; name an earlier migration to roll back to it; '0' reverts all.
#                 elastic-migration: a version such as 1.0.11; omit for all pending migrations.
#   secret      - either migration job: name of the secret holding the database USERNAME/PASSWORD
#                 (montford in dev, mooncrest in test, moonstep in prod). Omit to copy whatever
#                 the api StatefulSet in that namespace uses.
#   step        - elastic-migration only: run one step of the migration named by 'migration'
#                 (prepare, copy, verify, cutover). Omit, or 'all', to run every step.

# Local configuration (openshift/.env, gitignored - see .env.sample): ACR credentials for
# machines where 'az login' is unavailable. The same values the build/push/pull/tag scripts use.
_env_file="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)/.env"
if [[ -f "$_env_file" ]]; then
  set -a
  source "$_env_file"
  set +a
fi

# Run from this script's directory so its sibling scripts (./stop.sh) resolve the same way
# whether it is started by make, by release.sh from the repository root, or by hand.
cd "$(dirname "${BASH_SOURCE[0]}")" || exit 1

env=${1-dev}
tag=${2-latest}
name=${3-}
migration=${4-}
secret=${5-}
step=${6-}

if [[ -n "$migration" && "$name" != "db-migration" && "$name" != "elastic-migration" ]]; then
  echo "ERROR: a migration target only applies to n=db-migration or n=elastic-migration (got n='$name')."
  exit 1
fi

if [[ -n "$secret" && "$name" != "db-migration" && "$name" != "elastic-migration" ]]; then
  echo "ERROR: a database secret only applies to n=db-migration or n=elastic-migration (got n='$name')."
  exit 1
fi

if [[ -n "$step" && "$name" != "elastic-migration" ]]; then
  echo "ERROR: a step only applies to n=elastic-migration (got n='$name')."
  exit 1
fi

if [[ "$name" == "elastic-migration" ]]; then
  case "$step" in
    ""|all|prepare|copy|verify|cutover) ;;
    *) echo "ERROR: elastic-migration step must be prepare, copy, verify, cutover, or all (got p='$step')."; exit 1 ;;
  esac
  if [[ -n "$step" && "$step" != "all" && -z "$migration" ]]; then
    echo "ERROR: a step runs one migration; name it, e.g. m=1.0.11 p=$step."
    exit 1
  fi
  case "$env" in
    dev|test|prod) ;;
    *) echo "ERROR: elastic-migration environment must be dev, test, or prod."; exit 1 ;;
  esac
  if [[ -n "$migration" && ! "$migration" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
    echo "ERROR: elastic-migration requires a version such as 1.0.11 (not an EF migration or 0)."
    exit 1
  fi
fi

if [[ -n "$name" ]]; then
  echo "Deploying $name to $env"
else
  echo "Deploying to $env"
fi

# Detect OS (Git Bash / MSYS / Cygwin all report Windows-like uname)
_os=$(uname -s 2>/dev/null || echo "Windows")
case "$_os" in
  MINGW*|MSYS*|CYGWIN*) _is_windows=true ;;
  *) _is_windows=false ;;
esac

# Validate migration controls before registry promotion or cluster changes.
_migration_deadline=${MIGRATION_ACTIVE_DEADLINE_SECONDS:-1800}
_migration_startup=${MIGRATION_STARTUP_TIMEOUT_SECONDS:-900}
if [[ "$name" == "elastic-migration" ]]; then
  _migration_deadline=${MIGRATION_ACTIVE_DEADLINE_SECONDS:-86400}
  if [[ -n "${ELASTIC_MIGRATION_BASELINE:-}" && ! "$ELASTIC_MIGRATION_BASELINE" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
    echo "ERROR: ELASTIC_MIGRATION_BASELINE must be a version such as 1.0.10."
    exit 1
  fi
  _reindex_rate=${ELASTIC_MIGRATION_REQUESTS_PER_SECOND:--1}
  if [[ "$_reindex_rate" != "-1" && ! "$_reindex_rate" =~ ^[1-9][0-9]{0,8}$ ]]; then
    echo "ERROR: ELASTIC_MIGRATION_REQUESTS_PER_SECOND must be a positive integer or -1."
    exit 1
  fi
fi
if [[ "$name" == "elastic-migration" || "$name" == "db-migration" ]]; then
  for _duration in "$_migration_deadline" "$_migration_startup"; do
    if [[ ! "$_duration" =~ ^[1-9][0-9]{0,7}$ ]]; then
      echo "ERROR: migration execution and startup timeouts must be positive integer seconds."
      exit 1
    fi
  done
fi

# --- Pre-flight: verify required tools are available ---
_missing=false

if ! command -v oc &>/dev/null; then
  echo "ERROR: oc (OpenShift CLI) is not installed."
  echo "       https://docs.openshift.com/container-platform/latest/cli_reference/openshift_cli/getting-started-cli.html"
  _missing=true
fi

if command -v jq &>/dev/null; then
  _json_tool="jq"
elif command -v python3 &>/dev/null; then
  echo "NOTE: jq not found; will use python3 for JSON parsing."
  echo "      To install jq (also works in Git Bash on Windows):"
  echo "        Windows:       winget install stedolan.jq"
  echo "        Windows:       choco install jq  (if using Chocolatey)"
  echo "        RHEL/Fedora:   sudo dnf install jq"
  echo "        Ubuntu/Debian: sudo apt install jq"
  echo "        macOS:         brew install jq"
  _json_tool="python3"
else
  echo "ERROR: Neither jq nor python3 is available."
  echo "       Install jq (also works in Git Bash on Windows):"
  echo "         Windows:       winget install stedolan.jq"
  echo "         Windows:       choco install jq  (if using Chocolatey)"
  echo "         RHEL/Fedora:   sudo dnf install jq"
  echo "         Ubuntu/Debian: sudo apt install jq"
  echo "         macOS:         brew install jq"
  _missing=true
fi

if [[ "$_is_windows" == false ]] && command -v skopeo &>/dev/null; then
  _tag_tool="skopeo"
elif command -v curl &>/dev/null; then
  if [[ "$_is_windows" == false ]]; then
    echo "NOTE: skopeo not found; will use curl for image retagging."
    echo "      To install skopeo:"
    echo "        RHEL/Fedora:   sudo dnf install skopeo"
    echo "        Ubuntu/Debian: sudo apt install skopeo"
    echo "        macOS:         brew install skopeo"
  fi
  _tag_tool="curl"
else
  echo "ERROR: Neither skopeo nor curl is available. Install one to proceed."
  echo "       RHEL/Fedora:   sudo dnf install skopeo"
  echo "       Ubuntu/Debian: sudo apt install skopeo"
  echo "       macOS:         brew install skopeo"
  _missing=true
fi

if ! docker info &>/dev/null 2>&1; then
  echo "ERROR: Docker is not running. Start Docker Desktop (or the Docker daemon) and try again."
  _missing=true
fi

[[ "$_missing" == true ]] && exit 1

# Windows builds of these tools end lines with CRLF, and $(...) keeps the CR, which corrupts
# credentials. Strip it, and keep each tool's own exit status.
if [[ "$_is_windows" == true ]]; then
  jq () { command jq "$@" | tr -d '\r'; return "${PIPESTATUS[0]}"; }
  python3 () { command python3 "$@" | tr -d '\r'; return "${PIPESTATUS[0]}"; }
  az () { command az "$@" | tr -d '\r'; return "${PIPESTATUS[0]}"; }
fi
# -------------------------------------------------------

oc project 9b301c-tools

# Extract ACR registry details from an existing deployment image
_acr_image=$(oc get deployment nginx -n 9b301c-$env -o jsonpath='{.spec.template.spec.containers[0].image}' 2>/dev/null)
ACR_HOST=$(echo "$_acr_image" | cut -d'/' -f1)
if [[ -z "$ACR_HOST" ]]; then
  ACR_HOST="bcgov-c4awhwfpcremdbga.azurecr.io"
fi

# ACR registry name used by az acr commands (distinct from the login server hostname)
ACR_NAME="bcgov"

echo "Using ACR registry: $ACR_HOST"

# Extract ACR credentials from the known imagePullSecret
_secret_name="acr-secret"
_dockerconfig=$(oc get secret "$_secret_name" -n 9b301c-$env -o jsonpath='{.data.\.dockerconfigjson}' | base64 -d)

if [[ "$_json_tool" == "jq" ]]; then
  ACR_USER=$(echo "$_dockerconfig" | jq -r ".auths[\"$ACR_HOST\"].username")
  ACR_PASS=$(echo "$_dockerconfig" | jq -r ".auths[\"$ACR_HOST\"].password")
else
  ACR_USER=$(echo "$_dockerconfig" | python3 -c "import sys,json; d=json.load(sys.stdin); print(d['auths']['$ACR_HOST']['username'])")
  ACR_PASS=$(echo "$_dockerconfig" | python3 -c "import sys,json; d=json.load(sys.stdin); print(d['auths']['$ACR_HOST']['password'])")
fi

if [[ -z "$ACR_USER" || -z "$ACR_PASS" ]]; then
  echo "ERROR: Could not extract ACR credentials from secret '$_secret_name'."
  exit 1
fi

# Log into Azure and ACR using the Azure CLI, then refresh ACR_USER/ACR_PASS.
# Prefers admin credentials (push access); falls back to --expose-token (no Docker needed).
_acr_login () {
  if ! command -v az &>/dev/null; then
    echo "ERROR: Azure CLI (az) is not installed. Cannot authenticate automatically."
    echo "       Install: https://learn.microsoft.com/cli/azure/install-azure-cli"
    exit 1
  fi
  if ! az account show &>/dev/null 2>&1; then
    echo "Logging into Azure (az login)..."
    az login
  fi
  echo "Logging into ACR ($ACR_HOST)..."
  # Try admin credentials first — these have full push/pull access
  local _admin_user _admin_pass
  _admin_user=$(az acr credential show --name "$ACR_NAME" --query username -o tsv 2>/dev/null)
  _admin_pass=$(az acr credential show --name "$ACR_NAME" --query "passwords[0].value" -o tsv 2>/dev/null)
  if [[ -n "$_admin_user" && -n "$_admin_pass" ]]; then
    ACR_USER="$_admin_user"
    ACR_PASS="$_admin_pass"
  else
    # Admin user not enabled — use OAuth token exchange (requires AcrPush role, no Docker needed)
    echo "NOTE: Admin credentials unavailable; using OAuth token exchange (AcrPush role required)."
    local _token_json _refresh_token _access_token_json

    # Step 1: get the refresh token
    _token_json=$(az acr login --name "$ACR_NAME" --expose-token --output json 2>/dev/null)
    if [[ "$_json_tool" == "jq" ]]; then
      _refresh_token=$(echo "$_token_json" | jq -r '.accessToken')
    else
      _refresh_token=$(echo "$_token_json" | python3 -c "import sys,json; print(json.load(sys.stdin)['accessToken'])")
    fi

    # Step 2: exchange the refresh token for an access token with pull+push scope
    _access_token_json=$(curl -sf -X POST "https://$ACR_HOST/oauth2/token" \
      --data-urlencode "grant_type=refresh_token" \
      --data-urlencode "service=$ACR_HOST" \
      --data-urlencode "scope=repository:*:pull,push" \
      --data-urlencode "refresh_token=$_refresh_token")

    ACR_USER="00000000-0000-0000-0000-000000000000"
    if [[ "$_json_tool" == "jq" ]]; then
      ACR_PASS=$(echo "$_access_token_json" | jq -r '.access_token')
    else
      ACR_PASS=$(echo "$_access_token_json" | python3 -c "import sys,json; print(json.load(sys.stdin)['access_token'])")
    fi

    if [[ -z "$ACR_PASS" || "$ACR_PASS" == "null" ]]; then
      echo "ERROR: Failed to exchange refresh token for an access token."
      echo "       Ensure your Azure account has the AcrPush role on $ACR_HOST."
      exit 1
    fi
  fi
}

# Use the local docker credential for ACR when the cluster secret is stale - e.g. a token from
# 'az acr login --expose-token' pasted from Cloud Shell on a machine where 'az login' itself is
# blocked by Conditional Access. Exchanges the stored refresh token for a pull+push access
# token; checks the snap docker config path too, since snap confinement keeps it out of ~/.docker.
_docker_cred_login () {
  local _cfg _refresh _resp _access
  for _cfg in "${DOCKER_CONFIG:-$HOME/.docker}/config.json" "$HOME/snap/docker/current/.docker/config.json"; do
    [[ -f "$_cfg" ]] || continue
    if [[ "$_json_tool" == "jq" ]]; then
      _refresh=$(jq -r ".auths[\"$ACR_HOST\"].identitytoken // empty" "$_cfg" 2>/dev/null)
    else
      _refresh=$(python3 -c "import json,sys; print(json.load(open(sys.argv[1])).get('auths',{}).get(sys.argv[2],{}).get('identitytoken',''))" "$_cfg" "$ACR_HOST" 2>/dev/null)
    fi
    [[ -n "$_refresh" ]] || continue
    _resp=$(curl -sf -X POST "https://$ACR_HOST/oauth2/token" \
      --data-urlencode "grant_type=refresh_token" \
      --data-urlencode "service=$ACR_HOST" \
      --data-urlencode "scope=repository:*:pull,push" \
      --data-urlencode "refresh_token=$_refresh") || continue
    if [[ "$_json_tool" == "jq" ]]; then
      _access=$(echo "$_resp" | jq -r '.access_token // empty')
    else
      _access=$(echo "$_resp" | python3 -c "import sys,json; print(json.load(sys.stdin).get('access_token',''))")
    fi
    if [[ -n "$_access" ]]; then
      ACR_USER="00000000-0000-0000-0000-000000000000"
      ACR_PASS="$_access"
      return 0
    fi
  done
  return 1
}

# ACR credentials from openshift/.env (ACR_USERNAME/ACR_PASSWORD) - an ACR token or admin
# credential with push access. Preferred over az on machines where 'az login' is blocked.
# Scoped ACR tokens cannot basic-auth the /v2/ API directly, so the credentials are exchanged
# for an oauth2 access token and used with the null-GUID basic convention - the same shape the
# docker-credential path below produces.
_env_cred_login () {
  [[ -n "${ACR_USERNAME:-}" && -n "${ACR_PASSWORD:-}" ]] || return 1
  local _resp _access
  _resp=$(curl -sf -u "$ACR_USERNAME:$ACR_PASSWORD"     "https://$ACR_HOST/oauth2/token?service=$ACR_HOST&scope=repository:*:pull,push") || return 1
  if [[ "$_json_tool" == "jq" ]]; then
    _access=$(echo "$_resp" | jq -r '.access_token // empty')
  else
    _access=$(echo "$_resp" | python3 -c "import sys,json; print(json.load(sys.stdin).get('access_token',''))")
  fi
  [[ -n "$_access" ]] || return 1
  ACR_USER="00000000-0000-0000-0000-000000000000"
  ACR_PASS="$_access"
}

# Verify ACR credentials are valid before doing any work; auto-login if not
echo "Verifying ACR authentication..."
_auth_status=$(curl -sf -o /dev/null -w "%{http_code}" -u "$ACR_USER:$ACR_PASS" "https://$ACR_HOST/v2/")
if [[ "$_auth_status" != "200" ]]; then
  echo "NOTE: ACR credentials invalid or expired (HTTP $_auth_status)."
  if _env_cred_login && [[ $(curl -sf -o /dev/null -w "%{http_code}" -u "$ACR_USER:$ACR_PASS" "https://$ACR_HOST/v2/") == "200" ]]; then
    echo "Using ACR credentials from openshift/.env."
  elif _docker_cred_login; then
    echo "Using the local docker credential for $ACR_HOST."
  else
    echo "Attempting login..."
    _acr_login
  fi
  _auth_status=$(curl -sf -o /dev/null -w "%{http_code}" -u "$ACR_USER:$ACR_PASS" "https://$ACR_HOST/v2/")
  if [[ "$_auth_status" != "200" ]]; then
    echo "ERROR: ACR authentication failed after login (HTTP $_auth_status)."
    exit 1
  fi
fi
echo "ACR authentication verified."

# Get current pod counts
getPods () {
  name=${1-}
  type=${2-deployment}
  env=${3-'dev'}
  result=$(oc get $type -n 9b301c-$env $name -o "jsonpath={.status.availableReplicas}" 2>/dev/null)
  # Ensure we always return a number (default to 0 if empty)
  if [ -z "$result" ]; then
    result="0"
  fi
  echo "$result"
}

scale () {
  name=${1-}
  replicas=${2-0}
  type=${3-deployment}
  env=${4-'dev'}
  oc scale $type $name -n 9b301c-$env --replicas=$replicas || fail "could not scale $type/$name to $replicas"
}

# rollout_status <type/name> - wait for a workload to become ready.
rollout_status () {
  oc rollout status "$1" --timeout=10m -n 9b301c-$env || fail "$1 did not become ready"
}

# Retag an image in ACR: source tag → env tag (manifest copy, no layer download)
# Uses skopeo when available; falls back to curl + Docker Registry v2 API on Windows or when skopeo is absent.
# Verify an image tag exists in ACR after tagging
acr_verify () {
  local image=$1
  local _accept="application/vnd.docker.distribution.manifest.list.v2+json,application/vnd.docker.distribution.manifest.v2+json,application/vnd.oci.image.index.v1+json,application/vnd.oci.image.manifest.v1+json"
  local _status
  _status=$(curl -sf -o /dev/null -w "%{http_code}" -u "$ACR_USER:$ACR_PASS" \
    -H "Accept: $_accept" \
    "https://$ACR_HOST/v2/$image/manifests/$env")
  if [[ "$_status" != "200" ]]; then
    echo "ERROR: Tag verification failed for $image:$env (HTTP $_status)."
    exit 1
  fi
  echo "  ✓ $ACR_HOST/$image:$env"
}

# Retag an image in ACR: source tag → env tag (manifest copy, no layer download)
# Uses skopeo when available; falls back to curl + Docker Registry v2 API on Windows or when skopeo is absent.
if [[ "$_tag_tool" == "skopeo" ]]; then
  acr_tag () {
    local image=$1
    # --all copies a multi-platform index as it is, keeping its digest. Without it skopeo picks
    # the image for the machine running this script, which fails on macOS (no darwin image).
    if ! skopeo copy --all \
        --src-creds "$ACR_USER:$ACR_PASS" \
        --dest-creds "$ACR_USER:$ACR_PASS" \
        "docker://$ACR_HOST/$image:$tag" \
        "docker://$ACR_HOST/$image:$env"; then
      echo "ERROR: skopeo failed to tag $image ($tag → $env)."
      exit 1
    fi
    acr_verify "$image"
  }
else
  acr_tag () {
    local image=$1
    local _accept="application/vnd.docker.distribution.manifest.list.v2+json,application/vnd.docker.distribution.manifest.v2+json,application/vnd.oci.image.index.v1+json,application/vnd.oci.image.manifest.v1+json"

    # Fetch the content-type of the source manifest
    local _ctype
    _ctype=$(curl -sf -u "$ACR_USER:$ACR_PASS" \
      -I -H "Accept: $_accept" \
      "https://$ACR_HOST/v2/$image/manifests/$tag" \
      | grep -i "^content-type:" | awk '{print $2}' | tr -d '\r')

    if [[ -z "$_ctype" ]]; then
      echo "ERROR: Could not fetch manifest for $image:$tag — image may not exist in ACR."
      exit 1
    fi

    # Push the manifest under the new tag (no layer download). It is piped byte for byte: a
    # shell variable would drop trailing newlines and so change the image digest.
    local _put_status
    _put_status=$(curl -sf -u "$ACR_USER:$ACR_PASS" \
      -H "Accept: $_accept" \
      "https://$ACR_HOST/v2/$image/manifests/$tag" \
      | curl -sf -o /dev/null -w "%{http_code}" -u "$ACR_USER:$ACR_PASS" \
      -X PUT \
      -H "Content-Type: $_ctype" \
      --data-binary @- \
      "https://$ACR_HOST/v2/$image/manifests/$env")
    if [[ "$_put_status" != "201" && "$_put_status" != "200" ]]; then
      echo "ERROR: Failed to tag $image ($tag → $env) — ACR returned HTTP $_put_status."
      echo "       Ensure your account has the AcrPush role or that admin credentials are enabled."
      exit 1
    fi

    acr_verify "$image"
  }
fi

# --- Migration jobs (n=db-migration or n=elastic-migration) ------------------------------------
# Both tools apply pending migrations by default. EF accepts a positional migration name
# (or 0 to revert all); Elasticsearch accepts --version. Run either as a one-shot Job.
if [[ "$name" == "db-migration" || "$name" == "elastic-migration" ]]; then
  if [[ -n "$migration" && ! "$migration" =~ ^[A-Za-z0-9_.-]+$ ]]; then
    echo "ERROR: invalid migration target '$migration'."
    echo "       Expected a migration name (e.g. 20250704120000_AddAutomation) or 0 to revert all."
    exit 1
  fi

  # The connection is assembled by TNOContextFactory from three values (see
  # src/libs/dal/TNOContextFactory.cs:76-80). Read where they come from off the live api
  # StatefulSet rather than hard-coding them: the credential secret is named differently in
  # every environment (montford in dev, mooncrest in test, moonstep in prod), and the
  # 'database' secret named in api/base/statefulset.yaml is stale.
  _api_env_ref() {
    oc get statefulset api -n "9b301c-$env" \
      -o jsonpath="{.spec.template.spec.containers[0].env[?(@.name==\"$1\")].valueFrom.$2.$3}" 2>/dev/null || true
  }
  _cs_cm=$(_api_env_ref ConnectionStrings__TNO configMapKeyRef name)
  _cs_key=$(_api_env_ref ConnectionStrings__TNO configMapKeyRef key)
  _user_secret=$(_api_env_ref DB_POSTGRES_USERNAME secretKeyRef name)
  _user_key=$(_api_env_ref DB_POSTGRES_USERNAME secretKeyRef key)
  _pass_secret=$(_api_env_ref DB_POSTGRES_PASSWORD secretKeyRef name)
  _pass_key=$(_api_env_ref DB_POSTGRES_PASSWORD secretKeyRef key)

  # These have been the same in every environment; only the secret name varies.
  _cs_cm=${_cs_cm:-api}
  _cs_key=${_cs_key:-CONNECTION_STRING}
  _user_key=${_user_key:-USERNAME}
  _pass_key=${_pass_key:-PASSWORD}

  if ! oc get configmap "$_cs_cm" -n "9b301c-$env" \
      -o "jsonpath={.data.$_cs_key}" 2>/dev/null | grep -q .; then
    echo "ERROR: missing configmap/$_cs_cm key $_cs_key in 9b301c-$env."
    exit 1
  fi

  # An explicit s= wins over whatever the api uses.
  if [[ -n "$secret" ]]; then
    _user_secret=$secret
    _pass_secret=$secret
  fi

  if [[ -z "$_user_secret" || -z "$_pass_secret" ]]; then
    echo "ERROR: could not determine the database credential secret for 9b301c-$env."
    echo "       The api StatefulSet has no DB_POSTGRES_USERNAME/PASSWORD reference to copy."
    echo "       Name it explicitly: bash do oc deploy -n $name -e $env -s <secret>"
    echo "       Secrets in 9b301c-$env:"
    oc get secret -n "9b301c-$env" -o name 2>/dev/null | sed 's|^|         |'
    exit 1
  fi

  # Check the secret up front - a bad name only shows up as CreateContainerConfigError later.
  for _s in "$_user_secret:$_user_key" "$_pass_secret:$_pass_key"; do
    _s_name=${_s%:*}
    _s_key=${_s#*:}
    if ! oc get secret "$_s_name" -n "9b301c-$env" &>/dev/null; then
      echo "ERROR: secret '$_s_name' does not exist in 9b301c-$env."
      echo "       Secrets in 9b301c-$env:"
      oc get secret -n "9b301c-$env" -o name 2>/dev/null | sed 's|^|         |'
      exit 1
    fi
    if ! oc get secret "$_s_name" -n "9b301c-$env" -o "jsonpath={.data.$_s_key}" 2>/dev/null | grep -q .; then
      echo "ERROR: secret '$_s_name' in 9b301c-$env has no '$_s_key' key. It holds:"
      oc get secret "$_s_name" -n "9b301c-$env" -o go-template='{{range $k,$v := .data}}         {{$k}}{{"\n"}}{{end}}' 2>/dev/null
      exit 1
    fi
  done

  if [[ -n "$secret" ]]; then
    echo "  database: configmap/$_cs_cm[$_cs_key], secret/$_user_secret (from s=)"
  else
    echo "  database: configmap/$_cs_cm[$_cs_key], secret/$_user_secret (as used by the api)"
  fi

  _elastic_env=""
  _memory_request=256Mi
  _memory_limit=1Gi
  if [[ "$name" == "elastic-migration" ]]; then
    # Match the Elastic Migration CD workflow: dev uses the local cluster; test/prod
    # use Elastic Cloud. Overrides allow explicitly targeting a different cluster.
    if [[ "$env" == "dev" ]]; then
      _indexing_config=${ELASTIC_MIGRATION_CONFIGMAP:-indexing-service}
      _elastic_secret=${ELASTIC_MIGRATION_SECRET:-elastic}
      _elastic_auth=${ELASTIC_MIGRATION_AUTH:-basic}
    else
      _indexing_config=${ELASTIC_MIGRATION_CONFIGMAP:-indexing-service-cloud}
      _elastic_secret=${ELASTIC_MIGRATION_SECRET:-elastic-cloud}
      _elastic_auth=${ELASTIC_MIGRATION_AUTH:-apikey}
    fi
    case "$_elastic_auth" in
      basic|apikey) ;;
      *) echo "ERROR: ELASTIC_MIGRATION_AUTH must be basic or apikey."; exit 1 ;;
    esac

    # Validate references before promoting the image. Keep values (especially secrets)
    # out of the generated manifest and logs; Kubernetes resolves the references.
    _elastic_ref() {
      local variable=$1 kind=$2 resource=$3 key=$4
      if ! oc get "$kind" "$resource" -n "9b301c-$env" \
          -o "jsonpath={.data.$key}" 2>/dev/null | grep -q .; then
        echo "ERROR: missing $kind/$resource key $key in 9b301c-$env." >&2
        return 1
      fi
      local ref=secretKeyRef
      [[ "$kind" == "configmap" ]] && ref=configMapKeyRef
      cat <<YAML
            - name: $variable
              valueFrom:
                $ref:
                  name: $resource
                  key: $key
YAML
    }
    _elastic_env=$(_elastic_ref Elastic__Url configmap "$_indexing_config" ELASTICSEARCH_URI) || exit 1
    _elastic_env+=$'\n'"$(_elastic_ref Elastic__ContentIndex configmap "$_indexing_config" CONTENT_INDEX)" || exit 1
    _elastic_env+=$'\n'"$(_elastic_ref Elastic__PublishedIndex configmap "$_indexing_config" PUBLISHED_INDEX)" || exit 1
    if [[ "$_elastic_auth" == "apikey" ]]; then
      _elastic_env+=$'\n'"$(_elastic_ref Elastic__ApiKey secret "$_elastic_secret" ApiKey)" || exit 1
    else
      _elastic_env+=$'\n'"$(_elastic_ref Elastic__Username secret "$_elastic_secret" USERNAME)" || exit 1
      _elastic_env+=$'\n'"$(_elastic_ref Elastic__Password secret "$_elastic_secret" PASSWORD)" || exit 1
    fi
    _elastic_env+=$'\n'"            - name: Elastic__BaselineVersion
              value: \"${ELASTIC_MIGRATION_BASELINE:-}\"
            - name: Elastic__ReindexRequestsPerSecond
              value: \"$_reindex_rate\""
    _memory_request=1Gi
    _memory_limit=2Gi
  fi

  # Retag only once the configuration checks out, so a bad s= does not move the ACR tag first.
  echo "Tagging image in ACR ($ACR_HOST): $name:$tag → $name:$env"
  acr_tag "$name"

  _job="$name-$(date +%Y%m%d%H%M%S)"
  if [[ -n "$step" && "$step" != "all" ]]; then
    _job="$name-$step-$(date +%Y%m%d%H%M%S)"
  fi
  if [[ -n "$migration" ]]; then
    echo "Migrating 9b301c-$env to '$migration'${step:+, step '$step'}"
    _args="[\"$migration\"]"
    if [[ "$name" == "elastic-migration" ]]; then
      # Pass the version and step as configuration rather than --version/--step: images built
      # before the tool dropped DragonFruit reject --version and ignore the step.
      _args="[]"
      _elastic_env+=$'\n'"            - name: Elastic__MigrationVersion
              value: \"$migration\"
            - name: Elastic__Step
              value: \"${step:-all}\""
    fi
  else
    echo "Applying all pending migrations to 9b301c-$env"
    _args="[]"
  fi

  oc apply -n "9b301c-$env" -f - <<YAML || exit 1
apiVersion: batch/v1
kind: Job
metadata:
  name: $_job
  labels:
    name: $name
    part-of: tno
    component: $name
    managed-by: deploy.sh
spec:
  # A half-applied migration should stop and be looked at, never be retried blindly.
  backoffLimit: 0
  activeDeadlineSeconds: $_migration_deadline
  # Keep the finished Job around for a day so its logs remain readable.
  ttlSecondsAfterFinished: 86400
  template:
    metadata:
      labels:
        name: $name
        part-of: tno
        component: $name
    spec:
      restartPolicy: Never
      imagePullSecrets:
        - name: acr-secret
      containers:
        - name: $name
          image: $ACR_HOST/$name:$env
          imagePullPolicy: Always
          args: $_args
          resources:
            requests:
              cpu: 100m
              memory: $_memory_request
            limits:
              cpu: 1000m
              memory: $_memory_limit
          env:
            - name: ConnectionStrings__TNO
              valueFrom:
                configMapKeyRef:
                  name: $_cs_cm
                  key: $_cs_key
            - name: DB_POSTGRES_USERNAME
              valueFrom:
                secretKeyRef:
                  name: $_user_secret
                  key: $_user_key
            - name: DB_POSTGRES_PASSWORD
              valueFrom:
                secretKeyRef:
                  name: $_pass_secret
                  key: $_pass_key
$_elastic_env
YAML

  # Wait for the container to actually start before following its output. `oc logs -f` fails
  # outright while the pod is still ContainerCreating, and this image is a dotnet SDK build
  # carrying the whole source tree - the first pull onto a node routinely takes minutes.
  _pod=""
  _phase=""
  _start=$SECONDS
  _next_beat=$((SECONDS + 30))
  _deadline=$((SECONDS + _migration_startup))
  while (( SECONDS < _deadline )); do
    _pod=$(oc get pod -l "job-name=$_job" -n "9b301c-$env" -o jsonpath='{.items[0].metadata.name}' 2>/dev/null || true)
    if [[ -n "$_pod" ]]; then
      _phase=$(oc get pod "$_pod" -n "9b301c-$env" -o jsonpath='{.status.phase}' 2>/dev/null || true)
      case "$_phase" in
        Running|Succeeded|Failed) break ;;
      esac

      _reason=$(oc get pod "$_pod" -n "9b301c-$env" -o jsonpath='{.status.containerStatuses[0].state.waiting.reason}' 2>/dev/null || true)
      case "$_reason" in
        ImagePullBackOff|ErrImagePull|InvalidImageName|CreateContainerConfigError|CreateContainerError)
          # A missing image or a missing ConfigMap/Secret key will never resolve on its own.
          echo "ERROR: $_pod cannot start ($_reason)."
          oc describe pod "$_pod" -n "9b301c-$env" | sed -n '/^Events:/,$p'
          echo "       Cleanup: oc delete job/$_job -n 9b301c-$env"
          exit 1
          ;;
      esac

      # Heartbeat every 30s so a long image pull does not look like a hang.
      if (( SECONDS >= _next_beat )); then
        echo "  waiting for $_pod: ${_reason:-$_phase} ($((SECONDS - _start))s)"
        _next_beat=$((SECONDS + 30))
      fi
    fi
    sleep 5
  done

  if [[ -z "$_pod" ]]; then
    echo "ERROR: no pod was created for job $_job."
    echo "       Cleanup: oc delete job/$_job -n 9b301c-$env"
    exit 1
  fi

  oc logs -f "$_pod" -n "9b301c-$env" || true

  # `oc wait --for=condition=complete` blocks for the whole timeout when the Job fails, so
  # check both outcomes instead.
  _succeeded=""
  _job_failed=""
  _deadline=$((_start + _migration_deadline + 60))
  while (( SECONDS < _deadline )); do
    _succeeded=$(oc get job "$_job" -n "9b301c-$env" -o jsonpath='{.status.succeeded}' 2>/dev/null)
    _job_failed=$(oc get job "$_job" -n "9b301c-$env" -o jsonpath='{.status.failed}' 2>/dev/null)
    [[ "$_succeeded" == "1" ]] && break
    [[ -n "$_job_failed" && "$_job_failed" != "0" ]] && break
    sleep 5
  done

  if [[ "$_succeeded" != "1" ]]; then
    echo "ERROR: migration job $_job did not succeed."
    oc get job "$_job" -n "9b301c-$env" -o 'jsonpath={range .status.conditions[*]}{.type}{": "}{.reason}{" - "}{.message}{"\n"}{end}'
    oc get pod "$_pod" -n "9b301c-$env" -o 'jsonpath={range .status.containerStatuses[*]}{.name}{": "}{.state.terminated.reason}{" exit="}{.state.terminated.exitCode}{"\n"}{end}'
    if [[ "$name" == "elastic-migration" ]]; then
      echo "       Native Elasticsearch tasks may still be running; rerun to reconnect."
    fi
    echo "       Logs:    oc logs job/$_job -n 9b301c-$env"
    echo "       Cleanup: oc delete job/$_job -n 9b301c-$env"
    exit 1
  fi

  echo "Migration complete (job $_job, retained for 24h)."
  exit 0
fi
# ----------------------------------------------------------------------------

# --- Single workload deploy (n=) --------------------------------------------
# Retag just this workload's image and roll it, leaving the rest of the environment alone.
# The image is read off the workload rather than a hard-coded table, so this keeps working as
# services are added, before they reach the full lists below.
if [[ -n "$name" ]]; then
  if oc get deployment "$name" -n "9b301c-$env" &>/dev/null; then
    _type=deployment
  elif oc get statefulset "$name" -n "9b301c-$env" &>/dev/null; then
    _type=statefulset
  else
    echo "ERROR: no deployment or statefulset named '$name' in 9b301c-$env."
    echo "       Available workloads:"
    oc get deployment,statefulset -n "9b301c-$env" -o name | sed 's|^|         |'
    exit 1
  fi

  _image_ref=$(oc get "$_type" "$name" -n "9b301c-$env" -o jsonpath='{.spec.template.spec.containers[0].image}') || exit 1
  _image_host=${_image_ref%%/*}
  _image_repo=${_image_ref#*/}
  _image_repo=${_image_repo%%@*}
  _image_repo=${_image_repo%%:*}
  _container=$(oc get "$_type" "$name" -n "9b301c-$env" -o jsonpath='{.spec.template.spec.containers[0].name}') || exit 1
  _target_image=""

  echo "Deploying $_type/$name to 9b301c-$env"
  echo "  image: $_image_ref"

  if [[ "$_image_host" == "$ACR_HOST" ]]; then
    echo "Tagging image in ACR ($ACR_HOST): $_image_repo:$tag → $_image_repo:$env"
    acr_tag "$_image_repo"
    # GitHub promotion pins workloads to digests. A restart alone would keep
    # that old digest, even after the environment tag has moved.
    _target_image="$ACR_HOST/$_image_repo:$env"
  else
    echo "NOTE: $_image_ref is not hosted in $ACR_HOST; skipping the retag and rolling as-is."
  fi

  # Use the same rollout as CI, including OnDelete StatefulSet handling and
  # preservation of Recreate deployments and configured replica counts.
  if ! bash ./release/rollout.sh "9b301c-$env" "$_type" "$name" 1200s "$_target_image" "$_container"; then
    echo "ERROR: $_type/$name did not finish rolling out in 9b301c-$env."
    exit 1
  fi

  echo "Deployment complete!"
  exit 0
fi
# ----------------------------------------------------------------------------

# Every failed step is recorded rather than stopping the script, so a failure part-way through
# still scales the rest of the environment back up. The deploy then reports the failures and
# exits non-zero instead of claiming success.
_failures=()
fail () {
  echo "ERROR: $*"
  _failures+=("$*")
}

# Get current pod counts for all services (25 total - oracle not in dev)

# Stateless Services (10 services)
podsNginx=$(getPods nginx deployment $env)
podsEditor=$(getPods editor deployment $env)
podsSubscriber=$(getPods subscriber deployment $env)
podsNginxEditor=$(getPods nginx-editor deployment $env)
podsNginxSubscriber=$(getPods nginx-subscriber deployment $env)
podsCharts=$(getPods charts-api deployment $env)
podsApi=$(getPods api statefulset $env)
podsApiServices=$(getPods api-services deployment $env)
podsFFmpeg=$(getPods ffmpeg-service deployment $env)
podsTranscription=$(getPods transcription-service deployment $env)
# Live Events: one replica at most, it owns the live-audio topic.
podsLiveTranscription=$(getPods live-transcription-service deployment $env)

# Kafka Consumers - Stateless (8 services)
podsFolderCollection=$(getPods folder-collection-service deployment $env)
podsContent=$(getPods content-service deployment $env)
# DEV runs the local indexer; TEST and PROD only have the Elastic Cloud one.
if [[ "$env" == "dev" ]]; then
  podsIndexing=$(getPods indexing-service deployment $env)
else
  podsIndexingCloud=$(getPods indexing-service-cloud deployment $env)
fi
podsEventHandler=$(getPods event-handler-service deployment $env)
podsNotification=$(getPods notification-service deployment $env)
podsReporting=$(getPods reporting-service deployment $env)
podsChesRetry=$(getPods ches-retry-service deployment $env)
podsAutoClipper=$(getPods auto-clipper-service deployment $env)
podsAutomation=$(getPods automation-service deployment $env)
podsContentAnalysis=$(getPods content-analysis-service deployment $env)

# Kafka Consumers - Single-Instance (4 services)
podsScheduler=$(getPods scheduler-service deployment $env)
podsFileMonitor=$(getPods filemonitor-service deployment $env)
podsSyndication=$(getPods syndication-service deployment $env)
podsImage=$(getPods image-service deployment $env)

# Supporting Services
podsKafkaUI=$(getPods kafka-ui deployment $env)

# Tag all images in ACR ($tag → $env)
echo "Tagging images in ACR ($ACR_HOST): $tag → $env"

# Stateless Services
acr_tag nginx
acr_tag app
acr_tag nginx-editor
acr_tag nginx-subscriber
acr_tag charts-api
acr_tag api
acr_tag ffmpeg-service
acr_tag transcription-service
acr_tag live-transcription-service

# Kafka Consumers (Stateless)
acr_tag folder-collection-service
acr_tag content-service
acr_tag indexing-service
acr_tag event-handler-service
acr_tag notification-service
acr_tag reporting-service
acr_tag ches-retry-service
acr_tag auto-clipper-service
acr_tag automation-service
acr_tag content-analysis-service

# Kafka Producers (Single-Instance)
acr_tag scheduler-service
acr_tag filemonitor-service
acr_tag syndication-service
acr_tag image-service

# Stop everything
./stop.sh $env || fail "stop.sh did not stop every service"

# Start everything
echo "Scaling services back to original replica counts"

# Stateless Services
scale api $podsApi statefulset $env
scale api-services $podsApiServices deployment $env

# Wait until the API is running
rollout_status statefulset/api
rollout_status deployment/api-services

scale nginx $podsNginx deployment $env
scale editor $podsEditor deployment $env
scale subscriber $podsSubscriber deployment $env
scale nginx-editor $podsNginxEditor deployment $env
scale nginx-subscriber $podsNginxSubscriber deployment $env
scale charts-api $podsCharts deployment $env
scale ffmpeg-service $podsFFmpeg deployment $env
scale transcription-service $podsTranscription deployment $env
scale live-transcription-service $podsLiveTranscription deployment $env

# Kafka Consumers
scale folder-collection-service $podsFolderCollection deployment $env
scale content-service $podsContent deployment $env
if [[ "$env" == "dev" ]]; then
  scale indexing-service $podsIndexing deployment $env
else
  scale indexing-service-cloud $podsIndexingCloud deployment $env
fi
scale event-handler-service $podsEventHandler deployment $env
scale notification-service $podsNotification deployment $env
scale reporting-service $podsReporting deployment $env
scale ches-retry-service $podsChesRetry deployment $env
scale auto-clipper-service $podsAutoClipper deployment $env
scale automation-service $podsAutomation deployment $env
scale content-analysis-service $podsContentAnalysis deployment $env

# Kafka Producers (Single-Instance)
scale scheduler-service $podsScheduler deployment $env
scale filemonitor-service $podsFileMonitor deployment $env
scale syndication-service $podsSyndication deployment $env
scale image-service $podsImage deployment $env

# Supporting Services
# scale oracle $podsOracle deployment $env  # Not deployed in dev
scale kafka-ui $podsKafkaUI deployment $env

if [[ ${#_failures[@]} -gt 0 ]]; then
  echo
  echo "Deployment FAILED - ${#_failures[@]} step(s) did not succeed:"
  printf '  - %s\n' "${_failures[@]}"
  exit 1
fi
echo "Deployment complete!"
