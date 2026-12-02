namespace EmbervaleTeleport;

public enum LandingMode { Relaxed, Strict, Minimal }

internal readonly record struct ColumnReading(double? Y, string Reason, bool Retry = false);

internal readonly record struct LandingResult(TerrainPoint? Point, string Reason);

internal static class LandingColumn
{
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
    internal static ColumnReading ReadCenter(LandingMode mode, int bottom, ref int top,
        Func<int, int, ColumnReading> readBand, Func<double, ColumnReading> readPatch)
    {
        var low = Math.Max(bottom, top - BandCells);
        var center = readBand(low, top - low);
        if (center.Reason == "MissingSupport" && low > bottom)
        {
            top = low;
            return new(null, "ScanningColumn", true);
        }
        if (center.Y is not { } y || mode == LandingMode.Minimal) return center;
        var footprint = readPatch(y);
        return footprint.Y.HasValue ? center : footprint;
    }

    internal static async Task<LandingResult> Resolve(LandingMode mode, double x, double z, Func<bool> active,
        Func<ColumnReading> read, Func<TerrainRay, TerrainRayReply> cast, Func<Task> nextTick)
    {
        if (!Preflight.InMap(x, z)) return new(null, "InvalidCoordinates");
        (double Column, TerrainHit Ray)? previous = null;
        var reason = "RequestInactive";
        while (active())
        {
            var column = read();
            reason = column.Reason;
            if (!column.Retry)
            {
                if (column.Y is not { } y) return new(null, reason);
                if (!double.IsFinite(y) || y is < 0 or > 1500) return new(null, "InvalidElevation");
                var ray = new TerrainRay(new(x, y + 2.5, z), new(x, y - 1.5, z), 0);
                if (!active()) return new(null, "RequestInactive");
                var reply = cast(ray);
                if (reply.Ok)
                {
                    if (reply.Hit is not { } hit) return new(null, "RayMiss");
                    if (!hit.Position.IsFinite || !double.IsFinite(hit.Distance)) return new(null, "InvalidRayHit");
                    if (hit.Distance <= 0.1 || ray.From.Y - hit.Position.Y <= 0.1) return new(null, "OccupiedRayOrigin");
                    if (Math.Abs(hit.Position.X - x) > 0.1 || Math.Abs(hit.Position.Z - z) > 0.1 ||
                        Math.Abs(ray.From.Y - hit.Position.Y - hit.Distance) > 0.02) return new(null, "RayGeometryMismatch");
                    if (Math.Abs(hit.Position.Y - y) > 0.75) return new(null, "RayElevationMismatch");
                    if (hit.Position.Y > 1500) return new(null, "InvalidElevation");
                    if (mode != LandingMode.Strict || previous is { } prior && Math.Abs(prior.Column - y) <= 0.25 &&
                        Math.Abs(prior.Ray.Position.Y - hit.Position.Y) <= 0.25 &&
                        prior.Ray.Material == hit.Material && prior.Ray.Voxel == hit.Voxel)
                        return active() ? new(new(x, Math.Max(y, hit.Position.Y), z), "Confirmed") : new(null, "RequestInactive");
                    reason = previous.HasValue ? "SuccessiveReadMismatch" : "AwaitingConfirmation";
                    previous = (y, hit);
                }
                else
                {
                    reason = reply.Reason ?? "RayRefused";
                    if (reason is not ("NotLoaded" or "BudgetExceeded" or "FrameBudget" or "WorldNotReady"))
                        return new(null, reason);
                    previous = null;
                }
            }
            else previous = null;
            await nextTick();
        }
        return new(null, reason);
    }
}
