using System.Text.Json;

namespace EmbervaleTeleport;

// The click position travels separately in Kiln's authenticated map action.
// A marker is an untrusted hint from this click, never a server ground result.
internal sealed record MarkerHint(uint Id, double X, double Z, double? Height, double Tolerance = 2)
{
    internal bool Usable(double x, double z) => Preflight.InMap(X, Z) &&
        Height is > 0 and <= 1500 && Tolerance is > 0 and <= 24 &&
        Math.Pow(X - x, 2) + Math.Pow(Z - z, 2) <= Tolerance * Tolerance;

    internal static double SelectionRadius(double metresPerPixel) =>
        double.IsFinite(metresPerPixel) && metresPerPixel > 0 ? Math.Clamp(14 * metresPerPixel, 2, 24) : 2;
}

internal sealed record TravelRequest(Guid Id, string Method, MarkerHint? Marker)
{
    internal const string Action = "teleport-protected-v18";
    internal const string PreviousAction = "teleport-landing-v17";
    internal const string DiagnosticAction = "teleport-here";
    internal const string LegacyAction = "teleport-landing-v15";

    internal static string RefusalMessage(string? reason) =>
        reason == $"this server has no map action embervale-teleport:{Action} (is the mod installed on it?)"
            ? "This action requires Embervale Teleport 0.1.8-protected.1 on the server."
            : reason ?? "The request was refused.";

    internal static TravelRequest? Parse(string action, string? argument)
    {
        if (action is LegacyAction or DiagnosticAction)
            return Guid.TryParseExact(argument, "N", out var id) && id != Guid.Empty ? new(id, "legacy", null) : null;
        if (action is not (Action or PreviousAction) || argument is null || argument.Length > 512) return null;
        try
        {
            var request = JsonSerializer.Deserialize<TravelRequest>(argument);
            return request is { Method: "menu" or "hold" or "controller" } && request.Id != Guid.Empty ? request : null;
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
