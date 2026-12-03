"""Exercise the delivered Linux scripts using only an isolated mods directory."""
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest

KIT = Path(os.environ["SCWD_REVIEW_KIT"])
MOD = "survivor-warehouse-diagnostic"


class CandidateTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.mods = self.root / "mods"
        self.mods.mkdir()
        self.kit = self.root / "kit"
        self.kit.mkdir()
        for pattern in ("*.sh", "*.zip", "*.py", "SHA256SUMS"):
            for p in KIT.glob(pattern):
                shutil.copy2(p, self.kit)
        self.target = self.mods / MOD

    def call(self, name, *args, ok=True):
        result = subprocess.run([self.kit / (name + ".sh"), *args], capture_output=True, text=True)
        self.assertEqual(result.returncode == 0, ok, result.stderr)

    def test_round_trip(self):
        self.call("verify")
        self.call("install", self.mods)
        self.call("install", self.mods)
        self.call("verify", self.mods)
        self.call("uninstall", self.mods)
        self.assertEqual(list(self.mods.iterdir()), [])

    def test_no_implicit_install(self):
        self.call("install", ok=False)
        self.assertFalse(self.target.exists())

    def test_preserves_foreign_file(self):
        self.call("install", self.mods)
        extra = self.target / "private.txt"
        extra.write_text("keep")
        self.call("uninstall", self.mods, ok=False)
        self.assertEqual(extra.read_text(), "keep")

    def test_preserves_modified_assembly(self):
        self.call("install", self.mods)
        assembly = self.target / "SurvivorWarehouseDiagnostic.dll"
        assembly.write_bytes(b"modified")
        for op in ("install", "verify", "uninstall"):
            self.call(op, self.mods, ok=False)
        self.assertEqual(assembly.read_bytes(), b"modified")

    def test_refuses_corrupt_zip(self):
        next(self.kit.glob("*.zip")).write_bytes(b"broken")
        self.call("install", self.mods, ok=False)
        self.assertFalse(self.target.exists())

    def test_refuses_symlink(self):
        elsewhere = self.root / "elsewhere"
        elsewhere.mkdir()
        self.target.symlink_to(elsewhere)
        for op in ("install", "verify", "uninstall"):
            self.call(op, self.mods, ok=False)
        self.assertTrue(self.target.is_symlink())
