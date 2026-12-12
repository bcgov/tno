# Elasticsearch migration 1.0.11

The tool coordinates native Elasticsearch `_reindex` tasks. It does **not** rebuild the whole
content corpus from PostgreSQL. It copies both existing content indexes, setting Elasticsearch's
external `_version` from `projectionRevision` (legacy missing revisions start at zero). It then
hydrates current analyses and content with system topics from PostgreSQL, scans lightweight
ID/revision projections, and repairs missing/stale documents and removes extras in bounded batches.
Published documents never retain unapproved audio/video transcript bodies or their analysis.
The evidence index is populated and checked against current analyses.

To run it in OpenShift, follow the [operations runbook](../../../../openshift/kustomize/elastic-migration/README.md).

Writers do not need to be paused. Every copy, repair and live write is versioned by
`projectionRevision`, so an older revision can never replace a newer one. Live writes go through the
aliases to the old indexes until cutover. A PostgreSQL session advisory lock prevents two migration
coordinators for the same database from running concurrently.

## Steps

`Elastic__Step` (`--step`/`-s`, or `-p` through `bash do oc deploy -n elastic-migration`) runs one step of a single migration named
by `Elastic__MigrationVersion`; `all`, the default, runs every step in order. Only migrations that
override `SupportsSteps` accept a step, and a rollback always runs every step. Each step records its
completion in the destinations' mapping `_meta`, and the next step refuses to start until it is there.

| Step | 1.0.11 |
| --- | --- |
| `prepare` | Create the destinations with their mappings and the old indexes' dynamic mappings. They load with 0 replicas, `refresh_interval: -1` and `gc_deletes: 48h`; the intended replicas and `gc_deletes` are kept in `_meta`. Runs the `up/pre` scripts. |
| `copy` | Native `_reindex` of both content indexes. |
| `verify` | Rehydrate analyses and system-topic content, then compare and repair. |
| `cutover` | Restore the settings, wait for the replicas, move the aliases, verify again, run the `up` and `up/post` scripts, record history. |

Between `prepare` and `cutover` a second indexing service can write live changes straight into the
destinations (`Elastic__ContentIndex`, `Elastic__PublishedIndex`, `Elastic__EvidenceIndex` set to the
names `prepare` logs). The long `gc_deletes` keeps its deletes, so the copy cannot bring deleted
content back. Repairs treat a version conflict as success: a newer revision is already indexed.

## Targets and prerequisites

| Environment | Primary Elasticsearch | Index ConfigMap | Credential Secret |
| --- | --- | --- | --- |
| DEV | OpenShift Elasticsearch | `indexing-service` | `elastic` (basic auth) |
| TEST / PROD | Elasticsearch Cloud | `indexing-service-cloud` | `elastic-cloud` (API key) |

Read the actual `CONTENT_INDEX` and `PUBLISHED_INDEX` values from the selected ConfigMap; names
are different between DEV and Cloud. Only the primary cluster is migrated. Additional OpenShift
storage in TEST does not increase Elasticsearch Cloud storage. Check Cloud capacity separately;
PROD does not need additional OpenShift Elasticsearch storage to migrate its Cloud cluster.

Before starting:

1. Take/verify a usable Elasticsearch snapshot and database backup. Check the destination cluster's
   health, shard allocation, disk watermarks, and free storage. `_reindex` still needs a second copy
   of primary data plus replicas and indexing overhead. The tool preserves each source index's
   shard/replica counts instead of imposing the old three-replica template. Concrete-index backup
   clones preserve replica counts too; allow additional temporary space if the storage cannot
   hard-link the source segments. Never disable production disk watermarks to force the migration.
2. Verify PostgreSQL has the content-analysis schema and `content.projection_revision` column.
   Inspect the target cluster's migration history. DEV was at 1.0.10; the inspected TEST history
   was empty and PROD's migration index was absent. Verify the existing schema before explicitly
   baselining those clusters to 1.0.10. A baseline records history; it does not apply missing changes.
3. Ensure the Elasticsearch credential can read source indexes/settings, create/write destination
   indexes and mappings, read cluster tasks/health, manage aliases, clone concrete indexes, and
   write migration history. Concrete-index replacement also requires deleting that concrete name.
   The backup clone is checked for recovered primaries before replacement.
4. Keep PostgreSQL, Kafka, and the primary Elasticsearch cluster running. Preserve Kafka consumer
   groups/offsets; do not delete topics or reset offsets.

## Failed DEV run: old partial destinations

The original database-rebuild migration left `content_v1.0.11`, `unpublished_content_v1.0.11`, and
possibly `content_evidence_v1.0.11`. The tool **never automatically deletes** retained destinations.
New cycles use generation-suffixed names, so these older fixed-name indexes do not block an upgrade.
A collision at a generated destination requires matching ownership and cycle metadata; otherwise
the tool refuses and names the index.

Before explicitly deleting any old partial destination, inspect `GET /_alias`, the index's mapping,
and `GET /_tasks?actions=*reindex&detailed=true`. Confirm no alias uses it and no process/task writes
it. Remove only those verified partial destinations. Keep the live 1.0.10 indexes. Do not use a
wildcard deletion command. An index with matching native migration generation metadata is resumed, not deleted.

## Build and run

From the repository root, after the checks above:

```bash
make -C openshift build n=elastic-migration t=latest
make -C openshift push n=elastic-migration t=latest
make -C openshift deploy n=elastic-migration e=dev t=latest m=1.0.11            # every step
make -C openshift deploy n=elastic-migration e=dev t=latest m=1.0.11 p=prepare  # one step
```

For a verified Cloud schema without history, explicitly supply the baseline:

```bash
ELASTIC_MIGRATION_BASELINE=1.0.10 \
  make -C openshift deploy n=elastic-migration e=test t=latest m=1.0.11
# Use e=prod for the PROD Cloud primary, after validating TEST.
```

The GitHub Actions workflow uses the same deployment script. Its manual inputs take an optional
baseline. A hosted runner may time out before a long Job finishes; inspect the Job or reconnect using the CLI.

| Script environment variable | Default | Purpose |
| --- | --- | --- |
| `ELASTIC_MIGRATION_BASELINE` | empty | Baseline only when history is absent |
| `ELASTIC_MIGRATION_REQUESTS_PER_SECOND` | -1 | New-task document throttle; positive integer or unlimited (-1) |
| `MIGRATION_ACTIVE_DEADLINE_SECONDS` | 86400 | Elasticsearch Job execution limit; DB Jobs still default to 1800 |
| `MIGRATION_STARTUP_TIMEOUT_SECONDS` | 900 | Separate wait for image/container startup |

Direct tool invocations use `Elastic__BaselineVersion`, `Elastic__ReindexRequestsPerSecond` and
`Elastic__Step`. `Elastic__NumberOfShards` and `Elastic__NumberOfReplicas`
can explicitly override preserved topology. `Elastic__EvidenceIndex` defaults to `content_evidence`.

## Recovery and cutover

Destination mapping `_meta` persists the source index name/UUID, Elasticsearch task ID, and copy
completion. A replacement Job reconnects to that task. `X-Opaque-Id` identifies a task launched just
before the coordinator lost its response. If the server loses a task (for example after a node
restart), the tool clears the stale task ID and fails with instructions to rerun. The next run
replays into the retained destination using external versions, without overwriting newer repairs.
Task failures and cancellations never count as completion; the next run copies again. A replaced
source UUID or unmanaged destination fails closed.

**Stopping or timing out the Kubernetes Job does not cancel a server-side Elasticsearch task.**
Inspect the logged task with `GET /_tasks/<task-id>`; either let it finish and
rerun, or cancel it explicitly with `POST /_tasks/<task-id>/_cancel` and wait for cancellation before
cleanup. Never delete a destination while its task is running. Existing tasks keep their original
throttle; use `POST /_reindex/<task-id>/_rethrottle?requests_per_second=...` to change it.

The migration compares database IDs/revisions with both `_source.projectionRevision` and `_version`
in the target. Counts alone are insufficient. It repairs differences pass by pass. A document the
comparison finds that the database no longer has is deleted; one the database still has (created
while the comparison ran) is indexed again instead. Content that changes during a pass differs in
the next one at a newer revision and is repaired; once no difference is left over from an earlier
pass, live changes are left to the indexing service. A difference at the same revision after its
repair fails the migration. It also verifies published membership and evidence membership. Aliases
move in one atomic request and are checked again before history is recorded.
If the alias name is currently a concrete index (common on Cloud), the tool clones it to a backup,
waits for the backup's primaries, and replaces the concrete name with the alias in the same request.
A crash after alias cutover is recoverable: rerunning reuses the targets and verifies before recording
history. Migration history uses a stable version ID so a retry cannot create duplicate records.

After success, inspect aliases, test editor/subscriber search and published transcript filtering,
then keep the old indexes/backups until the application
checks and the retention window pass. Old copies cost storage; deletion is an explicit later action.

Rollback to `m=1.0.10` also requires storage. It performs a native copy into
rollback destinations, removes analysis fields from the copied documents, repairs from PostgreSQL,
and switches aliases. It retains the 1.0.11/evidence indexes. Each cycle uses destinations suffixed with a generation derived from the source index UUIDs.
Interrupted runs reuse that generation, including after alias cutover. Subsequent upgrade/rollback
cycles create fresh destinations without deleting retained backups. Rollback removes the evidence
alias atomically with the primary alias switch. Clean up retained generations explicitly after validation.

## Retire OpenShift Elasticsearch in TEST/PROD

The TEST/PROD overlays and local Compose indexing defaults keep local `elastic` StatefulSet and local `indexing-service` Deployment replicas
to zero. `indexing-service-cloud` remains enabled. Before applying that state, confirm API, reporting,
search, evidence lookup, and all relevant services use the Cloud endpoint and smoke-test Cloud reads
and writes. Then stop the secondary local writer and cluster:

```bash
oc scale deployment/indexing-service --replicas=0 -n 9b301c-test
oc scale statefulset/elastic --replicas=0 -n 9b301c-test
oc scale deployment/indexing-service --replicas=0 -n 9b301c-prod
oc scale statefulset/elastic --replicas=0 -n 9b301c-prod
```

Retire it during an indexing pause: stop the local `indexing-service`, then the Cloud writer, move the Cloud writer's
consumer group to the local one's position and set its `INDEX_ONLY` to `false` before it starts again. From then on it
is the only service that updates content status and sends alerts, notifications and folder messages, and it picks up
exactly where the local one stopped. The ordered steps are in the
[1.0.11 checklist](../../../../openshift/kustomize/elastic-migration/1.0.11.md#31-pause-indexing-and-retire-the-local-cluster). Scaling down retains local
PVCs and therefore does not release storage quota. Reclaim local PVCs only after snapshots and Cloud
verification, checking the PV reclaim policy first. This branch does not delete cluster data or apply
these operational changes automatically.

## Verification

```bash
dotnet build src/tools/elastic/migration/
python3 -m unittest discover -s openshift/scripts/tests -v
# Point ONLY to an explicitly disposable, local Elasticsearch instance:
MMI_ELASTIC_TEST_URL=http://127.0.0.1:19274 \
MMI_MIGRATION_TEST_POSTGRES='Host=127.0.0.1;Port=15439;Database=postgres;Username=postgres;Password=migration-test-only' \
  dotnet test src/tools/elastic/tests/
```

The native integration tests create uniquely named indexes and delete only their own indexes. Without
`MMI_ELASTIC_TEST_URL`, Elasticsearch tests are skipped. They exercise real Painless transformations,
legacy version zero and subsequent writes, published transcript filtering, restart recovery, failed,
cancelled and missing tasks, source replacement, and rollback transformation. The PostgreSQL-backed
tests create uniquely named databases, verify targeted repairs/evidence membership, conversion of
concrete indexes to aliases, restart after cutover, and rollback, and run the steps in and out of
order with a simulated second indexing service writing and deleting between them, then drop only
those test databases.
It requires `MMI_MIGRATION_TEST_POSTGRES` with a local role allowed to create/drop databases.
CI runs the suite on every version an environment runs before the 9.x upgrade, 8.19.21 (PROD), 8.19.25
(Local, DEV) and 8.19.26 (TEST), and on 9.5.7, the target for every environment.

The comparison checks membership and revisions, not every original document field. Legacy revision
zero assumes the old indexed document was correct before revision tracking; equal-revision body
corruption cannot be detected without reading/reconstructing those bodies. Current analyses and
system-topic content are explicitly rehydrated.

References: [Elasticsearch 7.17 reindex](https://www.elastic.co/guide/en/elasticsearch/reference/7.17/docs-reindex.html),
[task management](https://www.elastic.co/guide/en/elasticsearch/reference/7.17/tasks.html).
