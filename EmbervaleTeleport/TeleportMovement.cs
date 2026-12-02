namespace EmbervaleTeleport;

internal readonly record struct NativeArrival(bool Moved, bool TimedOut, bool Unexpected,
    bool SameEntity, TerrainPoint Position);

internal enum MovementResult
{
    Arrived,
    NativeFailed,
    NativeTimedOut,
    ArrivalUnverified,
}

internal enum SustainedArrival
{
    Confirmed,
    RolledBack,
    Drifted,
    Unverified,
    SessionChanged,
}

internal static class TeleportMovement
{
    private static readonly int[] ObservationTimesMs = [100, 500, 1000, 2000, 3000];
    private const double ArrivalRadius = 1;
    private const double ReturnRadius = 5;

    // Place the character slightly above the voxel hit rather than inside it.
    internal static TerrainPoint Destination(TerrainPoint surface) => surface with { Y = surface.Y + 0.5 };

    internal static MovementResult Verify(TerrainPoint destination, NativeArrival native, TerrainPoint? actual)
    {
        if (native.TimedOut) return MovementResult.NativeTimedOut;
        if (!native.Moved) return MovementResult.NativeFailed;
        if (native.Unexpected || !native.SameEntity || !Near(destination, native.Position) ||
            actual is not { } position || !Near(destination, position))
            return MovementResult.ArrivalUnverified;
        return MovementResult.Arrived;
    }

    internal static async Task<SustainedArrival> Observe(
        TerrainPoint start, TerrainPoint destination, Func<bool> current, Func<TerrainPoint?> read,
        Func<long> elapsed, Func<Task> nextTick, Action<int, long, TerrainPoint?> observed)
    {
        var outcome = SustainedArrival.Confirmed;
        // The game's emergency return can be nearby rather than on the exact
        // starting coordinate. Require disjoint start and arrival regions.
        const double distinctDistance = ArrivalRadius + ReturnRadius;
        var distinctStart = DistanceSquared(destination, start) > distinctDistance * distinctDistance;
        foreach (var due in ObservationTimesMs)
        {
            while (current() && elapsed() < due)
                await nextTick();
            if (!current()) return SustainedArrival.SessionChanged;

            var age = elapsed();
            // A hitch can skip a sample. One late read cannot stand in for several observations.
            var point = age <= due + 250 ? read() : null;
            observed(due, age, point);

            if (point is not { IsFinite: true } position)
            {
                if (outcome == SustainedArrival.Confirmed) outcome = SustainedArrival.Unverified;
                continue;
            }
            if (Near(destination, position)) continue;
            if (distinctStart && DistanceSquared(start, position) <= ReturnRadius * ReturnRadius) outcome = SustainedArrival.RolledBack;
            else if (outcome != SustainedArrival.RolledBack) outcome = SustainedArrival.Drifted;
        }
        return current() ? outcome : SustainedArrival.SessionChanged;
    }

    private static bool Near(TerrainPoint destination, TerrainPoint position) =>
        DistanceSquared(destination, position) <= ArrivalRadius * ArrivalRadius;

    private static double DistanceSquared(TerrainPoint destination, TerrainPoint position)
    {
        var dx = position.X - destination.X;
        var dy = position.Y - destination.Y;
        var dz = position.Z - destination.Z;
        // Match Kiln's one-metre native off-target threshold. NaN and infinity fail the comparison.
        return dx * dx + dy * dy + dz * dz;
    }
}
