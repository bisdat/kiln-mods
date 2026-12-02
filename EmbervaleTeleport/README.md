# Embervale Teleport v0.1.5

Administrators can travel to open, near-level ground selected on the world map. Controlled gameplay testing on Bazzite/Proton with Kiln dev.32.10 confirmed both gestures, server permission checks, independent landing validation, safe refusal and sustained client/server arrival after native teleportation with a replication checkpoint. No rollback was observed in the tested runs. Dedicated servers and joined remote players still require gameplay qualification.

## Install or remove

Use Kiln **0.2.0-dev.32.10**, Mod API **0.2.38** (Enshrouded client build **27063612**). With the game or server stopped, import `embervale-teleport-0.1.5.zip` into Kiln Library and enable version 0.1.5 in the profile you launch. Enable the same version on the host and on each client that will initiate travel. A local host uses the mod for both roles. Greeneye and ShroudForge are not required. To remove it, stop the session, disable the mod in each affected profile, then remove the package from the Library if desired.

## Teleport from the world map

- Right-click empty ground and select **Teleport here**.
- Alternatively, hold **Shift + left mouse** on empty ground for one second. The HUD shows percentage progress. Moving the pointer leaves the destination at the initial press. Release either key or button early, press Escape, close the map or lose focus to cancel the countdown.
- Once the action is submitted, close the map manually. Stay still for three seconds while the host verifies arrival. Automatic closing awaits a Kiln API. [Upstream issue #178](https://github.com/frostdev-ops/kiln/issues/178)

The host checks the requesting player's administrator permission, including before movement. A visible menu or completed countdown does not grant permission.

## Landing and authority

The client captures the click pixel, checks it against the captured map view and sends the selected X/Z. The server identifies the sender, checks admin rights, serializes requests for that player and rejects replays. Both map gestures use the same movement handler.

The host requests the footprint's streaming tiles and requires a complete merged voxel read. It scans the cells touched by X/Z ±0.4 m from Y=1500 down to the build grid's origin or world Y=0, whichever is higher. Each column needs terrain support, 2.5 m of clear cells above it and at most 0.5 m of height variation across the footprint. Building materials in the approach reject the destination, including zero-fill building cells. The scan uses the terrain material and fill byte, including partial fills. Kiln's build debug surface command uses the same height calculation.

A short downward voxel ray must hit near the measured surface at a positive distance consistent with its origin. The host repeats the tile read and ray on a later tick. Unknown data, disagreement, changed permissions and exhausted budgets fail closed. The six-second terrain ceiling also reserves 3.5 seconds of the map action's remaining budget. These checks address voxel geometry. Full prop colliders and water are outside the voxel query contract.

The server calls Kiln's native teleport with walkable-ground search and a replication checkpoint. It checks the returned entity, flags, position and live server transform, then samples the server transform at 100, 500, 1000, 2000 and 3000 ms. Each accepted sample must be within 1 m of the verified destination. A missed sample, observed rollback, unexplained drift or a raw-target result prevents a success reply. A move can have happened even if verification fails. The check never locks the character or repeatedly moves it back. The client independently logs its published transform for comparison. A native move already submitted has no cancellation parameter and can outlast the client's request.

## Troubleshooting

- If the menu or countdown is missing, check the client and host profile versions. Check the Kiln client log for map capabilities, menu registration, overlay and pointer ownership.
- For a refused destination, try open, nearly level ground away from roofs, steep edges and obstructions. As an administrator, run `/embervale-preflight` in chat for a read-only ray diagnostic at your **current** X/Z. Travel uses the independent footprint and ray checks above. [Upstream ground-query issue #177](https://github.com/frostdev-ops/kiln/issues/177)
- For an unexpected arrival or drift warning, capture the clicked landmark and match the request ID, projected target, server samples and client trace in the two logs. Moving during observation can produce a conservative failure. A refusal before movement and a failed observation after movement have different consequences.

## Build and regressions

In the kiln-build Distrobox, run the following from the repository root.

```bash
dotnet run --project tests/embervale-teleport -c Release
bash scripts/build.sh EmbervaleTeleport
python3 tests/embervale-teleport/verify-package.py bin/Release/embervale-teleport-0.1.5.zip
```

The review build passed 205 managed assertions, including footprint support and clearance, occupied ray origins, delayed residency, interrupted sessions, permissions, gestures, replay handling, native flags and sustained-arrival outcomes. The package verifier checks ZIP integrity, its four entries, the manifest identity and credits. These tests use simulated inputs.
