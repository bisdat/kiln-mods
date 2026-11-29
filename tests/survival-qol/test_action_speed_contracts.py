"""Adapter contracts complement executable tests of the production reconciler."""
from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[2]
CONFIG = (ROOT / "SurvivalQoL/SurvivalQoLConfig.cs").read_text()
MOD = (ROOT / "SurvivalQoL/SurvivalQoLMod.cs").read_text()
PROJECT = (ROOT / "SurvivalQoL/SurvivalQoL.csproj").read_text()


class ActionSpeedContracts(unittest.TestCase):
    def test_independent_integer_sliders_range_and_defaults(self):
        for name in ("MeleeAttack", "BowAction", "ToolAction"):
            self.assertRegex(CONFIG, rf"\[Range\(1, 10\)\]\s+public int {name}SpeedMultiplier \{{ get; set; \}} = 1;")

    def test_tick_and_config_lifecycle(self):
        handler = MOD.split("private void OnConfigChanged", 1)[1].split("/// <summary>", 1)[0]
        self.assertIn("_actionSpeedDirty = true", handler)
        self.assertNotIn("ApplyActionSpeeds()", handler)
        tick = MOD.split("private void OnPre", 1)[1]
        self.assertLess(tick.index("ApplyActionSpeeds();"), tick.index("if (!Players.Available)"))
        self.assertIn("Equals(status, _lastActionSpeedStatus)", MOD)

    def test_native_owned_defaults_and_independent_gates(self):
        adapter = MOD.split("private void ApplyActionSpeeds()", 1)[1].split("private void UpdateRules()", 1)[0]
        for api in ("ActionSpeed.Available", "ActionSpeed.Status", "ActionSpeed.MeleeSamplingAbove",
                    "ActionSpeed.SetDefault(kind, value)", "ActionSpeed.ClearDefault(kind)"):
            self.assertIn(api, adapter)
        self.assertIn("status.BowTiming", adapter)
        self.assertIn("status.MeleeSampling", adapter)
        self.assertNotIn("Prediction", adapter)
        self.assertNotIn("Players.", adapter)
        self.assertNotRegex(adapter, r"options\.\w+\s*=")

    def test_runtime_requirements_and_architecture(self):
        for contract in ('Kiln.Sdk/0.2.0-dev.31.31', '<KilnApiVersion>0.2.28</KilnApiVersion>',
                         '<KilnSide>server</KilnSide>', '<KilnClients>none</KilnClients>',
                         '<KilnDependency Include="kiln" Version=">=0.2.0-dev.31.31"'):
            self.assertIn(contract, PROJECT)


if __name__ == "__main__":
    unittest.main()
