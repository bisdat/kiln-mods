using System.Text.Json;

namespace EmbervaleTeleport;

// The click position travels separately in Kiln's authenticated map action.
// A marker is an untrusted hint from this click, never a server ground result.
internal sealed record MarkerHint(uint Id, double X, double Z, double? Height)
{
    internal bool Usable(double x, double z) => Preflight.InMap(X, Z) &&
        Height is > 0 and <= 1500 && Math.Pow(X - x, 2) + Math.Pow(Z - z, 2) <= 4;
}

internal sealed record TravelRequest(Guid Id, string Method, MarkerHint? Marker)
{
    internal static TravelRequest? Parse(string? argument)
    {
        if (Guid.TryParseExact(argument, "N", out var id) && id != Guid.Empty)
            return new(id, "legacy", null);
        if (argument is null || argument.Length > 512) return null;
        try
        {
            var request = JsonSerializer.Deserialize<TravelRequest>(argument);
            return request is { Method: "menu" or "hold" } && request.Id != Guid.Empty ? request : null;
        }
        catch (JsonException) { return null; }
    }
}

internal sealed class PendingMapClose<T> where T : struct
{
    private (string Id, uint Session, T Screen)? _pending;
    internal void Arm(string id, uint session, T screen) => _pending = (id, session, screen);
    internal T? Take(string id, uint session)
    {
        if (_pending is not { } p || p.Id != id || p.Session != session) return null;
        _pending = null;
        return p.Screen;
    }
}
