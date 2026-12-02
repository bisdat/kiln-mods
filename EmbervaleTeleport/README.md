# Embervale Teleport v0.1.6

Gameplay test candidate for administrator map travel. Both gestures and sustained arrival verification passed hosted gameplay checks in v0.1.5. Gameplay acceptance for the new validation modes is pending.

## Install or remove

Use Kiln **0.2.0-dev.32.10**, Mod API **0.2.38** (Enshrouded client build **27063612**). With the game or server stopped, import `embervale-teleport-0.1.6.zip` into Kiln Library and enable version 0.1.6 in the profile you launch. Enable the same version on the host and on each client that will initiate travel. A local host uses the mod for both roles. Greeneye and ShroudForge are not required. To remove it, stop the session, disable the mod in each affected profile, then remove the package from the Library if desired.

## Teleport from the world map

- Right-click empty ground and select **Teleport here**.
- Alternatively, hold **Shift + left mouse** on empty ground for one second. The HUD shows percentage progress. Moving the pointer leaves the destination at the initial press. Release either key or button early, press Escape, close the map or lose focus to cancel the countdown.
- Once the action is submitted, close the map manually. Stay still for three seconds while the host verifies arrival. Automatic closing awaits a Kiln API. [Upstream issue #178](https://github.com/frostdev-ops/kiln/issues/178)

The host checks the requesting player's administrator permission, including before movement. A visible menu or completed countdown does not grant permission.

## Landing and authority

The client captures the click pixel, checks it against the captured map view and sends the selected X/Z. The server identifies the sender, checks admin rights, serializes requests for that player and rejects replays. Both map gestures use the same movement handler.

Set **LandingValidation** in Kiln's Embervale Teleport server configuration (`embervale-teleport-server.json`, entry `landingValidation`). The host reads the policy once per request. Joined clients send only the target and request ID.

| Mode | Terrain required before moving |
| --- | --- |
| **Relaxed** (default) | Resolve the center elevation, then check a patch one cell wide (0.5 × 0.5 m on this build). Require terrain support in each touched column, four cells (2 m) of clearance and at most two cells (1 m) of variation. Confirm the center with one short ray. |
| **Strict** | Apply the v0.1.5 full-height read over X/Z ±0.4 m. Every touched column needs support, 2.5 m of clearance and at most 0.5 m of variation. Repeat on a later tick and require stable elevations and identical ray material and voxel. |
| **Minimal** | Resolve the top terrain elevation in the center column and confirm it with one short ray. Adjacent slopes and footprint clearance do not affect admission. |

Relaxed and Minimal scan the center from the sky downward in bands of up to 256 cells. A missing band waits for residency within the request budget. The scan stops at the first surface, so cells beneath it need no further read. Terrain height includes partial voxel fill. Building fill represents paint, so building material in the scanned approach, even at zero fill, cannot establish a terrain landing. The short ray must cross the measured surface from above and report a positive distance consistent with its endpoints. Water and full prop colliders are outside the voxel contract. [Kiln voxel representation](https://github.com/frostdev-ops/kiln/blob/81c413cf289ea46551a58568d5f09682e2bbcc49/managed/services/Kiln.Build/Types.cs)

The smaller patch and two-cell tolerance allow ordinary uneven ground. The native search can find walkable ground roughly 10 m above or below the target and reports a raw-target fallback when it fails. The mod keeps the clicked X/Z instead of searching outward across possible walls or ledges. The six-second terrain ceiling reserves 3.5 seconds of the request budget for movement and observation. [Native teleport contract](https://github.com/frostdev-ops/kiln/blob/81c413cf289ea46551a58568d5f09682e2bbcc49/managed/services/Kiln.World/Teleport.cs)

The server calls Kiln's native teleport with walkable-ground search and a replication checkpoint. It checks the returned entity, flags, position and live server transform, then samples the server transform at 100, 500, 1000, 2000 and 3000 ms. Each accepted sample must be within 1 m of the verified destination. A missed sample, observed rollback, unexplained drift or a raw-target result prevents a success reply. A move can have happened even if verification fails. The check never locks the character or repeatedly moves it back. The client independently logs its published transform for comparison. A native move already submitted has no cancellation parameter and can outlast the client's request.

## Troubleshooting

- If the menu or countdown is missing, check the client and host profile versions. Check the Kiln client log for map capabilities, menu registration, overlay and pointer ownership.
- For a refusal, find the request ID in the host log. The landing entry includes mode, target and reason, such as `BuildingMaterial`, `TerrainVariation`, `WaitingForTiles` or `OccupiedRayOrigin`. As an administrator, run `/embervale-preflight` in chat for a read-only ray diagnostic at your **current** X/Z. Travel uses the independent footprint and ray checks above. [Upstream ground-query issue #177](https://github.com/frostdev-ops/kiln/issues/177)
- For an unexpected arrival or drift warning, capture the clicked landmark and match the request ID, projected target, server samples and client trace in the two logs. Moving during observation can produce a conservative failure. A refusal before movement and a failed observation after movement have different consequences.

## Build and regressions

In the kiln-build Distrobox, run the following from the repository root.

```bash
dotnet run --project tests/embervale-teleport -c Release
bash scripts/build.sh EmbervaleTeleport
python3 tests/embervale-teleport/verify-package.py bin/Release/embervale-teleport-0.1.6.zip
```

The review build passed 266 managed assertions, including footprint support and clearance, occupied ray origins, delayed residency, interrupted sessions, permissions, gestures, replay handling, native flags and sustained-arrival outcomes. The package verifier checks ZIP integrity, its four entries, the manifest identity and credits. These tests use simulated inputs.
