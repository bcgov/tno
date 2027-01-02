import unittest

from detect_deploy_changes import detect_deploy_changes


class DetectDeployChangesTests(unittest.TestCase):
    def test_retired_contentmigration_is_never_selected(self):
        paths = ['src/services/contentmigration/Program.cs',
                 'openshift/kustomize/services/contentmigration-current/base/deploy.yaml',
                 'openshift/kustomize/services/contentmigration-historic/base/deploy.yaml']
        for scope, changed in [('all', []), ('changed', ['src/libs/entities/Content.cs']),
                               ('changed', paths)]:
            with self.subTest(scope=scope, changed=changed):
                result = detect_deploy_changes(changed, scope)
                for matrix in ['build_matrix', 'service_matrix']:
                    self.assertNotIn('contentmigration-service',
                                     [item['name'] for item in result[matrix]['include']])
                if changed == paths:
                    self.assertFalse(result['has_builds'])
                    self.assertFalse(result['deploy_services'])

    def test_api_and_charts_changes_deploy_independently(self):
        for path, expected in (("src/api/Program.cs", "api"), ("src/charts-api/src/server.ts", "charts-api")):
            with self.subTest(path=path):
                result = detect_deploy_changes([path], "changed")
                self.assertEqual([item["name"] for item in result["build_matrix"]["include"]], [expected])
                self.assertEqual(result["deploy_api"], expected == "api")
                self.assertEqual(result["deploy_services"], expected == "charts-api")

    def test_charts_api_is_rolled_out_after_its_callers(self):
        # PROD promotion rolls the API first, then the services in matrix order. charts-api
        # rejects a caller without its key, so reporting-service must already be rolled out.
        for scope, changed in [('all', []), ('changed', ['src/libs/core/Text.cs', 'src/charts-api/src/server.ts'])]:
            for environment in ['dev', 'test', 'prod']:
                with self.subTest(scope=scope, environment=environment):
                    result = detect_deploy_changes(changed, scope, environment)
                    names = [item['name'] for item in result['service_matrix']['include']]
                    self.assertIn('reporting-service', names)
                    self.assertEqual(names[-1], 'charts-api')

    def test_all_scope_selects_everything(self):
        result = detect_deploy_changes([], "all")

        self.assertTrue(result["has_builds"])
        self.assertTrue(result["deploy_api"])
        self.assertTrue(result["deploy_services"])
        self.assertTrue(result["deploy_frontend"])
        self.assertTrue(result["run_db_migration"])
        self.assertEqual(len(result["build_matrix"]["include"]), 19)
        self.assertEqual(len(result["service_matrix"]["include"]), 17)
        self.assertEqual(len(result["frontend_matrix"]["include"]), 2)

    def test_app_change_builds_app_and_deploys_both_frontends(self):
        result = detect_deploy_changes(["src/app/src/editor/App.tsx"], "changed")

        self.assertEqual(
            result["build_matrix"]["include"],
            [
                {
                    "name": "app",
                    "image": "app",
                    "dockerfile": "src/app/Dockerfile.nginx",
                    "context": "./src/app",
                    "build_arg_name": "APP_VERSION",
                }
            ],
        )
        self.assertEqual(
            result["frontend_matrix"]["include"],
            [{"name": "editor", "deployment": "editor"}, {"name": "subscriber", "deployment": "subscriber"}],
        )
        self.assertFalse(result["deploy_api"])
        self.assertFalse(result["deploy_services"])
        self.assertFalse(result["run_db_migration"])

    def test_frontend_manifest_change_deploys_only_that_frontend(self):
        result = detect_deploy_changes(["openshift/kustomize/app/subscriber/base/deploy.yaml"], "changed")

        self.assertEqual(result["build_matrix"]["include"], [])
        self.assertEqual(result["frontend_matrix"]["include"], [{"name": "subscriber", "deployment": "subscriber"}])

    def test_shared_dotnet_change_builds_api_and_dotnet_services(self):
        result = detect_deploy_changes(["src/libs/entities/Models/Content.cs"], "changed")
        build_names = {item["name"] for item in result["build_matrix"]["include"]}
        service_names = {item["name"] for item in result["service_matrix"]["include"]}

        self.assertIn("api", build_names)
        self.assertIn("content-service", build_names)
        self.assertIn("folder-collection-service", build_names)
        self.assertNotIn("charts-api", build_names)
        self.assertNotIn("app", build_names)
        self.assertTrue(result["deploy_api"])
        self.assertTrue(result["deploy_services"])
        self.assertIn("content-service", service_names)
        self.assertFalse(result["run_db_migration"])

    def test_dal_change_runs_db_migration(self):
        result = detect_deploy_changes(["src/libs/dal/Migrations/20260512034029_1.5.0.cs"], "changed")

        self.assertTrue(result["deploy_api"])
        self.assertTrue(result["deploy_services"])
        self.assertTrue(result["run_db_migration"])

    def test_migration_dockerfile_change_runs_db_migration(self):
        result = detect_deploy_changes(["src/libs/Dockerfile"], "changed")

        self.assertTrue(result["deploy_api"])
        self.assertTrue(result["deploy_services"])
        self.assertTrue(result["run_db_migration"])

    def test_service_change_only_selects_that_service(self):
        result = detect_deploy_changes(["src/services/indexing/IndexingService.cs"], "changed")

        self.assertEqual(result["build_matrix"]["include"][0]["name"], "indexing-service")
        self.assertEqual(result["service_matrix"]["include"], [{"name": "indexing-service", "deployment": "indexing-service"}])
        self.assertFalse(result["deploy_api"])
        self.assertTrue(result["deploy_services"])
        self.assertFalse(result["deploy_frontend"])

    def test_indexing_service_deploys_to_cloud_indexer_in_test_and_prod(self):
        for environment in ("test", "prod"):
            for scope in ("all", "changed"):
                result = detect_deploy_changes(["src/services/indexing/IndexingService.cs"], scope, environment)
                deployments = {item["name"]: item["deployment"] for item in result["service_matrix"]["include"]}

                self.assertEqual(deployments["indexing-service"], "indexing-service-cloud")
                self.assertNotIn("indexing-service", deployments.values())

    def test_indexing_service_deploys_to_local_indexer_in_dev(self):
        result = detect_deploy_changes(["src/services/indexing/IndexingService.cs"], "changed", "dev")

        self.assertEqual(result["service_matrix"]["include"], [{"name": "indexing-service", "deployment": "indexing-service"}])

    def test_live_transcription_service_builds_and_deploys(self):
        for path, builds in [
            ("src/services/live-transcription/LiveTranscriptionManager.cs", True),
            ("openshift/kustomize/services/live-transcription/base/deploy.yaml", False),
        ]:
            with self.subTest(path=path):
                result = detect_deploy_changes([path], "changed", "prod")
                build_names = [item["name"] for item in result["build_matrix"]["include"]]
                self.assertEqual(build_names, ["live-transcription-service"] if builds else [])
                self.assertEqual(
                    result["service_matrix"]["include"],
                    [{"name": "live-transcription-service", "deployment": "live-transcription-service"}],
                )

    def test_shared_dotnet_change_includes_live_transcription_service(self):
        result = detect_deploy_changes(["src/libs/core/Extensions/StringExtensions.cs"], "changed")

        self.assertIn("live-transcription-service", {item["name"] for item in result["build_matrix"]["include"]})
        self.assertIn("live-transcription-service", {item["name"] for item in result["service_matrix"]["include"]})

    def test_no_relevant_changes_has_empty_matrices(self):
        result = detect_deploy_changes(["docs/readme.md"], "changed")

        self.assertFalse(result["has_builds"])
        self.assertFalse(result["deploy_api"])
        self.assertFalse(result["deploy_services"])
        self.assertFalse(result["deploy_frontend"])
        self.assertFalse(result["run_db_migration"])
        self.assertEqual(result["build_matrix"], {"include": []})


if __name__ == "__main__":
    unittest.main()
