using Kiln;

namespace EmbervaleTeleport;

public sealed class EmbervaleTeleportConfig
{
    [RequiresRestart]
    [Comment("Allow world-map clicks when Kiln cannot supply a clipped frame. Native widgets may overlap the projected map.")]
    public bool AllowUnclippedMapTargets { get; set; } = true;
}

public sealed class EmbervaleTeleportServerConfig
{
    private LandingMode _mode = LandingMode.Relaxed;

    [Comment("Relaxed checks a small terrain patch and a ground ray. Strict requires the v0.1.5 level footprint and two matching rays. Minimal checks only center terrain elevation and one ground ray.")]
    public LandingMode LandingValidation
    {
        get => _mode;
        set => _mode = Enum.IsDefined(value) ? value : LandingMode.Relaxed;
    }
}
