"""Capture verified TEST digests and promote them without rebuilding or reading TEST tags."""
from concurrent.futures import ThreadPoolExecutor
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import threading
import time

REGISTRY = "bcgov-c4awhwfpcremdbga.azurecr.io"
TEST = "9b301c-test"
PROD = "9b301c-prod"
# Rolled out first, one after the other: nothing else starts until both are ready.
API_WORKLOADS = ("statefulset/api", "deployment/api-services")
# Rolled out after every other workload. charts-api rejects a caller that does not send its key,
# so its callers (the API and reporting-service) must already be on the new release.
LAST_WORKLOADS = ("deployment/charts-api",)


def run(*args, **kwargs):
    # Reads and deleting an old, fixed-name pod are safe to repeat after a lost
    # response. Never replay create: the migration may already have started.
    retryable = args[:2] in {("oc", "get"), ("oc", "logs")} or args[:3] == ("oc", "delete", "pod/db-migration")
    if retryable:
        args = (*args, "--request-timeout=30s")
    for attempt in range(5):
        try:
            return subprocess.run(args, check=True, text=True, capture_output=True, **kwargs).stdout.strip()
        except subprocess.CalledProcessError as error:
            message = (error.stderr or "").lower()
            permanent = any(text in message for text in ("forbidden", "unauthorized", "notfound", "x509:"))
            transient = any(text in message for text in (
                "connection refused", "connection reset by peer", "i/o timeout",
                "tls handshake timeout", "context deadline exceeded", "client.timeout", "unexpected eof",
            ))
            if not retryable or permanent or not transient or attempt == 4:
                raise
            print(f"OpenShift {args[1]} lost connectivity; retry {attempt + 1}/4 in 5s", flush=True)
            time.sleep(5)


def get(namespace, resource, *args):
    return json.loads(run("oc", "get", resource, "-n", namespace, *args, "-o", "json"))


def exists(namespace, resource):
    """True when the resource exists; any other oc failure (login, permissions) still raises."""
    return bool(run("oc", "get", resource, "-n", namespace, "--ignore-not-found", "-o", "name"))


def tag_exists(image):
    """True when the ACR tag exists. Only a missing manifest counts as absent; any other failure raises."""
    try:
        run("docker", "buildx", "imagetools", "inspect", image)
        return True
    except subprocess.CalledProcessError as error:
        if "not found" in (error.stderr or "").lower():
            return False
        raise


def repository(image):
    return image.split("@", 1)[0].split(":", 1)[0]


def digest_image(image, expected_repository):
    image = re.sub(r"^[a-z-]+://", "", image)
    if not re.fullmatch(re.escape(expected_repository) + r"@sha256:[0-9a-f]{64}", image):
        raise ValueError(f"Expected immutable {expected_repository} image, got {image!r}")
    return image


def container_for(workload, repo):
    matches = [c for c in workload["spec"]["template"]["spec"]["containers"]
               if repository(c["image"]) == repo]
    if len(matches) != 1:
        raise ValueError(f"Expected exactly one container using {repo}")
    return matches[0]


def running_image(workload, pods, repo):
    container = container_for(workload, repo)
    replicas = workload["spec"].get("replicas", 1)
    if replicas < 1:
        raise ValueError("Cannot certify an image in TEST with no running replicas")
    images = []
    for pod in pods:
        if pod["metadata"].get("deletionTimestamp"):
            continue
        statuses = [c for c in pod.get("status", {}).get("containerStatuses", [])
                    if c["name"] == container["name"]]
        if len(statuses) != 1 or not statuses[0].get("ready"):
            raise ValueError("TEST has an unready container")
        images.append(digest_image(statuses[0]["imageID"], repo))
    if len(images) != replicas or len(set(images)) != 1:
        raise ValueError("TEST replicas do not all run the same image digest")
    return images[0]


def capture():
    targets = []
    if os.environ["DEPLOY_API"] == "true":
        targets += [("statefulset", "api", "api"), ("deployment", "api-services", "api")]
    for item in json.loads(os.environ["SERVICE_MATRIX"])["include"]:
        targets.append(("deployment", item["deployment"], item["name"]))
    for item in json.loads(os.environ["FRONTEND_MATRIX"])["include"]:
        targets.append(("deployment", item["deployment"], "app"))
    entries = []
    for kind, name, image_name in targets:
        resource = f"{kind}/{name}"
        workload = get(TEST, resource)
        labels = workload["spec"]["selector"]["matchLabels"]
        if not labels or workload["spec"]["selector"].get("matchExpressions"):
            raise ValueError(f"Unsupported selector for {resource}")
        selector = ",".join(f"{key}={value}" for key, value in labels.items())
        pods = get(TEST, "pods", "-l", selector)["items"]
        image = running_image(workload, pods, f"{REGISTRY}/{image_name}")
        entries.append({"kind": kind, "name": name, "image": image})
    migration = os.environ.get("MIGRATION_IMAGE", "")
    if os.environ["RUN_MIGRATION"] == "true":
        digest_image(migration, f"{REGISTRY}/db-migration")
    elif migration:
        raise ValueError("Unexpected migration image")
    # One repository must never promote conflicting digests (e.g. the two API workloads).
    images = {}
    for entry in entries:
        repo = repository(entry["image"])
        if repo in images and images[repo] != entry["image"]:
            raise ValueError(f"TEST workloads disagree about {repo}")
        images[repo] = entry["image"]
    manifest = {"sha": os.environ["GITHUB_SHA"], "run_id": os.environ["GITHUB_RUN_ID"],
                "workloads": entries, "migration": migration}
    Path("release.json").write_text(json.dumps(manifest, indent=2) + "\n")
    with open(os.environ["GITHUB_STEP_SUMMARY"], "a") as summary:
        summary.write("## TEST release ready for PROD approval\n\n")
        summary.write(f"Commit: `{manifest['sha']}`\n\n| Workload | Tested image |\n|---|---|\n")
        for entry in entries:
            summary.write(f"| {entry['kind']}/{entry['name']} | `{entry['image']}` |\n")
        if migration:
            summary.write(f"| Database migration | `{migration}` |\n")


def migration_pod(image, api):
    source = container_for(api, f"{REGISTRY}/api")
    required = {"ConnectionStrings__TNO", "DB_POSTGRES_USERNAME", "DB_POSTGRES_PASSWORD"}
    env = [e for e in source.get("env", []) if e["name"] in required]
    if {e["name"] for e in env} != required or any("valueFrom" not in e for e in env):
        raise ValueError("PROD API must provide database configuration through config/secret references")
    return {"apiVersion": "v1", "kind": "Pod", "metadata": {"name": "db-migration", "namespace": PROD},
            "spec": {"restartPolicy": "Never", "imagePullSecrets": [{"name": "acr-secret"}],
                     "containers": [{"name": "db-migration", "image": image, "env": env,
                                     "resources": {"requests": {"memory": "2Gi", "cpu": "500m"},
                                                   "limits": {"memory": "4Gi", "cpu": "1000m"}}}]}}


def migrate(pod):
    run("oc", "delete", "pod/db-migration", "-n", PROD, "--ignore-not-found=true", "--wait=true", "--timeout=30s")
    run("oc", "create", "-f", "-", input=json.dumps(pod))
    deadline = time.monotonic() + 600
    while time.monotonic() < deadline:
        phase = get(PROD, "pod/db-migration")["status"].get("phase")
        if phase in {"Succeeded", "Failed"}:
            print(run("oc", "logs", "pod/db-migration", "-n", PROD))
            if phase == "Failed":
                raise ValueError("PROD database migration failed; workloads were not changed")
            return
        time.sleep(5)
    raise ValueError("PROD database migration timed out; workloads were not changed")


def resource_of(entry):
    return f"{entry['kind']}/{entry['name']}"


def rollout_command(entry, container):
    return ["bash", "openshift/scripts/release/rollout.sh", PROD,
            entry["kind"], entry["name"], "1200s", entry["image"], container]


def parallel_limit():
    """How many workloads roll out at once after the API (PROMOTE_PARALLEL, 1 to 8, default 4)."""
    value = os.environ.get("PROMOTE_PARALLEL", "4")
    if not re.fullmatch(r"[1-8]", value):
        raise ValueError("PROMOTE_PARALLEL must be a number from 1 to 8")
    return int(value)


def say(text):
    """Print progress. A log that cannot be written must not change or hide a rollout's result."""
    for stream in (sys.stdout, sys.stderr):
        try:
            print(text, file=stream, flush=True)
            return
        except Exception:
            continue


def roll_out_together(groups, limit):
    """Roll out each group of workloads in turn, at most `limit` workloads at a time.

    Each rollout's output is printed as one block when it ends. Once a rollout has failed no
    further rollout starts, in this group or a later one; those already running are left to
    finish, so no workload is abandoned half-way. The error names what failed and what was
    never started.
    """
    planned = [item for group in groups for item in group]
    # One lock makes "no rollout has failed, so start this one" a single step, and keeps the
    # printed blocks whole.
    lock = threading.Lock()
    started, failed = [], []

    def roll_out(item):
        entry, container = item
        resource = resource_of(entry)
        ok, output, log, process = False, "", None, None
        try:
            with lock:
                if failed:
                    return
                started.append(resource)
                # The output goes to a file, not a pipe, so waiting for the rollout never
                # depends on reading it.
                log = tempfile.TemporaryFile()
                say(f"Promoting {resource} to {entry['image']}")
                process = subprocess.Popen(rollout_command(entry, container),
                                           stdout=log, stderr=subprocess.STDOUT)
        except Exception as error:  # a rollout that cannot be started counts as failed
            output = f"{type(error).__name__}: {error}"
        if process is not None:
            # A rollout that has started is always waited for.
            ok = process.wait() == 0
            try:
                log.seek(0)
                output = log.read().decode(errors="replace")
            except Exception as error:  # the result stands; only its output is missing
                output = f"The output could not be read. {type(error).__name__}: {error}"
        if log is not None:
            try:
                log.close()
            except Exception:
                pass
        with lock:
            if not ok:
                failed.append(resource)
            say(f"::group::{resource}: {'rolled out' if ok else 'FAILED'}\n{output.strip()}\n::endgroup::")

    for group in groups:
        if failed:
            break
        with ThreadPoolExecutor(max_workers=limit) as pool:
            list(pool.map(roll_out, group))
    if failed:
        message = "PROD rollout failed: " + ", ".join(failed)
        not_started = [resource_of(entry) for entry, _ in planned if resource_of(entry) not in started]
        if not_started:
            message += "; not started: " + ", ".join(not_started)
        raise ValueError(message)


def promote(manifest):
    if manifest["sha"] != os.environ["GITHUB_SHA"] or manifest["run_id"] != os.environ["GITHUB_RUN_ID"]:
        raise ValueError("Release artifact does not belong to this workflow run")
    # Preflight every setting, workload and image before changing PROD.
    parallel_limit()
    planned = []
    skipped = []
    images = set()
    seen = set()
    for entry in manifest["workloads"]:
        if entry["kind"] not in {"deployment", "statefulset"} or not re.fullmatch(r"[a-z0-9-]+", entry["name"]):
            raise ValueError("Invalid workload in release artifact")
        repo = repository(entry["image"])
        if not repo.startswith(REGISTRY + "/"):
            raise ValueError("Unexpected registry")
        digest_image(entry["image"], repo)
        resource = f"{entry['kind']}/{entry['name']}"
        if resource in seen:
            raise ValueError(f"{resource} is listed twice in the release artifact")
        seen.add(resource)
        # TEST can run workloads PROD does not. Promoting never creates a
        # workload: one missing from PROD is reported and skipped, the rest of the release goes ahead.
        if not exists(PROD, resource):
            print(f"::warning::{resource} does not exist in {PROD}; skipped", flush=True)
            skipped.append(resource)
            continue
        workload = get(PROD, resource)
        container = container_for(workload, repo)["name"]
        planned.append((entry, container))
        images.add(entry["image"])
    pod = None
    if manifest["migration"]:
        image = digest_image(manifest["migration"], f"{REGISTRY}/db-migration")
        pod = migration_pod(image, get(PROD, "statefulset/api"))
        images.add(image)
    for image in sorted(images):
        run("docker", "buildx", "imagetools", "inspect", image)
    # Preserve the existing PROD tag for manual rollback. An image released to PROD for the first
    # time (a new service) has no :prod tag and nothing to preserve; any other failure stops here.
    for image in sorted(images):
        repo = repository(image)
        if tag_exists(f"{repo}:prod"):
            run("docker", "buildx", "imagetools", "create", "--tag", f"{repo}:prod-backup", f"{repo}:prod")
        else:
            print(f"{repo}:prod does not exist yet (first release); no prod-backup tag", flush=True)
    if pod:
        migrate(pod)
    for image in sorted(images):
        run("docker", "buildx", "imagetools", "create", "--tag", f"{repository(image)}:prod", image)
    # The API StatefulSet, then the API Deployment; a failure stops the promotion there.
    for entry, container in planned:
        if resource_of(entry) in API_WORKLOADS:
            print(f"Promoting {resource_of(entry)} to {entry['image']}", flush=True)
            subprocess.run(rollout_command(entry, container), check=True)
    # Then the services and frontends, several at a time, and last the workloads that need the
    # others to be on the new release.
    limit = parallel_limit()
    rest = [item for item in planned if resource_of(item[0]) not in API_WORKLOADS]
    roll_out_together([[item for item in rest if resource_of(item[0]) not in LAST_WORKLOADS],
                       [item for item in rest if resource_of(item[0]) in LAST_WORKLOADS]], limit)
    with open(os.environ["GITHUB_STEP_SUMMARY"], "a") as summary:
        summary.write(f"## PROD promotion completed\n\nDeployed TEST release `{manifest['sha']}` by digest.\n")
        if skipped:
            summary.write("\nNot in PROD, skipped: " + ", ".join(f"`{r}`" for r in skipped) + "\n")


if __name__ == "__main__":
    try:
        if sys.argv[1] == "capture":
            capture()
        elif sys.argv[1] == "promote":
            promote(json.loads(Path("release.json").read_text()))
        elif sys.argv[1] == "migration-image":
            pod = get(os.environ["NAMESPACE"], "pod/db-migration")
            if pod["status"]["phase"] != "Succeeded":
                raise ValueError("Migration has not succeeded")
            status = next(c for c in pod["status"]["containerStatuses"] if c["name"] == "db-migration")
            image = digest_image(status["imageID"], f"{REGISTRY}/db-migration")
            with open(os.environ["GITHUB_OUTPUT"], "a") as output:
                output.write(f"image={image}\n")
        else:
            raise ValueError("Unknown command")
    except (ValueError, subprocess.CalledProcessError) as error:
        print(str(error), file=sys.stderr)
        if isinstance(error, subprocess.CalledProcessError):
            print(error.stderr or "", file=sys.stderr)
        sys.exit(1)
