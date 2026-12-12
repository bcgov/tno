# TEST to PROD deployment workflow

A release deploys to TEST first. After TEST succeeds, a required reviewer approves
promotion to PROD. PROD receives the exact image digests recorded from TEST,
including the database migration image when a migration ran.

```mermaid
flowchart TD
    Push["Push / merge to master"] --> Select["Select changed components"]
    Manual["Manual Deploy All: test"] --> Scope["Select all or changed components"]
    Select --> Validate
    Scope --> Validate

    subgraph TEST["1 · Deploy and verify TEST"]
        Validate["Validate request and selected components"] --> Build["Build, scan and publish selected images"]
        Build --> Migration["Run database migration if selected"]
        Migration --> API["Roll out API StatefulSet, then API Deployment<br/>if selected"]
        API --> Services["Roll out selected backend services"]
        API --> Frontend["Roll out selected frontend deployments"]
        Services --> Success{"All selected phases succeeded?"}
        Frontend --> Success
    end

    Success -->|No| Stop["Stop: no PROD promotion"]
    Success -->|Yes| GateConfig["Verify PROD required reviewers are configured"]
    GateConfig --> Capture["Capture consistent running TEST image digests<br/>and successful migration image"]
    Capture --> Artifact["Save release.json artifact<br/>Show workloads and digests in job summary"]
    GateConfig -.->|Missing approval rule| Stop
    Capture -.->|Unready, stopped or inconsistent replicas| Stop

    subgraph APPROVAL["2 · Human approval"]
        Artifact --> Review{"Review TEST and release summary<br/>Approve deployment to prod?"}
        Review -->|Reject / cancel| Stop
    end

    subgraph PROD["3 · Promote the approved release to PROD"]
        Review -->|Approve| Download["Download this run's release.json<br/>No rebuild and no lookup of TEST tags"]
        Download --> Preflight["Verify PROD workloads and saved image digests"]
        Preflight --> Backup["Back up current prod image tags"]
        Backup --> ProdMigration["Run the same migration image if selected<br/>Use PROD database configuration"]
        ProdMigration --> Tags["Promote saved image digests to prod tags"]
        Tags --> ProdAPI["Roll out API StatefulSet, then API Deployment<br/>if selected, using saved digests"]
        ProdAPI --> Rest["Roll out selected services, then frontends<br/>using saved digests"]
        Rest --> Complete["PROD rollout verified<br/>Publish completion summary"]
    end

    classDef approval fill:#fff3cd,stroke:#a66b00,color:#332200;
    classDef evidence fill:#e0f2fe,stroke:#0369a1,color:#082f49;
    classDef stopped fill:#fee2e2,stroke:#b91c1c,color:#450a0a;
    classDef done fill:#dcfce7,stroke:#15803d,color:#052e16;
    class Review approval;
    class Capture,Artifact,Download evidence;
    class Stop stopped;
    class Complete done;
```

Unselected phases are skipped. A manifest-only change can roll out an existing
image without building one. Runs without deployment targets, and deployments to
DEV, do not request PROD approval. Any PROD step failure stops the remaining
promotion steps; a partial release is not automatically rolled back.

## Approving a release

1. Open the GitHub Actions run and review the **Record verified TEST release**
   summary, which lists the selected workloads and their immutable image digests.
2. Validate the application in TEST.
3. Select **Review deployments → prod → Approve and deploy** to promote that
   release, or reject it to leave PROD unchanged by this run.

The `prod` GitHub environment is configured with **Fosol** as its required
reviewer, permits the `master` branch, and disables administrator bypass.
Approval is allowed for your own workflow runs.

## What stays the same between TEST and PROD

| Item | Promotion behavior |
| --- | --- |
| Application images | Use the recorded `repository@sha256:…` references from TEST. |
| Migration image | Use the digest of the successful TEST migration pod, if selected. |
| Configuration and credentials | Keep PROD settings; migrations use PROD API database references. |
| Replica counts | Preserve existing PROD replica counts. |
| Release scope | Promote only the workloads selected for this TEST release. |

The artifact is named `tested-release-<run ID>` and is retained for 30 days.
Promotion verifies that it belongs to the current workflow run and commit.
Later changes to a mutable `test` tag cannot change the saved release.

The TEST concurrency lock remains held during approval and promotion, so later
TEST releases queue. Approve, reject, or cancel the pending run to let the next
release proceed. PROD promotions also have their own concurrency lock.

## Implementation

- [Automatic deployment trigger](../.github/workflows/auto-deploy.yml)
- [Deployment workflow and approval gate](../.github/workflows/deploy-all.yml)
- [Digest capture and promotion](../.github/scripts/promote_release.py)
- [Migration workflow](../.github/workflows/_reusable-db-migration-cd.yml)
- [Environment setup and operational requirements](../openshift/README.md#approving-test-images-for-production)
