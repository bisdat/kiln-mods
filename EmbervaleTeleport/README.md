# Embervale Teleport 0.1.7

Administrator travel from the Enshrouded world map. Requires Kiln 0.2.0-dev.32.12 / API 0.2.40. Import `embervale-teleport-0.1.7.zip` into Kiln Library with the game stopped. Select 0.1.7 on the host and client to use the native marker and map-close features. Retain the gameplay-accepted 0.1.6 package in the Library for rollback.

Choose **Teleport here** from the ground context menu, or hold **Shift + left mouse** for one second. Releasing either input early, pressing Escape, closing the map or losing focus cancels the countdown. Panning and zooming retain their normal controls. Each completed activation submits one admin-checked request. Stay still during the three-second arrival check.

## Multiplayer compatibility

| Client | Server | Expected behaviour |
|---|---|---|
| 0.1.7 | 0.1.7 | Both gestures use the versioned movement action, marker validation and optional native map close. |
| 0.1.6 | 0.1.7 | The host accepts the legacy GUID-only action and validates the clicked ground with its own policy. The client closes the map manually. |
| 0.1.7 | 0.1.6 | Kiln rejects the unknown action before movement. The client asks for server version 0.1.7 and leaves the map open. There is no second request. |
| Mod absent | 0.1.7 | The client mod is optional. The player can join without its teleport gestures. |

Both supported movement paths share the server's administrator, session, replay, terrain and arrival checks. Mixed-version behaviour has been checked against the protocol and in simulations. Joined-client gameplay acceptance is pending.

## Configuration

Kiln manages the following entries in the active profile. The client samples its preferences at dispatch. The host snapshots its validation policy per request.

| File | JSON key | Default | Effect |
|---|---|---|---|
| embervale-teleport-client.json | `closeMapOnTeleport` | true | Close the captured screen after the host verifies the native move and immediate server position. Kiln waits up to five seconds for button release. A refusal is logged and consumes the close attempt. |
| embervale-teleport-client.json | `preferNativeMarkerHeight` | true | Try the game marker in the initiating click snapshot. A missing height, unsuitable landing or marker more than 2 m from the click falls back to the clicked X/Z. Kiln-added markers remain outside the ground action. |
| embervale-teleport-client.json | `allowUnclippedMapTargets` | true | Accept clicks inside the map projection and client window when the visible clip is unavailable. Requires mod restart. |
| embervale-teleport-server.json | `landingValidation` | Balanced | Choose Balanced or Strict below. Existing Relaxed and Minimal configuration values both load as Balanced. |

| Host check | Balanced | Strict |
|---|---|---|
| Terrain footprint | Center column from sky in bands of 256 cells, then patch of ±½ cell. For a native height hint, measure the local patch directly. | Entire column from sky over X/Z ±0.4 m, including marker candidates. |
| Minimum overhead clearance across footprint | 2 m | 2.5 m |
| Maximum height variation | Two cells (1 m at 0.5 m/cell) | 0.5 m |
| Ray confirmation | One geometrically valid crossing agreeing with terrain within 0.75 m | Two on separate ticks. Both column and ray elevations must repeat within 0.25 m, with identical material and voxel. |

A marker is a height hint. The host checks its footprint, requires measured terrain within 0.75 m of the recorded height and independently checks the ground ray. Both policies reject invalid coordinates, origin hits, missing support, unknown or building material, stale requests and unauthorized players. Both use the native walkable-ground search, replication checkpoint, immediate transform verification and sustained arrival checks. A late rollback can still be reported after the map closes.

## Gameplay acceptance and rollback

1. On a local host, test the same open terrain by menu and hold. Confirm one move per activation, countdown cancellation on early release, and normal pan/zoom. Turn automatic closing off and repeat.
2. Keep the button held through arrival, then release. Repeat holding longer than five seconds. Close and reopen the map while waiting. Verify the old request never closes the reopened map or repeats a move.
3. Test a native pin with a recorded height, one without, a pin above unsuitable terrain, a Kiln-added marker, and ordinary empty ground. Match the selected source and final coordinates to the click in kiln.log. Repeat with marker preference off.
4. Try the same locations in Balanced and Strict, including flat, uneven, obstructed and unloaded terrain. Record attempts and outcomes per mode. For denied or unvalidated travel, verify the map stays open. Remain still for three seconds after movement and check for rollback.
5. Repeat on a joined admin client and a non-admin. Change world or disconnect while pending. Verify permissions, feedback, map identity, compatibility with the other eight accepted mods, and the absence of duplicate movement.
6. To roll back, stop the session, select the retained 0.1.6 version on the host and participating clients, and restore the prior server mode if edited.

The request ID links client selection, server terrain and ray evidence, movement, arrival and map-close results in kiln.log. The optional administrator command `/embervale-preflight` performs a separate read-only diagnostic at the player's current position. For fallback investigation enable debug-level logging to retain Kiln's own null-result reason.

## Build and verification

From the repository root in kiln-build:

```bash
dotnet run --project tests/embervale-teleport -c Release
bash scripts/build.sh EmbervaleTeleport
python3 tests/embervale-teleport/verify-package.py bin/Release/embervale-teleport-0.1.7.zip
bash .kiln-upstream/native/core/tests/test-ui-map.sh
```

See the [investigation and incremental changelog](INVESTIGATION-0.1.7.md).
