using Kiln;

namespace EmbervaleTeleport;

internal static class TeleportMovement
{
    internal static TerrainPoint Destination(TerrainPoint surface) => surface with { Y = surface.Y + 0.5 };

    internal static MapActionResult Result(ProtectedTeleportResult trip, EntityId player, TerrainPoint destination, TerrainPoint? actual)
    {
        if (trip.Player != player) return MapActionResult.Fail("Protected trip returned a different player.");
        return trip.Outcome switch
        {
            ProtectedTeleportOutcome.Landed when trip.ClientConfirmed && Near(trip.Target) && Near(trip.Position) &&
                actual is { } live && Near(new WorldPosition(live.X, live.Y, live.Z)) => MapActionResult.Done("Protected landing confirmed."),
            ProtectedTeleportOutcome.Landed => MapActionResult.Fail("Arrival at the requested landing could not be confirmed."),
            ProtectedTeleportOutcome.Refused => MapActionResult.Refuse($"Protected teleport refused. {trip.Reason}"),
            ProtectedTeleportOutcome.TimedOut => MapActionResult.Fail($"Protected teleport timed out. {trip.Reason}"),
            ProtectedTeleportOutcome.Recovered => MapActionResult.Fail($"Destination timed out. Recovered to the starting area. {trip.Reason}"),
            _ => MapActionResult.Fail($"Protected teleport ended ({trip.Outcome}). {trip.Reason}"),
        };

        bool Near(WorldPosition position)
        {
            var dx = position.X - destination.X;
            var dy = position.Y - destination.Y;
            var dz = position.Z - destination.Z;
            return dx * dx + dy * dy + dz * dz <= 1;
        }
    }
}
