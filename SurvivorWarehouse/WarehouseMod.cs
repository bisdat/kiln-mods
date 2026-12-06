using System.Diagnostics;
using System.Globalization;
using Kiln;

namespace Bisdat.SurvivorWarehouse;

public sealed partial class WarehouseMod : Mod
{
    private sealed class Trial(string run, SurvivorInfo npc, uint item, uint world, Readiness start, ulong step)
    {
        public readonly string Run = run;
        public readonly SurvivorInfo Npc = npc;
        public readonly uint Item = item, World = world;
        public readonly Evidence Evidence = new();
        public readonly Coverage Coverage = new(start, step);
        public readonly uint? Generation = GenerationOf(npc.Entity);
        public readonly long Started = Stopwatch.GetTimestamp();
        public readonly Dictionary<EntityId, string> Sources = new();
        public readonly Dictionary<EntityId, long?> Before = new();
        public readonly Dictionary<EntityId, Dictionary<uint, long>?> BeforeItems = new();
    }

    private readonly Dictionary<EntityId, Trial> trials = new();
    private readonly List<IDisposable> handles = new();
    private ulong serverStep;
    private NetChannel channel = null!;
    private bool observingPre, observingPost;


    public override void OnLoad()
    {
        channel = Network.Channel("survivor-warehouse:probe", "5", required: false)
            .Register<Notice>((m, _) => QueueClient(m), NetDirection.ToClient)
            .Register<MenuAsk>((m, ctx) => HandleMenu(ctx.Player, m), NetDirection.ToServer)
            .Register<OpenAsk>((m, ctx) => AuthorizeOpen(ctx.Player, m), NetDirection.ToServer);
        handles.Add(channel);
        Context.Tick.Pre += SampleCoverage;
        handles.Add(Events.On<PlayerLeftEvent>(e => { sessions.Remove(e.Player.Entity); InterruptTrial(e.Player.Entity, "player-left"); }));
        handles.Add(Events.On<TeleportedEvent>(e => LeaveWarehouse(e.Entity, "teleport")));
        handles.Add(Events.On<EntityDeathEvent>(e => LeaveWarehouse(e.Victim, "death")));
        if (Client.Available && Client.IsClient && Ui.Available)
        {
            handles.Add(KeyInput.Listen(OnInput, KeyListenFlags.Own | KeyListenFlags.Pad));
            Ui.Screens.UiTick += ObserveUi;
            Ui.Frame += SampleHandoff;
            handles.Add(KeyBindings.Register("survivor-warehouse.open", "NumpadSubtract", ShowMenu,
                "Open Survivor Crafting Warehouse", "Survivor Crafting Warehouse"));
            padOpen = KeyBindings.Register("survivor-warehouse.open-pad", "None", null,
                "Open Warehouse (controller)", "Survivor Crafting Warehouse");
            // Keys stores the chord. The owning listener decides synchronously on the current HUD.
            padOpen.Consume = false;
            handles.Add(padOpen);
            ReadPreference();
        }
    }

    private void LeaveWarehouse(EntityId player, string reason)
    {
        if (sessions.Remove(player, out var session))
            Send(player, new(Operation.End, session.Token, 0, 0, reason));
        InterruptTrial(player, reason);
    }

    private void EnsureObservers()
    {
        if (!observingPre)
        {
            try
            {
                handles.Add(Events.On<CraftEvent>(OnCraft, EventPriority.Monitor, receiveCanceled: true));
                observingPre = true;
            }
            catch (Exception ex) { Log.Warn($"SCW pre observer unavailable: {ex.Message}"); }
        }
        if (!observingPost)
        {
            try
            {
                handles.Add(Events.On<ItemCraftedEvent>(OnResult, EventPriority.Monitor));
                observingPost = true;
            }
            catch (Exception ex) { Log.Warn($"SCW post observer unavailable: {ex.Message}"); }
        }
    }

    private void BeginTrial(EntityId player, SurvivorInfo npc, uint item, string run, bool automatic)
    {
        var id = npc.Id.Value;
        EnsureObservers();
        var readiness = ReadObservers();
        var trial = new Trial(run, npc, item, Client.ServerWorldSession, readiness, serverStep);
        var definition = Knowledge.Npcs.FirstOrDefault(n => n.NpcId == id);
        Log.Info($"SCW begin run={trial.Run} {Describe(player, npc, definition)} recipes={Capabilities.Is("gameplay.recipes")} generation={trial.Generation} observer-start={readiness}");
        if (automatic || item != 0)
        {
            try { CaptureSources(player, trial); }
            catch (Exception ex) { Log.Warn($"SCW inventory coverage incomplete run={trial.Run}: {ex.Message}"); }
        }
        trials[player] = trial;
        Send(player, new(Operation.Begin, trial.Run, id, npc.Entity.Value, automatic ? "selected" : "developer"));
    }

    private void FinishTrial(EntityId player, Trial trial, bool blocked, uint blockedRecipe)
    {
        trials.Remove(player);

        var e = trial.Evidence;
        var readiness = ReadObservers();
        var continuous = trial.Coverage.Through(serverStep, readiness);
        var end = $"SCW end run={trial.Run} outcome={e.Outcome(blocked, continuous, continuous)} observer-end={readiness} continuous-sampled-coverage={continuous} samples={trial.Coverage.Samples} result-without-matching-request={e.UnpairedResults} identity-unconfirmed={e.UnconfirmedIdentity} requests={e.Requests} cancelled={e.Cancelled} success={e.Successes} rejected={e.Failures} other-station-events={e.OtherStationEvents} reported-ui-blocked={blocked}";
        if (blockedRecipe != 0) Log.Info($"SCW tester-recipe run={trial.Run} recipe={blockedRecipe:x8} {Recipe(blockedRecipe)}");
        Log.Info(end);
        Send(player, new(Operation.End, trial.Run, 0, 0, e.Summary(blocked, continuous)));
        foreach (var (source, label) in trial.Sources)
        {
            if (trial.Item == 0)
            {
                var afterItems = InventoryCounts(source, source == player);
                trial.BeforeItems.TryGetValue(source, out var beforeItems);
                if (afterItems == null || beforeItems == null)
                    Log.Info($"SCW delta run={trial.Run} source={label}/{source} coverage=unknown");
                else
                    foreach (var item in beforeItems.Keys.Union(afterItems.Keys))
                        if (beforeItems.GetValueOrDefault(item) != afterItems.GetValueOrDefault(item))
                            Log.Info($"SCW delta run={trial.Run} source={label}/{source} item={item:x8} before={beforeItems.GetValueOrDefault(item)} after={afterItems.GetValueOrDefault(item)}");
                continue;
            }
            var after = Quantity(source, trial.Item, source == player);
            var before = trial.Before.GetValueOrDefault(source);
            Log.Info($"SCW delta run={trial.Run} source={label}/{source} item={trial.Item:x8} before={Number(before)} after={Number(after)} delta={Number(after - before)}");
        }
    }

    private static string Number(long? n) => n?.ToString() ?? "unknown";
    private static string Base(EntityId entity) => entity.IsNone ? "no-entity" : Bases.Of(entity)?.Id.ToString() ?? "none";
    private static string Describe(EntityId player, SurvivorInfo npc, KnowledgeNpc? row) =>
        $"survivor={npc.Id.Value:x8} name={npc.DebugName} unlocked={npc.Unlocked} registry-unlocked={row?.Unlocked?.ToString() ?? "unknown"} workshop={row?.Workshop.ToString("x8") ?? "unknown"} assistant={row?.CraftingAssistant.ToString() ?? "unknown"} server-entity={npc.Entity.Value} server-live={!npc.Entity.IsNone} home={npc.Home} home-base={npc.BaseId?.ToString() ?? "unresolved"} physical-base={Base(npc.Entity)} player-base={Base(player)}";

    private Trial? Current(EntityId player)
    {
        if (!trials.TryGetValue(player, out var trial)) return null;
        if (trial.World == Client.ServerWorldSession && Stopwatch.GetElapsedTime(trial.Started) < TimeSpan.FromMinutes(10)) return trial;
        InterruptTrial(player, "expired-or-world-transition");
        return null;
    }

    private void InterruptTrial(EntityId player, string reason)
    {
        if (trials.Remove(player, out var trial))
            Log.Info($"SCW interrupted run={trial.Run} reason={reason} observer-end={ReadObservers()} coverage=incomplete samples={trial.Coverage.Samples}");
    }

    private bool Send(EntityId player, Notice message)
    {
        if (Client.IsHosting && player == Client.LocalPlayer) { QueueClient(message); return true; }
        return channel.SendTo(player, message);
    }

    private void AuthorizeOpen(EntityId player, OpenAsk ask)
    {
        Game.AssertTickThread();
        var run = ask.Run;
        var trial = Current(player);
        if (trial == null || trial.Run != run)
        {
            // An expired request is answered only to its authenticated sender.
            if (run.Length <= 64) Send(player, new(Operation.Open, run, 0, 0, "no-current-case", ask.Attempt));
            return;
        }
        try
        {
            var npc = Survivors.Find(trial.Npc.Id);
            var row = Knowledge.Npcs.FirstOrDefault(n => n.NpcId == trial.Npc.Id.Value);
            var identity = npc == null ? "missing-roster" : Identify(trial, npc.Entity);
            var reason = !Commands.IsAdmin(CommandSource.ForPlayer(player)) ? "permission-revoked"
                : Bases.Of(player) == null ? "outside-player-base"
                : npc == null || !npc.Unlocked ? "missing-or-locked"
                : npc.Entity.IsNone ? "no-server-entity"
                : npc.BaseId == null ? "unresolved-home-base"
                : npc.Entity != trial.Npc.Entity ? "entity-changed-start-new-case"
                : identity != "match" ? identity
                : !CraftingSurvivor(npc, row) ? "survivor-ineligible"
                : "";
            Log.Info($"SCW open-check run={run} reason={reason} {(npc == null ? "missing" : Describe(player, npc, row))}");
            Send(player, new(Operation.Open, run, trial.Npc.Id.Value, npc?.Entity.Value ?? 0, reason, ask.Attempt));
        }
        catch (Exception ex)
        {
            Log.Warn($"SCW open-refused run={run} {ex.Message}");
            Send(player, new(Operation.Open, run, trial.Npc.Id.Value, 0, "server-read-unavailable", ask.Attempt));
        }
    }

    private void ReportAssistant(KnowledgeNpc npc)
    {
        var association = $"SCW assistant survivor={npc.NpcId:x8} parent=unresolved recipe-owner=unresolved workshop={npc.Workshop:x8}";
        try
        {
            if (npc.Workshop != 0 && Capabilities.Is("gameplay.recipes"))
            {
                var ids = Gameplay.WorkshopRecipes(npc.Workshop);
                Log.Info($"{association} workshop-recipe-count={ids.Count} at-read-limit={ids.Count == 512}");
                foreach (var batch in ids.Chunk(32))
                    Log.Info($"SCW workshop={npc.Workshop:x8} workshop-recipe-ids=[{string.Join(",", batch.Select(id => id.ToString("x8")))}]");
                return;
            }
        }
        catch (Exception ex) { Log.Warn($"{association} workshop-read={ex.Message}"); }
        Log.Info($"{association} workshop-recipe-ids=unavailable");
    }

    private Readiness ReadObservers()
    {
        try
        {
            var status = Gameplay.Status;
            return new(observingPre, observingPost, status?.WorldRunning, status?.Intercept, status?.CraftHook,
                Capabilities.Is("gameplay.intercept"), Capabilities.Is("gameplay.craft_hooks"));
        }
        catch (Exception) { return new(observingPre, observingPost, null, null, null, false, false); }
    }

    private void SampleCoverage(in TickInfo tick)
    {
        if (sessions.Count != 0 || trials.Count != 0) CheckServerWorld();
        serverStep = tick.Step;
        if (trials.Count == 0) return;
        var readiness = ReadObservers();
        foreach (var player in trials.Keys.ToArray())
        {
            var trial = Current(player);
            if (trial == null) { LeaveWarehouse(player, "expired"); continue; }
            trial.Coverage.Sample(tick.Step, readiness);
            if (tick.Step % 30 != 0) continue;
            try
            {
                var npc = Survivors.Find(trial.Npc.Id);
                var row = Knowledge.Npcs.FirstOrDefault(n => n.NpcId == trial.Npc.Id.Value);
                if (npc == null || !CraftingSurvivor(npc, row) || Bases.Of(player) == null ||
                    Identify(trial, trial.Npc.Entity) != "match")
                    LeaveWarehouse(player, "survivor-or-base-changed");
            }
            catch (Exception ex)
            {
                Log.Warn($"SCW session validation: {ex.Message}");
                LeaveWarehouse(player, "validation-unavailable");
            }
        }
    }

    private static uint? GenerationOf(EntityId entity)
    {
        var read = WorldConcurrent.Open(entity, WorldKind.Server);
        return read.IsOk ? read.Value.Generation : null;
    }

    private static string Identify(Trial trial, EntityId station)
    {
        try
        {
            var npc = Survivors.Find(trial.Npc.Id);
            var live = WorldConcurrent.Open(station, WorldKind.Server);
            var template = live.IsOk ? WorldConcurrent.Template(live.Value) : default;
            return Evidence.Identity(trial.Npc.Entity.Value, npc?.Entity.Value, station.Value, trial.Generation,
                live.IsOk ? live.Value.Generation : null, live.IsOk && template.IsOk && Villagers.NpcIdOf(template.Value) == trial.Npc.Id.Value);
        }
        catch (Exception) { return "server-read-unavailable"; }
    }

    private void OnCraft(CraftEvent e)
    {
        var trial = Current(e.Operator);
        if (trial == null) return;
        var identity = Identify(trial, e.Station);
        if (trial.Evidence.Accept(identity))
            trial.Evidence.Request(new(e.Operator.Value, e.Station.Value, e.RecipeId, e.Step), e.Amount, e.Canceled);
        Log.Info($"SCW request run={trial.Run} identity={identity} injected={e.Injected} step={e.Step} operator={e.Operator} station={e.Station} station-position={e.StationPosition} recipe={e.RecipeId:x8} amount={e.Amount} cancelled={e.Canceled} {Recipe(e.RecipeId)}");
    }

    private void OnResult(ItemCraftedEvent e)
    {
        var trial = Current(e.Operator);
        if (trial == null) return;
        var identity = Identify(trial, e.Station);
        var correlation = trial.Evidence.Accept(identity)
            ? trial.Evidence.Result(new(e.Operator.Value, e.Station.Value, e.RecipeId, e.Step), e.Succeeded)
            : "unattributed";
        Log.Info($"SCW result run={trial.Run} identity={identity} correlation={correlation} step={e.Step} operator={e.Operator} station={e.Station} station-position={e.StationPosition} recipe={e.RecipeId:x8} workshop={e.WorkshopId:x8} result={e.Result} raw={e.RawResult} {Recipe(e.RecipeId)}");
    }

    private static string Recipe(uint id)
    {
        try
        {
            var recipe = Gameplay.Recipe(id);
            if (recipe != null) return $"recipe-workshop={recipe.Workshop:x8} required-props=0x{recipe.RequiredProps:x16}";
        }
        catch (Exception ex) { return $"recipe-details-unavailable={ex.Message}"; }
        return "recipe-details=unknown";
    }

    private void CaptureSources(EntityId player, Trial trial)
    {
        trial.Sources[player] = "player-generic-unequipped";
        var bases = new List<BaseInfo?> { Bases.Of(player), Bases.Of(trial.Npc.Entity) };
        if (trial.Npc.BaseId is Guid home)
            bases.Add(Bases.All.FirstOrDefault(b => b.Id.Value == home || b.Altars.Any(a => a.Id.Value == home)));
        foreach (var b in bases.OfType<BaseInfo>().DistinctBy(b => b.Id))
        {
            var stock = Bases.Storage(b.Id).ToHashSet();
            var candidates = stock.Concat(Bases.Chests(b.Id)).Distinct().ToArray();
            Log.Info($"SCW inventory run={trial.Run} base={b.Id} candidates={candidates.Length} sampled={Math.Min(32,candidates.Length)}");
            foreach (var id in candidates.Take(32))
                trial.Sources.TryAdd(id, $"{b.Id}/{(stock.Contains(id) ? "crafting-stock" : "other-container")}");
        }
        foreach (var owner in trial.Sources.Keys)
            if (trial.Item == 0) trial.BeforeItems[owner] = InventoryCounts(owner, owner == player);
            else trial.Before[owner] = Quantity(owner, trial.Item, owner == player);
    }

    private static Dictionary<uint, long>? InventoryCounts(EntityId owner, bool backpack)
    {
        try
        {
            var inventory = Items.Read(owner);
            if (inventory == null || !inventory.Initialized || inventory.Slots.Count >= 256) return null;
            return inventory.Slots.Where(s => !backpack || (s.Category == InventoryCategory.Generic && !s.IsEquipped))
                .GroupBy(s => s.Item.Value).ToDictionary(g => g.Key, g => g.Sum(s => (long)s.Count));
        }
        catch (Exception) { return null; }
    }

    private static long? Quantity(EntityId owner, uint item, bool backpack)
    {
        try
        {
            var inventory = Items.Read(owner);
            if (inventory == null || !inventory.Initialized || inventory.Slots.Count >= 256) return null;
            return inventory.Slots.Where(s => s.Item.Value == item && (!backpack || (s.Category == InventoryCategory.Generic && !s.IsEquipped))).Sum(s => (long)s.Count);
        }
        catch (Exception) { return null; }
    }

    public override void OnUnload()
    {
        lock (clientGate)
        {
            unloaded = true;
            ResetClient("unload", notifyServer: false);
        }
        Ui.Screens.UiTick -= ObserveUi;
        Ui.Frame -= SampleHandoff;
        Context.Tick.Pre -= SampleCoverage;
        foreach (var handle in handles.AsEnumerable().Reverse()) handle.Dispose();
        sessions.Clear();
        foreach (var player in trials.Keys.ToArray()) InterruptTrial(player, "unload");
    }
}
