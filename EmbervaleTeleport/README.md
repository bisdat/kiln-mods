# Embervale Teleport 0.1.11

Requires Kiln 0.2.0-dev.33.1 or newer (API 0.2.59). With the game stopped, import `embervale-teleport-0.1.11.zip` and select 0.1.11 on the host and participating clients. Keep 0.1.10 for rollback.

**Mouse:** Right-click for the game's normal marker, waypoint and ping actions. To teleport, point at the destination and hold **Shift + left mouse** for one second. Release early or press Escape to cancel.

**Controller:** RS is active only on the foreground world map, including the map tab. In gameplay, RS passes through to skills such as Airborne Architect. Leaving the map during the countdown cancels it. Pan the map until the small aiming square sits over your destination. Press the right stick **in** (RS), hold for one second, then release. Release early or press **B** during the countdown to cancel. You can aim the square at a visible marker or empty ground. Kiln exposes mouse hover identity only, so controller aim selects ground coordinates. The square appears during controller navigation. Progress appears during the hold. To change RS, open **Kiln → Keys → Embervale Teleport → Hold to teleport on the map**, select the controller column and press your new button or chord. Release the buttons and return to the map. The new binding works immediately. The Controller column remains active even with a keyboard key on the same row. Choose **Unbound** in the Controller column to disable controller teleport. Stay still for three seconds after moving.

## Multiplayer compatibility

Version 0.1.9 clients require a protected-teleport host for protected travel. Older hosts refuse the new action. The 0.1.9 host still accepts the 0.1.7 and legacy requests with the same server checks. Use matching versions for final outcome notifications after the map transport's ten-second deadline. The mod remains optional for players who do not use the gesture.

## Configuration

Kiln manages the following entries in the active profile. Restart the mod for entries marked restart. Other changes apply to subsequent requests when Kiln reloads the config. The host snapshots its validation policy per request.

| File | JSON key | Default | Effect |
|---|---|---|---|
| embervale-teleport-client.json | `closeMapOnTeleport` | true | Close the captured screen after the host verifies client-confirmed protected arrival at the validated destination. Kiln waits up to five seconds for button release. A refusal is logged and consumes the close attempt. |
| embervale-teleport-client.json | `preferNativeMarkerHeight` | true | Try the game marker in the initiating click snapshot. A missing height, unsuitable landing or marker outside the projection tolerance (maximum 24 m) falls back to the clicked X/Z. Kiln-added markers remain outside the ground action. |
| embervale-teleport-client.json | `allowUnclippedMapTargets` | true | Accept clicks inside the map projection and client window when the visible clip is unavailable. Requires mod restart. |
| embervale-teleport-server.json | `landingValidation` | Balanced | Choose Balanced or Strict below. Existing Relaxed and Minimal configuration values both load as Balanced. |
| keybinds.json (client) | `embervale-teleport.controller` | Pad:RS | Change this in **Kiln → Keys**. Choose a controller button, a shoulder/trigger chord, or Unbound. B as the final button is reserved for cancellation. Keyboard selections on this row have no teleport action. Kiln saves the choice across restarts. Requires an XInput controller, including Steam Input in XInput mode. |
| embervale-teleport-client.json | `mouseModifier` | Shift | Live. Choose Shift, Ctrl or Alt in the mod settings. Hold the chosen modifier with left mouse. |
| embervale-teleport-client.json | `rebindNativeMenu` | false | Live. True puts **Teleport here** on plain right-click and moves the game's menu to **Shift + right-click**. Plain right-drag then belongs to the popup. Left-drag pans. Other mods can override the native binding. |
| embervale-teleport-server.json | `nearbyLandingRadius` | 5 | Integer metres, clamped to 0–5 by the host. Zero disables nearby landing. |

| Host check | Balanced | Strict |
|---|---|---|
| Terrain footprint | Center column from sky in bands of 256 cells, then patch of ±½ cell. For hints within 2 m, measure the local patch directly. More distant markers also require the sky-down scan. | Entire column from sky over X/Z ±0.4 m, including marker candidates. |
| Minimum overhead clearance across footprint | 2 m | 2.5 m |
| Maximum height variation | Two cells (1 m at 0.5 m/cell) | 0.5 m |
| Ray confirmation | One geometrically valid crossing agreeing with terrain within 0.75 m | Two on separate ticks. Both column and ray elevations must repeat within 0.25 m, with identical material and voxel. |

A marker is a height hint. The host checks its footprint, requires measured terrain within 0.75 m of the recorded height and independently checks the ground ray. Both policies reject invalid coordinates, origin hits, missing support, unknown or building material, stale requests and unauthorized players. Both pass the validated landing to Kiln's protected trip with the default ground search, checkpoint, two-second settle, 30-second landing timeout and return-to-start recovery. The host still requires Kiln to report a client-confirmed landing for the same player and a requested target within 1 m of the verified destination.

After the move, an obstacle can displace the player. The reported and live positions must each be within 4 m in 3D and 2 m vertically of the verified destination, and within 2 m of each other. These checks affect the success message and map closing only. They do not expand the terrain search or change how Kiln moves the player. Refusal, recovery and timeout keep the map open.

## Gameplay acceptance and rollback

1. Right-click the map and choose **Create Marker**. Try **Send Ping**, **Set Waypoint**, selecting a marker and right-dragging to pan. Repeat marker creation using only the controller and the game's normal map prompts.
2. Hold Shift + left mouse on empty terrain for one second. Repeat across the map. Expect one move and the original map to close after arrival. Release early on another attempt. Expect to stay in place with the map open.
3. For the optional **Teleport here** menu, enable `rebindNativeMenu` and try plain right-click. Confirm Shift + right-click still offers the native actions. Restore the default to use normal right-click again.
4. With Airborne Architect equipped, use RS in gameplay before opening the map and immediately after closing it. Verify the skill works each time. Try both the dedicated map and the menu’s map tab. Switch to inventory halfway through a hold and verify it cancels. Using only the controller, pan the teleport square over visible open terrain. Hold RS until the countdown finishes, then release. Repeat with early release and with B halfway through. The cancelled attempts should leave you in place on the same map. Verify panning, zooming, marker selection, waypoints, ping, normal map closing and gameplay buttons.
5. At two zoom levels, point at the edge of a native marker on open terrain and use the mouse hold. Try a building-associated marker near its edge, then the middle of a broad roof. A valid exact landing takes priority. An obstructed click may put you on checked terrain up to 5 m away with a nearby-landing message. If the search fails, expect a refusal and an open map. Direct constructed landings are unsupported. With the controller, visually place the square at the pin and repeat.
6. Repeat flat, uneven and obstructed destinations in Balanced and Strict. Set the host radius to zero and repeat the obstruction. Turn off `closeMapOnTeleport` on the client and confirm successful travel leaves the map open. Restore your settings.
7. With closing enabled, close and reopen the map during a submitted request. The replacement map must stay open. Try holding the controller activation through arrival, then release within five seconds. A longer hold leaves the map open. Check for a single move, normal controls and sustained arrival.
8. Switch from mouse to controller and back. Check that only controller navigation shows the idle square and that progress disappears after cancel or submission. In Keys, use Listening to select LT, RT, LS and a shoulder chord in turn. Release it, return to the map and check the old button, the new chord, early release and B. Change the mouse modifier and the optional native menu in mod settings during the same session. Confirm your controller choice still works after leaving Settings and restarting the game. Select Unbound, restart again and check that neither RS nor the last chord starts a countdown. Restore your preferred binding in Keys.
9. Assign a keyboard key alongside RS on the controller row. Confirm RS still works and that the keyboard key alone cannot start a controller hold. Repeat near a tree where collision nudges the player sideways and check for one confirmed arrival and normal map closing.
10. In joined play, repeat as admin and non-admin, and check 0.1.11 on both sides. A denial leaves the player and map in place. No developer commands are needed.

On each OS, include a long trip into unloaded terrain and try a second gesture while protection is active. Record the destination, whether ground and collision were ready, and whether walking, falling and gliding return to normal. Capture the client and host logs with the request ID, outcome and client confirmation. If recovery or timeout occurs, record the final position and verify the map stays open. Windows 11 and joined-client gameplay remain unverified. To roll back, select 0.1.10 on both sides with the game stopped.

## Build and verification

From the repository root in kiln-build:

```bash
dotnet run --project tests/embervale-teleport -c Release
bash scripts/build.sh EmbervaleTeleport
python3 tests/embervale-teleport/verify-package.py bin/Release/embervale-teleport-0.1.11.zip
bash .kiln-upstream/native/core/tests/test-ui-map.sh
```

See the [investigation and incremental changelog](INVESTIGATION-0.1.7.md).
