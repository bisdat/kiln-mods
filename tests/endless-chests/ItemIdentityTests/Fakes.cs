// Deliberate test doubles, not Kiln TestKit APIs. Only the registry boundary
// is faked; the tests execute production ItemCatalogue and ChestNameMatcher.
namespace Kiln
{
    public sealed class CommentAttribute(string text) : Attribute { public string Text => text; }
    public sealed class RangeAttribute(double min, double max) : Attribute { public double Min => min; public double Max => max; }
    public readonly record struct ItemId(uint Value);
    public sealed record ItemInfo(ItemId Id, string Name, string? DisplayName,
        string Category, bool IsBlueprint = false);
    public static class Items
    {
        public static readonly Dictionary<uint, ItemInfo> Registry = [];
        public static ItemInfo? Get(ItemId id) => Registry.GetValueOrDefault(id.Value);
    }
    public sealed class CommandException(string message) : Exception(message);
    public readonly record struct EntityId(uint Value);
    public static class World
    {
        public static bool Available => false;
        public static int ComponentSize(EntityId id, string name) => 0;
        public static bool TryRead<T>(EntityId id, string name, out T value) where T : unmanaged
        {
            value = default;
            return false;
        }
    }
}
