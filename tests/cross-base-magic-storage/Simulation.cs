// Minimal tick-world fixture. The separate KilnPack build verifies the actual SDK signatures.
namespace Kiln;

public record struct EntityId(int Value) { public bool IsNone => Value == 0; }
public record Player(EntityId Entity, ulong SteamId, bool InGame = true);
public record PlayerLeftEvent(Player Player);
public record TickInfo(TimeSpan WallDelta);
public delegate void TickHandler(in TickInfo tick);
public class TickBus
{
    public event TickHandler? Pre;
    public void Advance(double seconds) => Pre?.Invoke(new(TimeSpan.FromSeconds(seconds)));
}
public class ModContext { public TickBus Tick { get; } = new(); }
public abstract class Mod
{
    public ModContext Context { get; } = new();
    public abstract void OnLoad();
    public abstract void OnUnload();
}
public class SubscribeAttribute : Attribute;
public class KilnUnavailableException : NotSupportedException;
public static class Log { public static void Info(string message) => Console.WriteLine(message); }
public static class Capabilities { public static bool Is(string name) => true; }
public record Base(int Id, ulong? Owner, EntityId[] Stock);
public record Membership(ulong Owner) { public bool Has(ulong id) => Owner == id; }
public static class BaseMembers
{
    public static bool Available = true;
    public static Membership? Of(Base b) => b.Owner is { } owner ? new(owner) : null;
}
public static class Bases
{
    public static bool Available = true;
    public static List<Base> All = [];
    public static EntityId[] Storage(int id) => All.Single(b => b.Id == id).Stock;
}
public static class Players { public static List<Player> All = []; }
public record CraftSourceOptions { public CraftSourceFilter Filter { get; init; } public IReadOnlyCollection<ItemId>? Items { get; init; } public bool Building { get; init; } public bool Fills { get; init; } public bool Altar { get; init; } }
public class CraftSourceHandle(Action dispose) : IDisposable { public void Dispose() => dispose(); }
public static class Crafting
{
    public const string SourcesCapability = "crafting.sources";
    public static readonly HashSet<(int, int)> Links = [];
    public static CraftSourceOptions? LastOptions;
    public static int Refuse;
    public static CraftSourceHandle AddSource(EntityId p, EntityId c, CraftSourceOptions o)
    {
        LastOptions = o;
        if (c.Value == Refuse) throw new ArgumentException("uninitialized");
        if (!o.Building || !o.Fills || !Links.Add((p.Value, c.Value)))
            throw new Exception("duplicate or incorrect options");
        return new(() => Links.Remove((p.Value, c.Value)));
    }
}

public enum CraftSourceFilter { Deny, Allow }
public record struct ItemId(uint Value);
public record RecipeInput(ItemId Item, uint Category);
public record Recipe(RecipeInput[] Inputs);
public record IngredientOption(ItemId Item);
public record IngredientCategory(uint Id, IngredientOption[] Options);
public static class Stations
{
    public static IngredientCategory[] Categories = [new(9, [new(new(2))])];
}
public record VoxelMaterial(ItemId[] PlacingItems);
public class VoxelCatalog : List<VoxelMaterial>
{
    public bool Available => true;
    public string Reason => "";
}
public static class Content
{
    public static bool Ready = true;
    public static List<Recipe> Recipes = [new([new(new(1), 0), new(default, 9)])];
    public static VoxelCatalog TryGetVoxelMaterials(string language) => [new([new(3)])];
}
