"""Guard the gameplay entry points alongside the official TestKit worker tests."""
from pathlib import Path
import unittest

MOD = Path(__file__).resolve().parents[2] / "SurvivorWarehouseDiagnostic"


class DispatchTests(unittest.TestCase):
    def test_client_entity_reads_are_confined_to_the_worker(self):
        for path in MOD.glob("*.cs"):
            if path.name in {"Diagnostic.cs", "ClientSnapshot.cs"}:
                continue
            with self.subTest(path=path.name):
                self.assertNotIn("WorldConcurrent.", path.read_text())
        self.assertNotIn("WorldKind.Client", (MOD / "Diagnostic.cs").read_text())

    def test_roster_and_preflight_use_the_tested_dispatcher(self):
        for filename in ("Menu.cs", "ClientProbe.cs"):
            with self.subTest(path=filename):
                self.assertIn("StartClientRead(m);", (MOD / filename).read_text())
        self.assertIn("ClientSnapshot.Dispatch(Context.Tasks, m)", (MOD / "ClientReads.cs").read_text())
