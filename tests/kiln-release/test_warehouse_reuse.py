"""Exercise the publish decision with local release assets and an isolated publish folder."""
import hashlib
import importlib
import io
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch
from urllib.error import HTTPError
from zipfile import ZipFile

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "scripts"))
selector = importlib.import_module("select-warehouse-zip")
candidate = selector.candidate


class WarehouseReuse(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.folder = Path(temp.name)
        self.repo = self.folder / "repo"
        self.repo.mkdir()
        self.git("init", "-q")
        self.git("config", "user.name", "Warehouse test")
        self.git("config", "user.email", "warehouse@example.invalid")
        self.git("config", "commit.gpgsign", "false")
        self.write_input("SurvivorWarehouse/Nav.cs", "stable")
        self.dispatcher = (selector.ROOT / "scripts/build.sh").read_text()
        self.write_input("scripts/build.sh", self.dispatcher)
        self.stable_sha = self.commit()
        self.write_input("OtherMod/Mod.cs", "unrelated")
        self.write_input("SurvivorWarehouse/review/candidate.py", "review helper")
        self.built_sha = self.commit()
        checkout = patch.object(selector, "ROOT", self.repo)
        checkout.start()
        self.addCleanup(checkout.stop)
        self.package = self.folder / candidate.ARCHIVE
        self.package.write_bytes(b"fresh compatibility build")
        version = "0.2.0-dev.32.23"
        self.stable = {
            "version": version, "tag": "v" + version, "mod": "SurvivorWarehouse",
            "mod_source_sha": self.stable_sha, "release_target": "b" * 40, "checked_out_sha": "b" * 40,
            "official_assets_sha256": dict.fromkeys(selector.resolver.package_names(version), "c" * 64),
        }
        self.stable["sdk_fingerprint"] = selector.resolver.sdk_fingerprint(self.stable)
        self.metadata = self.folder / "kiln-sdk-provenance-SurvivorWarehouse.json"
        self.metadata.write_text(json.dumps(dict(self.stable, mod_source_sha=self.built_sha)))
        self.stable["release_url"] = "stable release"
        self.tag = f"{candidate.MOD}-v{candidate.VERSION}"
        self.payload = io.BytesIO()
        manifest = {"id": candidate.MOD, "version": candidate.VERSION, "apiVersion": "0.2.46",
                    "dependencies": {"kiln": ">=0.2.0-dev.32.20"}, "entryAssembly": "SurvivorWarehouse.dll",
                    "side": "both", "clients": "mod"}
        with ZipFile(self.payload, "w") as archive:
            for member in candidate.MEMBERS:
                archive.writestr(candidate.MOD + "/" + member,
                                 json.dumps(manifest) if member == "kiln.mod.json" else "fixture")
        self.digest = hashlib.sha256(self.payload.getvalue()).hexdigest()
        self.sums = f"{self.digest}  {candidate.ARCHIVE}\n".encode()
        names = [candidate.ARCHIVE, "SHA256SUMS", "kiln-sdk-provenance.json"]
        self.release = {"tag_name": self.tag, "draft": False, "prerelease": False,
                        "assets": [{"name": name} for name in names]}
        self.remote = {f"releases/tags/{self.tag}": self.release,
                       f"commits/{self.tag}": {"sha": self.stable["mod_source_sha"]}}
        self.lookup = self.enter_patch("release_json", side_effect=self.remote.__getitem__)
        self.download = self.enter_patch("read_asset", side_effect=self.asset)
        self.verify = self.enter_patch("check_call", target=subprocess, side_effect=self.check_archive)

    def git(self, *args):
        return subprocess.check_output(["git", *args], cwd=self.repo, text=True).strip()

    def write_input(self, path, content):
        target = self.repo / path
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_text(content)

    def commit(self):
        self.git("add", "-A")
        self.git("commit", "-qm", "test revision")
        return self.git("rev-parse", "HEAD")

    def enter_patch(self, name, target=selector, **kwargs):
        mock = patch.object(target, name, **kwargs)
        self.addCleanup(mock.stop)
        return mock.start()

    def asset(self, asset):
        return {"kiln-sdk-provenance.json": json.dumps(self.stable).encode(),
                "SHA256SUMS": self.sums, candidate.ARCHIVE: self.payload.getvalue()}[asset["name"]]

    def check_archive(self, command):
        self.assertEqual(Path(command[-1]).read_bytes(), self.payload.getvalue())
        self.assertEqual(Path(command[-1]).name, candidate.ARCHIVE)

    def test_unrelated_commit_publishes_stable_bytes_and_original_provenance(self):
        self.assertNotEqual(self.stable_sha, self.built_sha)
        self.assertIn(self.digest, selector.select(self.folder))
        self.assertEqual(self.package.read_bytes(), self.payload.getvalue())
        self.assertEqual(json.loads(self.metadata.read_bytes()), self.stable)
        self.verify.assert_called_once()

    def test_only_embervale_pin_changes_reuse_stable_zip(self):
        self.git("checkout", "-q", "--detach", self.stable_sha)
        old = self.dispatcher.split("  EmbervaleTeleport)\n    export KILN_RELEASE_TAG=")[1].splitlines()[0]
        self.write_input("scripts/build.sh", self.dispatcher.replace(
            "  EmbervaleTeleport)\n    export KILN_RELEASE_TAG=" + old,
            "  EmbervaleTeleport)\n    export KILN_RELEASE_TAG=" + old + ".1"))
        self.metadata.write_text(json.dumps(dict(self.stable, mod_source_sha=self.commit())))
        self.assertIn(self.digest, selector.select(self.folder))
        self.assertEqual(self.package.read_bytes(), self.payload.getvalue())
        self.verify.assert_called_once()

    def test_warehouse_pin_and_shared_dispatch_edits_keep_fresh_build(self):
        for marker in ("  SurvivorWarehouse)\n    export KILN_RELEASE_TAG=v", "set -euo pipefail"):
            with self.subTest(marker=marker):
                self.assertIn(marker, self.dispatcher)
                self.write_input("scripts/build.sh", self.dispatcher.replace(marker, marker + "1"))
                self.assertFalse(selector.same_build_inputs(self.stable_sha, self.commit()))

    def test_removed_build_dispatcher_keeps_fresh_build(self):
        (self.repo / "scripts/build.sh").unlink()
        self.assertFalse(selector.same_build_inputs(self.stable_sha, self.commit()))

    def test_missing_release_only_404_falls_back(self):
        for code in (404, 403, 500):
            self.lookup.side_effect = HTTPError("", code, "", {}, None)
            if code == 404:
                selector.select(self.folder)
            else:
                with self.assertRaises(HTTPError):
                    selector.select(self.folder)
        self.download.assert_not_called()
        self.assert_fresh()

    def test_draft_and_prerelease_keep_build(self):
        for flag in ("draft", "prerelease"):
            self.release[flag] = True
            selector.select(self.folder)
            self.release[flag] = False
        self.download.assert_not_called()
        self.assert_fresh()

    def test_build_input_changes_keep_fresh_zip(self):
        for path in ("SurvivorWarehouse/Nav.cs", "SurvivorWarehouse/SurvivorWarehouse.csproj",
                     "SurvivorWarehouse/assets/icon.png", "SurvivorWarehouse/review/NewSource.cs",
                     "LICENSE", "scripts/build-compat.py", "Directory.Build.props", "global.json", ".globalconfig"):
            with self.subTest(path=path):
                self.git("checkout", "-q", "--detach", self.built_sha)
                self.write_input(path, "changed")
                built = json.loads(self.metadata.read_bytes())
                built["mod_source_sha"] = self.commit()
                self.metadata.write_text(json.dumps(built))
                self.assertIn("inputs differ", selector.select(self.folder))
                self.assert_fresh()
        self.download.assert_not_called()

    def test_deleted_input_and_missing_commit(self):
        (self.repo / "SurvivorWarehouse/Nav.cs").unlink()
        self.assertFalse(selector.same_build_inputs(self.stable_sha, self.commit()))
        with self.assertRaises(subprocess.CalledProcessError):
            selector.same_build_inputs("f" * 40, self.built_sha)

    def test_different_official_package_bytes_keep_build(self):
        self.stable["official_assets_sha256"][next(iter(self.stable["official_assets_sha256"]))] = "e" * 64
        self.stable["sdk_fingerprint"] = selector.resolver.sdk_fingerprint(self.stable)
        selector.select(self.folder)
        self.download.assert_called_once()
        self.assert_fresh()

    def test_inconsistent_provenance_blocks_publication(self):
        for key in ("checked_out_sha", "sdk_fingerprint", "mod_source_sha"):
            with self.subTest(key=key), patch.dict(self.stable, {key: "f" * 40}):
                with self.assertRaises(ValueError):
                    selector.select(self.folder)
                self.assert_fresh()

    def test_missing_bad_or_duplicate_checksum_blocks_publication(self):
        for sums in (b"", self.sums.replace(self.digest.encode(), b"f" * 64), self.sums * 2):
            self.sums = sums
            with self.assertRaises(ValueError):
                selector.select(self.folder)
            self.assert_fresh()
        self.verify.assert_not_called()

    def test_missing_matching_asset_blocks_publication(self):
        self.release["assets"] = [a for a in self.release["assets"] if a["name"] != candidate.ARCHIVE]
        with self.assertRaises(KeyError):
            selector.select(self.folder)
        self.assert_fresh()

    def test_only_publish_selects_stable_zip_after_validation(self):
        workflow = (Path(__file__).resolve().parents[2] / ".github/workflows/kiln-latest.yml").read_text()
        before, publish = workflow.split("\n  publish:", 1)
        run = "run: python3 scripts/select-warehouse-zip.py"
        self.assertNotIn(run, before)
        self.assertLess(publish.index("Fail closed on missing packages"), publish.index(run))
        self.assertLess(publish.index(run), publish.index("uses: softprops/action-gh-release"))

    def test_failed_navigation_check_blocks_publication(self):
        self.verify.side_effect = subprocess.CalledProcessError(1, "dotnet")
        with self.assertRaises(subprocess.CalledProcessError):
            selector.select(self.folder)
        self.assert_fresh()

    def assert_fresh(self):
        self.assertEqual(self.package.read_bytes(), b"fresh compatibility build")
        self.assertNotIn("release_url", json.loads(self.metadata.read_bytes()))
