"""Verify promotion identity, TEST evidence, migration ordering and failure barriers."""
import json
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import yaml

import promote_release as release

ROOT = Path(__file__).resolve().parents[2]
IMAGE = release.REGISTRY + '/api@sha256:' + 'a' * 64
OTHER = release.REGISTRY + '/api@sha256:' + 'b' * 64
MIGRATION = release.REGISTRY + '/db-migration@sha256:' + 'c' * 64


def workload(replicas=1):
    return {'spec': {'replicas': replicas, 'selector': {'matchLabels': {'app': 'api'}},
                     'template': {'spec': {'containers': [{'name': 'api', 'image': release.REGISTRY + '/api:test',
                                                          'env': [
                                                              {'name': 'ConnectionStrings__TNO', 'valueFrom': {'configMapKeyRef': {'name': 'api', 'key': 'CONNECTION_STRING'}}},
                                                              {'name': 'DB_POSTGRES_USERNAME', 'valueFrom': {'secretKeyRef': {'name': 'production-db', 'key': 'USERNAME'}}},
                                                              {'name': 'DB_POSTGRES_PASSWORD', 'valueFrom': {'secretKeyRef': {'name': 'production-db', 'key': 'PASSWORD'}}},
                                                          ]}]}}}}


def pod(image=IMAGE, ready=True):
    return {'metadata': {}, 'status': {'containerStatuses': [{'name': 'api', 'ready': ready, 'imageID': 'docker-pullable://' + image}]}}


class PromotionTests(unittest.TestCase):
    def test_safe_oc_commands_retry_transient_connection_failures(self):
        error = release.subprocess.CalledProcessError(1, 'oc', stderr='connect: connection refused')
        for args in [('oc', 'get', 'pods'), ('oc', 'logs', 'pod/db-migration'),
                     ('oc', 'delete', 'pod/db-migration', '--ignore-not-found=true')]:
            with self.subTest(args=args), patch.object(release.time, 'sleep'), \
                    patch.object(release.subprocess, 'run', side_effect=[error,
                        release.subprocess.CompletedProcess(args, 0, stdout='done')]) as command:
                self.assertEqual(release.run(*args), 'done')
                self.assertEqual(command.call_count, 2)
                self.assertIn('--request-timeout=30s', command.call_args.args[0])

    def test_retries_are_bounded_and_do_not_repeat_migration_creation(self):
        for args, message, attempts in [
                (('oc', 'get', 'pods'), 'connection refused', 5),
                (('oc', 'get', 'pods'), 'Forbidden', 1),
                (('oc', 'get', 'pods'), 'Unauthorized; connection refused', 1),
                (('oc', 'get', 'pods'), 'NotFound', 1),
                (('oc', 'create', '-f', '-'), 'connection refused', 1),
                (('docker', 'buildx', 'imagetools', 'create'), 'connection refused', 1)]:
            error = release.subprocess.CalledProcessError(1, args, stderr=message)
            with self.subTest(args=args, message=message), patch.object(release.time, 'sleep'), \
                    patch.object(release.subprocess, 'run', side_effect=error) as command:
                with self.assertRaises(release.subprocess.CalledProcessError):
                    release.run(*args)
                self.assertEqual(command.call_count, attempts)

    def setUp(self):
        # Every PROD workload exists unless a test says otherwise.
        exists = patch.object(release, 'exists', return_value=True)
        exists.start()
        self.addCleanup(exists.stop)

    def test_capture_uses_running_digest_not_mutable_tag(self):
        self.assertEqual(release.running_image(workload(), [pod()], release.REGISTRY + '/api'), IMAGE)

    def test_capture_rejects_unready_missing_mixed_or_stopped_replicas(self):
        for desired, pods in [(1, [pod(ready=False)]), (1, []), (2, [pod(), pod(OTHER)]), (0, [])]:
            with self.subTest(desired=desired, pods=pods), self.assertRaises(ValueError):
                release.running_image(workload(desired), pods, release.REGISTRY + '/api')

    def test_capture_ignores_terminating_old_pods(self):
        old = pod(OTHER)
        old['metadata']['deletionTimestamp'] = 'now'
        self.assertEqual(release.running_image(workload(), [pod(), old], release.REGISTRY + '/api'), IMAGE)

    def test_mutable_tags_and_wrong_repositories_are_rejected(self):
        for image in [release.REGISTRY + '/api:test', MIGRATION, 'containerd://sha256:' + 'a' * 64]:
            with self.subTest(image=image), self.assertRaises(ValueError):
                release.digest_image(image, release.REGISTRY + '/api')

    def test_migration_uses_prod_references_and_tested_digest(self):
        result = release.migration_pod(MIGRATION, workload())
        self.assertEqual(result['metadata']['namespace'], release.PROD)
        container = result['spec']['containers'][0]
        self.assertEqual(container['image'], MIGRATION)
        self.assertEqual(container['env'][1]['valueFrom']['secretKeyRef']['name'], 'production-db')
        bad = workload()
        bad['spec']['template']['spec']['containers'][0]['env'] = []
        with self.assertRaises(ValueError):
            release.migration_pod(MIGRATION, bad)

    def manifest(self):
        return {'sha': 'commit', 'run_id': '123', 'migration': MIGRATION, 'workloads': [
            {'kind': 'statefulset', 'name': 'api', 'image': IMAGE},
            {'kind': 'deployment', 'name': 'api-services', 'image': IMAGE}]}

    def test_wrong_run_fails_before_any_external_call(self):
        with patch.dict(os.environ, GITHUB_SHA='other', GITHUB_RUN_ID='123'), patch.object(release, 'get') as get:
            with self.assertRaises(ValueError):
                release.promote(self.manifest())
            get.assert_not_called()

    def test_preflight_failure_prevents_mutations(self):
        with patch.dict(os.environ, GITHUB_SHA='commit', GITHUB_RUN_ID='123'), \
                patch.object(release, 'get', side_effect=ValueError('missing workload')), \
                patch.object(release, 'run') as run:
            with self.assertRaises(ValueError):
                release.promote(self.manifest())
            run.assert_not_called()

    def test_migration_failure_blocks_tag_promotion_and_rollouts(self):
        calls = []
        with patch.dict(os.environ, GITHUB_SHA='commit', GITHUB_RUN_ID='123'), \
                patch.object(release, 'get', return_value=workload()), \
                patch.object(release, 'run', side_effect=lambda *args, **kw: calls.append(args)), \
                patch.object(release, 'migrate', side_effect=ValueError('failed')), \
                patch.object(release.subprocess, 'run') as rollout:
            with self.assertRaises(ValueError):
                release.promote(self.manifest())
            rollout.assert_not_called()
            self.assertFalse(any('--tag' in c and c[c.index('--tag') + 1].endswith(':prod') for c in calls))

    def test_promote_never_builds_or_reads_test_tags_and_orders_migration_before_apis(self):
        calls = []
        with tempfile.TemporaryDirectory() as temp, \
                patch.dict(os.environ, GITHUB_SHA='commit', GITHUB_RUN_ID='123', GITHUB_STEP_SUMMARY=temp + '/summary'), \
                patch.object(release, 'get', return_value=workload()), \
                patch.object(release, 'run', side_effect=lambda *args, **kw: calls.append(args)), \
                patch.object(release, 'migrate', side_effect=lambda p: calls.append(('migrate', p['spec']['containers'][0]['image']))), \
                patch.object(release.subprocess, 'run', side_effect=lambda args, **kw: calls.append(tuple(args))):
            release.promote(self.manifest())
        self.assertFalse(any(':test' in str(c) or 'docker build ' in str(c) for c in calls))
        migration = calls.index(('migrate', MIGRATION))
        rollouts = [(i, c) for i, c in enumerate(calls) if c[0] == 'bash']
        self.assertEqual([c[3:5] for _, c in rollouts], [('statefulset', 'api'), ('deployment', 'api-services')])
        self.assertTrue(all(i > migration and IMAGE in c for i, c in rollouts))

    def test_api_rollout_failure_stops_downstream_rollouts(self):
        with patch.dict(os.environ, GITHUB_SHA='commit', GITHUB_RUN_ID='123'), \
                patch.object(release, 'get', return_value=workload()), \
                patch.object(release, 'run'), patch.object(release, 'migrate'), \
                patch.object(release.subprocess, 'run', side_effect=release.subprocess.CalledProcessError(1, 'rollout')) as rollout:
            with self.assertRaises(release.subprocess.CalledProcessError):
                release.promote(self.manifest())
            self.assertEqual(rollout.call_count, 1)

    def test_capture_records_only_selected_workloads_and_migration(self):
        saved = []
        with tempfile.TemporaryDirectory() as temp, patch.dict(os.environ, {
                'DEPLOY_API': 'false', 'SERVICE_MATRIX': '{"include": []}',
                'FRONTEND_MATRIX': '{"include": [{"name": "editor", "deployment": "editor"}]}',
                'RUN_MIGRATION': 'true', 'MIGRATION_IMAGE': MIGRATION,
                'GITHUB_SHA': 'commit', 'GITHUB_RUN_ID': '123', 'GITHUB_STEP_SUMMARY': temp + '/summary'}), \
                patch.object(release, 'get', side_effect=[workload(), {'items': [pod()]}]), \
                patch.object(release, 'running_image', return_value=release.REGISTRY + '/app@sha256:' + 'd' * 64), \
                patch.object(Path, 'write_text', side_effect=lambda text: saved.append(json.loads(text))):
            release.capture()
        self.assertEqual(saved[0]['migration'], MIGRATION)
        self.assertEqual([e['name'] for e in saved[0]['workloads']], ['editor'])
        self.assertEqual(saved[0]['run_id'], '123')

    def test_capture_rejects_conflicting_api_digests_before_publishing(self):
        with patch.dict(os.environ, {
                'DEPLOY_API': 'true', 'SERVICE_MATRIX': '{"include": []}',
                'FRONTEND_MATRIX': '{"include": []}', 'RUN_MIGRATION': 'false', 'MIGRATION_IMAGE': ''}), \
                patch.object(release, 'get', side_effect=[workload(), {'items': [pod()]}, workload(), {'items': [pod(OTHER)]}]), \
                patch.object(Path, 'write_text') as save:
            with self.assertRaisesRegex(ValueError, 'disagree'):
                release.capture()
            save.assert_not_called()

    def test_only_successful_test_release_reaches_protected_prod_environment(self):
        jobs = yaml.safe_load((ROOT / '.github/workflows/deploy-all.yml').read_text())['jobs']
        prepare = jobs['prepare-promotion']
        self.assertIn("inputs.environment == 'test'", prepare['if'])
        self.assertIn('!cancelled()', prepare['if'])
        for phase in ['db-migration', 'deploy-api', 'deploy-services', 'deploy-frontend']:
            self.assertIn(phase, prepare['needs'])
            self.assertIn(f"needs.{phase}.result == 'success'", prepare['if'])
        promotion = jobs['promote-prod']
        self.assertEqual(promotion['environment'], 'prod')
        self.assertEqual(promotion['needs'], 'prepare-promotion')
        self.assertIn("needs.prepare-promotion.result == 'success'", promotion['if'])
        self.assertFalse(promotion['concurrency']['cancel-in-progress'])
        migration = yaml.safe_load((ROOT / '.github/workflows/_reusable-db-migration-cd.yml').read_text())['jobs']['migrate']
        names = [s.get('name') for s in migration['steps']]
        self.assertLess(names.index('Capture tested migration image'), names.index('Cleanup Migration Pod'))

    def test_record_job_runs_in_the_test_environment_for_its_token(self):
        jobs = yaml.safe_load((ROOT / '.github/workflows/deploy-all.yml').read_text())['jobs']
        self.assertEqual(jobs['prepare-promotion']['environment'], '${{ inputs.environment }}')

    def test_workload_missing_from_prod_is_skipped_and_reported(self):
        calls = []
        manifest = self.manifest()
        migrated = release.REGISTRY + '/contentmigration-service@sha256:' + 'e' * 64
        manifest['workloads'].append({'kind': 'deployment', 'name': 'contentmigration-service', 'image': migrated})
        with tempfile.TemporaryDirectory() as temp, \
                patch.dict(os.environ, GITHUB_SHA='commit', GITHUB_RUN_ID='123', GITHUB_STEP_SUMMARY=temp + '/summary'), \
                patch.object(release, 'exists', side_effect=lambda ns, r: r != 'deployment/contentmigration-service'), \
                patch.object(release, 'get', return_value=workload()), \
                patch.object(release, 'run', side_effect=lambda *args, **kw: calls.append(args)), \
                patch.object(release, 'migrate'), \
                patch.object(release.subprocess, 'run', side_effect=lambda args, **kw: calls.append(tuple(args))):
            release.promote(manifest)
            summary = Path(temp + '/summary').read_text()
        self.assertFalse(any('contentmigration-service' in str(c) for c in calls))
        self.assertEqual([c[4] for c in calls if c[0] == 'bash'], ['api', 'api-services'])
        self.assertIn('`deployment/contentmigration-service`', summary)

    def test_first_release_of_an_image_has_no_backup_and_still_promotes(self):
        calls = []

        def run(*args, **kw):
            calls.append(args)
            if args[:4] == ('docker', 'buildx', 'imagetools', 'inspect') and args[4].endswith(':prod'):
                raise release.subprocess.CalledProcessError(1, args, stderr='ERROR: ...:prod: not found')
        with tempfile.TemporaryDirectory() as temp, \
                patch.dict(os.environ, GITHUB_SHA='commit', GITHUB_RUN_ID='123', GITHUB_STEP_SUMMARY=temp + '/summary'), \
                patch.object(release, 'get', return_value=workload()), \
                patch.object(release, 'run', side_effect=run), patch.object(release, 'migrate'), \
                patch.object(release.subprocess, 'run', side_effect=lambda args, **kw: calls.append(tuple(args))):
            release.promote(self.manifest())
        tags = [c[c.index('--tag') + 1] for c in calls if '--tag' in c]
        self.assertFalse(any(t.endswith(':prod-backup') for t in tags))
        self.assertIn(release.REGISTRY + '/api:prod', tags)
        self.assertEqual(len([c for c in calls if c[0] == 'bash']), 2)

    def test_registry_errors_other_than_not_found_still_stop_the_promotion(self):
        error = release.subprocess.CalledProcessError(1, 'inspect', stderr='unauthorized: authentication required')
        with patch.object(release, 'run', side_effect=error):
            with self.assertRaises(release.subprocess.CalledProcessError):
                release.tag_exists(release.REGISTRY + '/api:prod')


if __name__ == '__main__':
    unittest.main()
