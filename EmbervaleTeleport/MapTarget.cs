namespace EmbervaleTeleport;

internal static class MapTarget
{
    internal static string? Rejection(bool onGround, bool hasHeight, double x, double z,
        bool hasVisibleFrame, bool insideVisibleFrame, bool insideClient, bool allowUnclipped, bool popupOpen)
    {
        if (popupOpen) return "A game or Kiln popup is open.";
        if (!onGround || hasHeight || !Preflight.InMap(x, z)) return "Invalid surface map target.";
        if (!insideClient || !insideVisibleFrame) return "Click was outside the map area.";
        if (!hasVisibleFrame && !allowUnclipped) return "The map frame is unclipped and fallback is disabled.";
        return null;
    }
}
