// Deliberate test doubles, not Kiln TestKit APIs. Only the registry boundary
// is faked; the tests execute production ItemCatalogue and ChestNameMatcher.
namespace Kiln
{
    public readonly record struct ItemId(uint Value);
    public sealed record ItemInfo(ItemId Id, string Name, string? DisplayName,
        string Category, bool IsBlueprint = false);
    public static class Items
    {
        public static readonly Dictionary<uint, ItemInfo> Registry = [];
        public static ItemInfo? Get(ItemId id) => Registry.GetValueOrDefault(id.Value);
    }
    public sealed class CommandException(string message) : Exception(message);
}
namespace EndlessChests
{
    internal static class ChestNames
    {
        public static ulong Hash(string name)
        {
            var hash = 14695981039346656037UL;
            foreach (var b in System.Text.Encoding.UTF8.GetBytes(name))
                hash = unchecked((hash ^ b) * 1099511628211UL);
            return hash;
        }
    }
}
