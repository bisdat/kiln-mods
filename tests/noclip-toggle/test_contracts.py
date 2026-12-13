"""Static integration checks for the NoClip hotkey wrapper.

Actual compilation against the published Kiln SDK is performed by CI.
"""
from pathlib import Path
import re
import unittest
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[2]
SOURCE = (ROOT / "NoClipToggle/NoClipToggleMod.cs").read_text()
PROJECT = ET.parse(ROOT / "NoClipToggle/NoClipToggle.csproj").getroot()

class NoClipToggleContractTests(unittest.TestCase):
    def test_mod_version_and_sdk(self):
        self.assertEqual(PROJECT.get('Sdk'), 'Kiln.Sdk/0.2.0-dev.32.38')
        self.assertEqual(PROJECT.findtext('PropertyGroup/Version'), '0.1.3')
        self.assertEqual(PROJECT.findtext('PropertyGroup/KilnApiVersion'), '0.2.57')
        self.assertEqual(PROJECT.findtext('PropertyGroup/KilnSide'), 'both')
        self.assertEqual(PROJECT.findtext('PropertyGroup/KilnClients'), 'none')
        dependencies = PROJECT.findall('ItemGroup/KilnDependency')
        self.assertEqual([dep.attrib for dep in dependencies], [
            {'Include': 'kiln', 'Version': '>=0.2.0-dev.32.38'},
        ])

    def test_key_schedules_to_server_tick(self):
        self.assertIn('"Backquote"', SOURCE)
        self.assertNotIn('"Ctrl+F10"', SOURCE)
        self.assertIn('KeyBindings.Register(', SOURCE)
        self.assertIn('Context.Scheduler.Post(', SOURCE)

    def test_server_controls_built_in_noclip(self):
        self.assertIn('NoClip.Of(player)', SOURCE)
        self.assertIn('NoClip.SetQuietly(player, !before.On)', SOURCE)
        self.assertNotRegex(SOURCE, r'\bNoClip\.Set\s*\(')
        self.assertIn('NoClip.Available', SOURCE)

    def test_hud_keeps_outcome_and_recovery_feedback(self):
        self.assertIn('Hud.Toast(reply.Text, reply.Ok ? ToastKind.Success : ToastKind.Warning)', SOURCE)
        self.assertIn('new(false, result.On, result.Message)', SOURCE)
        self.assertIn('NoClip.Of(player).Restoring', SOURCE)
        self.assertIn('restoring safe position', SOURCE)

    def test_authenticated_remote_request(self):
        self.assertIn('Toggle(context.Player, isHost: false)', SOURCE)
        self.assertIn('Permissions.Has(player, NoClip.PermissionNode)', SOURCE)
        self.assertNotIn('Toggle(request.Player', SOURCE)

    def test_no_direct_collision_hooks(self):
        self.assertNotIn('Natives.Hook(', SOURCE)
        self.assertNotIn('MovementCollider', SOURCE)
        self.assertEqual(SOURCE.count('Rules.Apply('), 1)
        self.assertIn('Rules.Apply(player, new PlayerRules', SOURCE)
        self.assertEqual(re.findall(r'new PlayerRules\s*\{([^}]*)\}', SOURCE),
                         [' FlightPose = pose '] * 2)

    def test_server_pose_choices(self):
        self.assertIn('Config.Register<NoClipSettings>(ConfigKind.Server)', SOURCE)
        self.assertIn('= PoseChoice.Levitate;', SOURCE)
        for pose in ('Superman', 'Hover'):
            self.assertIn(f'PoseChoice.{pose} => FlightPose.{pose}', SOURCE)
        self.assertIn('_ => FlightPose.Levitate', SOURCE)

    def test_pose_lifetime(self):
        self.assertLess(SOURCE.index('if (result.On == before.On)'), SOURCE.index('StartPose(player);'))
        self.assertIn('!entry.Rule.Active || !Rules.Of(player).NoClip', SOURCE)
        self.assertIn('_poses.Remove(player, out var entry)', SOURCE)
        self.assertIn('entry.Rule.Update(', SOURCE)
        unload = SOURCE.split('public override void OnUnload()')[1]
        self.assertIn('Context.Tick.Pre -= OnPre', unload)
        self.assertIn('entry.Rule.Dispose()', unload)
        self.assertNotIn('NoClip.Set', unload)

if __name__ == '__main__':
    unittest.main()
