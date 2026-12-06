using System.Diagnostics;
using Kiln;

namespace Bisdat.SurvivorWarehouse;

public sealed partial class WarehouseMod
{
    private sealed record PendingRead(Notice Notice, uint World, KilnTask<ClientSnapshot> Work);
    private readonly List<PendingRead> clientReads = new();

    private void StartClientRead(Notice m)
    {
        if (m.Entity == 0)
        {
            ApplyClientRead(m, new("no-server-reference", "unknown", "no-server-entity"));
            return;
        }
        try
        {
            var work = ClientSnapshot.Dispatch(Context.Tasks, m);
            clientReads.Add(new(m, menuWorld, work));
        }
        catch (Exception ex)
        {
            Log.Warn($"SCW cannot dispatch client read op={m.Op} run={m.Run} reason={ex.Message}");
            ApplyClientRead(m, new("dispatch-failed", "unknown", "client-read-unavailable"));
        }
    }

    private void CancelClientReads()
    {
        foreach (var pending in clientReads) pending.Work.Cancel();
        clientReads.Clear();
    }

    // Client-main UI tick, under clientGate. Never waits. The worker returns values and never touches UI or trial state.
    private void PollClientReads()
    {
        for (int i = clientReads.Count - 1; i >= 0; i--)
        {
            var pending = clientReads[i];
            if (!pending.Work.GetAwaiter().IsCompleted) continue;
            clientReads.RemoveAt(i);
            if (pending.World != menuWorld) continue;
            ClientSnapshot snapshot;
            try { snapshot = pending.Work.Result; }
            catch (Exception ex)
            {
                Log.Warn($"SCW client read op={pending.Notice.Op} run={pending.Notice.Run} reason={ex.Message}");
                snapshot = new("read-failed", "unknown", "client-read-unavailable");
            }
            ApplyClientRead(pending.Notice, snapshot);
        }
    }

    private void ApplyClientRead(Notice m, ClientSnapshot snapshot)
    {
        Log.Info($"SCW client op={m.Op} run={m.Run} survivor={m.Survivor:x8} server-entity={m.Entity} client-availability={snapshot.Status} roster-identity={snapshot.Identity} refusal={snapshot.Refusal ?? "none"}");
        if (m.Op == Operation.Row)
        {
            var index = choices.FindIndex(c => c.Id == m.Survivor);
            if (index >= 0) choices[index] = choices[index] with { Generation = snapshot.Refusal == null ? snapshot.Generation : null };
            return;
        }
        if (phase != Phase.Reading || run != m.Run || target?.Id != m.Survivor || targetEntity != m.Entity) return;
        if (snapshot.Refusal != null) { Fail("That survivor is out of reach.", snapshot.Refusal); return; }
        if (snapshot.Generation != target.Generation) { Fail("That survivor has moved. Open the Warehouse again.", "client-generation-changed"); return; }
        try
        {
            if (!Ui.CanOpenEntityScreen(EntityScreenKind.NpcCrafting))
            {
                Fail("Survivor crafting is unavailable.", Ui.EntityScreenUnavailableReason(EntityScreenKind.NpcCrafting));
                return;
            }
            var screen = Ui.Screens.Current;
            if (presentation.Ready(screen, false, Ui.MenuOpen, SourceWorkshop) != true)
            {
                Fail("Close other menus and try again.", "handoff-lost");
                return;
            }
            Log.Info($"SCW native-submit run={run} survivor={m.Survivor:x8} entity={m.Entity}");
            phase = Phase.Opening;
            var entity = new EntityId(m.Entity);
            if (!Ui.EntityScreenNavAvailable)
            {
                Fail("Warehouse navigation is unavailable.", Ui.EntityScreenNavUnavailableReason);
                return;
            }
            if (navigation is { IsOpen: true } owner)
                opening = new(token => owner.SwitchTo(entity, EntityScreenKind.NpcCrafting, token));
            else if (active == null)
            {
                var entries = choices.Select(c => new EntityScreenNavEntry(c.Name)).ToArray();
                firstOpen = new(token => Ui.OpenEntityScreenSession(entity, EntityScreenKind.NpcCrafting,
                    entries, choices.IndexOf(target), token));
            }
            else ResetClient("native-session-ended");
        }
        catch (Exception ex) { Fail("Survivor crafting is unavailable.", ex.Message); }
    }
}
