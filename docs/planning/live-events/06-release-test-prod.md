# Live Events release to TEST and PROD

This runbook takes an OpenShift environment from the release before Live Events to the Live Events
release (PR #2760, promoted in #2763 together with #2764 and #2765). TEST was prepared with it on
2026-12-12, before #2763 was merged. Repeat it for PROD with `ENV=prod`.

**Two ways to do PROD.** Steps 2–4 must be done by hand either way: the workflow doesn't create them.
- **Workflow:** after #2763 merges, Auto Deploy releases to TEST and waits at the PROD approval.
  Do steps 0 and 2–4 for PROD, then approve. The approval runs migration 1.5.17 and promotes the
  images TEST tested, including `live-transcription-service` (#2764), and keeps its `Recreate`
  rollout. Then scale `live-transcription-service` to 1 (step 6, last line) and verify (step 7).
- **By hand:** every step below, as TEST was done.

PROD is read-only for agents: a person with PROD access runs every PROD command.

**How PROD was actually released (2026-12-13).** The workflow route could not be used: the
"Record verified TEST release" job had no `environment:` and failed its OpenShift login (401), and
the `prod` GitHub environment had no `OPENSHIFT_TOKEN`. PR #2768 fixes the workflow;
`.github/DEPLOYMENT.md` says how to add the token. PROD was released by hand instead, from what
Auto Deploy had just put in TEST rather than from `release-923ca5d35`:

```bash
A=bcgov-c4awhwfpcremdbga.azurecr.io; AUTH=~/snap/docker/current/.docker/config.json   # deploy.sh's ACR login
# 1. Freeze what TEST runs (after checking each :test digest against TEST's pods), and keep PROD's.
#    skopeo copy --all keeps the digest exactly; docker buildx imagetools create re-wraps
#    single-platform images in a new index, with a different digest.
for img in <the 23 images deploy.sh tags> db-migration; do
  skopeo copy --all --authfile $AUTH docker://$A/$img:test docker://$A/$img:release-9313677
  skopeo copy --all --authfile $AUTH docker://$A/$img:prod docker://$A/$img:rollback-prod-20261213
done
# 2. Migration 1.5.17, then every workload (`bash do oc deploy` has no -y: it does not ask).
bash do oc deploy -e prod -t release-9313677 -n db-migration
bash do oc deploy -e prod -t release-9313677           # PROD down 06:31-06:34 UTC
oc -n 9b301c-prod scale deploy/live-transcription-service --replicas=1
```

Steps 2–4 had been done on 2026-12-12. Rollback for this release uses `rollback-prod-20261213`
(`live-transcription-service`'s is the 12-12 release image, as it had no earlier one) and
migration `20261104183621_1.5.16`.

## What the release needs in an environment

| Piece | How it gets there | Automated by the merge to `master`? |
| --- | --- | --- |
| Kafka topic `live-audio` (migration `V1.0.2`) | `bash do oc kafka-update` | No; run it by hand |
| ConfigMap, Service and Deployment `live-transcription-service` | `oc apply -k` on the environment's overlay | No; new objects |
| `api` StatefulSet env `LiveMedia__S3__*` | patch (step 4) | No; `deploy-all` changes images, not env |
| Database migration `1.5.17` | `db-migration` job | Yes, when the release selects it |
| Images (`api`, `app`, `notification-service` and the rest) | `deploy.sh` or `deploy-all` | Yes |
| Image `live-transcription-service` | `deploy.sh` or `deploy-all` | Yes, since #2764, but the Deployment must exist first (step 3) |

The service reuses secrets that every environment already has:
- `azure-cognitive-services` (`AZURE_REGION`, `AZURE_COGNITIVE_SERVICES_KEY`): Azure Speech.
- `s3-backup-credentials` (`S3_*`): live audio under the `live/` prefix of the environment's own bucket.
- `ches`, `keycloak`, and the `services` ConfigMap.

## Before you start

```bash
cd ~/code/mmi
git switch dev && git pull                  # or master once #2763 is merged
ENV=test                                    # or prod
N=9b301c-$ENV
A=bcgov-c4awhwfpcremdbga.azurecr.io
TAG=release-923ca5d35                       # the ACR tag holding the tested images (step 1)
STAMP=$(date -u +%Y%m%d)
R=.git/deploy-records/$ENV-$STAMP; mkdir -p $R
oc whoami                                   # log in first: oc login --token=... --server=https://api.silver.devops.gov.bc.ca:6443
docker buildx imagetools inspect $A/api:$ENV >/dev/null && echo "ACR ok"   # ACR access (see deploy.sh for logins)
```

Check that the secrets exist and have the keys the service reads:

```bash
for s in azure-cognitive-services s3-backup-credentials ches keycloak; do
  echo "$s: $(oc -n $N get secret $s -o jsonpath='{.data}' | grep -o '"[^"]*":' | tr -d '":' | tr '\n' ' ')"
done
oc -n $N get cm services -o jsonpath='{.data}' | grep -o '"[A-Z_]*":' | tr -d '":' | tr '\n' ' '
```

## 0. Snapshot and rollback tags

```bash
oc -n $N get deploy,sts -o custom-columns=KIND:.kind,NAME:.metadata.name,REPL:.spec.replicas,IMAGE:.spec.template.spec.containers[0].image > $R/replicas-before.txt
oc -n $N get pods -o jsonpath='{range .items[*]}{.metadata.name}{" "}{.status.containerStatuses[0].imageID}{"\n"}{end}' > $R/running-image-digests-before.txt
oc -n $N get deploy,sts,svc,route -o yaml > $R/workloads-before.yaml
oc -n $N get cm -o yaml > $R/configmaps-before.yaml
oc -n $N get sts api -o yaml > $R/statefulset-api-before.yaml

IMAGES="nginx app nginx-editor nginx-subscriber charts-api api ffmpeg-service transcription-service folder-collection-service content-service indexing-service event-handler-service notification-service reporting-service ches-retry-service auto-clipper-service automation-service content-analysis-service scheduler-service filemonitor-service syndication-service image-service db-migration"
for i in $IMAGES; do
  d=$(docker buildx imagetools inspect $A/$i:$ENV --format '{{json .Manifest.Digest}}' | tr -d '"')
  docker buildx imagetools create --tag $A/$i:rollback-$ENV-$STAMP $A/$i@$d >/dev/null && echo "$i $d" >> $R/acr-rollback-tags.txt
done
# live-transcription-service has no earlier image: its rollback tag is the release image (see Rollback)
d=$(docker buildx imagetools inspect $A/live-transcription-service:$TAG --format '{{json .Manifest.Digest}}' | tr -d '"')
docker buildx imagetools create --tag $A/live-transcription-service:rollback-$ENV-$STAMP $A/live-transcription-service@$d
```

## 1. The images to release

TEST was given the exact digests DEV ran at the time: the CI build of `923ca5d35`. The list is in
`.git/deploy-records/test-20261212/release-tags.txt`. Those digests were tagged `release-923ca5d35`
in ACR, so **PROD reuses the same tag** and receives the images tested in TEST. Check it still
points where TEST's record says:

```bash
docker buildx imagetools inspect $A/api:$TAG --format '{{json .Manifest.Digest}}'
docker buildx imagetools inspect $A/live-transcription-service:$TAG --format '{{json .Manifest.Digest}}'
```

If PROD is released by the workflow instead (see the top), skip this step and steps 5–6: the
approval promotes the images TEST ran and runs the migration.

## 2. Kafka topic

```bash
bash do oc kafka-update -e $ENV -d          # dry run: should only create live-audio (V1.0.2)
bash do oc kafka-update -e $ENV -y | tee $R/kafka-update.log
oc -n $N exec kafka-broker-0 -- kafka-topics --bootstrap-server kafka-headless:29092 --describe --topic live-audio | head -1
```

## 3. Live transcription service objects

Create them at 0 replicas: `live-transcription-service:$ENV` doesn't exist until step 6.

```bash
O=openshift/kustomize/services/live-transcription/overlays/$ENV
oc apply -k $O --dry-run=server
oc apply -k $O && oc -n $N scale deploy/live-transcription-service --replicas=0
```

## 4. S3 settings for the API

The repo manifest (`openshift/kustomize/api/base/statefulset.yaml`) has these four entries.
Patch them in rather than re-applying the whole manifest, which would also bring other drift.
This restarts the `api` pods one at a time.

```bash
P='['; for p in "AccessKey S3_ACCESS_KEY" "SecretKey S3_SECRET_KEY" "BucketName S3_BUCKET_NAME" "ServiceUrl S3_SERVICE_URL"; do set -- $p
  P="$P{\"op\":\"add\",\"path\":\"/spec/template/spec/containers/0/env/-\",\"value\":{\"name\":\"LiveMedia__S3__$1\",\"valueFrom\":{\"secretKeyRef\":{\"name\":\"s3-backup-credentials\",\"key\":\"$2\"}}}},"; done; P="${P%,}]"
oc -n $N patch sts api --type=json -p "$P"
oc -n $N get sts api -o jsonpath='{range .spec.template.spec.containers[0].env[*]}{.name}{"\n"}{end}' | grep LiveMedia
```

## 5. Database migration 1.5.17

```bash
bash openshift/scripts/deploy.sh $ENV $TAG db-migration 2>&1 | tee $R/db-migration.log
grep -E "Applying migration|Done" $R/db-migration.log    # expect only 20261210193303_1.5.17
```

## 6. Images and restart

This promotes `$TAG` onto every `:$ENV` image, including `live-transcription-service`, then stops
and restarts the environment, keeping the replica counts. The restart takes about 5 minutes and
the environment is down during it.

```bash
bash openshift/scripts/deploy.sh $ENV $TAG 2>&1 | tee $R/deploy.log
oc -n $N scale deploy/live-transcription-service --replicas=1
```

## 7. Verify

```bash
oc -n $N get deploy,sts -o custom-columns=NAME:.metadata.name,WANT:.spec.replicas,READY:.status.readyReplicas | awk '$2!=$3'   # only elastic (0 replicas)
oc -n $N logs deploy/live-transcription-service --tail=50 | grep -i -E "subscrib|error"   # "Subscribing to topics: live-audio"
```

Then in the environment's editor:
1. Admin > Live Sources: create the capture station's source and copy its key.
2. Live Events: create an event (enabled) for that source.
3. Point a capture at the environment.
   - `LIVE_INGEST_URL` is `https://tno[-test].apps.silver.devops.gov.bc.ca/api/live/ingest`, which is what the Mac installers use.
   - That route reaches the `api` Service directly, the same way in DEV, TEST and PROD.
   - Install or update the capture Mac with a package built after #2765. Its uploader retries every
     segment, because the OpenShift router closes connections every 15–30 s. Older packages lose 3–6% of the audio.
4. Check the source's "Last audio", then press **Start** on the event and watch the transcript follow it in the editor and the subscriber app.

## Rollback (in this order)

`deploy.sh` also tags `live-transcription-service`, which has no image from before the release.
Step 0 gives it a rollback tag equal to the release image, so the image rollback below can run.

```bash
bash openshift/scripts/deploy.sh $ENV $TAG db-migration 1.5.16        # drops the live_* tables and their data
oc -n $N scale deploy/live-transcription-service --replicas=0          # deploy.sh then keeps it at 0
bash openshift/scripts/deploy.sh $ENV rollback-$ENV-$STAMP
oc delete -k openshift/kustomize/services/live-transcription/overlays/$ENV
oc -n $N set env statefulset/api LiveMedia__S3__AccessKey- LiveMedia__S3__SecretKey- LiveMedia__S3__BucketName- LiveMedia__S3__ServiceUrl-
bash do oc kafka-update -e $ENV -n 1.0.2 -r                             # optional; the topic is harmless
```

Live audio already written stays under `live/` in the environment's bucket.
