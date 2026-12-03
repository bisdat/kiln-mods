namespace EmbervaleTeleport;

public enum LandingMode { Relaxed, Strict, Minimal, Balanced }

internal readonly record struct ColumnReading(double? Y, string Reason, bool Retry = false);

internal readonly record struct LandingResult(TerrainPoint? Point, string Reason);

internal sealed class LandingBudget
{
    public int Reads, CompletedRays, Refusals, Helpers;
    public int VoxelReads { get; private set; }
    public bool TryReadArea()
    {
        if (VoxelReads >= 96) return false;
        VoxelReads++;
        return true;
    }
}

internal static class LandingColumn
{
    private const int MaxCompletedRays = 4;
    private const int MaxTransientRefusals = 8;
    private const double ElevationTolerance = 0.75;

    internal const int BandCells = 256;
    internal const double RelaxedHalfWidthCells = 0.5;

    // Building fill is paint, so it cannot establish a terrain elevation.
    internal static ColumnReading Surface(ReadOnlySpan<ushort> cells, int width, int height, int depth,
        double bottom, double cellSize, double clearance, double variation)
    {
        if (width <= 0 || depth <= 0 || height <= 0 || cells.Length != (long)width * height * depth ||
            !double.IsFinite(bottom) || !double.IsFinite(cellSize) || cellSize <= 0) return new(null, "InvalidGrid");
        double lowest = double.PositiveInfinity, highest = double.NegativeInfinity;
        for (int z = 0; z < depth; z++)
        for (int x = 0; x < width; x++)
        {
            var found = false;
            for (int y = height - 1; y >= 0; y--)
            {
                var raw = cells[(z * height + y) * width + x];
                var material = raw & 255;
                var fill = raw >> 8;
                if (material >= 128) return new(null, "BuildingMaterial");
                if (fill == 0) continue;
                if (material == 0) return new(null, "UnknownMaterial");
                if ((height - y - 1) * cellSize < clearance) return new(null, "InsufficientClearance");
                var surface = bottom + (y + fill / 255.0) * cellSize;
                lowest = Math.Min(lowest, surface);
                highest = Math.Max(highest, surface);
                found = true;
                break;
            }
            if (!found) return new(null, "MissingSupport");
            if (highest - lowest > variation) return new(null, "TerrainVariation");
        }
        return new(highest, "Measured");
    }

    // Read from the sky down. Only a completely resident, empty band permits
    // advancing the cursor. The first non-terrain obstacle ends the search.
    internal static ColumnReading ReadCenter(int bottom, ref int top,
        Func<int, int, ColumnReading> readBand, Func<double, ColumnReading> readPatch)
    {
        var low = Math.Max(bottom, top - BandCells);
        var center = readBand(low, top - low);
        if (center.Reason == "MissingSupport" && low > bottom)
        {
            top = low;
            return new(null, "ScanningColumn", true);
        }
        if (center.Y is not { } y) return center;
        var footprint = readPatch(y);
        return footprint.Y.HasValue ? center : footprint;
    }

    internal static async Task<(string Source, LandingResult Result)> Select(double x, double z, MarkerHint? marker,
        Func<bool> active, Func<double, double, double?, Task<LandingResult>> resolve, Action<string> logMarker)
    {
        if (marker is not null)
        {
            if (marker.Usable(x, z) && active())
            {
                var result = await resolve(marker.X, marker.Z, marker.Height);
                logMarker(result.Reason);
                if (result.Point.HasValue) return ("native-marker", result);
            }
            else logMarker("Missing, invalid or distant marker height/position, or request inactive");
        }
        return ("click-terrain", active() ? await resolve(x, z, null) : new(null, "RequestInactive"));
    }

    internal static bool NearbyEligible(string reason) => reason is "BuildingMaterial" or
        "MissingSupport" or "InsufficientClearance" or "TerrainVariation";

    // A sparse 2.5 m lattice. Equal-distance offsets have a fixed tie order.
    internal static IEnumerable<(double X, double Z)> Nearby(double x, double z, int radius)
    {
        if (radius <= 0) yield break;
        var spacing = Math.Min(2.5, radius);
        var steps = Math.Min(5, radius) / spacing;
        for (int distanceSquared = 1; distanceSquared <= steps * steps; distanceSquared++)
        for (int dx = -2; dx <= 2; dx++)
        for (int dz = -2; dz <= 2; dz++)
            if (dx * dx + dz * dz == distanceSquared && Preflight.InMap(x + dx * spacing, z + dz * spacing))
                yield return (x + dx * spacing, z + dz * spacing);
    }

    internal static async Task<(LandingResult Result, int Examined)> SelectNearby(double x, double z, int radius,
        LandingResult result, Func<bool> active, Func<Task> nextTick, Func<double, double, Task<LandingResult>> resolve)
    {
        var examined = 0;
        foreach (var candidate in Nearby(x, z, radius))
        {
            if (result.Point.HasValue || !NearbyEligible(result.Reason) || !active()) break;
            await nextTick();
            if (!active()) return (new(null, "RequestInactive"), examined);
            examined++;
            result = await resolve(candidate.X, candidate.Z);
        }
        return (result, examined);
    }

    internal static async Task<LandingResult> Resolve(LandingMode mode, double x, double z, Func<bool> active,
        Func<ColumnReading> read, Func<TerrainRay, TerrainRayReply> cast, Func<Task> nextTick,
        Func<double, Task<TerrainPoint?>>? findGround = null, LandingBudget? budget = null)
    {
        if (!Preflight.InMap(x, z)) return new(null, "InvalidCoordinates");
        (double Column, TerrainHit Ray)? previous = null;
        var reason = "RequestInactive";
        budget ??= new();
        string? lastRayReason = null;
        TerrainPoint? fallback = null;
        while (active())
        {
            if (budget.Reads >= 96) return new(null, $"ColumnLimit ({reason})");
            budget.Reads++;
            var column = read();
            reason = column.Reason;
            if (!column.Retry)
            {
                if (column.Y is not { } y) return new(null, reason);
                if (!double.IsFinite(y) || y is < 0 or > 1500) return new(null, "InvalidElevation");
                if (fallback is { } helper && Math.Abs(helper.Y - y) > ElevationTolerance)
                    return new(null, "FindGroundColumnMismatch");
                var ray = new TerrainRay(new(x, y + (fallback.HasValue ? 3.5 : 2.5), z), new(x, y - 1.5, z), 0);
                if (!active()) return new(null, "RequestInactive");
                if (budget.Refusals >= MaxTransientRefusals) return new(null, "TransientRayLimit");
                if (budget.CompletedRays >= MaxCompletedRays) return new(null, $"RayLimit ({lastRayReason})");
                var reply = cast(ray);
                if (reply.Ok)
                {
                    budget.CompletedRays++;
                    if (reply.Hit is not { } hit)
                    {
                        if (fallback.HasValue || findGround is null || budget.Helpers >= 1) return new(null, "RayMiss");
                        var fromY = y + 4;
                        budget.Helpers++;
                        var alternate = await findGround(fromY);
                        if (!active()) return new(null, "RequestInactive");
                        if (alternate is not { } p) return new(null, "RayMiss / FindGroundUnresolved");
                        if (!p.IsFinite || p.Y is < 0 or > 1500 || Math.Abs(p.X - x) > 0.1 || Math.Abs(p.Z - z) > 0.1 ||
                            fromY - p.Y <= 0.1 || Math.Abs(p.Y - y) > ElevationTolerance)
                            return new(null, "InvalidFindGroundResult");
                        fallback = p;
                        previous = null;
                        await nextTick();
                        continue;
                    }
                    if (!hit.Position.IsFinite || !double.IsFinite(hit.Distance)) return new(null, "InvalidRayHit");
                    if (hit.Distance <= 0.1 || ray.From.Y - hit.Position.Y <= 0.1) return new(null, "OccupiedRayOrigin");
                    if (Math.Abs(hit.Position.X - x) > 0.1 || Math.Abs(hit.Position.Z - z) > 0.1 ||
                        Math.Abs(ray.From.Y - hit.Position.Y - hit.Distance) > 0.02) return new(null, "RayGeometryMismatch");
                    if (Math.Abs(hit.Position.Y - y) > ElevationTolerance) return new(null, "RayElevationMismatch");
                    if (fallback is { } evidence && (Math.Abs(hit.Position.Y - evidence.Y) > ElevationTolerance ||
                        Math.Abs(hit.Position.X - evidence.X) > 0.1 || Math.Abs(hit.Position.Z - evidence.Z) > 0.1))
                        return new(null, "FindGroundRayMismatch");
                    if (hit.Position.Y > 1500) return new(null, "InvalidElevation");
                    if (mode != LandingMode.Strict || previous is { } prior && Math.Abs(prior.Column - y) <= 0.25 &&
                        Math.Abs(prior.Ray.Position.Y - hit.Position.Y) <= 0.25 &&
                        prior.Ray.Material == hit.Material && prior.Ray.Voxel == hit.Voxel)
                        return active() ? new(new(x, Math.Max(y, hit.Position.Y), z), fallback.HasValue ? "ConfirmedAfterFindGround" : "Confirmed") : new(null, "RequestInactive");
                    reason = previous.HasValue ? "SuccessiveReadMismatch" : "AwaitingConfirmation";
                    previous = (y, hit);
                }
                else
                {
                    reason = reply.Reason ?? "RayRefused";
                    if (reason is not ("NotLoaded" or "BudgetExceeded" or "FrameBudget" or "WorldNotReady"))
                        return new(null, reason);
                    if (++budget.Refusals >= MaxTransientRefusals) return new(null, $"TransientRayLimit ({reason})");
                    previous = null;
                }
            }
            else previous = null;
            if (!column.Retry) lastRayReason = reason;
            await nextTick();
        }
        return new(null, reason);
    }
}
