namespace EmbervaleTeleport;

internal static class LandingColumn
{
    // x varies fastest in Build.TryRead, followed by y, then z. All cells
    // across the character's footprint must offer open sky and near-level ground.
    internal static double? Surface(ReadOnlySpan<ushort> cells, int width, int height, int depth,
        double bottom, double cellSize)
    {
        if (width <= 0 || depth <= 0 || height <= 0 || cells.Length != (long)width * height * depth ||
            !double.IsFinite(bottom) || !double.IsFinite(cellSize) || cellSize <= 0) return null;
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
                // Building material can denote an unpainted block even at zero fill.
                if (material >= 128) return null;
                if (fill == 0) continue;
                if (material == 0 || (height - y - 1) * cellSize < 2.5) return null;
                var surface = bottom + (y + fill / 255.0) * cellSize;
                lowest = Math.Min(lowest, surface);
                highest = Math.Max(highest, surface);
                found = true;
                break;
            }
            if (!found || highest - lowest > 0.5) return null;
        }
        return highest;
    }

    internal static async Task<TerrainPoint?> Resolve(double x, double z, Func<bool> active,
        Func<(bool Ready, double? Y)> read, Func<TerrainRay, TerrainRayReply> cast, Func<Task> nextTick)
    {
        (double Column, TerrainHit Ray)? previous = null;
        while (active())
        {
            var column = read();
            if (column.Ready)
            {
                if (column.Y is not { } y || !double.IsFinite(y)) return null;
                var ray = new TerrainRay(new(x, y + 2.5, z), new(x, y - 1.5, z), 0);
                if (!active()) return null;
                var reply = cast(ray);
                if (reply.Ok)
                {
                    if (reply.Hit is not { } hit || !hit.Position.IsFinite || !double.IsFinite(hit.Distance) ||
                        hit.Distance <= 0.1 || Math.Abs(hit.Position.X - x) > 0.1 || Math.Abs(hit.Position.Z - z) > 0.1 ||
                        Math.Abs(hit.Position.Y - y) > 0.75 || Math.Abs(ray.From.Y - hit.Position.Y - hit.Distance) > 0.02)
                        return null;
                    if (previous is { } prior && Math.Abs(prior.Column - y) <= 0.25 &&
                        Math.Abs(prior.Ray.Position.Y - hit.Position.Y) <= 0.25 &&
                        prior.Ray.Material == hit.Material && prior.Ray.Voxel == hit.Voxel && active())
                        return new TerrainPoint(x, Math.Max(y, hit.Position.Y), z);
                    previous = (y, hit);
                }
                else
                {
                    if (reply.Reason is not ("NotLoaded" or "BudgetExceeded" or "FrameBudget" or "WorldNotReady"))
                        return null;
                    previous = null;
                }
            }
            else previous = null;
            await nextTick();
        }
        return null;
    }
}
