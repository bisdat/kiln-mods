using Kiln;

namespace Bisdat.SurvivorWarehouseDiagnostic;

internal sealed record ClientSnapshot(string Status, string Identity, string? Refusal, uint? Generation = null)
{
    public string Availability => Refusal switch
    {
        null => "Available on client",
        "no-client-entity" => "Unloaded on client",
        "no-server-entity" => "No server entity",
        _ => "Client availability unknown"
    };

    public static KilnTask<ClientSnapshot> Dispatch(KilnTasks tasks, Notice m)
    {
        if (!Capabilities.Is("tasks.pool")) throw new InvalidOperationException("Kiln task pool unavailable.");
        return tasks.Run("Read diagnostic survivor", ctx => Task.FromResult(ReadClientWorld(ctx, m)));
    }

    // Only called by KilnTasks.Run. WorldConcurrent checks the actual calling context on hosts as well as joined clients.
    private static ClientSnapshot ReadClientWorld(KilnTaskContext ctx, Notice m)
    {
        ctx.Cancellation.ThrowIfCancellationRequested();
        var entity = WorldConcurrent.Open(new EntityId(m.Entity), WorldKind.Client);
        if (!entity.IsOk)
        {
            bool absent = entity.Status == ReadStatus.Absent && WorldConcurrent.IsPresent(WorldKind.Client);
            return new(entity.Status.ToString(), "unknown", absent ? "no-client-entity" : "client-read-unavailable");
        }
        var template = WorldConcurrent.Template(entity.Value);
        if (!template.IsOk) return new($"template-{template.Status}", "unknown", "client-identity-unverified");
        var matches = Villagers.NpcIdOf(template.Value) == m.Survivor;
        return new("present", matches ? "match" : "mismatch", matches ? null : "client-identity-mismatch", entity.Value.Generation);
    }
}
