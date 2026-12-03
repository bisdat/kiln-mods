"""Guard the official Kiln release follower against stale Endless Chests tests.

The compatibility workflow is a separate YAML from the normal packaging
workflow. Moving from INI groups to a canonical JSON catalogue previously
left this release watcher pointing at deleted scripts.
"""
from pathlib import Path
import re
import unittest

ROOT = Path(__file__).resolve().parents[2]
FOLLOWER = ROOT / ".github/workflows/kiln-latest.yml"
PACKAGE = ROOT / ".github/workflows/endless-chests.yml"


class CompatibilityWorkflowContracts(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.source = FOLLOWER.read_text(encoding="utf-8")
        cls.normal = PACKAGE.read_text(encoding="utf-8")

    def test_referenced_python_scripts_exist(self):
        scripts = set(re.findall(r"python3\s+(scripts/[\w./-]+\.py)", self.source))
        self.assertTrue(scripts, "No Python script references found")
        for script in scripts:
            with self.subTest(script=script):
                self.assertTrue((ROOT / script).is_file(), f"Missing CI script {script}")

    def test_follower_uses_current_canonical_catalogue_contract(self):
        s = self.source
        self.assertIn("python3 scripts/validate-endless-settings.py", s)
        self.assertIn("python3 scripts/validate-endless-catalogue.py", s)
        self.assertIn("python3 scripts/test-endless-catalogue-repairs.py", s)
        self.assertIn("python3 scripts/test-endless-final-27.py", s)
        self.assertIn("python3 scripts/test-endless-weapon-groups.py", s)
        self.assertIn("python3 scripts/test-chest-name-hashes.py", s)
        self.assertIn("python3 scripts/test-chest-case.py", s)
        self.assertNotIn("validate-endless-ini.py", s)
        self.assertNotIn("test-endless-item-ids.py", s)
        # Helper-script changes trigger Endless Chests' own CI. The SDK
        # watcher must not run an unrelated nine-mod build for those edits.
        self.assertIn("'scripts/**'", self.normal)
        trigger_scope = s.split("\npermissions:", 1)[0]
        for name in ("validate-endless-*.py", "test-endless-*.py", "test-chest-*.py"):
            self.assertNotIn(f"'scripts/{name}'", trigger_scope)

    def test_all_mod_compatibility_matrix(self):
        s = self.source
        self.assertIn("mod: [SurvivalQoL, EndlessChests, NoClipToggle, BaseStationMagicStorage, GemForgeStorage, BaseCleanup, EmbervaleTeleport, SurvivorWarehouseDiagnostic]", s)
        self.assertIn('"BaseStationMagicStorage": "base-station-magic-storage-*.zip"', s)
        self.assertIn("tests/base-station-magic-storage", s)
        self.assertIn("all eight managed builds and contract tests passed", s)
        self.assertIn('"GemForgeStorage": "gemforge-magic-storage-*.zip"', s)
        self.assertIn('"BaseCleanup": "base-cleanup-*.zip"', s)
        self.assertIn("tests/gemforge-storage", s)
        self.assertIn("tests/base-cleanup", s)
        self.assertIn('"EmbervaleTeleport": "embervale-teleport-*.zip"', s)
        self.assertIn("dotnet run --project tests/embervale-teleport", s)
        self.assertIn("tests/embervale-teleport/verify-package.py bin/Release/embervale-teleport-*.zip", s)
        self.assertIn('"SurvivorWarehouseDiagnostic": "survivor-warehouse-diagnostic-*.zip"', s)
        self.assertIn("BackupRetentionHarness.csproj", s)
        self.assertIn("EnhancedFishingRod/package.py", s)
        self.assertNotIn("buildingtools-kiln-native-adapter.yml", s)
        self.assertNotIn("needs.building-tools", s)
        self.assertFalse((ROOT / "BuildingToolsKiln").exists())
        self.assertFalse((ROOT / ".github/workflows/buildingtools-upstream-watch.yml").exists())
        self.assertIn("needs: [check, package, fishing-rod]", s)
        self.assertIn("needs: [check, package, fishing-rod, publish]", s)
        self.assertIn("needs.fishing-rod.result == 'success'", s)
        self.assertNotIn("RubbleRemover", s)
        self.assertNotIn("feature/rubble-remover", s)

    def test_sdk_watcher_is_not_an_hourly_every_source_rebuild(self):
        # The mod-specific CI workflows already build normal mod changes.
        # This watcher only needs new SDKs, infrastructure PRs and manual force.
        s = self.source
        triggers = s.split("\npermissions:", 1)[0]
        self.assertIn("cron: '17 5 * * *'", triggers)
        self.assertNotIn("cron: '17,47 * * * *'", triggers)
        for project in ("SurvivalQoL", "EndlessChests", "NoClipToggle",
                        "BaseStationMagicStorage"):
            self.assertNotIn(f"'{project}/**'", triggers)
        self.assertIn("key: kiln-sdk-verified-all9-v1-${{ steps.release.outputs.sdk_fingerprint }}", s)
        self.assertIn("key: kiln-sdk-verified-all9-v1-${{ needs.check.outputs.sdk_fingerprint }}", s)
        self.assertNotIn("key: kiln-release-verified-", s)
        self.assertIn("needs.check.outputs.build == 'true'", s)
        self.assertIn("github.event_name != 'pull_request'", s)
        self.assertIn("force", s)

    def test_identity_precedes_lookup_and_is_used_through_publication(self):
        s = self.source
        self.assertLess(s.index("run: python3 scripts/resolve-kiln-release.py"),
                        s.index("uses: actions/cache/restore@v4"))
        self.assertNotIn("kiln-sdk-verified-all7-v1-", s)
        self.assertNotIn("restore-keys:", s)
        self.assertIn('KILN_SDK_FINGERPRINT: ${{ needs.check.outputs.sdk_fingerprint }}', s)
        self.assertIn('RELEASE_TAG: kiln-compat-${{ needs.check.outputs.release_tag }}-sdk${{ needs.check.outputs.sdk_fingerprint }}-r${{ needs.check.outputs.source_sha }}', s)
        self.assertIn('fingerprint = resolver.sdk_fingerprint(data)', s)
        self.assertIn('data.get("mod_source_sha") != source_sha', s)

    def test_force_and_pr_bypass_cache_hit(self):
        import os
        import subprocess
        gate = self.source.split('          if [[ "$GITHUB_EVENT_NAME"', 1)[1].split('\n  package:', 1)[0]
        gate = 'if [[ "$GITHUB_EVENT_NAME"' + gate
        import tempfile
        for event, force, hit, expected in (
            ("schedule", "false", "true", "false"),
            ("schedule", "false", "", "true"),
            ("workflow_dispatch", "true", "true", "true"),
            ("workflow_dispatch", "false", "true", "false"),
            ("pull_request", "false", "true", "true"),
        ):
            with tempfile.NamedTemporaryFile() as output:
                subprocess.run(["bash", "-c", gate], check=True, capture_output=True,
                               env=dict(os.environ, GITHUB_EVENT_NAME=event, FORCE=force,
                                        CACHE_HIT=hit, GITHUB_OUTPUT=output.name))
                self.assertEqual(Path(output.name).read_text().strip(), f"build={expected}")

    def test_packaging_and_release_include_canonical_json(self):
        s = self.source
        filename = "endless-chests.catalogue.json"
        self.assertIn(f"cp EndlessChests/defaults/catalogue.json bin/Release/{filename}", s)
        self.assertIn(f"bin/Release/{filename}", s)
        self.assertIn(f"endless_assets = (\"endless-chests.defaults.ini\", \"{filename}\")", s)
        self.assertIn("if len(published) != 2 * len(specs) + len(endless_assets):", s)
        self.assertIn("python3 scripts/validate-endless-catalogue.py", self.normal)
        self.assertIn(f"bin/Release/{filename}", self.normal)


if __name__ == "__main__":
    unittest.main()
