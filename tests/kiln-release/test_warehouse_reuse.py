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
        self.package = self.folder / candidate.ARCHIVE
        self.package.write_bytes(b"fresh compatibility build")
        version = "0.2.0-dev.32.23"
        self.stable = {
            "version": version, "tag": "v" + version, "mod": "SurvivorWarehouse",
            "mod_source_sha": "a" * 40, "release_target": "b" * 40, "checked_out_sha": "b" * 40,
            "official_assets_sha256": dict.fromkeys(selector.resolver.package_names(version), "c" * 64),
        }
        self.stable["sdk_fingerprint"] = selector.resolver.sdk_fingerprint(self.stable)
        self.metadata = self.folder / "kiln-sdk-provenance-SurvivorWarehouse.json"
        self.metadata.write_text(json.dumps(self.stable))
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
        self.verify = self.enter_patch("run", target=subprocess, side_effect=self.check_archive)

    def enter_patch(self, name, target=selector, **kwargs):
        mock = patch.object(target, name, **kwargs)
        self.addCleanup(mock.stop)
        return mock.start()

    def asset(self, asset):
        return {"kiln-sdk-provenance.json": json.dumps(self.stable).encode(),
                "SHA256SUMS": self.sums, candidate.ARCHIVE: self.payload.getvalue()}[asset["name"]]

    def check_archive(self, command, check):
        self.assertTrue(check)
        self.assertEqual(Path(command[-1]).read_bytes(), self.payload.getvalue())
        self.assertEqual(Path(command[-1]).name, candidate.ARCHIVE)

    def test_exact_match_publishes_stable_bytes_and_provenance(self):
        self.assertIn(self.digest, selector.select(self.folder))
        self.assertEqual(self.package.read_bytes(), self.payload.getvalue())
        self.assertEqual(json.loads(self.metadata.read_bytes()), self.stable)
        self.verify.assert_called_once()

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

    def test_draft_prerelease_and_other_commit_keep_build(self):
        for flag in ("draft", "prerelease"):
            self.release[flag] = True
            selector.select(self.folder)
            self.release[flag] = False
        self.remote[f"commits/{self.tag}"]["sha"] = "d" * 40
        selector.select(self.folder)
        self.download.assert_not_called()
        self.assert_fresh()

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
        workflow = (selector.ROOT / ".github/workflows/kiln-latest.yml").read_text()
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
