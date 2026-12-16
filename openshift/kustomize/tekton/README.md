# Manual Tekton releases

GitHub Actions owns automatic releases: `dev` → `9b301c-dev`, `master` →
`9b301c-test`. Tekton is a manually invoked fallback. The `database-migration` and `deploy-all`
pipelines also support explicitly selected production releases.
The `git-webhook-dev` and `git-webhook-master` EventListeners now reject push
notifications through a constant-false CEL filter. Their definitions remain in
Git so reapplying them cannot accidentally re-enable duplicate releases.

## Reconcile installed definitions after merge

From the repository root, while no release is active:

```bash
bash openshift/scripts/release/install-tekton.sh --dry-run=server
bash openshift/scripts/release/install-tekton.sh
```

The script disables automatic listeners first and installs the current git,
build, migration, deployment tasks and `buildah-all`, `deploy-all`, and
`database-migration` pipelines.
It uses the cluster-provided `openshift/cli:latest` image stream, matching the live
tasks; the retired ACR `openshift-cli:latest` tag is not used. It does not start a
release or change application workloads. Existing service
accounts, registry secrets, bindings, and storage must already exist.

The previous live build task used retired `services/net/...` Dockerfile paths.
The current task uses `src/...`, resolves Dockerfiles against their actual build
contexts, and checks out the requested Git commit rather than silently using the
latest branch head. It does not trace registry credentials. Rotate the registry
credential previously exposed by the old task's shell tracing using the normal
credential-management procedure; the installer does not rotate credentials.

## Start a manual release

Use the OpenShift Pipelines UI to start **buildah-all**, or copy
`base/pipeline-runs/manual-release.yaml`, replace `GIT_REF` with the exact merged
commit SHA, select the matching branch/environment, and run `oc create -f` on the
edited file. Use `dev`/`dev` or `master`/`test`. The default example targets dev.
Do not run it concurrently with GitHub Actions deployment to the same environment.

`COMPONENT=all` builds the supported components and runs the migration. `*` selects
components changed in the chosen commit. For deployment and database migration, an
explicit component ID or comma-separated list selects only those components. For a multi-commit recovery release, prefer `all`.
The source workspace uses the existing `repo` PVC; the conditions workspace gets
its own PVC. Use an image tag unique to the release instead of reusing `latest`.

Release order:

1. Check out the exact commit and identify changes.
2. Build images and push to ACR.
3. Run the required database migration, using `montford` in dev or `mooncrest` in
   test (or the target API database references for production). A failure blocks the pipeline.
4. Promote selected images, stop/update/start StatefulSet `api`, and roll Deployment
   `api-services`. Both APIs must become ready before any other service starts.
5. Roll the remaining selected Deployments in parallel, preserving their replica
   counts. Any failed rollout fails the task.

The deployment task runs `openshift/scripts/release/rollout.sh` from the checked-out
commit. Therefore the fallback must use a commit containing the updated scripts.
Test uses `indexing-service-cloud`; both frontends use the single `app` image.
The API StatefulSet stops before restarting. Deployments configured as Recreate
also retain that strategy, including live transcription.

`deploy-all` is a deployment-only pipeline for already-built images and uses the
same migration/API gates. Legacy pipeline examples elsewhere in this directory
are not installed by the reconciliation script. Elasticsearch migration orchestration remains separate.

## Verification

```bash
python3 -m unittest discover -s .github/scripts -v
python3 -m unittest discover -s openshift/scripts/tests -p 'test_release*.py' -v
```

Tests use fake OpenShift/Buildah commands to exercise failure handling, migration
timeouts, both API gates, replica preservation, and build paths. Server-side dry
run checks the installed Tekton API schema. An actual dev release is still needed
to validate cluster capacity, image pulls, migrations, and application readiness.

## Repairing the December 16 failed runs

`database-migration-tqyl72` failed during registry login: its installed
`build-component` task defaulted to the internal registry instead of ACR.
`deploy-all-wwb1n3` failed because its migration task rejected `prod`.
The corrected pipelines explicitly pass `IMAGE_REGISTRY` to every relevant task;
application images come from `bcgov-c4awhwfpcremdbga.azurecr.io`. The Buildah tool
image also comes from ACR (`bcgov-c4awhwfpcremdbga.azurecr.io/buildah:latest`).

For **database-migration**, start a new run with:

- `GIT_REF=master`, `IMAGE_TAG=test`, `DEPLOY_TO=prod`.
- `FORCE_BUILD=no` to use the existing image. `yes` explicitly builds/pushes a new
  image using `src/libs/Dockerfile` and the `src/libs` context.
- `SERVER` empty: the task copies the configmap/secret references from the target
  API StatefulSet. If supplied, SERVER must match that API's secret. Do not reuse
  the old run's `SERVER=montford` for production.

For **deploy-all**, use `GIT_SOURCE=master`, `IMAGE_TAG=test`, `DEPLOY_TO=prod` and
`COMPONENT=api,api-services` for the two APIs only. Add `db-migration` to the list
if migration should run first. The pipeline accepts component IDs or workload
aliases, rejects unknown selections, and does not deploy other last-commit changes
when an explicit list is provided. `COMPONENT=all` selects all supported components,
including migration. `*` retains change detection.

Migration runs as a uniquely named Job, with a 30-minute execution deadline and
no automatic retries. Its logs and status remain available for 24 hours. A failure
blocks dependent deployment tasks. Registry credentials are passed on stdin and
are not shell-traced. The retired contentmigration service is excluded.

Do not rerun the old PipelineRuns unchanged: they retain their old parameters and
may retain task specifications. Create new runs using the corrected definitions.
Updating definitions alone does not deploy any applications or run migrations.

### CLI discovery hangs

The Silver cluster is OpenShift 4.18. Use an `oc` 4.18 client. On the affected VM,
`oc` 4.8.11 hung on normal discovery while raw API requests and `oc` 4.18 completed.
Obtain the Linux client from
https://mirror.openshift.com/pub/openshift-v4/clients/ocp/stable-4.18/openshift-client-linux.tar.gz,
replace the `oc` found by `command -v oc`, and run `hash -r`. Existing kubeconfig
credentials remain valid. Verify with `oc version --client` and a read-only
`oc get deployment nginx -n 9b301c-prod --request-timeout=15s` before deployment.
