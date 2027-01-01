#!/usr/bin/env bash
# Shared by GitHub Actions and the manual Tekton release. Requires only Bash and oc.
set -euo pipefail
namespace=${1:?namespace required}
kind=${2:?kind required}
name=${3:?workload required}
timeout=${4:-600s}
image=${5:-}
container=${6:-$name}
resource="$kind/$name"

retry_seconds=${OC_RETRY_SECONDS:-300}
[[ "$retry_seconds" =~ ^(0|[1-9][0-9]*)$ ]] || { echo "OC_RETRY_SECONDS must be a number of seconds, like 300" >&2; exit 1; }

# Lost connectivity is worth another try; a refused or missing resource is not.
transient_error() {
  case "$1" in
    *Forbidden*|*Unauthorized*|*NotFound*|*'x509:'*) return 1 ;;
    *'i/o timeout'*|*'TLS handshake timeout'*|*'connection reset by peer'*|*'connection refused'*|*'context deadline exceeded'*|*'Client.Timeout'*|*'unexpected EOF'*) return 0 ;;
    *'was refused'*|*'Unable to connect to the server'*|*'no route to host'*|*'network is unreachable'*|*'client connection lost'*) return 0 ;;
    *) return 1 ;;
  esac
}

# One request gives up after this long, so that a lost connection is seen and tried again.
read_timeout=(--request-timeout=10s)
change_timeout=(--request-timeout=30s)

# Run oc, trying again while the connection to the cluster is lost. It keeps trying for
# OC_RETRY_SECONDS (default 300) after the first lost connection; any other error fails at once.
# Use it only for reads and for changes that give the same result when they are repeated.
# Only the output of the attempt that succeeds is printed. With --stream as the first argument the
# output is not held back; use that for long waits whose output is not captured.
oc_retry() {
  local stream='' deadline='' output errors error status
  if [[ "$1" == --stream ]]; then stream=1; shift; fi
  output=$(mktemp)
  errors=$(mktemp)
  while :; do
    status=0
    if [[ -n "$stream" ]]; then
      oc "$@" 2>"$errors" || status=$?
    else
      oc "$@" >"$output" 2>"$errors" || status=$?
    fi
    error=$(cat "$errors")
    [[ -z "$error" ]] || printf '%s\n' "$error" >&2
    if (( status == 0 )); then
      cat "$output"
      rm -f "$output" "$errors"
      return 0
    fi
    [[ -n "$deadline" ]] || deadline=$((SECONDS + retry_seconds))
    if ! transient_error "$error" || (( SECONDS >= deadline )); then
      rm -f "$output" "$errors"
      return "$status"
    fi
    echo "oc $1 lost connectivity; retrying." >&2
    sleep 5
  done
}

pod_selector() {
  local selector
  selector=$(oc_retry get "$resource" -n "$namespace" "${read_timeout[@]}" -o 'go-template={{range $key, $value := .spec.selector.matchLabels}}{{$key}}={{$value}},{{end}}') || return 1
  selector=${selector%,}
  [[ -n "$selector" ]] || { echo "$resource has no pod selector" >&2; return 1; }
  printf '%s' "$selector"
}

if [[ "$kind" == statefulset ]]; then
  # The API cannot overlap old/new instances. Preserve its configured capacity.
  replicas=$(oc_retry get "$resource" -n "$namespace" "${read_timeout[@]}" -o 'jsonpath={.spec.replicas}')
  (( replicas > 0 )) || { echo "$resource has no desired replicas; cannot verify API readiness" >&2; exit 1; }
  selector=$(pod_selector)
  # Checked before anything is stopped: the timeout is a number of seconds, like 600s.
  [[ "$timeout" =~ ^(0|[1-9][0-9]*)s$ ]] || { echo "timeout must be a number of seconds, like 600s" >&2; exit 1; }
  seconds=${timeout%s}
  wait_errors=$(mktemp)
  query_errors=$(mktemp)
  trap 'rm -f "$wait_errors" "$query_errors"' EXIT
  oc_retry scale "$resource" -n "$namespace" "${change_timeout[@]}" --replicas=0
  # After a lost connection the pods are listed again first: waiting on pods that are already gone
  # is an error. A failed listing stops the script; the new pods never start beside the old ones.
  wait_deadline=$((SECONDS + seconds))
  wait_timeout=$timeout
  lost_deadline=''
  while :; do
    pods=$(oc_retry get pods -n "$namespace" -l "$selector" "${read_timeout[@]}" -o name)
    [[ -n "$pods" ]] || break
    if oc wait pod -n "$namespace" -l "$selector" --for=delete --timeout="$wait_timeout" 2>"$wait_errors"; then
      cat "$wait_errors" >&2
      break
    fi
    error=$(cat "$wait_errors")
    [[ -z "$error" ]] || printf '%s\n' "$error" >&2
    [[ -n "$lost_deadline" ]] || lost_deadline=$((SECONDS + retry_seconds))
    if ! transient_error "$error" || (( SECONDS >= lost_deadline )); then
      exit 1
    fi
    echo "oc wait lost connectivity; retrying." >&2
    # The next wait gets the time that is left, not the whole timeout again.
    remaining=$((wait_deadline - SECONDS))
    (( remaining > 0 )) || remaining=1
    wait_timeout="${remaining}s"
    sleep 5
  done
  # Leave it stopped on failure: never start downstream services after a partial API update.
  if [[ -n "$image" ]]; then
    oc_retry set image "$resource" "$container=$image" -n "$namespace" "${change_timeout[@]}"
  fi
  oc_retry scale "$resource" -n "$namespace" "${change_timeout[@]}" --replicas="$replicas"
  # Works for both OnDelete and RollingUpdate StatefulSets after a full stop/start.
  deadline=$((SECONDS + seconds))
  while :; do
    request_seconds=$((deadline - SECONDS))
    (( request_seconds <= 10 )) || request_seconds=10
    (( request_seconds > 0 )) || request_seconds=1
    if status=$(oc get "$resource" -n "$namespace" --request-timeout="${request_seconds}s" -o 'jsonpath={.metadata.generation}{"|"}{.status.observedGeneration}{"|"}{.status.readyReplicas}{"|"}{.status.currentRevision}{"|"}{.status.updateRevision}' 2>"$query_errors"); then
      cat "$query_errors" >&2
      IFS='|' read -r generation observed ready current_revision update_revision <<< "$status"
      if (( ${observed:-0} >= ${generation:-1} && ${ready:-0} == replicas )) &&
        [[ -n "$update_revision" && "$current_revision" == "$update_revision" ]]; then
        break
      fi
    else
      # A failed observation does not mean the workload failed. Retry transport
      # errors without replaying the stop/start, but keep permanent errors fatal.
      error=$(cat "$query_errors")
      printf '%s\n' "$error" >&2
      transient_error "$error" || exit 1
      echo "$resource readiness query lost connectivity; retrying within ${timeout}." >&2
    fi
    (( SECONDS < deadline )) || { echo "$resource readiness timed out" >&2; exit 1; }
    delay=$((deadline - SECONDS))
    (( delay <= 5 )) || delay=5
    sleep "$delay"
  done
elif [[ "$kind" == deployment ]]; then
  max_surge=${MAX_SURGE:-1}
  [[ "$max_surge" =~ ^[1-9][0-9]*$ ]] || { echo "MAX_SURGE must be a positive integer" >&2; exit 1; }
  if [[ "$name" == api-services ]]; then
    replicas=$(oc_retry get "$resource" -n "$namespace" "${read_timeout[@]}" -o 'jsonpath={.spec.replicas}')
    (( replicas > 0 )) || { echo "$resource has no desired replicas; cannot verify API readiness" >&2; exit 1; }
  fi
  # A Deployment whose manifest declares Recreate must never run two pods at once (the live
  # transcription service is a single ordered Kafka consumer that holds each live event's state),
  # so it keeps Recreate: the old pod stops before the new one starts. Every other Deployment
  # rolls with surge and no unavailability; the merge patch preserves replica counts and settings.
  strategy=$(oc_retry get "$resource" -n "$namespace" "${read_timeout[@]}" -o 'jsonpath={.spec.strategy.type}')
  if [[ "$strategy" != Recreate ]]; then
    oc_retry patch "$resource" -n "$namespace" "${change_timeout[@]}" --type=merge \
      -p '{"spec":{"strategy":{"type":"RollingUpdate","rollingUpdate":{"maxSurge":'"$max_surge"',"maxUnavailable":0}}}}'
  fi
  if [[ -n "$image" ]]; then
    oc_retry set image "$resource" "$container=$image" -n "$namespace" "${change_timeout[@]}"
  fi
  # Restart the pods the way `oc rollout restart` does, by setting restartedAt on the pod template.
  # The value is fixed for this run, so sending it again after a lost connection changes nothing
  # and the pods are not restarted a second time.
  restarted_at=$(date -u +%Y-%m-%dT%H:%M:%SZ)
  oc_retry patch "$resource" -n "$namespace" "${change_timeout[@]}" --type=merge \
    -p '{"spec":{"template":{"metadata":{"annotations":{"kubectl.kubernetes.io/restartedAt":"'"$restarted_at"'"}}}}}'
  echo "$resource restarted"
  oc_retry --stream rollout status "$resource" -n "$namespace" --timeout="$timeout"
else
  echo "Unsupported workload kind: $kind" >&2
  exit 1
fi
oc_retry get "$resource" -n "$namespace" "${read_timeout[@]}" -o wide
# Print the resolved running digests as release evidence, not just mutable tag names.
selector=$(pod_selector)
oc_retry get pods -n "$namespace" -l "$selector" "${read_timeout[@]}" \
  -o 'custom-columns=NAME:.metadata.name,READY:.status.containerStatuses[*].ready,IMAGE:.status.containerStatuses[*].imageID'
