# Recover the 2026-12-16 production promotion

Run: https://github.com/bcgov/tno/actions/runs/49694955440
Commit: `28d2555ca4f3b409887fa7a0fda445db62830480`.

TEST completed successfully. PROD logged in and completed image preflight and backup
tagging, then lost connectivity to the OpenShift API during
`oc delete pod/db-migration --ignore-not-found=true --wait=true`.
The error was `connect: connection refused` for `142.34.194.119:6443`.
The new migration, promotion to `:prod`, and application rollouts had not started.
The missing `contentmigration-service` was only a skip warning.

The fix retries transient failures for reads, logs and removal of the previous
migration pod (five attempts, a 30-second request timeout and five-second delays).
Authentication, authorization and certificate failures remain fatal. Migration pod
creation is never automatically replayed because a lost response could mean it
already started. Persistent cluster/network outages still require recovery before
deployment can proceed.

## Manual deployment

Use the updated checkout containing the digest-aware `bash do oc deploy` fix.
Run from the repository root, with Docker running, `oc`, `curl` and either `jq`
or Python installed, and an OpenShift login able to access PROD and the tools
project. The deploy helper supports ACR credentials in `openshift/.env`.

The pipeline publishes `test` tags. Use `-t test` to promote those existing images
to `prod`; no recovery tags or rebuilds are required. The commands below deploy
the current TEST images for the workloads selected by this release. If another
TEST build has run since the failed promotion, those tags may have changed. To
reproduce the specific run instead, retrieve its `tested-release-49694955440`
artifact and use the immutable digests listed below.

Run the block in Bash. The first two lines clear strict options left in your
interactive shell by the earlier instructions. Strict error handling is scoped to
a child Bash process, so a failed deployment stops the sequence without closing
your terminal. Variables defined inside that process do not persist afterward.

```bash
set +eu
set +o pipefail
bash <<'RECOVERY_BASH'
set -euo pipefail
tag=test

bash do oc deploy -e prod -n db-migration -t "$tag"
bash do oc deploy -e prod -n api -t "$tag"
bash do oc deploy -e prod -n api-services -t "$tag"

for workload in \
  content-service indexing-service-cloud transcription-service \
  content-analysis-service live-transcription-service reporting-service \
  notification-service scheduler-service ffmpeg-service event-handler-service \
  ches-retry-service syndication-service filemonitor-service image-service \
  auto-clipper-service folder-collection-service editor subscriber; do
  bash do oc deploy -e prod -n "$workload" -t "$tag"
done
RECOVERY_BASH
```

If a deployment fails, keep its error output and do not continue to the next
workload. To capture a retry of only the migration, run:

```bash
set +eu
set +o pipefail
bash do oc deploy -e prod -n db-migration -t test 2>&1 | tee /tmp/tno-db-migration.log
printf 'Deploy exit status: %s\n' "${PIPESTATUS[0]}"
```

Each command waits for its rollout; API StatefulSet deployment stops its old pods
and restores its replica count before proceeding. The migration copies database
configuration references from PROD's API; it applies all pending EF migrations.
The failed run already saved existing PROD image tags as `prod-backup` before the
connection failure. Do not rerun the full promotion after partial recovery without
checking those backup tags, because another promotion can overwrite them.

This release requires **19 distinct images**: `db-migration`, `api`, `app`, and the
16 backend service images below. `api` serves both API workloads; `app` serves both
editor and subscriber. `indexing-service-cloud` uses the `indexing-service` image.
No charts, nginx, Elasticsearch migration, or contentmigration image was selected
by this release. Avoid an unqualified `bash do oc deploy -e prod`: it deploys a
broader set of images and stops the whole environment. `bash do oc release` also
builds new images, so it does not reproduce the captured TEST release.

## Tested image inventory

Registry: `bcgov-c4awhwfpcremdbga.azurecr.io`.

| Target | Image and tested digest |
| --- | --- |
| `statefulset/api` | `api@sha256:05cbeb8cbfbacd8009c0d565723b30dfb8329c03af2db889dd2d0769d812d312` |
| `deployment/api-services` | `api@sha256:05cbeb8cbfbacd8009c0d565723b30dfb8329c03af2db889dd2d0769d812d312` |
| `deployment/content-service` | `content-service@sha256:2410a8aea1df8fb75eadfceb86277a017bc3e2c9e7819fcd24be12c01e5cdb43` |
| `deployment/indexing-service-cloud` | `indexing-service@sha256:963f99a3be904076027d5c6e2576f09278fd8920976de2c3503cd3b852491215` |
| `deployment/transcription-service` | `transcription-service@sha256:c01f68887dccf3c7a6fbc25e1013a8c93525120f75185908fc19c1529f0cbe7f` |
| `deployment/content-analysis-service` | `content-analysis-service@sha256:66920b4738e0473cdf62dc5ee2efa2c8e37ac4a7a2348c3758a6a73d6d047111` |
| `deployment/live-transcription-service` | `live-transcription-service@sha256:cc10ac010e9e39948c292f35bb1a950c6429ae044404ee4eb2631fa2a1dcbd5c` |
| `deployment/reporting-service` | `reporting-service@sha256:15a43c72fad1dc627ab28abb051c350c65a019a19cc30fe32936a42b357f682a` |
| `deployment/notification-service` | `notification-service@sha256:9d4bc2cbaf68b853de16c6e4b4045361d8401a5f133fd5beeade4cb562f25b16` |
| `deployment/scheduler-service` | `scheduler-service@sha256:815309138aa7836ab94adc2f0360393568fff1d7e131dfb8494518ab45db3045` |
| `deployment/ffmpeg-service` | `ffmpeg-service@sha256:14f6fdc91cfaaf6640a70b4a7c9063886bf5970dc8c6d2afff0cb176172e25a9` |
| `deployment/event-handler-service` | `event-handler-service@sha256:b57f6cd18013709cf11143166aad928fc7ccf1fc9221398cd7ed230beafc7c2f` |
| `deployment/ches-retry-service` | `ches-retry-service@sha256:0695aff0f43ace255b15e617ae4b762790521400d576f7a25016c715c33dff3d` |
| `deployment/syndication-service` | `syndication-service@sha256:8030f2b660d55b750a43d61c4d046fe50b7787338604547bec96a093f751093f` |
| `deployment/filemonitor-service` | `filemonitor-service@sha256:b74eeb5f186fbeb496350a14424749540cadf9a8f53d4ab6a0860d7f188b15a5` |
| `deployment/image-service` | `image-service@sha256:8b3996b978f477da393833b4f58e009033ebbb214e94d4d6e3ec668252d9e4a7` |
| `deployment/auto-clipper-service` | `auto-clipper-service@sha256:82e11c226201f36150594ef4e50b1d31606714416cfeade8a0d9952f78f90d49` |
| `deployment/folder-collection-service` | `folder-collection-service@sha256:0d72eda7308e658d4c3290934dc205e93f6d8114230f187673b11ffdad21e1b2` |
| `deployment/editor` | `app@sha256:8491128f01aa3ab4bde86f9becc6ba9c505f1d71d99dbbefcf1682e3fc9dbca3` |
| `deployment/subscriber` | `app@sha256:8491128f01aa3ab4bde86f9becc6ba9c505f1d71d99dbbefcf1682e3fc9dbca3` |
| Migration Job | `db-migration@sha256:0385cb89fe35dc26b7c4cb484b6fdb5692dd4f8dca5938c9f549906a3d620f90` |
