# Ground validation investigation and 0.1.7 changelog

## What the available evidence establishes

The reported failure rate is approximately nine failures per ten attempts. The two retained gameplay logs inspected for this review contained one completed 0.1.6 landing in Relaxed mode with immediate and sustained confirmation. They do not identify a dominant failure or establish the historical denominator. No 0.1.7 gameplay measurement is available.

The 0.1.6 movement path used server voxel reads and short `Queries.RaycastVoxels` confirmations. Its separate chat preflight used a segmented ray search. Neither called the map action's FindGround helper. The `FindGround = true` option on the eventual native teleport requests a different, walkable-position search. Successful voxel validation can therefore still end in a raw-target result, timeout, drift or rollback. The optional command alone cannot diagnose movement reliability.

Kiln dev.32.12's map helper explicitly handles exact zero distance or origin equality by stepping down through occupied cells. A positive hit very close to the origin can still pass its crossing test. The raw voxel-ray API remains in the confirmation path. Retain the independent 0.1 m origin exclusion and segment/distance agreement. The helper exposes a nullable point; its new debug line distinguishes no crossing, invalid range, refusal, load failure, retry cap and deadline, with first/last refusal and elapsed time. That line has no request ID. The mod brackets each call with its ID; overlapping async searches can interleave. [Pinned ground search](https://github.com/frostdev-ops/kiln/blob/602437bfcb3433317e3bafeab347aeb8ac5bb027/managed/services/Kiln.Map/MapGround.cs) · [Pinned action and diagnostics](https://github.com/frostdev-ops/kiln/blob/602437bfcb3433317e3bafeab347aeb8ac5bb027/managed/services/Kiln.Map/MapActions.cs)

## Check classification

| Classification | Checks and decision |
|---|---|
| Essential | Captured map pixel/projection agreement (0.1 m), finite X/Z in 0–12,000, actual grid bounds, valid measured elevation in 0–1,500, current world/player, server admin, remaining time, one active request, replay and uncertain-movement protection. Check every touched column for known terrain support, building material and clearance. Validate short-ray X/Z within 0.1 m, distance within 0.02 m of vertical travel and elevation within 0.75 m of the measured surface. |
| Historical defect | Reject hits at or within 0.1 m of the ray origin. Reject nonfinite and geometrically impossible hits. No accepted destination comes solely from the map helper or a marker. |
| Optional conservative | Strict's full-height footprint, 2.5 m headroom, 0.5 m terrain variation and repeated matching voxel/material and elevations. These can reject safe uneven ground or transient material changes. Keep the policy selectable. |
| Redundant for Balanced | The second identity-matched confirmation adds no independent collision geometry after measured support, headroom and a consistent short ray. The previous Relaxed policy already omitted it. Balanced carries forward its 2 m headroom, small supported patch and two-cell variation. The prior Minimal mode's center-only shortcut is retired. |
| Post-move verification | Preserve native flags, matching entity, server transform within 1 m, five samples at 100–3,000 ms and rollback/drift detection. Native refusal is surfaced separately. Movement can already have occurred when observation fails. |

Voxel clearance cannot certify water, dynamic entities or arbitrary prop colliders. The official native search can adjust the target by about 10 m vertically; the mod still requires arrival within 1 m. [Native teleport contract](https://github.com/frostdev-ops/kiln/blob/602437bfcb3433317e3bafeab347aeb8ac5bb027/managed/services/Kiln.World/Teleport.cs)

## Incremental changes and search limits

- Capture the original map screen and native hover snapshot for both gestures. The host treats marker data as untrusted and tries at most one bounded marker candidate. Fallback returns to the original clicked X/Z. Free clicks perform no marker search.
- Use a one-way movement notice to close promptly after immediate movement verification. Hosted play posts directly to the client. Joined play uses an optional, requester-only Kiln channel. If the notice is unavailable, a successful final reply can consume the same close intent. Kiln handles button release, stale screen/session and refusal. A refused close cannot trigger movement.
- Try the ordinary short confirmation first. Only a clean miss after a valid voxel measurement can trigger one FindGroundAsync call per candidate, from 4 m above that measurement, capped at 350 ms. A matching result permits a fresh footprint read and an independent short ray from 3.5 m above ground. All ordinary validation still applies. Invalid hits, unknown terrain material and clearance failures do not relax validation.
- Limit each candidate to 96 read iterations and four directly issued rays. Recheck activity after yielding. Stream missing tiles and retry transient budget/service conditions on later ticks. Kiln owns the helper's internal rays, shared per-step budget, lower bound of −200 m and 50-retry cap; it exposes no per-call ray-count parameter. Reject helper results outside the original column or 0.75 m height window. No horizontal search or movement takes place during resolution.
- The optional marker gets at most 500 ms within the shared six-second terrain window. Reserve 3.5 seconds of the remaining map-action budget for movement and observation. A native teleport already submitted has no cancellation parameter.
- Log client method, captured position, optional native marker, validation mode, ray geometry and refusal, selected source, accepted point, native outcome and map close. `WaitingForTiles` identifies residency; `TerrainReadUnavailable` identifies a failed read after residency. A ray miss, invalid hit, occupied origin, disagreement, expired request and native refusal are distinct outcomes.

Use paired attempts at the same destinations in hosted and joined play to establish whether reliability has improved. Keep the mode, source and failure stage for each attempt. Detailed gameplay logs stay local.
