using Kiln;

namespace EmbervaleTeleport;

public enum MouseHoldModifier { Shift, Ctrl, Alt }

public sealed class EmbervaleTeleportConfig
{
    [Comment("Close the initiating map after the host confirms native movement.")]
    public bool CloseMapOnTeleport { get; set; } = true;

    [Comment("Try the captured native game marker height when the server can validate it.")]
    public bool PreferNativeMarkerHeight { get; set; } = true;

    [Comment("Use the Controller column on Kiln’s Keys page to bind Hold to teleport on the map. B is reserved for cancellation. Off disables controller travel.")]
    public string ControllerActivation { get; set; } = "Pad:RS";

    [Comment("Left mouse teleport hold modifier. Shift, Ctrl or Alt.")]
    public MouseHoldModifier MouseModifier { get; set; } = MouseHoldModifier.Shift;

    [Comment("Move the native mouse menu to Shift+right-click and offer Teleport here on plain right-click.")]
    public bool RebindNativeMenu { get; set; }

    [RequiresRestart]
    [Comment("Allow world-map clicks when Kiln cannot supply a clipped frame. Native widgets may overlap the projected map.")]
    public bool AllowUnclippedMapTargets { get; set; } = true;
}

public sealed class EmbervaleTeleportServerConfig
{
    [Comment("Nearby terrain search radius in metres (0 to 5). Candidate spacing is 2.5 metres.")]
    public int NearbyLandingRadius { get; set; } = 5;

    private LandingMode _mode = LandingMode.Balanced;

    [Comment("Balanced checks a supported patch and one ray. Strict checks a larger footprint and two matching rays. Legacy Relaxed and Minimal map to Balanced.")]
    public LandingMode LandingValidation
    {
        get => _mode;
        set => _mode = value == LandingMode.Strict ? value : LandingMode.Balanced;
    }
}
