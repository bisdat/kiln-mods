using System.Diagnostics;
using Kiln;

namespace Bisdat.SurvivorWarehouse;

public sealed partial class WarehouseMod
{
    private sealed class MenuSession(string token)
    {
        public readonly string Token = token;
        private uint lastSelection;
        public bool TakeSelection(string request)
        {
            if (!request.StartsWith(Token + "/", StringComparison.Ordinal) ||
                !uint.TryParse(request.AsSpan(Token.Length + 1), out uint serial) || serial <= lastSelection)
                return false;
            lastSelection = serial;
            return true;
        }
    }

    private readonly Dictionary<EntityId, MenuSession> sessions = new();
    private uint serverSessionWorld;

    private void CheckServerWorld()
    {
        var world = Client.ServerWorldSession;
        if (world == serverSessionWorld) return;
        sessions.Clear();
        trials.Clear();
        serverSessionWorld = world;
    }

    private void HandleMenu(EntityId player, MenuAsk ask)
    {
        Game.AssertTickThread();
        CheckServerWorld();
        void Reject(string reason)
        {
            Log.Info($"SCW menu-refused action={ask.Action} player={player} token={ask.Token} reason={reason}");
            Send(player, new(Operation.Error, ask.Token, 0, 0, reason));
        }
        try
        {
            if (player.IsNone || Players.Find(player) == null) return;
            if (ask.Action == MenuAction.Finish)
            {
                if (sessions.GetValueOrDefault(player)?.Token == ask.Token)
                {
                    sessions.Remove(player);
                    if (Current(player) is { } finished) FinishTrial(player, finished, false, 0);
                }
                return;
            }
            if (!Commands.IsAdmin(CommandSource.ForPlayer(player))) { Reject("Warehouse access is restricted on this server."); return; }
            if (Bases.Of(player) == null) { Reject("Enter a flame base to open the Warehouse."); return; }
            if (ask.Action == MenuAction.List && Guid.TryParseExact(ask.Token, "N", out _))
            {
                if (sessions.GetValueOrDefault(player)?.Token == ask.Token) return;
                if (Current(player) is { } old) FinishTrial(player, old, false, 0);
                sessions[player] = new(ask.Token);
                SendRoster(player, ask.Token);
            }
            else if (ask.Action == MenuAction.Select && sessions.TryGetValue(player, out var session) &&
                     session.TakeSelection(ask.Token))
            {
                var npc = Survivors.Find(new SurvivorId(ask.Value));
                var row = Knowledge.Npcs.FirstOrDefault(r => r.NpcId == ask.Value);
                if (npc == null || !CraftingSurvivor(npc, row))
                { Reject("That survivor is unavailable."); return; }
                if (Current(player) is { } previous) FinishTrial(player, previous, false, 0);
                BeginTrial(player, npc, 0, ask.Token, true);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"SCW menu error action={ask.Action} reason={ex.Message}");
            Reject("Survivor crafting is unavailable. Try again.");
        }
    }

    private static bool CraftingSurvivor(SurvivorInfo npc, KnowledgeNpc? row) =>
        row != null && row.NpcId == npc.Id.Value && row.Unlocked != false &&
        PrimarySurvivor.Eligible(npc.Unlocked, npc.BaseId, row.Workshop, row.CraftingAssistant, row.DebugName);

    private void SendRoster(EntityId player, string token)
    {
        var catalogue = Knowledge.Npcs.ToDictionary(n => n.NpcId);
        var bases = Bases.All;
        uint count = 0;
        foreach (var npc in Survivors.List())
        {
            catalogue.TryGetValue(npc.Id.Value, out var row);
            Log.Info($"SCW roster query={token} {Describe(player, npc, row)}");
            if (!CraftingSurvivor(npc, row)) continue;
            var home = bases.FirstOrDefault(b => b.Id.Value == npc.BaseId || b.Altars.Any(a => a.Id.Value == npc.BaseId));
            var label = home?.Name ?? (home != null ? $"Base {home.Index}" : npc.BaseId.HasValue ? "Assigned (name unknown)" : "Unknown");
            var fallback = DisplayNames.FromDebugName(row!.DebugName);
            Send(player, new(Operation.Row, token, npc.Id.Value, npc.Entity.Value, label[..Math.Min(label.Length, 120)],
                Detail: fallback[..Math.Min(fallback.Length, 120)], NameTag: row.NameTag, Workshop: row.Workshop));
            count++;
        }
        Send(player, new(Operation.RosterReady, token, count, 0, ""));
    }

    private void ReadRow(Notice m)
    {
        var name = Professions.Label(m.Workshop, Content.Text);
        choices.Add(new(m.Survivor, string.IsNullOrWhiteSpace(name) ? m.Detail : name, m.Workshop, m.Entity));
        StartClientRead(m);
    }

    private bool SendMenu(MenuAsk ask)
    {
        var player = Client.LocalPlayer;
        if (!Client.IsHosting) return channel.SendToServer(ask);
        var world = Client.ServerWorldSession;
        Context.Scheduler.Post(() => { if (!unloaded && world == Client.ServerWorldSession) HandleMenu(player, ask); });
        return true;
    }
}
