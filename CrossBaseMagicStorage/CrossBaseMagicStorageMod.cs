// SPDX-License-Identifier: MIT
using Kiln;

namespace CrossBaseMagicStorage;

public sealed class CrossBaseMagicStorageMod : Mod
{
    private readonly record struct Link(EntityId Player, EntityId Chest);
    private readonly Dictionary<Link, CraftSourceHandle> active = [];
    private readonly Queue<Link> pending = [];
    private CraftSourceOptions? options;
    private double untilScan;
    private string? lastReport;
    private string? firstRefusal;
    private int bases;
    private int desiredCount;

    public override void OnLoad() => Context.Tick.Pre += Tick;

    public override void OnUnload()
    {
        Context.Tick.Pre -= Tick;
        Clear();
    }

    [Subscribe]
    private void OnLeave(PlayerLeftEvent e)
    {
        foreach (var key in active.Keys.Where(key => key.Player == e.Player.Entity).ToArray())
            Remove(key);
        pending.Clear();
        untilScan = 0;
    }

    private void Tick(in TickInfo tick)
    {
        untilScan -= tick.WallDelta.TotalSeconds;
        if (untilScan > 0 && pending.Count == 0) return;
        try
        {
            if (!Bases.Available || !BaseMembers.Available || !Capabilities.Is(Crafting.SourcesCapability))
            {
                Clear();
                untilScan = 5;
                Report("Waiting for base storage, base memberships and crafting sources.");
                return;
            }
            if (options is null)
            {
                options = ReadMaterials();
                if (options is null)
                {
                    untilScan = 2;
                    Report("Waiting for the recipe and material catalogs.");
                    return;
                }
            }
            if (untilScan <= 0 && pending.Count == 0)
                Discover();

            // Bound native registrations per tick when entering a world with hundreds of chests.
            for (var count = 0; count < 12 && pending.TryDequeue(out var key); count++)
            {
                try
                {
                    active.Add(key, Crafting.AddSource(key.Player, key.Chest, options));
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
                {
                    firstRefusal ??= $"player {key.Player}, chest {key.Chest}: {ex.Message}";
                }
            }
            if (pending.Count == 0)
            {
                untilScan = 5;
                var status = $"{bases} bases, {active.Count}/{desiredCount} player-chest links active.";
                Report(firstRefusal is null ? status : $"{status} Retrying refused sources. First refusal: {firstRefusal}");
            }
        }
        catch (KilnUnavailableException ex)
        {
            Clear();
            untilScan = 5;
            Report($"Waiting for Kiln: {ex.Message}");
        }
    }

    private CraftSourceOptions? ReadMaterials()
    {
        if (!Content.Ready || Content.Recipes.Count == 0) return null;
        var voxels = Content.TryGetVoxelMaterials("en-us");
        if (voxels is null) return null;
        var items = new HashSet<ItemId>();
        var categories = new HashSet<uint>();
        foreach (var recipe in Content.Recipes)
        {
            foreach (var input in recipe.Inputs)
            {
                if (input.Category != 0) categories.Add(input.Category);
                else if (input.Item.Value != 0) items.Add(input.Item);
            }
        }
        foreach (var category in Stations.Categories)
        {
            if (!categories.Remove(category.Id)) continue;
            foreach (var option in category.Options) items.Add(option.Item);
        }
        if (categories.Count != 0 || items.Count == 0) return null;
        foreach (var material in voxels)
        {
            foreach (var item in material.PlacingItems) items.Add(item);
        }
        items.Remove(default);
        Log.Info($"Offering {items.Count} distinct recipe ingredients and placement materials. " +
            $"Voxel catalog: {(voxels.Available ? "ready" : voxels.Reason)}. Kiln's crafting snapshot holds 1024 item types.");
        return new CraftSourceOptions { Filter = CraftSourceFilter.Allow, Items = items, Building = true, Fills = true, Altar = true };
    }

    private void Discover()
    {
        var players = Players.All.Where(p => p.InGame && !p.Entity.IsNone).ToArray();
        var desired = new HashSet<Link>();
        var allBases = Bases.All;
        bases = allBases.Count;
        foreach (var home in allBases)
        {
            var members = BaseMembers.Of(home);
            var chests = Bases.Storage(home.Id);
            foreach (var player in players)
            {
                if (members is not null && !members.Has(player.SteamId)) continue;
                foreach (var chest in chests)
                    desired.Add(new Link(player.Entity, chest));
            }
        }
        foreach (var key in active.Keys.Where(key => !desired.Contains(key)).ToArray())
            Remove(key);
        foreach (var key in desired)
            if (!active.ContainsKey(key)) pending.Enqueue(key);
        desiredCount = desired.Count;
        firstRefusal = null;
    }

    private void Clear()
    {
        pending.Clear();
        foreach (var source in active.Values) source.Dispose();
        active.Clear();
    }

    private void Remove(Link key)
    {
        active[key].Dispose();
        active.Remove(key);
    }

    private void Report(string message)
    {
        if (message == lastReport) return;
        Log.Info(message);
        lastReport = message;
    }
}
