# Embervale Teleport v0.1.5

Admin-only travel to open, near-level terrain. Right-click the world map and choose **Teleport here**, or hold **Shift + left mouse** on the destination for one second. The hold retains the initial click. Releasing early, losing focus or closing the map cancels it. The client and host need this candidate for travel. The versioned movement action prevents older diagnostic clients from unexpectedly moving a player.

Built for Kiln dev.32.10, Mod API 0.2.38 and Enshrouded client build 27063612. Offline and hosted gameplay qualification is pending. Remote multiplayer is unqualified. The existing admin chat command `/embervale-preflight` remains a read-only diagnostic of the older ray search.

## Landing and authority

The client captures the click pixel, checks it against the captured map view and sends the selected X/Z. The server identifies the sender, checks admin rights, serializes requests for that player and rejects replays. Both map gestures use the same movement handler.

The host requests the footprint's streaming tiles and requires a complete merged voxel read. It scans the cells touched by X/Z ±0.4 m from Y=1500 down to the build grid's origin or world Y=0, whichever is higher. Each column needs terrain support, 2.5 m of clear cells above it and at most 0.5 m of height variation across the footprint. Building materials in the approach reject the destination, including zero-fill building cells. The scan uses the terrain material and fill byte, including partial fills. Kiln's build debug surface command uses the same height calculation.

A short downward voxel ray must hit near the measured surface at a positive distance consistent with its origin. The host repeats the tile read and ray on a later tick. Unknown data, disagreement, changed permissions and exhausted budgets fail closed. The six-second terrain ceiling also reserves 3.5 seconds of the map action's remaining budget. These checks address voxel geometry. Full prop colliders and water are outside the voxel query contract.

The server calls Kiln's native teleport with walkable-ground search and a replication checkpoint. It checks the returned entity, flags, position and live server transform, then samples the server transform at 100, 500, 1000, 2000 and 3000 ms. Each accepted sample must be within 1 m of the verified destination. A missed sample, observed rollback, unexplained drift or a raw-target result prevents a success reply. A move can have happened even if verification fails. The check never locks the character or repeatedly moves it back. The client independently logs its published transform for comparison. A native move already submitted has no cancellation parameter and can outlast the client's request.

## Failure analysis

Report (5) records two hosted requests from near (8020.5, 764.5, 1558.0). The menu requested (7905.2, 1591.6), about 120 m horizontally. The hold requested (7898.2, 1587.8), about 126 m. The hold's captured coordinates reached the server and client samples stayed at the start. The v0.1.4 menu dispatched the diagnostic action and the hold dispatched movement. Both returned an empty terrain result before movement.

The mod used the default start Y=1500 and an explicit 4000 ms timeout. Kiln #177 scans toward Y=−200 in up to 256 m segments with overlap. Clear segments advance, occupied origins descend one grid cell at a time, and only a downward crossing is accepted. Both endpoints must be inside the realm's ray grid. A missing segment suspends the search. Budget refusals resume on later steps. Other unresolved reasons can trigger one build-column load and restart. Tile readiness and ray-cache residency are separate. A fixed out-of-grid endpoint can stay out of grid after a load.

The async helper also limits the retry loop to 50 iterations. At the observed roughly 60 steps/s that is about 0.8 s. The 810 and 816 ms returns are consistent with this cap. Null also covers an exhausted clear or occupied column, an unsuccessful load, an unavailable service and certain exceptions. The archive has no per-ray reason or live vertical grid bounds. The exact exit branch and first rejected segment cannot be reconstructed. The caller's “in time” message overinterpreted null. A longer timeout alone would retain the retry cap. This is an unsuitable landing API usage pattern with a documented helper limitation. The report does not establish a new engine or scheduler defect.

In report (3), v0.1.3 reported two native moves and matching immediate server transforms at Y=735.5. It used a checkpoint, disabled the native ground adjustment and reported success immediately. In report (4), four other columns returned Y=735, but independent rays from Y=737 hit their own origins at distance zero in solid voxel 0xFF1C. This corroborates the occupied-origin false positive in the older resolver. Placement inside terrain is a plausible cause of the observed return. Report (3) lacks later authoritative positions or an engine correction reason, so collision recovery and replication correction cannot be distinguished retrospectively.

Worst Map's anomalous (0, 10240) was the sampled game cursor. Kiln map actions use the input event's client pixel (with a client-area pointer fallback) and captured world-map rectangle. X grows rightward and Z grows upward. Both are in metres, with Y reserved for height. For rectangle (left, top, width, height), X=(px−left)/width × worldWidth and Z=(1−(py−top)/height) × worldDepth. The previous archive lacks the selection rectangles, click pixels and screenshots needed to verify the intended landmarks. Worst Map's approximate (1127,719) came from a different run. The candidate logs each selection's pixel, rectangle, world dimensions and transmitted point.

Greeneye's original takes the actual pointer and map pan/zoom at press time or uses a hovered pin's coordinates. On the authoritative world it queries the realm's terrain resource, uses the grid bounds for long rays, waits for missing cells and confirms the surface. It handles suspect origin hits, scene bounds, pits and pin floors separately. The host drives the native travel action and supplies its destination to the engine's Teleport component before application. It matches the actor/world and checks the resulting native transform. Some modes add host/client acknowledgements and protected recovery. This candidate uses Kiln's server-owned component and checkpoint path. It adds no hooks, patches or third-party runtime dependency. The verified SDK already exposes separate tile reads, voxel rays and native movement. [Original source](https://github.com/Greeneye0/embervale-teleport-enshrouded/tree/28625abc7504d800b28bcaa5e229544ca0e0dc60/src) · [Kiln map service](https://github.com/frostdev-ops/kiln/tree/v0.2.0-dev.32.10/managed/services/Kiln.Map) · [Kiln native movement](https://github.com/frostdev-ops/kiln/blob/v0.2.0-dev.32.10/native/services/world/teleport.cpp)

## Focused gameplay qualification

Use a disposable offline world, then repeat in a self-hosted world using Kiln and this ZIP without Greeneye or ShroudForge mods. Record the build, mode, selection screenshot and request ID for each test.

1. Stand on a known landmark. Use the context menu on visible open ground near the previous failures. Compare the clicked pixel, map projection, server target and visible arrival. Keep still for three seconds. Compare the five server samples with the client trace, then observe for a further ten seconds.
2. Repeat with Shift+LMB while moving the pointer after the initial press. Repeat after panning and zooming. Confirm the held target stays at the initial selection. Release early and repeat with Escape to verify cancellation.
3. Travel to a distant open-ground landmark outside current residency. Require complete footprint reads, two matching rays and sustained arrival. Try a steep edge and a built roof. Check that a refused preflight produces no native move. Record prop-adjacent and shoreline cases separately.
4. After confirmation, walk, sprint and jump. Check for normal collision, ordinary movement and delayed rollback. Movement during the three-second observation can produce a conservative drift result.
5. Exercise a non-admin request in a hosted session, overlapping gestures and a world exit during lookup. Check that each denied, stale or duplicate request produces no additional move. Compare host and joined-client positions before considering remote qualification.

## Build and regressions

In the kiln-build Distrobox, run the following from the repository root.

```bash
dotnet run --project tests/embervale-teleport -c Release
KILN_RELEASE_TAG=v0.2.0-dev.32.10 bash scripts/build-compat.sh EmbervaleTeleport
python3 tests/embervale-teleport/verify-package.py bin/Release/embervale-teleport-0.1.5.zip
```

The review build passed 205 managed assertions, including footprint support and clearance, occupied ray origins, delayed residency, interrupted sessions, permissions, gestures, replay handling, native flags and sustained-arrival outcomes. The package verifier checks ZIP integrity, its four entries, the manifest identity and credits. These tests use simulated inputs. Gameplay results are pending.
