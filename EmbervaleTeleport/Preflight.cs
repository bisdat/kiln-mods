namespace EmbervaleTeleport;

internal enum PreflightResult
{
    SurfaceValidated,
    Unavailable,
    Stale,
    Refused,
    TerrainTimeout,
    NoSurface,
    InvalidSurface,
}

internal readonly record struct TerrainPoint(double X, double Y, double Z)
{
    internal bool IsFinite => double.IsFinite(X) && double.IsFinite(Y) && double.IsFinite(Z);
}

internal readonly record struct TerrainCheck(PreflightResult Status, TerrainPoint? Surface = null);

internal static class Preflight
{
    // This prototype accepts the nonnegative map quadrant, with Kiln's native
    // teleport ceiling as a conservative upper limit, independent of client claims.
    internal static bool InMap(double x, double z) =>
        double.IsFinite(x) && x is >= 0 and <= 12_000 &&
        double.IsFinite(z) && z is >= 0 and <= 12_000;

    internal static async Task<TerrainCheck> Resolve(
        double x, double z, Func<bool> current, Func<bool> allowed, Func<bool> available,
        Func<TimeSpan> timeLeft, Func<TimeSpan, Task<TerrainPoint?>> ground)
    {
        var check = Check(current, allowed, available);
        if (check != PreflightResult.SurfaceValidated) return new(check);
        var remaining = timeLeft();
        if (remaining <= TimeSpan.Zero) return new(PreflightResult.TerrainTimeout);

        // Allow time to send the result and bound the work even if Kiln's request
        // budget becomes longer. Recheck on return even when terrain appears.
        var budget = TimeSpan.FromMilliseconds(Math.Min(4_000, remaining.TotalMilliseconds / 2));
        if (budget <= TimeSpan.Zero) return new(PreflightResult.TerrainTimeout);
        var started = Environment.TickCount64;
        var surface = await ground(budget);
        check = Check(current, allowed, available);
        if (check != PreflightResult.SurfaceValidated) return new(check);
        if (timeLeft() <= TimeSpan.Zero || Environment.TickCount64 - started >= budget.TotalMilliseconds)
            return new(PreflightResult.TerrainTimeout);
        if (surface is not { } hit) return new(PreflightResult.NoSurface);
        if (!InMap(hit.X, hit.Z) || !double.IsFinite(hit.Y) || hit.Y is < -200 or > 1_500 ||
            Math.Abs(hit.X - x) > 0.1 || Math.Abs(hit.Z - z) > 0.1)
            return new(PreflightResult.InvalidSurface);
        return new(PreflightResult.SurfaceValidated, hit);
    }

    internal const double ProbeAbove = 2;
    internal const double ProbeLength = 4;

    // Verify the candidate with a short ray whose endpoints differ from the
    // map resolver's 256 m segments. A hit at the ray origin proves no surface.
    internal static bool ConfirmsSurface(TerrainPoint candidate, TerrainPoint hit, double distance) =>
        InMap(hit.X, hit.Z) && hit.IsFinite && hit.Y is >= -200 and <= 1_500 &&
        Math.Abs(hit.X - candidate.X) <= 0.1 && Math.Abs(hit.Z - candidate.Z) <= 0.1 &&
        Math.Abs(hit.Y - candidate.Y) <= 0.25 &&
        distance is > 0.1 and < ProbeLength &&
        Math.Abs(distance - (candidate.Y + ProbeAbove - hit.Y)) <= 0.1;

    private static PreflightResult Check(Func<bool> current, Func<bool> allowed, Func<bool> available)
    {
        if (!available()) return PreflightResult.Unavailable;
        if (!current()) return PreflightResult.Stale;
        return allowed() ? PreflightResult.SurfaceValidated : PreflightResult.Refused;
    }
}
