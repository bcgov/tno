"""Run the installed-task scripts against fake tools; never deploy real workloads."""
import json
import os
from pathlib import Path
import re
import subprocess
import tempfile
import unittest

import yaml

ROOT = Path(__file__).resolve().parents[3]
BASE = ROOT / 'openshift/kustomize/tekton/base'


class TektonRecoveryTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.log = self.root / 'calls'
        self.log.write_text('')
        (self.root / 'build.env').write_text('BUILD_DB=true\nBUILD_CONTENT=true\n')
        self.env = dict(os.environ, PATH=f'{self.root}:{os.environ["PATH"]}',
                        CALLS=str(self.log), MANIFEST=str(self.root / 'job.yaml'))
        self.stub('oc', '''#!/usr/bin/env python3
import json, os, sys
from pathlib import Path
args=sys.argv[1:]
with open(os.environ['CALLS'],'a') as f: f.write(json.dumps(args)+'\\n')
query=' '.join(args)
if args[0]=='create':
    Path(os.environ['MANIFEST']).write_text(sys.stdin.read())
    print('db-migration-unique')
elif 'statefulset/api' in args:
    if 'ConnectionStrings__TNO' in query:
        print('api' if query.endswith('.name}') else 'CONNECTION_STRING')
    elif query.endswith('.name}'):
        print('moonstep')
    else:
        print('USERNAME' if 'DB_POSTGRES_USERNAME' in query else 'PASSWORD')
elif args[0]=='get' and 'job/db-migration-unique' in args:
    print('0|1|True' if os.environ.get('FAIL_JOB') else '1||')
''')
        self.stub('buildah', '''#!/usr/bin/env python3
import json, os, sys
from pathlib import Path
args=sys.argv[1:]
with open(os.environ['CALLS'],'a') as f: f.write(json.dumps(args)+'\\n')
if 'bud' in args:
    assert Path(args[args.index('-f')+1]).is_file(), args
    assert Path(args[-1]).is_dir(), args
if 'pull' in args: print('mock-image-id')
''')

    def stub(self, name, text):
        p = self.root / name
        p.write_text(text)
        p.chmod(0o755)

    def run_step(self, task, step, params=None, **env):
        spec = yaml.safe_load((BASE / 'tasks' / f'{task}.yaml').read_text())['spec']
        values = {f'params.{p["name"]}': str(p.get('default', '')) for p in spec['params']}
        values.update({f'params.{k}': v for k, v in (params or {}).items()})
        values.update({f'workspaces.{w}.path': str(self.root) for w in ['source', 'conditions', 'build']})
        script = next(s['script'] for s in spec['steps'] if s['name'] == step)
        for key, value in values.items():
            script = script.replace('$(' + key + ')', value)
        self.assertNotRegex(script, r'\$\((params|workspaces)\.')
        path = self.root / 'step.sh'
        path.write_text(script)
        return subprocess.run(['bash', str(path)], cwd=ROOT, env=dict(self.env, **env),
                              text=True, capture_output=True, timeout=60)

    def calls(self):
        return [json.loads(line) for line in self.log.read_text().splitlines()]

    def test_prod_migration_uses_acr_and_target_api_secret(self):
        result = self.run_step('db-migration-conditional', 'run',
                               {'DEPLOY': 'db-migration,api,api-services', 'DEPLOY_TO': 'prod', 'IMAGE_TAG': 'test'})
        self.assertEqual(result.returncode, 0, result.stderr)
        job = yaml.safe_load((self.root / 'job.yaml').read_text())
        container = job['spec']['template']['spec']['containers'][0]
        self.assertEqual(container['image'], 'bcgov-c4awhwfpcremdbga.azurecr.io/db-migration:test')
        self.assertEqual(container['env'][1]['valueFrom']['secretKeyRef']['name'], 'moonstep')
        self.assertEqual(job['spec']['backoffLimit'], 0)
        self.assertEqual(job['spec']['activeDeadlineSeconds'], 1800)
        self.assertFalse(any(c[0] == 'delete' for c in self.calls()))

    def test_explicit_api_list_skips_migration_despite_changed_database(self):
        result = self.run_step('db-migration-conditional', 'run', {'DEPLOY': 'api,api-services', 'DEPLOY_TO': 'prod'})
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(self.calls(), [])

    def test_wrong_database_secret_fails_before_creating_job(self):
        result = self.run_step('db-migration-conditional', 'run',
                               {'DEPLOY': 'yes', 'DEPLOY_TO': 'prod', 'SERVER': 'montford'})
        self.assertNotEqual(result.returncode, 0)
        self.assertIn('does not match', result.stderr)
        self.assertFalse(any(c[0] == 'create' for c in self.calls()))

    def test_failed_migration_is_fatal(self):
        result = self.run_step('db-migration-conditional', 'run', {'DEPLOY': 'yes'}, FAIL_JOB='1')
        self.assertNotEqual(result.returncode, 0)
        self.assertIn('downstream deployment is blocked', result.stderr)

    def test_build_no_uses_existing_image_even_if_database_changed(self):
        result = self.run_step('build-component', 'build', {'COMPONENT': 'db', 'BUILD': 'no'})
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(self.calls(), [])

    def test_build_yes_uses_real_dockerfile_without_tracing_credentials(self):
        result = self.run_step('build-component', 'build', {
            'COMPONENT': 'db', 'BUILD': 'yes', 'CONTEXT': str(ROOT / 'src/libs'),
            'DOCKERFILE': str(ROOT / 'src/libs/Dockerfile')},
            IMAGE_REGISTRY_USER='user', IMAGE_REGISTRY_PASS='secret-canary')
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertNotIn('secret-canary', result.stdout + result.stderr)
        self.assertNotIn('secret-canary', self.log.read_text())
        pushed_images = [c[-1] for c in self.calls() if 'push' in c]
        self.assertEqual(pushed_images, ['bcgov-c4awhwfpcremdbga.azurecr.io/db-migration:latest'])

    def test_explicit_list_tags_and_rolls_only_selected_api(self):
        params = {'DEPLOY': 'api,api-services', 'ENV': 'prod', 'IMAGE_TAG': 'test', 'CONTEXT': 'repo'}
        result = self.run_step('deploy-all', 'tag-acr', params,
                               IMAGE_REGISTRY_USER='user', IMAGE_REGISTRY_PASS='secret-canary')
        self.assertEqual(result.returncode, 0, result.stderr)
        pulls = [c[-1] for c in self.calls() if 'pull' in c]
        self.assertEqual(pulls, ['docker://bcgov-c4awhwfpcremdbga.azurecr.io/api:test'])
        rollout = self.root / 'repo/openshift/scripts/release/rollout.sh'
        rollout.parent.mkdir(parents=True)
        rollout.write_text('printf "%s/%s\\n" "$2" "$3" >> "$CALLS"\n')
        self.log.write_text('')
        result = self.run_step('deploy-all', 'deploy', params)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(self.log.read_text().splitlines(), ['statefulset/api', 'deployment/api-services'])

    def test_unknown_selection_fails_before_tagging(self):
        result = self.run_step('deploy-all', 'tag-acr', {'DEPLOY': 'api,typo', 'ENV': 'prod'})
        self.assertNotEqual(result.returncode, 0)
        self.assertEqual(self.calls(), [])

    def test_pipeline_registry_and_database_parameters_are_wired(self):
        for name in ['buildah-db-migration', 'deploy-all']:
            spec = yaml.safe_load((BASE / f'pipelines/{name}.yaml').read_text())['spec']
            params = {p['name']: p.get('default') for p in spec['params']}
            self.assertEqual(params['IMAGE_REGISTRY'], 'bcgov-c4awhwfpcremdbga.azurecr.io')
            for task in spec['tasks']:
                if task['name'] not in ['build-db-migration', 'db-migration', 'deploy-all']:
                    continue
                passed = {p['name']: p['value'] for p in task['params']}
                key = 'ACR_REGISTRY' if task['name'] == 'deploy-all' else 'IMAGE_REGISTRY'
                self.assertEqual(passed[key], '$(params.IMAGE_REGISTRY)')
                target = yaml.safe_load((BASE / 'tasks' / (task['taskRef']['name'] + '.yaml')).read_text())['spec']
                self.assertFalse(set(passed) - {p['name'] for p in target['params']})
            if name == 'buildah-db-migration':
                self.assertEqual(params['FORCE_BUILD'], 'no')
                self.assertEqual(params['SERVER'], '')


if __name__ == '__main__':
    unittest.main()
