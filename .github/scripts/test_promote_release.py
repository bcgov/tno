"""Verify promotion identity, TEST evidence, migration ordering and failure barriers."""
import json
import os
from pathlib import Path
import tempfile
import threading
import time
from types import SimpleNamespace
import unittest
from unittest.mock import patch

import yaml

import promote_release as release

ROOT = Path(__file__).resolve().parents[2]
IMAGE = release.REGISTRY + '/api@sha256:' + 'a' * 64
OTHER = release.REGISTRY + '/api@sha256:' + 'b' * 64
MIGRATION = release.REGISTRY + '/db-migration@sha256:' + 'c' * 64


def workflow(name):
    # PyYAML reads the key `on` as the boolean True.
    return yaml.safe_load((ROOT / '.github/workflows' / name).read_text())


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


class UnreadableLog:
    """A rollout log that accepts output and cannot be read back."""
    def __enter__(self):
        return self

    def __exit__(self, *error):
        return False

    def write(self, data):
        return len(data)

    def seek(self, position):
        raise OSError('disk error')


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

    def release_of(self, *names, migration=''):
        """A release of the two API workloads and the named Deployments, each with its own image."""
        manifest = self.manifest()
        manifest['migration'] = migration
        for name in names:
            repo = 'app' if name in ('editor', 'subscriber') else name
            manifest['workloads'].append({'kind': 'deployment', 'name': name,
                                          'image': f'{release.REGISTRY}/{repo}@sha256:' + 'd' * 64})
        return manifest

    def promote_with(self, manifest, rollout, changes=None, cannot_start=(), **environment):
        """Promote with `rollout(resource)` standing in for rollout.sh; returns the summary text.

        `rollout` runs while the stand-in process is awaited and returns its exit code (None is 0).
        `self.launched` lists the workloads in the order their process was started and
        `self.waited` those whose process was waited for. `changes` collects every registry
        command and the migration. A workload in `cannot_start` fails to start its process.
        """
        self.launched = launched = []
        changes = [] if changes is None else changes

        def prod(namespace, resource, *args):
            repo = 'app' if resource in ('deployment/editor', 'deployment/subscriber') else resource.split('/')[1]
            repo = 'api' if repo == 'api-services' else repo
            found = workload()
            found['spec']['template']['spec']['containers'][0].update(name='c', image=f'{release.REGISTRY}/{repo}:prod')
            return found

        def script(args, **kwargs):  # the API workloads: awaited where they are started
            resource = f'{args[3]}/{args[4]}'
            launched.append(resource)
            code = rollout(resource)
            if code:
                raise release.subprocess.CalledProcessError(code, args)

        self.waited = waited = []

        class Process:  # every other workload: started, then awaited
            def __init__(self, args, stdout, **kwargs):
                self.resource = f'{args[3]}/{args[4]}'
                if self.resource in cannot_start:
                    raise OSError('bash is missing')
                launched.append(self.resource)
                stdout.write(b'rollout output\n')

            def wait(self):
                try:
                    return rollout(self.resource) or 0
                finally:
                    waited.append(self.resource)
        with tempfile.TemporaryDirectory() as temp, \
                patch.dict(os.environ, GITHUB_SHA='commit', GITHUB_RUN_ID='123',
                           GITHUB_STEP_SUMMARY=temp + '/summary', **environment), \
                patch.object(release, 'get', side_effect=prod), patch.object(release, 'exists', return_value=True), \
                patch.object(release, 'run', side_effect=lambda *args, **kw: changes.append(args)), \
                patch.object(release, 'migrate', side_effect=lambda pod: changes.append(('migrate',))), \
                patch.object(release.subprocess, 'run', side_effect=script), \
                patch.object(release.subprocess, 'Popen', Process):
            release.promote(manifest)
            return Path(temp + '/summary').read_text()

    def test_services_and_frontends_roll_out_together_after_the_apis_and_charts_last(self):
        events, lock = [], threading.Lock()
        running = {'now': 0, 'most': 0}
        three_at_once = threading.Event()

        def rollout(resource):
            with lock:
                events.append(('start', resource))
                running['now'] += 1
                running['most'] = max(running['most'], running['now'])
                if running['now'] == 3:
                    three_at_once.set()
            if resource not in ('statefulset/api', 'deployment/api-services', 'deployment/charts-api'):
                three_at_once.wait(10)  # the first three hold on until all three are running
            with lock:
                running['now'] -= 1
                events.append(('end', resource))
        # charts-api is listed first, as the service matrix lists it.
        names = ['charts-api', 'content-service', 'reporting-service', 'notification-service', 'editor', 'subscriber']
        summary = self.promote_with(self.release_of(*names), rollout, PROMOTE_PARALLEL='3')
        self.assertIn('PROD promotion completed', summary)
        # The APIs one after the other, before anything else.
        self.assertEqual(events[:4], [('start', 'statefulset/api'), ('end', 'statefulset/api'),
                                      ('start', 'deployment/api-services'), ('end', 'deployment/api-services')])
        # charts-api starts only when every other workload has ended.
        self.assertEqual(self.launched[-1], 'deployment/charts-api')
        charts = events.index(('start', 'deployment/charts-api'))
        self.assertEqual(charts, len(events) - 2)
        self.assertEqual({r for kind, r in events[4:charts] if kind == 'end'},
                         {f'deployment/{n}' for n in names if n != 'charts-api'})
        # Three at once, and never more than the limit.
        self.assertTrue(three_at_once.is_set())
        self.assertEqual(running['most'], 3)

    def test_one_at_a_time_keeps_the_recorded_order(self):
        self.promote_with(self.release_of('charts-api', 'content-service', 'reporting-service', 'editor'),
                          lambda resource: None, PROMOTE_PARALLEL='1')
        self.assertEqual(self.launched, ['statefulset/api', 'deployment/api-services', 'deployment/content-service',
                                         'deployment/reporting-service', 'deployment/editor', 'deployment/charts-api'])

    def test_failed_service_rollout_starts_no_further_rollout_and_fails_the_promotion(self):
        with self.assertRaisesRegex(ValueError, r'^PROD rollout failed: deployment/content-service; not started: '
                                                r'deployment/reporting-service, deployment/editor, deployment/charts-api$'):
            self.promote_with(self.release_of('content-service', 'reporting-service', 'editor', 'charts-api'),
                              lambda resource: int(resource == 'deployment/content-service'), PROMOTE_PARALLEL='1')
        self.assertEqual(self.launched, ['statefulset/api', 'deployment/api-services', 'deployment/content-service'])

    def test_rollouts_already_running_finish_and_nothing_starts_after_a_failure(self):
        finished, both_running, failure_reported = [], threading.Event(), threading.Event()

        def rollout(resource):
            if resource == 'deployment/content-service':
                both_running.wait(10)  # fails while reporting-service is still rolling out
                return 1
            if resource == 'deployment/reporting-service':
                both_running.set()
                failure_reported.wait(10)  # still running when the failure is recorded
            finished.append(resource)
        printed = []

        def show(text, **kwargs):
            printed.append(text)
            if text.startswith('::group::deployment/content-service: FAILED'):
                failure_reported.set()
        with patch('builtins.print', side_effect=show), \
                self.assertRaisesRegex(ValueError, r'^PROD rollout failed: deployment/content-service; not started: '
                                                   r'deployment/editor, deployment/charts-api$'):
            self.promote_with(self.release_of('content-service', 'reporting-service', 'editor', 'charts-api'),
                              rollout, PROMOTE_PARALLEL='2')
        self.assertIn('deployment/reporting-service', finished)
        self.assertNotIn('deployment/editor', self.launched)
        self.assertNotIn('deployment/charts-api', self.launched)
        self.assertTrue(any(text.startswith('::group::deployment/reporting-service: rolled out') for text in printed))

    def test_rollout_that_cannot_be_started_counts_as_failed(self):
        printed = []
        with patch('builtins.print', side_effect=lambda text, **kw: printed.append(text)), \
                self.assertRaisesRegex(ValueError, r'^PROD rollout failed: deployment/content-service; not started: '
                                                   r'deployment/editor, deployment/charts-api$'):
            self.promote_with(self.release_of('content-service', 'editor', 'charts-api'), lambda resource: None,
                              cannot_start=['deployment/content-service'], PROMOTE_PARALLEL='1')
        self.assertTrue(any('FAILED' in text and 'OSError: bash is missing' in text for text in printed))
        self.assertEqual(self.launched, ['statefulset/api', 'deployment/api-services'])

    def test_every_started_rollout_is_waited_for(self):
        # Also when others fail, and when its own output cannot be read afterwards.
        others, all_running = [], threading.Event()

        def rollout(resource):
            if resource == 'deployment/content-service':
                all_running.wait(10)  # fails once the other two are rolling out
                return 1
            if resource.startswith('deployment/') and resource != 'deployment/api-services':
                others.append(resource)
                if len(others) == 2:
                    all_running.set()
        with patch.object(release.tempfile, 'TemporaryFile', side_effect=lambda: UnreadableLog()), \
                patch('builtins.print') as printed, \
                self.assertRaisesRegex(ValueError, '^PROD rollout failed: deployment/content-service; '
                                                   'not started: deployment/charts-api$'):
            self.promote_with(self.release_of('content-service', 'reporting-service', 'editor', 'charts-api'),
                              rollout, PROMOTE_PARALLEL='3')
        self.assertEqual(sorted(self.waited), sorted(self.launched[2:]))
        self.assertEqual(len(self.waited), 3)
        output = '\n'.join(str(call.args[0]) for call in printed.call_args_list)
        # An unreadable log does not change a rollout's result.
        self.assertIn('::group::deployment/editor: rolled out\nThe output could not be read. OSError: disk error', output)
        self.assertIn('::group::deployment/content-service: FAILED\nThe output could not be read.', output)

    def test_rollout_whose_log_cannot_be_created_counts_as_failed_while_another_runs(self):
        real, state = release.tempfile.TemporaryFile, {'failed': False}
        failure_reported = threading.Event()

        def log():
            # The second of the two rollouts to start cannot create its log; the first is running.
            if len(self.launched) == 3 and not state['failed']:
                state['failed'] = True
                raise OSError('no space left on device')
            return real()

        def show(text, **kwargs):
            if ': FAILED' in text:
                failure_reported.set()

        def rollout(resource):
            if resource in ('deployment/content-service', 'deployment/reporting-service'):
                failure_reported.wait(10)  # still running when the failure is recorded
        with patch.object(release.tempfile, 'TemporaryFile', side_effect=log), \
                patch('builtins.print', side_effect=show), \
                self.assertRaisesRegex(ValueError, r'^PROD rollout failed: deployment/(content|reporting)-service; '
                                                   r'not started: deployment/editor, deployment/charts-api$'):
            self.promote_with(self.release_of('content-service', 'reporting-service', 'editor', 'charts-api'),
                              rollout, PROMOTE_PARALLEL='2')
        self.assertEqual(len(self.launched), 3)
        self.assertEqual(self.waited, self.launched[2:])

    def test_log_that_cannot_be_written_does_not_hide_the_result(self):
        def broken(text, **kwargs):
            if text.startswith(('Promoting deployment/', '::group::')):
                raise BrokenPipeError('the log is closed')
        with patch('builtins.print', side_effect=broken), \
                self.assertRaisesRegex(ValueError, r'^PROD rollout failed: deployment/content-service; not started: '
                                                   r'deployment/editor, deployment/charts-api$'):
            self.promote_with(self.release_of('content-service', 'editor', 'charts-api'),
                              lambda resource: int(resource == 'deployment/content-service'), PROMOTE_PARALLEL='1')
        self.assertEqual(self.waited, ['deployment/content-service'])
        with patch('builtins.print', side_effect=broken):
            summary = self.promote_with(self.release_of('content-service', 'charts-api'), lambda resource: None)
        self.assertIn('PROD promotion completed', summary)
        self.assertEqual(self.waited, ['deployment/content-service', 'deployment/charts-api'])

    def test_rollouts_run_the_real_script_and_report_its_output_and_result(self):
        # No stand-in for the process here: a small rollout.sh shows the arguments, output and exit code arrive.
        entries = [({'kind': 'deployment', 'name': name, 'image': f'{release.REGISTRY}/{name}@sha256:' + 'd' * 64}, 'c')
                   for name in ['good-service', 'bad-service']]
        last = [({'kind': 'deployment', 'name': 'charts-api', 'image': f'{release.REGISTRY}/charts-api@sha256:' + 'd' * 64}, 'c')]
        previous = os.getcwd()
        with tempfile.TemporaryDirectory() as temp:
            script = Path(temp, 'openshift/scripts/release/rollout.sh')
            script.parent.mkdir(parents=True)
            script.write_bytes(b'echo "args: $*"; echo "to stderr" >&2; printf "\\377\\n"; [ "$3" != bad-service ]\n')
            os.chdir(temp)
            try:
                with patch('builtins.print') as printed, \
                        self.assertRaisesRegex(ValueError, '^PROD rollout failed: deployment/bad-service; '
                                                           'not started: deployment/charts-api$'):
                    release.roll_out_together([entries, last], 2)
            finally:
                os.chdir(previous)
        output = '\n'.join(str(call.args[0]) for call in printed.call_args_list)
        self.assertIn('::group::deployment/good-service: rolled out\nargs: 9b301c-prod deployment good-service 1200s '
                      + entries[0][0]['image'] + ' c\nto stderr\n', output)
        self.assertIn('::group::deployment/bad-service: FAILED\n', output)

    def test_parallel_limit_is_checked_before_prod_changes(self):
        for value in ['0', '9', 'four', '']:
            with self.subTest(value=value):
                changes = []
                with self.assertRaisesRegex(ValueError, 'PROMOTE_PARALLEL'):
                    self.promote_with(self.release_of('content-service', migration=MIGRATION),
                                      lambda resource: None, changes, PROMOTE_PARALLEL=value)
                self.assertEqual(self.launched, [])
                self.assertEqual(changes, [])
        # The same release with a valid limit does tag, migrate and roll out.
        changes = []
        self.promote_with(self.release_of('content-service', migration=MIGRATION), lambda resource: None, changes)
        self.assertIn(('migrate',), changes)
        self.assertTrue(any('--tag' in change for change in changes))
        self.assertEqual(len(self.launched), 3)

    def test_workload_listed_twice_is_rejected_before_prod_changes(self):
        manifest = self.release_of('content-service', 'content-service', migration=MIGRATION)
        changes = []
        with self.assertRaisesRegex(ValueError, 'deployment/content-service is listed twice'):
            self.promote_with(manifest, lambda resource: None, changes)
        self.assertEqual(self.launched, [])
        self.assertEqual(changes, [])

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

    def test_capture_keeps_the_apis_first_then_the_service_order_then_the_frontends(self):
        # Promotion rolls out in the recorded order, so the order given by the matrix must survive.
        saved = []
        matrix = {'include': [{'name': 'reporting-service', 'deployment': 'reporting-service'},
                              {'name': 'charts-api', 'deployment': 'charts-api'}]}
        with tempfile.TemporaryDirectory() as temp, patch.dict(os.environ, {
                'DEPLOY_API': 'true', 'SERVICE_MATRIX': json.dumps(matrix),
                'FRONTEND_MATRIX': '{"include": [{"name": "editor", "deployment": "editor"}]}',
                'RUN_MIGRATION': 'false', 'MIGRATION_IMAGE': '',
                'GITHUB_SHA': 'commit', 'GITHUB_RUN_ID': '123', 'GITHUB_STEP_SUMMARY': temp + '/summary'}), \
                patch.object(release, 'get', side_effect=lambda ns, resource, *args: {'items': [pod()]} if resource == 'pods' else workload()), \
                patch.object(release, 'running_image', side_effect=lambda w, pods, repo: repo + '@sha256:' + 'd' * 64), \
                patch.object(Path, 'write_text', side_effect=lambda text: saved.append(json.loads(text))):
            release.capture()
        self.assertEqual([e['name'] for e in saved[0]['workloads']],
                         ['api', 'api-services', 'reporting-service', 'charts-api', 'editor'])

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
        jobs = workflow('_reusable-deploy-environment.yml')['jobs']
        prepare = jobs['prepare-promotion']
        self.assertIn("inputs.environment == 'test'", prepare['if'])
        self.assertIn('!cancelled()', prepare['if'])
        for phase in ['db-migration', 'deploy-api', 'deploy-services', 'deploy-frontend']:
            self.assertIn(phase, prepare['needs'])
            self.assertIn(f"needs.{phase}.result == 'success'", prepare['if'])
        # The release counts as recorded only after the artifact is uploaded.
        steps = prepare['steps']
        self.assertEqual(steps[-1]['id'], 'recorded')
        self.assertEqual(steps[-2]['uses'], 'actions/upload-artifact@v4')
        self.assertEqual(prepare['outputs']['recorded'], '${{ steps.recorded.outputs.recorded }}')
        outputs = workflow('_reusable-deploy-environment.yml')[True]['workflow_call']['outputs']
        self.assertEqual(outputs['release_recorded']['value'], '${{ jobs.prepare-promotion.outputs.recorded }}')
        promotion = workflow('deploy-all.yml')['jobs']['promote-prod']
        self.assertEqual(promotion['environment'], 'prod')
        self.assertEqual(promotion['needs'], 'environment')
        self.assertIn("needs.environment.outputs.release_recorded == 'true'", promotion['if'])
        self.assertIn('!cancelled()', promotion['if'])
        self.assertFalse(promotion['concurrency']['cancel-in-progress'])
        migration = yaml.safe_load((ROOT / '.github/workflows/_reusable-db-migration-cd.yml').read_text())['jobs']['migrate']
        names = [s.get('name') for s in migration['steps']]
        self.assertLess(names.index('Capture tested migration image'), names.index('Cleanup Migration Pod'))

    def test_release_waiting_for_prod_approval_does_not_hold_back_the_next_test_deployment(self):
        # A run ends when its PROD approval is answered. Only the environment deployment may hold
        # the environment's group, and the approval job must be outside it.
        run = workflow('deploy-all.yml')
        self.assertNotIn('concurrency', run)
        self.assertEqual(list(run['jobs']), ['environment', 'promote-prod'])
        deployment = run['jobs']['environment']
        self.assertEqual(deployment['uses'], './.github/workflows/_reusable-deploy-environment.yml')
        self.assertNotIn('concurrency', deployment)
        self.assertEqual(run['jobs']['promote-prod']['concurrency']['group'], 'deploy-all-prod')
        inner = workflow('_reusable-deploy-environment.yml')
        self.assertEqual(inner['concurrency'], {'group': 'deploy-all-${{ inputs.environment }}', 'cancel-in-progress': False})
        self.assertEqual(list(inner[True]), ['workflow_call'])
        for name, job in inner['jobs'].items():
            self.assertNotEqual(job.get('environment'), 'prod', name)
        # The push workflow calls the run, and carries no group of its own either.
        push = workflow('auto-deploy.yml')
        self.assertNotIn('concurrency', push)
        self.assertEqual(push['jobs']['deploy']['uses'], './.github/workflows/deploy-all.yml')
        self.assertNotIn('concurrency', push['jobs']['deploy'])

    def test_environment_deployment_receives_the_same_inputs_and_secrets(self):
        run = workflow('deploy-all.yml')
        inner = workflow('_reusable-deploy-environment.yml')[True]['workflow_call']
        deployment = run['jobs']['environment']
        self.assertEqual(set(deployment['with']), set(inner['inputs']))
        self.assertEqual(set(deployment['secrets']), set(inner['secrets']))
        for trigger in ['workflow_dispatch', 'workflow_call']:
            self.assertEqual(set(run[True][trigger]['inputs']), set(inner['inputs']), trigger)
        for name in deployment['with']:
            self.assertEqual(deployment['with'][name], '${{ inputs.%s }}' % name)
        for name in deployment['secrets']:
            self.assertEqual(deployment['secrets'][name], '${{ secrets.%s }}' % name)

    def test_record_job_runs_in_the_test_environment_for_its_token(self):
        jobs = workflow('_reusable-deploy-environment.yml')['jobs']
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
