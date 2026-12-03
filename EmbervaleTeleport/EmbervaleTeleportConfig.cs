using Kiln;

namespace EmbervaleTeleport;

public sealed class EmbervaleTeleportConfig
{
    [Comment("Close the initiating map after the host confirms native movement.")]
    public bool CloseMapOnTeleport { get; set; } = true;

    [Comment("Try the captured native game marker height when the server can validate it.")]
    public bool PreferNativeMarkerHeight { get; set; } = true;

    [RequiresRestart]
    [Comment("Allow world-map clicks when Kiln cannot supply a clipped frame. Native widgets may overlap the projected map.")]
    public bool AllowUnclippedMapTargets { get; set; } = true;
}

public sealed class EmbervaleTeleportServerConfig
{
    private LandingMode _mode = LandingMode.Balanced;

    [Comment("Balanced checks a supported patch and one ray. Strict checks a larger footprint and two matching rays. Legacy Relaxed and Minimal map to Balanced.")]
    public LandingMode LandingValidation
    {
        get => _mode;
        set => _mode = value == LandingMode.Strict ? value : LandingMode.Balanced;
    }
}
