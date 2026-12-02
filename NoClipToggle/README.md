# NoClip Toggle for Enshrouded (Kiln)

A tiny client/server Kiln mod that provides a **remappable hotkey** for Kiln's
native NoClip feature. Kiln handles flight, collision and safe-position recovery.

- **Version** 0.1.2 (gameplay acceptance confirmed on Kiln 0.2.0-dev.32.9)
- **Requires** Kiln 0.2.0-dev.32.9 or newer with mod API 0.2.37 compatibility
- **Default shortcut** backtick

## Usage

1. Import `noclip-toggle-0.1.2.zip` through the Kiln Launcher and enable it
   in the profile you use to start Enshrouded.
2. In the active profile's `config/rules.json` set `"allowNoClip": true`.
   The server/world owner must permit NoClip.
3. Enter your hosted world, press **backtick key** once to enable, again to disable.
   The HUD shows `NoClip ON`, `NoClip OFF`, or Kiln's refusal reason.
   The hotkey uses `NoClip.SetQuietly` to suppress routine chat notices.
   Kiln still issues safety notices for teleport and recovery from inside terrain.
4. Open the in-game Kiln menu with **Insert**, choose **Keys**, and remap
   **NoClip Toggle** to another key. Kiln saves that in the profile's
   `config/keybinds.json`.

**Upgrading from the earlier Ctrl+F10 build:** Kiln remembers the key you
previously used, so the new default does **not** override an existing
binding. In **Insert → Keys**, reset **NoClip Toggle** to its default
(or rebind it directly to the backtick key) to switch to backtick key.

The mod supports a local hosted world directly on the server tick. It also
has an optional client/server channel for a Kiln multiplayer server with this
mod installed. For remote players it checks Kiln's built-in
`kiln.command.noclip` admin permission and accepts no player IDs from
the client. Multiplayer has not been game-tested.

NoClip ends when Kiln ends it (including teleport, death and world close).
The mod reads Kiln's live NoClip state on each press, so it never retains a
stale ON/OFF flag. It does not force NoClip off when the mod is unloaded.

If a key fails, use the built-in Kiln control folder's `noclip` command.
Offline single-player does not have normal chat input. For the local
`core-mods` profile, the NoClip policy file is at:
`~/.local/share/kiln/profiles/core-mods/config/rules.json`.

## Build

From the repository root in the `kiln-build` Distrobox, run the contract tests
and build against the minimum supported SDK:

```bash
python3 -m unittest discover -s tests/noclip-toggle -p 'test_*.py' -v
KILN_RELEASE_TAG=v0.2.0-dev.32.9 bash scripts/build-compat.sh NoClipToggle
```

The builder verifies the release commit and SDK package checksums, compiles
with .NET 10, and runs `KilnPack`. The output is
`bin/Release/noclip-toggle-0.1.2.zip`. Without `KILN_RELEASE_TAG`, it selects
the latest published Kiln dev release that ships an SDK.

Alternatively use the **Package NoClip Toggle** GitHub Actions workflow
and download its `noclip-toggle-0.1.2` artifact from a successful build for
CI verification. After merge and explicit authorisation, publish the exact
ZIP used for gameplay acceptance and verify its SHA-256 before uploading it.

## Acceptance checklist

- Hotkey works in hosted Bazzite/Proton without opening a terminal.
- HUD reports ON and OFF, movement follows each change, and the hotkey sends no routine chat notices.
- Disabling inside terrain restores to a free location and shows the safety notice.
- Key can be rebound through Kiln's Keys menu.
- Teleporting while NoClip is on shows Kiln's safety notice. Toggling after teleport or death reads Kiln's live state.
- Kiln's built-in `/noclip` still issues its usual command feedback.
- Remote-server requests cannot affect another player or bypass permissions.

The v0.1.1 backtick shortcut and toggle passed in-game on Bazzite/Proton.

License: MIT (repository root).
