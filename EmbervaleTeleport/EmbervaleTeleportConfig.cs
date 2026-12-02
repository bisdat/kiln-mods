using Kiln;

namespace EmbervaleTeleport;

public sealed class EmbervaleTeleportConfig
{
    [RequiresRestart]
    [Comment("Allow world-map clicks when Kiln cannot supply a clipped frame. Native widgets may overlap the projected map.")]
    public bool AllowUnclippedMapTargets { get; set; } = true;
}
