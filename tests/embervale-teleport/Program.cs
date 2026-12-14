using System.Numerics;
using EmbervaleTeleport;
using Kiln;

var passed = 0;

void Equal<T>(T expected, T actual, string name)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new InvalidOperationException($"{name}: expected {expected}, got {actual}");
    passed++;
}

var hold = new HoldCountdown<string>();
var pixel = new Vector2(400, 300);
var otherPixel = new Vector2(450, 300);
Equal<HoldCountdown<string>.Press?>(null, hold.RecordPress(0, 0, pixel), "press requires a client world");
Equal(false, hold.Capture("click first", 1, 100, pixel, null), "Map.Clicked without preceding KeyInput");
var press = hold.RecordPress(1, 100, pixel)!;
Equal<int?>(null, hold.Progress(1, 110), "KeyInput alone does not start countdown");
Equal(false, hold.Capture("early click", 1, 110, pixel, null), "unarmed press cannot consume Map.Clicked");
hold.Arm(press);
Equal(false, hold.Capture("wrong pixel", 1, 120, otherPixel, null), "click must be from this press");
Equal(false, hold.Capture("old world", 2, 120, pixel, null), "click must be in the press world");
Equal(true, hold.Capture("initial", 1, 130, pixel, null), "delayed Map.Clicked supplies initial target");
Equal(false, hold.Capture("duplicate click", 1, 140, pixel, null), "duplicate cannot replace the target");
hold.ObserveInput(true, true, 350);
hold.ObserveInput(true, true, 600);
Equal<int?>(50, hold.Progress(1, 600), "halfway HUD counts from physical press");
hold.ObserveInput(true, true, 850);
hold.ObserveInput(true, true, 1099);
Equal<string?>(null, hold.Take(1, 1099), "999 ms is too early");
Equal<string?>(null, hold.Take(1, 1100), "completion requires held input at the one-second mark");
hold.ObserveInput(true, true, 1100);
Equal("initial", hold.Take(1, 1100), "one second submits original Map.Clicked target");
Equal<string?>(null, hold.Take(1, 1101), "one dispatch per hold");

void ArmPress(long now) => hold.Arm(hold.RecordPress(1, now, pixel)!);
void StartHold(long now)
{
    ArmPress(now);
    Equal(true, hold.Capture("target", 1, now + 1, pixel, null), "confirm hold target");
    hold.ObserveInput(true, true, now + 2);
}

ArmPress(2000);
Equal(false, hold.Capture("late", 1, 2251, pixel, null), "late Map.Clicked cannot attach to stale press");
Equal(true, hold.CancelIfInvalid(1, 2251, true), "press on unrelated UI with no Map.Clicked expires");
Equal<int?>(null, hold.Progress(1, 2251), "unrelated UI press never shows a countdown");

foreach (var (onGround, hasHeight, x, z, hasClip, inside, name) in new[]
{
    (true, false, 30d, 80d, false, false, "outside the unclipped world projection"),
    (true, false, 30d, 80d, true, false, "outside actual map clip"),
    (false, false, 30d, 80d, true, true, "Kiln marker"),
    (true, true, 30d, 80d, true, true, "client height"),
    (true, false, double.NaN, 80d, true, true, "nonfinite coordinate"),
    (true, false, 30d, 12001d, true, true, "outside world bounds"),
})
{
    ArmPress(3000);
    var rejection = MapTarget.Rejection(onGround, hasHeight, x, z, hasClip, inside, true, true, false);
    Equal(true, rejection is not null, name);
    Equal(false, hold.Capture("rejected", 1, 3001, pixel, rejection), $"{name} cannot start a hold");
    Equal(false, hold.Tracking, $"{name} consumes rejected candidate");
}
Equal<string?>(null, MapTarget.Rejection(true, false, 30, 80, true, true, true, false, false), "valid clipped surface target");
var fallback = MapTarget.Rejection(true, false, 30, 80, false, true, true, true, false);
Equal<string?>(null, fallback, "valid unclipped surface with fallback enabled");
ArmPress(3100);
Equal(true, hold.Capture("unclipped", 1, 3110, pixel, fallback), "unclipped map click starts countdown");
for (var sample = 3200; sample <= 4100; sample += 100)
    hold.ObserveInput(true, true, sample);
Equal("unclipped", hold.Take(1, 4100), "unclipped target survives the one-second hold");
Equal<string?>(null, hold.Take(1, 4101), "unclipped hold dispatches once");
Equal(true, MapTarget.Rejection(true, false, 30, 80, false, true, true, false, false) is not null, "disabled fallback requires clip");
Equal(true, MapTarget.Rejection(true, false, 30, 80, false, true, false, true, false) is not null, "outside client window");
Equal(true, MapTarget.Rejection(true, false, 30, 80, false, true, true, true, true) is not null, "open popup blocks fallback");
Equal(true, MapTarget.Rejection(true, false, 30, 80, true, true, true, true, true) is not null, "open popup blocks clipped targets");

foreach (var (left, shift, name) in new[]
{
    (false, true, "left released"),
    (true, false, "Shift released"),
    (false, false, "focus lost"),
})
{
    StartHold(4000);
    Equal(true, hold.ObserveInput(left, shift, 4100), $"{name} cancels");
    Equal<string?>(null, hold.Take(1, 5100), $"{name} prevents dispatch");
}

foreach (var reason in new[] { "Escape", "right-click", "unloaded" })
{
    StartHold(6000);
    hold.Cancel();
    Equal<string?>(null, hold.Take(1, 7100), reason);
    Equal<int?>(null, hold.Progress(1, 7100), $"{reason} clears the countdown");
}

StartHold(8000);
Equal(true, hold.CancelIfInvalid(1, 8100, false), "map closure cancels");
StartHold(8500);
Equal(true, hold.CancelIfInvalid(1, 8600, false), "popup opening invalidates the active map gesture");
StartHold(9000);
Equal(true, hold.CancelIfInvalid(2, 9100, true), "new world discards old target");
StartHold(10000);
Equal(true, hold.CancelIfInvalid(1, 10253, true), "missing fresh input cancels");
StartHold(10500);
Equal(true, hold.ObserveInput(true, true, 10753), "a resumed render sample cannot revive stale input");
ArmPress(11000);
hold.Cancel();
Equal(false, hold.Capture("queued after release", 1, 11100, pixel, null), "cancellation discards queued Map.Clicked");
press = hold.RecordPress(1, 12000, pixel)!;
var nextPress = hold.RecordPress(1, 12020, pixel)!;
hold.Arm(press);
Equal(false, hold.Capture("first click after second down", 1, 12030, pixel, null), "old posted press cannot arm replacement");
hold.Arm(nextPress);
Equal(true, hold.Capture("second click", 1, 12040, pixel, null), "current queued press can still be confirmed");
for (var sample = 12220; sample <= 13020; sample += 200)
    hold.ObserveInput(true, true, sample);
Equal(false, hold.CancelIfInvalid(1, 13020, true), "already captured target requires only an open map, even if later frames lack a clip");
Equal("second click", hold.Take(1, 13020), "dispatch uses the original world target without a fresh clip");

var first = Guid.NewGuid();
var second = Guid.NewGuid();
var third = Guid.NewGuid();
var ledger = new RequestLedger<string>();
Equal(Admission.Accepted, ledger.Admit(1, "admin", first), "first request");
Equal(Admission.Duplicate, ledger.Admit(1, "admin", first), "duplicate while running");
Equal(Admission.Busy, ledger.Admit(1, "admin", second), "same player cannot overlap");
Equal(Admission.Accepted, ledger.Admit(1, "other-admin", first), "identity scopes request ID");
ledger.Finish(1, "admin");
Equal(Admission.Duplicate, ledger.Admit(1, "admin", first), "replay after completion");
Equal(Admission.Duplicate, ledger.Admit(1, "admin", second), "busy request cannot be replayed later");
Equal(Admission.Accepted, ledger.Admit(1, "admin", third), "next distinct request");
Equal(Admission.Accepted, ledger.Admit(2, "admin", first), "new world ledger");
Equal(Admission.Closed, ledger.Admit(1, "admin", first), "stale world cannot roll back the ledger");
ledger.Finish(1, "admin");
Equal(Admission.Busy, ledger.Admit(2, "admin", second), "stale completion cannot release current request");
ledger.Close();
Equal(Admission.Closed, ledger.Admit(2, "admin", second), "unload rejects new work");
Equal(Admission.Closed, ledger.Admit(3, "admin", second), "unload remains closed across worlds");

var movementLedger = new RequestLedger<string>();
Equal(Admission.Accepted, movementLedger.Admit(1, "admin", first, movement: true), "one native request admitted");
Equal(Admission.Busy, movementLedger.Admit(1, "admin", second, movement: true), "transport expiry cannot unlock pending native movement");
movementLedger.Finish(1, "admin", movementUncertain: true);
Equal(Admission.Duplicate, movementLedger.Admit(1, "admin", first, movement: true), "timed-out nonce cannot replay");
Equal(Admission.Uncertain, movementLedger.Admit(1, "admin", third, movement: true), "new nonce cannot repeat uncertain movement");
Equal(Admission.Accepted, movementLedger.Admit(1, "admin", Guid.NewGuid()), "terrain diagnostic allowed after native timeout");
movementLedger.Finish(1, "admin");
Equal(Admission.Accepted, movementLedger.Admit(2, "admin", first, movement: true), "new world clears old native uncertainty");
movementLedger.Finish(1, "admin", movementUncertain: true);
movementLedger.Finish(2, "admin");
Equal(Admission.Accepted, movementLedger.Admit(2, "admin", second, movement: true), "old callback cannot lock new world");

foreach (var (x, z) in new[] { (double.NaN, 1d), (1d, double.PositiveInfinity), (-1d, 1d), (1d, 12001d) })
    Equal(false, Preflight.InMap(x, z), $"reject invalid coordinates ({x}, {z})");
Equal(true, Preflight.InMap(0, 12000), "finite inclusive map bounds");

bool current = true, admin = true, available = true;
var timeLeft = TimeSpan.FromSeconds(9);
var probes = 0;
TimeSpan actualBudget = default;
TerrainPoint? hit = new(123, 42, 456);
Func<TimeSpan, Task<TerrainPoint?>> probe = budget =>
{
    probes++;
    actualBudget = budget;
    return Task.FromResult(hit);
};
Task<TerrainCheck> Resolve() =>
    Preflight.Resolve(123, 456, () => current, () => admin, () => available, () => timeLeft, probe);

admin = false;
Equal(new TerrainCheck(PreflightResult.Refused), await Resolve(), "non-admin denied");
available = false;
admin = true;
Equal(new TerrainCheck(PreflightResult.Unavailable), await Resolve(), "missing capabilities refuse");
available = true;
timeLeft = TimeSpan.Zero;
Equal(new TerrainCheck(PreflightResult.TerrainTimeout), await Resolve(), "expired action refuses before probing");
Equal(0, probes, "no terrain reads after initial refusal");

timeLeft = TimeSpan.FromSeconds(9);
Equal(new TerrainCheck(PreflightResult.SurfaceValidated, hit), await Resolve(), "only verified server ground becomes an arrival candidate");
Equal(TimeSpan.FromSeconds(4), actualBudget, "terrain budget cap");
hit = null;
timeLeft = TimeSpan.FromSeconds(2);
Equal(new TerrainCheck(PreflightResult.NoSurface), await Resolve(), "unavailable terrain has no fallback");
Equal(TimeSpan.FromSeconds(1), actualBudget, "uses only part of remaining action time");
hit = new(124, 42, 456);
Equal(new TerrainCheck(PreflightResult.InvalidSurface), await Resolve(), "mismatched column refuses");
hit = new(123, double.NaN, 456);
Equal(new TerrainCheck(PreflightResult.InvalidSurface), await Resolve(), "nonfinite altitude refuses");
hit = new(123, 1501, 456);
Equal(new TerrainCheck(PreflightResult.InvalidSurface), await Resolve(), "out-of-range altitude refuses");

async Task CheckAfterAwait(Action transition, PreflightResult expected, string name)
{
    var pending = new TaskCompletionSource<TerrainPoint?>(TaskCreationOptions.RunContinuationsAsynchronously);
    probe = _ => pending.Task;
    var result = Resolve();
    Equal(false, result.IsCompleted, $"{name} starts asynchronously");
    transition();
    pending.SetResult(new TerrainPoint(123, 42, 456));
    Equal(new TerrainCheck(expected), await result, name);
    current = admin = available = true;
    timeLeft = TimeSpan.FromSeconds(9);
}

await CheckAfterAwait(() => timeLeft = TimeSpan.Zero, PreflightResult.TerrainTimeout, "late ground after deadline");
await CheckAfterAwait(() => current = false, PreflightResult.Stale, "world or player changed during load");
await CheckAfterAwait(() => current = false, PreflightResult.Stale, "unload during terrain load");
await CheckAfterAwait(() => admin = false, PreflightResult.Refused, "permissions revoked during load");
await CheckAfterAwait(() => available = false, PreflightResult.Unavailable, "capability lost during load");

var ground = new TerrainPoint(123, 42, 456);
var destination = TeleportMovement.Destination(ground);
Equal(new TerrainPoint(123, 42.5, 456), destination, "arrival offset preserves the verified column");
var playerId = new EntityId(17);
var requested = new WorldPosition(destination.X, destination.Y, destination.Z);
var arrived = new ProtectedTeleportResult(ProtectedTeleportOutcome.Landed, playerId, requested, requested, "", TimeSpan.FromSeconds(3), true);
MapActionResult Verify(ProtectedTeleportResult trip) => TeleportMovement.Result(trip, playerId, destination, ground);
Equal(true, Verify(arrived).Ok, "protected landing at the validated target");
foreach (var (outcome, wording) in new[] {
    (ProtectedTeleportOutcome.Refused, "refused"), (ProtectedTeleportOutcome.TimedOut, "timed out"),
    (ProtectedTeleportOutcome.Recovered, "Recovered to the starting area"), (ProtectedTeleportOutcome.Interrupted, "Interrupted") })
{
    var result = Verify(arrived with { Outcome = outcome, Reason = "fixture reason" });
    Equal(false, result.Ok, $"{outcome} leaves map open");
    Equal(true, result.Reason!.Contains(wording) && result.Reason.Contains("fixture reason"), $"{outcome} explains the result");
}
Equal(false, Verify(arrived with { Player = default }).Ok, "wrong player");
Equal(false, Verify(arrived with { ClientConfirmed = false }).Ok, "no client ground confirmation");
Equal(false, Verify(arrived with { Target = default }).Ok, "different requested landing");
Equal(false, Verify(arrived with { Position = default }).Ok, "different final landing");
Equal(false, TeleportMovement.Result(arrived, playerId, destination, null).Ok, "missing live transform");
Equal(false, TeleportMovement.Result(arrived, playerId, destination, ground with { X = double.NaN }).Ok, "invalid live transform");

// Observed targets and final positions. Use a simulated matching server read.
foreach (var (target, final) in new[] {
    (new WorldPosition(3379.2, 886.2, 3621.4), new WorldPosition(3381.0, 884.6, 3623.6)),
    (new WorldPosition(4978.0, 770.7, 5713.3), new WorldPosition(4975.9, 771.4, 5713.4)) })
{
    var move = arrived with { Target = target, Position = final };
    Equal(true, TeleportMovement.Result(move, playerId, new(target.X,target.Y,target.Z),
        new TerrainPoint(final.X,final.Y,final.Z)).Ok, "client-confirmed obstacle adjustment");
}
bool Adjusted(double x, double y, double liveX, double liveY) =>
    TeleportMovement.Result(arrived with { Position = new(requested.X+x, requested.Y+y, requested.Z) },
        playerId, destination, destination with { X=destination.X+liveX, Y=destination.Y+liveY }).Ok;
Equal(true, Adjusted(4,0,4,0), "four metre boundary");
Equal(true, Adjusted(0,-2,0,-2), "two metre vertical boundary");
Equal(false, Adjusted(4.01,0,4,0), "final beyond radius");
Equal(false, Adjusted(4,0,4.01,0), "live beyond radius");
Equal(false, Adjusted(4,1,4,1), "combined 3D distance");
Equal(false, Adjusted(0,2.01,0,2.01), "different elevation");
Equal(false, Adjusted(2,0,-2,0), "live and final disagree");
Equal(false, Adjusted(double.NaN,0,0,0), "invalid reported position");
Equal(false, Verify(arrived with { Target = new(requested.X+1.01, requested.Y, requested.Z) }).Ok,
    "requested target still limited to one metre");

var candidate = new TerrainPoint(7937.35, 735, 1497.08);
Equal(true, Preflight.ConfirmsSurface(candidate, candidate, 2), "repeated elevation allowed when a separate ray confirms it");
Equal(false, Preflight.ConfirmsSurface(candidate, candidate with { Y = 737 }, 0), "reject a hit at the second ray's origin");
Equal(false, Preflight.ConfirmsSurface(candidate, candidate, 0), "reject zero-distance evidence even at the candidate");
Equal(false, Preflight.ConfirmsSurface(candidate, candidate with { Y = 734 }, 3), "reject a different nearby surface");
Equal(false, Preflight.ConfirmsSurface(candidate, candidate, double.NaN), "reject invalid ray distance");
Equal(false, Preflight.ConfirmsSurface(candidate, candidate with { Z = candidate.Z + 0.2 }, 2), "reject hit in a different column");

TerrainRayReply Miss() => new(true, null);
TerrainRayReply Refusal(string reason) => new(false, reason);
TerrainRayReply Hit(TerrainRay ray, double y, uint material = 2408435457, ushort voxel = 65308) =>
    new(true, null, new TerrainHit(ray.From with { Y = y }, Math.Abs(ray.From.Y - y), material, voxel));

async Task<(TerrainSearchResult Result, List<TerrainRayReading> Readings, List<TerrainRay> Loads)> Search(
    Func<TerrainRay, TerrainRayReply> rays, Func<TerrainRay, bool?>? load = null, int budget = 4000,
    long? changeSessionAt = null, double anchor = 765)
{
    var now = 0L;
    var readings = new List<TerrainRayReading>();
    var loads = new List<TerrainRay>();
    var search = new TerrainSearch(7756.7, 1680.4, anchor, 256, TimeSpan.FromMilliseconds(budget),
        () => now, () => changeSessionAt is null || now < changeSessionAt,
        () => { now += 16; return Task.CompletedTask; }, rays,
        ray => { loads.Add(ray); return load is null ? true : load(ray); }, readings.Add);
    return (await search.Run(), readings, loads);
}

var aboveTerrain = await Search(ray => ray.From.Y >= 810 && ray.To.Y <= 810 ? Hit(ray, 810) : Miss());
Equal(TerrainSearchStatus.Confirmed, aboveTerrain.Result.Status, "highest surface confirmed through clear upper bands");
Equal<double?>(810, aboveTerrain.Result.Surface?.Y, "confirmed terrain elevation");
Equal(2, aboveTerrain.Readings.Count(reading => reading.State == TerrainRayState.Surface), "positive-distance surface recorded twice");
Equal(TerrainRayPurpose.Confirmation, aboveTerrain.Readings[^1].Purpose, "confirmation ray is labelled distinctly");
Equal(true, aboveTerrain.Readings.All(reading => reading.Ray.Realm == 0), "each reading keeps its realm");
Equal<uint?>(2408435457, aboveTerrain.Readings[^1].Reply.Hit?.Material, "material retained");
Equal<ushort?>(65308, aboveTerrain.Readings[^1].Reply.Hit?.Voxel, "raw voxel retained");
Equal(0, aboveTerrain.Loads.Count, "loaded terrain needs no explicit load");

var clearColumn = await Search(_ => Miss());
Equal(TerrainSearchStatus.ClearColumn, clearColumn.Result.Status, "loaded clear column");
Equal(-200d, clearColumn.Readings[^1].Ray.To.Y, "bottom ray clipped to declared bounds");

var occupied = await Search(ray => Hit(ray, ray.From.Y));
Equal(TerrainSearchStatus.OccupiedOrigin, occupied.Result.Status, "fully occupied starting point cannot certify surface");
Equal<double?>(0, occupied.Readings[^1].Reply.Hit?.Distance, "zero distance retained in trace");
Equal<TerrainPoint?>(null, occupied.Result.Surface, "occupied origin yields no destination");
var nearOrigin = await Search(ray => Hit(ray, ray.From.Y - 0.05));
Equal(TerrainSearchStatus.OccupiedOrigin, nearOrigin.Result.Status, "near-origin hit is rejected");

var seam = await Search(ray => ray.From.Y == 1244 ? Hit(ray, 1244) :
    ray.From.Y == 1246 ? Hit(ray, 1243.75) : Miss());
Equal(TerrainSearchStatus.Confirmed, seam.Result.Status, "seam hit can be re-read from the previously cleared band");
Equal<double?>(1243.75, seam.Result.Surface?.Y, "seam retry uses a positive-distance hit");

var tileReady = false;
var streamed = await Search(ray => ray.From.Y == 1500 && ray.To.Y == 1244 && !tileReady ? Refusal("NotLoaded") :
    ray.From.Y >= 1400 && ray.To.Y <= 1400 ? Hit(ray, 1400) : Miss(), _ => tileReady = true);
Equal(TerrainSearchStatus.Confirmed, streamed.Result.Status, "load and retry can recover the upper band");
Equal(1, streamed.Loads.Count, "one explicit load request for missing upper band");
Equal(streamed.Readings[1].Ray, streamed.Loads[0], "load covers the unresolved ray column");
Equal(streamed.Readings[1].Ray, streamed.Readings[2].Ray, "the same unresolved band is recast");
Equal<string?>("NotLoaded", streamed.Readings[1].Reply.Reason, "refusal reason retained");

var missingUpper = await Search(ray => ray.From.Y == 1500 && ray.To.Y == 1244 ? Refusal("NotLoaded") :
    ray.From.Y >= 810 && ray.To.Y <= 810 ? Hit(ray, 810) : Miss(), _ => false, budget: 80);
Equal(TerrainSearchStatus.Deadline, missingUpper.Result.Status, "unloaded upper band times out");
Equal(2, missingUpper.Readings.Count, "no lower-band probe while an upper band is unresolved");
Equal<TerrainPoint?>(null, missingUpper.Result.Surface, "lower terrain cannot become a result through missing upper data");

TerrainRayReply GridRay(TerrainRay ray) =>
    Math.Max(ray.From.Y, ray.To.Y) >= 1024 || Math.Min(ray.From.Y, ray.To.Y) < 512
        ? Refusal("OutOfGrid") : Miss();
var grid = await Search(GridRay);
Equal(TerrainSearchStatus.ClearColumn, grid.Result.Status, "both vertical grid boundaries are probed");
Equal(true, grid.Readings.Any(reading => reading.State == TerrainRayState.OutOfGrid), "grid refusals logged separately");
Equal(true, grid.Readings.Any(reading => reading.Ray.From.Y > 1023.98 && reading.Ray.From.Y < 1024 &&
    reading.Ray.To.Y < 900 && reading.State == TerrainRayState.Clear), "scan starts just inside the measured ceiling");
Equal(true, grid.Readings[^1].Ray.To.Y is >= 512 and < 512.02, "scan ends just inside the measured floor");
Equal(0, grid.Loads.Count, "grid rejection does not trigger terrain loading");
Equal(TerrainSearchStatus.OutOfGrid, (await Search(_ => Refusal("OutOfGrid"))).Result.Status, "no accessible anchor");

foreach (var reason in new[] { "BudgetExceeded", "FrameBudget" })
{
    var budgetRefused = await Search(_ => Refusal(reason), budget: 64);
    Equal(TerrainSearchStatus.Deadline, budgetRefused.Result.Status, $"{reason} respects the wall-time budget");
    Equal(true, budgetRefused.Readings.All(reading => reading.State == TerrainRayState.Budget &&
        reading.Reply.Reason == reason && reading.Ray == budgetRefused.Readings[0].Ray), $"{reason} retries the same segment");
    Equal(0, budgetRefused.Loads.Count, $"{reason} requires no terrain load");
}
var rayLimit = await Search(_ => Refusal("BudgetExceeded"), budget: 10000);
Equal(TerrainSearchStatus.RayLimit, rayLimit.Result.Status, "request also has an independent ray cap");
Equal(96, rayLimit.Readings.Count, "bounded ray count");

var hits = 0;
var movedSurface = await Search(ray => ray.From.Y >= 810 && ray.To.Y <= 810
    ? Hit(ray, ++hits == 1 ? 810 : 809) : Miss());
Equal(TerrainSearchStatus.Inconsistent, movedSurface.Result.Status, "two conflicting readings cannot confirm terrain");
hits = 0;
var changedVoxel = await Search(ray => ray.From.Y >= 810 && ray.To.Y <= 810
    ? Hit(ray, 810, voxel: ++hits == 1 ? (ushort)65308 : (ushort)65281) : Miss());
Equal(TerrainSearchStatus.Inconsistent, changedVoxel.Result.Status, "changed voxel at the same height cannot confirm terrain");
var unknownUpper = await Search(ray => ray.From.Y == 1500 && ray.To.Y == 1244 ? Refusal("InvalidHit") : Miss());
Equal(TerrainSearchStatus.Unresolved, unknownUpper.Result.Status, "invalid upper hit is unresolved");
Equal(2, unknownUpper.Readings.Count, "the search never skips an invalid upper segment");
var cancelledLoad = await Search(ray => ray.From.Y == 1500 && ray.To.Y == 1244 ? Refusal("NotLoaded") : Miss(),
    _ => false, changeSessionAt: 40);
Equal(TerrainSearchStatus.Cancelled, cancelledLoad.Result.Status, "session change cancels explicit streaming polls");
Equal(2, cancelledLoad.Loads.Count, "no streaming poll after the session changes");
Equal(TerrainSearchStatus.LoadRefused, (await Search(_ => Refusal("NotLoaded"), _ => null)).Result.Status,
    "build-world streaming refusal ends the search");

// Two adjacent columns share a surface. Air may retain a terrain material.
var footprint = Enumerable.Repeat((ushort)28, 20).ToArray();
footprint[2] = footprint[3] = 0xff1c;
ColumnReading Patch(double clearance = 2.5, double variation = 0.5) =>
    LandingColumn.Surface(footprint, 2, 10, 1, 760, 0.5, clearance, variation);
Equal<double?>(761, Patch().Y, "loaded full footprint");
footprint[9] = 0x0080;
Equal("BuildingMaterial", Patch().Reason, "unpainted building overhead");
footprint[9] = 0xff1c;
Equal("TerrainVariation", Patch().Reason, "steep footprint");
footprint[9] = 0;
footprint[3] = 0;
Equal("MissingSupport", Patch().Reason, "unsupported edge");
footprint[3] = 0xff1c;
var landingTick = 0;
Task LandingTick() { landingTick++; return Task.CompletedTask; }
TerrainRayReply FloorHit(TerrainRay r) => new(true, null, new(new(r.From.X, 761, r.From.Z), 2.5, 1, 0xff1c));
var config = new EmbervaleTeleportServerConfig();
Equal(LandingMode.Balanced, config.LandingValidation, "server config default");
config.LandingValidation = (LandingMode)45;
Equal(LandingMode.Balanced, config.LandingValidation, "undefined mode falls back to Balanced");
foreach (var mode in Enum.GetValues<LandingMode>())
{
    config.LandingValidation = mode;
    Equal(mode == LandingMode.Strict ? mode : LandingMode.Balanced, config.LandingValidation, "valid server setting");
    landingTick = 0;
    Task<LandingResult> ResolveLanding(Func<ColumnReading> read, Func<TerrainRay, TerrainRayReply> cast,
        double x = 7905.2, double z = 1591.6, int ticks = 70) =>
        LandingColumn.Resolve(mode, x, z, () => landingTick < ticks, read, cast, LandingTick);
    var verified = await ResolveLanding(() => landingTick > 50 ? Patch() : new(null, "WaitingForTiles", true), FloorHit);
    Equal<TerrainPoint?>(new(7905.2, 761, 1591.6), verified.Point, "delayed residency");
    Equal(mode == LandingMode.Strict ? 52 : 51, landingTick, "strict alone repeats the ray on a later tick");
    landingTick = 0;
    Equal("OccupiedRayOrigin", (await ResolveLanding(() => Patch(), r => new(true, null, new(r.From, 0, 1, 0xff1c)))).Reason,
        "occupied ray origin fails closed");
    Equal("WaitingForTiles", (await ResolveLanding(() => new(null, "WaitingForTiles", true),
        _ => throw new Exception("unloaded ray"), ticks: 5)).Reason, "unloaded tile deadline");
    landingTick = 0;
    foreach (double y in new[] { double.NaN, double.PositiveInfinity, -1, 1501 })
        Equal("InvalidElevation", (await ResolveLanding(() => new(y, "Measured"), FloorHit)).Reason, "invalid terrain elevation");
    Equal("InvalidCoordinates", (await ResolveLanding(() => throw new Exception(), FloorHit, double.NaN)).Reason, "invalid X");
    Equal("InvalidCoordinates", (await ResolveLanding(() => throw new Exception(), FloorHit, z: 12001)).Reason, "invalid Z");
    Equal("MissingSupport", (await ResolveLanding(() => new(null, "MissingSupport"), FloorHit)).Reason, "no fallback Y");
    Equal("InvalidRayHit", (await ResolveLanding(() => Patch(), r =>
        new(true, null, new(new(r.From.X, double.NaN, r.From.Z), 2.5, 1, 0xff1c)))).Reason, "nonfinite ray");
    Equal("RayGeometryMismatch", (await ResolveLanding(() => Patch(), r =>
        new(true, null, new(new(r.From.X + 1, 761, r.From.Z), 2.5, 1, 0xff1c)))).Reason, "displaced ray");
    var materialChange = await ResolveLanding(() => Patch(), r => new(true, null,
        new(new(r.From.X, 761, r.From.Z), 2.5, (uint)landingTick, (ushort)landingTick)), ticks: 4);
    Equal(mode == LandingMode.Strict ? "SuccessiveReadMismatch" : "Confirmed", materialChange.Reason, "ray identity");
}
landingTick = 0;
Equal<TerrainPoint?>(null, (await LandingColumn.Resolve(LandingMode.Strict, 1, 2, () => landingTick == 0, () => Patch(),
    FloorHit, LandingTick)).Point, "session lost before confirmation");
landingTick = 0;
Equal("SuccessiveReadMismatch", (await LandingColumn.Resolve(LandingMode.Strict, 1, 2, () => landingTick < 4, () => Patch(),
    r => { var y = landingTick % 2 == 0 ? 760.3 : 761;
           return new(true, null, new(new(r.From.X, y, r.From.Z), r.From.Y - y, 1, 0xff1c)); },
    LandingTick)).Reason, "unstable short ray below a stable voxel footprint");

var partial = new ushort[] { 0x801c, 28, 28, 28, 28 };
Equal("InsufficientClearance", LandingColumn.Surface(partial, 1, 5, 1, 760, 0.5, 2.5, 0.5).Reason,
    "four air cells do not satisfy strict clearance");
Equal<double?>(760 + 128 / 255.0 * 0.5, LandingColumn.Surface(partial, 1, 5, 1, 760, 0.5, 2, 1).Y,
    "four clear cells and partial terrain fill satisfy relaxed clearance");
{
    int top = 700;
    ColumnReading Scan(ColumnReading band, Func<double, ColumnReading> patch) =>
        LandingColumn.ReadCenter(0, ref top, (low, height) => band, patch);
    ColumnReading UnexpectedPatch(double _) => throw new Exception("unexpected footprint read");
    Equal(true, Scan(new(null, "WaitingForTiles", true), UnexpectedPatch).Retry, "wait for complete band");
    Equal(700, top, "never skip unknown band");
    Equal(true, Scan(new(null, "MissingSupport"), UnexpectedPatch).Retry, "advance past known air");
    Equal(444, top, "bounded scan");
    Equal(false, Scan(new(null, "BuildingMaterial"), UnexpectedPatch).Retry, "building blocks further descent");
    footprint[7] = 0xff1c;
    Equal("TerrainVariation", Patch().Reason, "two-cell slope exceeds strict tolerance");
    Equal<double?>(761, Scan(new(761, "Measured"), _ => Patch(2, 1)).Y, "two-cell slope keeps measured center");
    footprint[9] = 0xff1c;
    Equal("TerrainVariation",
        Scan(new(761, "Measured"), _ => Patch(2, 1)).Reason, "steeper adjacent terrain");
    footprint[7] = footprint[9] = 0;
}
var close = new PendingMapClose<int>();
close.Arm("hold", 10, 101);
Equal<int?>(null, close.Take("other", 10), "unsolicited movement notice ignored");
Equal<int?>(null, close.Take("hold", 11), "new world cannot consume old handle");
Equal<int?>(101, close.Take("hold", 10), "delayed close always gets original generation");
Equal<int?>(null, close.Take("hold", 10), "refusal or held-input completion cannot rearm close");
close.Arm("menu", 12, 102);
close.Take("menu", 12); // failed final reply discards the intent
Equal<int?>(null, close.Take("menu", 12), "late movement notice after refusal does nothing");
var clientConfig = new EmbervaleTeleportConfig();
Equal(true, clientConfig.CloseMapOnTeleport && clientConfig.PreferNativeMarkerHeight, "client defaults");
var marker = new MarkerHint(123, 11, 20, 761);
var message = new TravelRequest(Guid.NewGuid(), "hold", marker);
Equal(message, TravelRequest.Parse(TravelRequest.Action, System.Text.Json.JsonSerializer.Serialize(message)), "marker request round trip");
Equal<TravelRequest?>(null, TravelRequest.Parse(TravelRequest.Action, "{}"), "reject empty request");
foreach (var (hint, valid, usable) in new (MarkerHint?, bool, bool)[] {
    (null, false, false), (marker, true, true), (marker, false, true),
    (marker with { Height = null }, false, false), (marker with { Height = 0 }, false, false),
    (marker with { Height = double.NaN }, false, false), (marker with { X = 1000 }, false, false) })
{
    var calls = new List<(double X, double Z, double? Y)>();
    var selection = await LandingColumn.Select(10, 20, hint, () => true, (x, z, y) => {
        calls.Add((x,z,y));
        return Task.FromResult(new LandingResult(y.HasValue && !valid ? null : new(x, 761, z), "test"));
    }, _ => {});
    Equal(valid ? "native-marker" : "click-terrain", selection.Source, "destination source");
    Equal(usable && !valid ? 2 : 1, calls.Count, "bounded marker fallback");
    Equal(valid ? (11d,20d,(double?)761) : (10d,20d,(double?)null), calls[^1], "fallback uses original click");
}
var castCount = 0;
var finds = 0;
Task<LandingResult> Retry(Func<double, TerrainPoint?> find, bool alwaysMiss = false) =>
    LandingColumn.Resolve(LandingMode.Balanced, 10, 20, () => true, () => new(761, "Measured"),
        ray => ++castCount == 1 || alwaysMiss ? new(true, null) :
            new(true, null, new(new(10, 761, 20), ray.From.Y - 761, 1, 1)),
        () => Task.CompletedTask, y => { finds++; return Task.FromResult(find(y)); });
Equal("ConfirmedAfterFindGround", (await Retry(_ => new(10, 761, 20))).Reason, "short miss recovers only after another valid ray");
Equal((2,1), (castCount,finds), "one helper, two rays");
castCount = finds = 0;
Equal("RayMiss", (await Retry(_ => new(10, 761, 20), true)).Reason, "second miss is terminal");
Equal((2,1), (castCount,finds), "no repeated helper search");
castCount = 0;
Equal("InvalidFindGroundResult", (await Retry(y => new(10, y, 20))).Reason, "reject helper origin");
castCount = 0;
Equal("RayMiss / FindGroundUnresolved", (await Retry(_ => null)).Reason, "null helper cannot authorize travel");
// A helper hit can agree with the first column while later observations drift.
foreach (var mode in new[] { LandingMode.Balanced, LandingMode.Strict })
{
    async Task<LandingResult> ConfirmFallback(double[] columns, double[] rayHeights)
    {
        var reading = 0;
        var rayIndex = 0;
        return await LandingColumn.Resolve(mode, 10, 20, () => true,
            () => new(columns[reading++], "Measured"), ray =>
            {
                if (rayIndex++ == 0) return new(true, null);
                var y = rayHeights[rayIndex - 2];
                return new(true, null, new(new(10, y, 20), ray.From.Y - y, 1, 1));
            }, () => Task.CompletedTask, _ => Task.FromResult<TerrainPoint?>(new(10, 761, 20)));
    }
    Equal("FindGroundColumnMismatch", (await ConfirmFallback([761, 762], [])).Reason, "reread drift after helper");
    Equal("FindGroundRayMismatch", (await ConfirmFallback([761, 761.6], [762])).Reason, "ray agrees only with reread");
    Equal("ConfirmedAfterFindGround", (await ConfirmFallback([761, 761.2, 761.2], [761.3, 761.3])).Reason,
        "all evidence agrees after fallback");
    if (mode == LandingMode.Strict)
        Equal("FindGroundRayMismatch", (await ConfirmFallback([761, 761.5, 761.6], [761.7, 761.8])).Reason,
            "second strict ray agrees with first ray but disagrees with helper");
}
foreach (var transient in new[] { "BudgetExceeded", "FrameBudget", "NotLoaded", "WorldNotReady" })
{
    var attempts = 0;
    Task<LandingResult> WithRefusals(int refusals) => LandingColumn.Resolve(LandingMode.Strict, 10, 20,
        () => true, () => new(761, "Measured"), ray => ++attempts <= refusals
            ? new(false, transient) : FloorHit(ray), () => Task.CompletedTask);
    Equal("Confirmed", (await WithRefusals(6)).Reason, "six transient refusals still permit two strict readings");
    Equal(8, attempts, "transient recovery query count");
    attempts = 0;
    Equal($"TransientRayLimit ({transient})", (await WithRefusals(100)).Reason, "persistent refusal terminates");
    Equal(8, attempts, "no late query after refusal cap");
}
var attemptsWithChangingMaterial = 0;
var unstable = await LandingColumn.Resolve(LandingMode.Strict, 10, 20, () => true, () => new(761, "Measured"),
    ray => ++attemptsWithChangingMaterial % 2 == 1 ? new(false, "FrameBudget") :
        new(true, null, new(new(10, 761, 20), ray.From.Y - 761, (uint)attemptsWithChangingMaterial, 1)),
    () => Task.CompletedTask);
Equal(true, unstable.Reason.StartsWith("RayLimit"), "completed readings remain bounded across transient refusals");
Equal(8, attemptsWithChangingMaterial, "four completed observations and four refusals");
var legacyId = message.Id.ToString("N");
Equal(message.Id, TravelRequest.Parse("teleport-landing-v15", legacyId)!.Id, "0.1.6 GUID accepted by legacy handler");
Equal<TravelRequest?>(null, TravelRequest.Parse(TravelRequest.Action, legacyId), "current action requires structured arguments");
Equal<TravelRequest?>(null, TravelRequest.Parse("teleport-landing-v15", System.Text.Json.JsonSerializer.Serialize(message)),
    "legacy action never interprets JSON");
Equal("This action requires Embervale Teleport 0.1.9 on the server.",
    TravelRequest.RefusalMessage($"this server has no map action embervale-teleport:{TravelRequest.Action} (is the mod installed on it?)"),
    "0.1.6 server has no current action");
Equal("only an admin may do this", TravelRequest.RefusalMessage("only an admin may do this"), "preserve host denials");
var reportMarker = new MarkerHint(0, 8019.75, 1561.25, 764, MarkerHint.SelectionRadius(10240 / 5461.335));
Equal(true, reportMarker.Usable(8034.9768, 1576.2335), "reported native hover at wide zoom");
Equal(false, (reportMarker with { Tolerance = MarkerHint.SelectionRadius(0.2) }).Usable(8034.9768, 1576.2335), "same world offset outside close zoom icon");
Equal(false, (reportMarker with { Tolerance = 90 }).Usable(8034, 1576), "forged tolerance");
Equal(false, reportMarker.Usable(8044, 1561), "hard server limit");
Equal(2d, MarkerHint.SelectionRadius(double.NaN), "invalid scale");
var offsets = LandingColumn.Nearby(100,100,500).ToArray();
Equal(12, offsets.Length, "hard maximum radius");
Equal(0, LandingColumn.Nearby(100,100,0).Count(), "disabled search");
var distances = offsets.Select(p => Math.Pow(p.X-100, 2) + Math.Pow(p.Z-100, 2)).ToArray();
Equal(true, distances.SequenceEqual(distances.Order()) && distances.Max() == 25, "nearest first within five metres");
foreach (var reason in new[] {"BuildingMaterial","MissingSupport","InsufficientClearance","TerrainVariation"})
{
    var nearby = await LandingColumn.SelectNearby(100,100,5,new(null, reason), () => true,
        () => Task.CompletedTask, (x,z) => Task.FromResult(x == offsets[2].X && z == offsets[2].Z
            ? new LandingResult(new(x,100,z),"Confirmed") : new(null,reason)));
    Equal(3, nearby.Examined, "first safe candidate");
    Equal(new TerrainPoint(offsets[2].X,100,offsets[2].Z),nearby.Result.Point!.Value, "selected nearest validated ground");
}
foreach (var reason in new[] {"RequestInactive","WaitingForTiles","RayElevationMismatch","FindGroundColumnMismatch","TerrainReadUnavailable","InvalidCoordinates"})
{
    var none = await LandingColumn.SelectNearby(100,100,5,new(null,reason), () => true,
        () => throw new Exception("unexpected scheduling"), (x,z) => throw new Exception("unexpected search"));
    Equal(0,none.Examined,reason);
}
bool live = true;
var lost = await LandingColumn.SelectNearby(100,100,5,new(null,"BuildingMaterial"), () => live,
    () => { live = false; return Task.CompletedTask; }, (x,z) => throw new Exception("stale lookup"));
Equal("RequestInactive",lost.Result.Reason,"world change between candidates");
var allBlocked = await LandingColumn.SelectNearby(100,100,5,new(null,"BuildingMaterial"), () => true,
    () => Task.CompletedTask, (x,z) => Task.FromResult(new LandingResult(null,"BuildingMaterial")));
Equal((12,false),(allBlocked.Examined,allBlocked.Result.Point.HasValue),"large roof has no confirmed nearby terrain");
var shared = new LandingBudget { Reads = 95 };
Task<LandingResult> LastRead() => LandingColumn.Resolve(LandingMode.Balanced, 10, 20, () => true,
    () => new(null,"BuildingMaterial"), _ => throw new Exception("unexpected cast"), () => Task.CompletedTask, budget: shared);
Equal("BuildingMaterial",(await LastRead()).Reason,"last allowed read");
Equal(true,(await LastRead()).Reason.StartsWith("ColumnLimit"),"new candidate shares previous read budget");
Equal(96,shared.Reads,"no extra read");

long padClock = 100;
const string controllerId = "embervale-teleport.controller";
using (var aim = new ControllerAim(true,new Logger(), () => padClock))
{
    KeyBindings.Row!.KeyboardKey = new KeyChord(0x54, KeyMods.Ctrl);
    KeyBindings.Rebind(controllerId,"Pad:LB+LS");
    Equal(false, KeyBindings.Row.Key.IsPad, "keyboard has display priority in a dual binding");
    Equal(true, KeyBindings.Row.PadKey.IsPad, "controller chord remains independent");
    PadInput.Index = 2;
    var primary = new KeyPress(0x206,KeyMods.PadLB,Controller:2);
    var buttons = PadButtons.LB | PadButtons.LS;
    void Frame()
    {
        PadInput.State = new(true,buttons,99999999) { Polls = PadInput.State.Polls + 1 };
        Ui.Render();
    }
    bool Press(KeyPress input) => KeyInput.Handler!(input);
    UiWidgets.Input = (true, UiInputDevice.KeyboardMouse);
    Frame();
    Equal(0, UiDraw.Squares, "mouse navigation has no controller square");
    UiWidgets.Input = (true, UiInputDevice.Gamepad);
    Frame();
    Equal(1, UiDraw.Squares, "gamepad square");
    Equal<string?>(null, UiDraw.Text, "no permanent map text");
    Equal(false,Press(primary with { Mods = 0 }),"unrelated chord passes through");
    Equal(false,Press(new(0x01)),"mouse press passes through");
    Equal(true,Press(primary),"configured chord owns only activating stick");
    Equal(false,Press(primary with { Owned = true, Repeat = true }),"held repeat");
    PadInput.Owner = false;
    Equal(false,aim.Take(1,padClock).HasValue,"tick inside offering callback waits for poll completion");
    Frame();
    Equal(false,aim.Take(1,padClock).HasValue,"unpublished owner waits at first poll");
    PadInput.Owner = true;
    PadInput.State = PadInput.State with { Buttons = 0, Polls = PadInput.State.Polls + 1 };
    Equal(false,aim.Take(1,padClock).HasValue,"published claim with an earlier physical sample waits");
    Ui.Render();
    Equal<string?>(null,UiDraw.Text,"incomplete acquisition shows no countdown");
    Frame();
    aim.Take(1,padClock);
    Ui.Render();
    Equal(true,UiDraw.Text?.Contains("%") == true,"countdown visible during confirmed activation");
    var startingView = Map.View;
    Map.View = new MapView { Visible = new(100,100,600,400) };
    for (int i = 0; i < 9; i++)
    {
        padClock += 100;
        Frame();
        Equal(false,aim.Take(1,padClock).HasValue,"countdown still active");
    }
    padClock += 100;
    Frame();
    var target = aim.Take(1,padClock)!.Value;
    Equal(new Vector2(410,300), target.Target.Pixel,"initiating visible centre inside client window");
    Equal(new WorldPosition(820,0,600), target.Target.Position,"projected aim independent of mouse");
    Equal(startingView,target.Target.View,"initiating projection retained");
    Equal(false,aim.Take(1,padClock).HasValue,"single controller dispatch");
    foreach (var cancel in new[] {"release","B","closed","changed screen","session","ownership","popup","capture"})
    {
        Map.IsOpen = true;
        Map.Screen(1);
        PadInput.Owner = true;
        Ui.Screens.Current.PopupOpen = false;
        Frame();
        Equal(true,Press(primary),"start "+cancel);
        padClock++;
        Frame();
        aim.Take(1,padClock);
        padClock++;
        Frame();
        switch(cancel)
        {
            case "release": Press(primary with { Down=false,Owned=true }); break;
            case "B": Equal(true,Press(new(0x20d,Controller:2)),"B consumed during countdown"); break;
            case "closed": Map.IsOpen=false; break;
            case "changed screen": Map.Screen(2); break;
            case "ownership": PadInput.Owner=false; break;
            case "popup": Ui.Screens.Current.PopupOpen=true; break;
            case "capture": Ui.Render(true); break;
        }
        Equal(false,aim.Take(cancel == "session" ? 2u : 1u,padClock).HasValue,"cancel before dispatch "+cancel);
        Equal(false,Press(new(0x20d,Controller:2)), "normal B after "+cancel);
    }
    Ui.Screens.Current.PopupOpen=false;
    Map.IsOpen=true;
    Map.Screen(1);
    Frame();
    Equal(true,Press(primary),"begin old binding");
    var listener = KeyInput.Handler;
    KeyBindings.Rebind("embervale-teleport.controller","Pad:RS");
    Frame();
    Equal(false,PadInput.Owner,"rebinding relinquishes old ownership");
    Equal<string?>(null,UiDraw.Text,"binding change removes countdown");
    Equal(false,Press(primary),"old binding passes");
    buttons = PadButtons.RS;
    for (int i=0;i<12;i++) { padClock+=100; Frame(); Equal(false,aim.Take(1,padClock).HasValue,"held button cannot start after rebind"); }
    Equal(true,Press(new(0x207,Controller:2)),"fresh R3 press activates new binding immediately");
    PadInput.Owner=true;
    for(int i=0;i<9;i++) { padClock+=100; Frame(); aim.Take(1,padClock); }
    padClock+=100; Frame();
    Equal(true,aim.Take(1,padClock).HasValue,"default R3 reaches dispatch on controller 2");
    Frame();
    Equal<string?>(null,UiDraw.Text,"no instruction after submission");
    KeyBindings.Rebind(controllerId,"None");
    Equal(false,Press(new(0x207,Controller:2)),"live config disable");
    Equal(false,Press(new(0x54,KeyMods.Ctrl)),"keyboard alone cannot activate controller teleport");
    KeyBindings.Rebind(controllerId,"Pad:LB+LS");
    Equal(true,ReferenceEquals(listener,KeyInput.Handler),"rebind reuses the original listener");
    Map.IsOpen=false;
    Equal(false,Press(primary),"gameplay input never consumed");
}
// Drive the actual gesture coordinator through client ticks, render frames,
// pointer events and Map.Clicked. MapActions.Run is the transport boundary.
KeyBindings.Profile.Clear(); // Start with a new player profile.
var liveConfig = new ModConfig<EmbervaleTeleportConfig>();
Map.IsOpen = true;
Map.View = new MapView();
Map.Screen(1);
PadInput.Index = 0;
long inputClock = 1000;
using (var gestures = new ClientGesture(new Logger(), liveConfig, () => inputClock))
{
    void StepFrame(PadButtons buttons)
    {
        inputClock += 100;
        PadInput.State = new(true,buttons,77) { Polls = PadInput.State.Polls + 1 };
        Ui.Render();
        Client.Advance();
    }
    void ClickWith(KeyMods mods)
    {
        UiDraw.PhysicalMods = mods;
        var mouse = new KeyPress(1,mods);
        Equal(false,KeyInput.Pointer!(mouse),"physical mouse press passes through");
        var pixel = mouse.Position!.Value;
        Map.View!.TryScreenToWorld(pixel,out var pos);
        Map.Click(new(MapButton.Left,mods,pixel,pos,null,Map.View));
    }
    Equal(0,MapGameMenu.Bindings,"native menu default");
    liveConfig.Value.RebindNativeMenu=true;
    Client.Advance(); Client.Advance();
    Equal((1,1),(MapGameMenu.Bindings,MapMenu.Entries),"one live optional menu");
    liveConfig.Value.RebindNativeMenu=false;
    Client.Advance();
    Equal((0,0),(MapGameMenu.Bindings,MapMenu.Entries),"native right-click restored live");
    ClickWith(KeyMods.Shift);
    StepFrame(0);
    Equal(true,Hud.Status!().Contains('%'),"default mouse countdown");
    liveConfig.Value.MouseModifier=MouseHoldModifier.Alt;
    Client.Advance();
    Equal("",Hud.Status!(),"mouse rebind cancels countdown");
    ClickWith(KeyMods.Shift);
    Equal("",Hud.Status!(),"old modifier inactive");
    ClickWith(KeyMods.Alt);
    for(int i=0;i<11;i++) StepFrame(0);
    Equal(1,MapActions.Calls,"new mouse modifier dispatches once");
    Map.IsOpen=false;
    ClickWith(KeyMods.Alt);
    Equal(false,KeyInput.Handler!(new(0x207)),"ordinary pad input outside map");
    for(int i=0;i<11;i++) StepFrame(0);
    Equal(1,MapActions.Calls,"ordinary gameplay input never dispatches");
    Map.IsOpen=true;
    StepFrame(0);
    // Keep the same live projection and handle across foreground changes, as in the client log.
    foreach (var hud in new[] { HudScreen.InGame, HudScreen.Backpack, HudScreen.Invalid })
    {
        Ui.Screens.Current.Hud = hud;
        Equal(false,KeyInput.Handler!(new(0x207)), $"RS passes through on {hud} before redraw");
        StepFrame(PadButtons.RS);
        Equal(0,UiDraw.Squares,$"no controller aim on {hud}");
        Equal(false,KeyInput.Handler!(new(0x207)), $"RS still passes with an open map projection on {hud}");
    }
    Ui.Screens.Current.Hud = HudScreen.Map;
    Map.Tab = MapMenuTab.Inventory;
    StepFrame(0);
    Equal(false,KeyInput.Handler!(new(0x207)), "standalone map HUD with inventory selected passes RS");
    Ui.Screens.Current.Hud = HudScreen.InGameMenu;
    Map.Route = MapScreenKind.MenuTab;
    Map.Tab = MapMenuTab.Inventory;
    StepFrame(0);
    Equal(false,KeyInput.Handler!(new(0x207)), "inventory tab passes RS");
    Map.Tab = MapMenuTab.Map;
    StepFrame(0);
    Equal(true,KeyInput.Handler!(new(0x207)), "map tab accepts fresh RS");
    StepFrame(PadButtons.RS);
    Map.Tab = MapMenuTab.Inventory;
    Client.Advance(); // No draw or release between changing tab and ticking the hold.
    Map.Tab = MapMenuTab.Map;
    for (int i=0;i<12;i++) StepFrame(PadButtons.RS);
    Equal(false,KeyInput.Handler!(new(0x207,Repeat:true)), "held RS cannot restart on map entry");
    Equal(1,MapActions.Calls,"off-map and interrupted holds never dispatch");
    StepFrame(0);
    Equal(true,KeyInput.Handler!(new(0x207)), "new press on map tab after interrupted hold");
    Ui.Screens.Current.Hud = HudScreen.InGame;
    Equal(false,KeyInput.Handler!(new(0x20d)), "B passes to gameplay even before the next frame");
    Ui.Screens.Current.Hud = HudScreen.Map;
    Map.Route = MapScreenKind.Standalone;
    StepFrame(0);
    Equal(KeyChord.Parse("Pad:RS"),KeyBindings.Row!.Key,"fresh profile defaults to R3");
    PadInput.Owner=true;
    Equal(true,KeyInput.Handler!(new(0x207)),"owning callback starts default R3");
    Client.Advance();
    Equal(1,MapActions.Calls,"no dispatch from incomplete offer poll");
    for(int i=0;i<15;i++) StepFrame(PadButtons.RS);
    Equal(2,MapActions.Calls,"one controller dispatch through MapActions.Run");
    StepFrame(0);
    Equal<string?>(null,UiDraw.Text,"idle after controller release");
    Equal(true,KeyInput.Handler!(new(0x207)),"start stale poll test");
    StepFrame(PadButtons.RS);
    inputClock+=251;
    Client.Advance();
    for(int i=0;i<10;i++) StepFrame(PadButtons.RS);
    Equal(2,MapActions.Calls,"stalled polls cancel without movement");
    foreach (var outcome in new[] { ProtectedTeleportOutcome.Refused, ProtectedTeleportOutcome.TimedOut,
        ProtectedTeleportOutcome.Recovered, ProtectedTeleportOutcome.Landed })
    {
        // The native map action expires while the protected trip is still running.
        MapActions.Reply = MapActionResult.Fail("no answer from the server");
        var closes = Map.CloseCalls;
        var calls = MapActions.Calls;
        ClickWith(KeyMods.Alt);
        for (int i = 0; i < 11; i++) StepFrame(0);
        var pendingId = MapActions.LastId;
        Equal(calls + 1, MapActions.Calls, "protected request submitted");
        ClickWith(KeyMods.Alt);
        for (int i = 0; i < 11; i++) StepFrame(0);
        Equal(calls + 1, MapActions.Calls, "retry blocked while awaiting late outcome");
        Equal(closes, Map.CloseCalls, "map stays open before final outcome");
        var result = Verify(arrived with { Outcome = outcome });
        gestures.TripFinished(pendingId, result.Ok, result.Message ?? result.Reason!);
        gestures.TripFinished(pendingId, true, "duplicate");
        Equal(closes + (outcome == ProtectedTeleportOutcome.Landed ? 1 : 0), Map.CloseCalls, $"map close policy for {outcome}");
    }
    MapActions.Reply = MapActionResult.Done("arrived");
    var listener = KeyInput.Handler;
    foreach (var selection in new[] { "Pad:LT", "Pad:RT", "Pad:LB+LS", "Pad:LS" })
    {
        var chord = KeyChord.Parse(selection);
        var held = (PadButtons)(1u << (int)(chord.VirtualKey - 0x200));
        if (chord.Mods == KeyMods.PadLB) held |= PadButtons.LB;
        KeyBindings.Rebind(controllerId,selection);
        StepFrame(0);
        // The reviewed build restored the stale R3 field on the following refresh.
        liveConfig.Reload("""{"controllerActivation":"Pad:RS"}""");
        for (int i=0;i<8;i++) StepFrame(0);
        Equal(chord,KeyBindings.Row!.Key,"Kiln Keys selection survives frames, ticks and legacy settings reload");
        Equal(false,KeyInput.Handler!(new(0x207)),"previous default passes through");
        Equal(true,ReferenceEquals(listener,KeyInput.Handler),"same owned listener after remap");
        var before = MapActions.Calls;
        Equal(true,KeyInput.Handler!(new(chord.VirtualKey,chord.Mods)),"new controller selection starts hold");
        PadInput.Owner=true;
        for (int i=0;i<15;i++) StepFrame(held);
        Equal(before+1,MapActions.Calls,"new selection dispatches once");
        StepFrame(0);
    }
}
using (var restarted = new ClientGesture(new Logger(),new(), () => inputClock))
{
    Equal(KeyChord.Parse("Pad:LS"),KeyBindings.Row!.Key,"saved LS wins on client restart");
    KeyBindings.Rebind(controllerId,"None");
    Ui.Render();
    Equal(false,KeyInput.Handler!(new(0x206)),"unbound ignores old button");
}
using (var restarted = new ClientGesture(new Logger(),new(), () => inputClock))
{
    Ui.Render(); Client.Advance();
    Equal(default(KeyChord),KeyBindings.Row!.Key,"unbound persists across restart and refresh");
    Equal(false,KeyInput.Handler!(new(0x207)),"unbound ignores default stick");
}
var defaults = new EmbervaleTeleportConfig();
Equal(false,defaults.RebindNativeMenu,"default gives every right-click to the game");
Equal(MouseHoldModifier.Shift,defaults.MouseModifier,"default keyboard modifier");
Equal(true,typeof(EmbervaleTeleportConfig).GetProperty("ControllerActivation") is null,"controller editor absent from Settings");
Equal(true,defaults.CloseMapOnTeleport,"default native close");
Equal(5,new EmbervaleTeleportServerConfig().NearbyLandingRadius,"default search radius");
Equal(4,LandingColumn.Nearby(10,10,1).Count(),"one metre search stays inside radius");
var areaBudget = new LandingBudget();
for (int i = 0; i < 96; i++) Equal(true,areaBudget.TryReadArea(),"available voxel area");
Equal(false,areaBudget.TryReadArea(),"footprint shares the limit with centre reads");
Equal(96,areaBudget.VoxelReads,"no extra voxel reads after cap");
Console.WriteLine($"PASS: {passed} assertions (managed simulations, no native gameplay).");
