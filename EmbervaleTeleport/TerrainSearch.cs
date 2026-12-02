namespace EmbervaleTeleport;

internal readonly record struct TerrainRay(TerrainPoint From, TerrainPoint To, byte Realm);
internal readonly record struct TerrainHit(TerrainPoint Position, double Distance, uint Material, ushort Voxel);
internal readonly record struct TerrainRayReply(bool Ok, string? Reason, TerrainHit? Hit = null);
internal readonly record struct TerrainRayReading(TerrainRay Ray, TerrainRayReply Reply, TerrainRayState State, TerrainRayPurpose Purpose);

internal enum TerrainRayPurpose { Boundary, Scan, Seam, Confirmation }
internal enum TerrainRayState { Clear, Surface, OccupiedOrigin, NotLoaded, OutOfGrid, Budget, NotReady, Refused, InvalidHit }
internal enum TerrainSearchStatus { Confirmed, ClearColumn, OccupiedOrigin, OutOfGrid, Unresolved, Inconsistent, LoadRefused, Deadline, RayLimit, Cancelled }
internal readonly record struct TerrainSearchResult(TerrainSearchStatus Status, TerrainPoint? Surface = null);

internal sealed class TerrainSearch(
    double x, double z, double anchorY, double maxRayLength, TimeSpan budget, Func<long> clock,
    Func<bool> current, Func<Task> nextTick, Func<TerrainRay, TerrainRayReply> cast,
    Func<TerrainRay, bool?> requestTiles, Action<TerrainRayReading> record)
{
    internal const double LowerY = -200;
    internal const double UpperY = 1500;
    private const byte Realm = 0;
    private const double BoundaryTolerance = 0.01;
    private const double BoundaryProbeLength = 0.125;
    private const double MinimumHitDistance = 0.1;
    private const int MaxRays = 96;

    private readonly long _started = clock();
    private int _rays;
    private TerrainSearchStatus _stopped;

    internal async Task<TerrainSearchResult> Run()
    {
        var ceiling = UpperY;
        var floor = LowerY;
        var upperProbe = await Read(Ray(ceiling, ceiling - BoundaryProbeLength), TerrainRayPurpose.Boundary);
        if (upperProbe is null) return new(_stopped);
        if (upperProbe.Value.State == TerrainRayState.OutOfGrid)
        {
            if (!double.IsFinite(anchorY)) return new(TerrainSearchStatus.OutOfGrid);
            var anchor = Math.Clamp(anchorY, LowerY + BoundaryProbeLength, UpperY - BoundaryProbeLength);
            var probe = await Read(Ray(anchor, anchor - BoundaryProbeLength), TerrainRayPurpose.Boundary);
            if (probe is null) return new(_stopped);
            if (!InBounds(probe.Value.State)) return new(BoundaryFailure(probe.Value.State));
            var edge = await FindEdge(anchor, ceiling, upper: true);
            if (edge is null) return new(_stopped);
            ceiling = edge.Value;
        }
        else if (!InBounds(upperProbe.Value.State))
        {
            return new(BoundaryFailure(upperProbe.Value.State));
        }

        var top = ceiling;
        while (top - floor > BoundaryTolerance)
        {
            var bottom = Math.Max(floor, top - maxRayLength);
            var reading = await Read(Ray(top, bottom), TerrainRayPurpose.Scan);
            if (reading is null) return new(_stopped);
            if (reading.Value.State == TerrainRayState.OutOfGrid)
            {
                // The origin was already shown to be in the ray grid. Find the
                // lower endpoint from inside the same vertical interval.
                var edge = await FindEdge(top, bottom, upper: false);
                if (edge is null) return new(_stopped);
                if (top - edge.Value <= BoundaryProbeLength || edge.Value <= floor)
                    return new(TerrainSearchStatus.OutOfGrid);
                floor = edge.Value;
                continue;
            }
            if (reading.Value.State == TerrainRayState.Clear)
            {
                top = bottom;
                continue;
            }
            if (reading.Value.State == TerrainRayState.OccupiedOrigin && top < ceiling)
            {
                // Re-enter the seam from the already scanned band above it.
                reading = await Read(Ray(Math.Min(ceiling, top + 2), Math.Max(floor, top - 2)), TerrainRayPurpose.Seam);
                if (reading is null) return new(_stopped);
                if (reading.Value.State == TerrainRayState.Clear) return new(TerrainSearchStatus.Inconsistent);
            }
            if (reading.Value.State == TerrainRayState.OccupiedOrigin)
                return new(TerrainSearchStatus.OccupiedOrigin);
            if (reading.Value.State != TerrainRayState.Surface)
                return new(BoundaryFailure(reading.Value.State));

            var first = reading.Value.Reply.Hit!.Value;
            var confirmation = await Read(reading.Value.Ray, TerrainRayPurpose.Confirmation);
            if (confirmation is null) return new(_stopped);
            if (confirmation.Value.State != TerrainRayState.Surface)
                return new(confirmation.Value.State is TerrainRayState.Clear or TerrainRayState.OccupiedOrigin
                    ? TerrainSearchStatus.Inconsistent : BoundaryFailure(confirmation.Value.State));
            var second = confirmation.Value.Reply.Hit!.Value;
            if (Math.Abs(first.Position.Y - second.Position.Y) > 0.25 ||
                first.Material != second.Material || first.Voxel != second.Voxel)
                return new(TerrainSearchStatus.Inconsistent);
            return new(TerrainSearchStatus.Confirmed, second.Position);
        }
        return new(TerrainSearchStatus.ClearColumn);
    }

    private TerrainRay Ray(double from, double to) =>
        new(new TerrainPoint(x, from, z), new TerrainPoint(x, to, z), Realm);

    private async Task<double?> FindEdge(double inside, double outside, bool upper)
    {
        // The ray grid is a convex box. One verified interior point and one
        // out-of-grid point at this X/Z bracket its edge on this side.
        while (Math.Abs(inside - outside) > BoundaryTolerance)
        {
            var middle = (inside + outside) / 2;
            var probe = Ray(middle, middle + (upper ? -BoundaryProbeLength : BoundaryProbeLength));
            var reading = await Read(probe, TerrainRayPurpose.Boundary);
            if (reading is null) return null;
            if (reading.Value.State == TerrainRayState.OutOfGrid) outside = middle;
            else if (InBounds(reading.Value.State)) inside = middle;
            else
            {
                _stopped = BoundaryFailure(reading.Value.State);
                return null;
            }
        }
        return inside;
    }

    private async Task<TerrainRayReading?> Read(TerrainRay ray, TerrainRayPurpose purpose)
    {
        var requested = false;
        if (_rays > 0) await nextTick();
        while (CanContinue())
        {
            if (_rays >= MaxRays)
            {
                _stopped = TerrainSearchStatus.RayLimit;
                return null;
            }
            _rays++;
            var reply = cast(ray);
            var state = Classify(ray, reply);
            var reading = new TerrainRayReading(ray, reply, state, purpose);
            record(reading);

            if (state == TerrainRayState.NotLoaded && purpose != TerrainRayPurpose.Boundary)
            {
                if (!requested)
                {
                    requested = true;
                    // Polling Build.IsLoaded explicitly requests missing tiles,
                    // with a world/session check before every poll.
                    while (CanContinue())
                    {
                        var ready = requestTiles(ray);
                        if (ready is null)
                        {
                            _stopped = TerrainSearchStatus.LoadRefused;
                            return null;
                        }
                        if (ready.Value) break;
                        await nextTick();
                    }
                    if (!CanContinue()) return null;
                }
            }
            else if (state is not (TerrainRayState.Budget or TerrainRayState.NotReady))
            {
                return reading;
            }
            await nextTick();
        }
        return null;
    }

    private bool CanContinue()
    {
        if (!current()) _stopped = TerrainSearchStatus.Cancelled;
        else if (clock() - _started >= budget.TotalMilliseconds) _stopped = TerrainSearchStatus.Deadline;
        else return true;
        return false;
    }

    private static bool InBounds(TerrainRayState state) =>
        state is TerrainRayState.Clear or TerrainRayState.Surface or TerrainRayState.OccupiedOrigin or TerrainRayState.NotLoaded;

    private static TerrainSearchStatus BoundaryFailure(TerrainRayState state) =>
        state == TerrainRayState.OutOfGrid ? TerrainSearchStatus.OutOfGrid : TerrainSearchStatus.Unresolved;

    private static TerrainRayState Classify(TerrainRay ray, TerrainRayReply reply)
    {
        if (!reply.Ok)
            return reply.Reason switch
            {
                "NotLoaded" => TerrainRayState.NotLoaded,
                "OutOfGrid" => TerrainRayState.OutOfGrid,
                "BudgetExceeded" or "FrameBudget" => TerrainRayState.Budget,
                "WorldNotReady" => TerrainRayState.NotReady,
                "InvalidHit" => TerrainRayState.InvalidHit,
                _ => TerrainRayState.Refused,
            };
        if (reply.Hit is not { } hit) return TerrainRayState.Clear;
        var along = Math.Abs(hit.Position.Y - ray.From.Y);
        if (!hit.Position.IsFinite || !double.IsFinite(hit.Distance) || hit.Distance < 0 ||
            Math.Abs(hit.Position.X - ray.From.X) > 0.1 || Math.Abs(hit.Position.Z - ray.From.Z) > 0.1 ||
            hit.Position.Y < Math.Min(ray.From.Y, ray.To.Y) - 0.01 ||
            hit.Position.Y > Math.Max(ray.From.Y, ray.To.Y) + 0.01 || Math.Abs(hit.Distance - along) > 0.02)
            return TerrainRayState.InvalidHit;
        return hit.Distance <= MinimumHitDistance || along <= MinimumHitDistance
            ? TerrainRayState.OccupiedOrigin : TerrainRayState.Surface;
    }
}
