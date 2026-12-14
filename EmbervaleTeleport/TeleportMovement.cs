using Kiln;

namespace EmbervaleTeleport;

internal static class TeleportMovement
{
    // The requested target stays strict. Collision can move a confirmed landing around an obstacle.
    private const double TargetTolerance = 1;
    private const double LandingTolerance = 4;
    private const double VerticalTolerance = 2;
    private const double LiveAgreement = 2;

    internal static TerrainPoint Destination(TerrainPoint surface) => surface with { Y = surface.Y + 0.5 };

    internal static MapActionResult Result(ProtectedTeleportResult trip, EntityId player, TerrainPoint destination, TerrainPoint? actual)
    {
        if (trip.Player != player) return MapActionResult.Fail("Protected trip returned a different player.");
        return trip.Outcome switch
        {
            ProtectedTeleportOutcome.Landed when trip.ClientConfirmed &&
                Within(trip.Target, destination, TargetTolerance) &&
                Within(trip.Position, destination, LandingTolerance) &&
                actual is { } live && Within(new WorldPosition(live.X, live.Y, live.Z), destination, LandingTolerance) &&
                Within(trip.Position, live, LiveAgreement) => MapActionResult.Done("Protected landing confirmed."),
            ProtectedTeleportOutcome.Landed => MapActionResult.Fail("Arrival at the requested landing could not be confirmed."),
            ProtectedTeleportOutcome.Refused => MapActionResult.Refuse($"Protected teleport refused. {trip.Reason}"),
            ProtectedTeleportOutcome.TimedOut => MapActionResult.Fail($"Protected teleport timed out. {trip.Reason}"),
            ProtectedTeleportOutcome.Recovered => MapActionResult.Fail($"Destination timed out. Recovered to the starting area. {trip.Reason}"),
            _ => MapActionResult.Fail($"Protected teleport ended ({trip.Outcome}). {trip.Reason}"),
        };
    }

    private static bool Within(WorldPosition position, TerrainPoint expected, double radius)
    {
        var dx = position.X - expected.X;
        var dy = position.Y - expected.Y;
        var dz = position.Z - expected.Z;
        return System.Math.Abs(dy) <= VerticalTolerance && dx * dx + dy * dy + dz * dz <= radius * radius;
    }
}
