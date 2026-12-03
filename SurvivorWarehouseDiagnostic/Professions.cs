namespace Bisdat.SurvivorWarehouseDiagnostic;

// WorkshopRegistryResource.workshops[].{workshopId,name} on the dev.32.11 client.
// The English role also serves clients whose game text table is unavailable.
internal static class Professions
{
    private static readonly (uint Workshop, uint Tag, string English)[] Roles =
    [
        (0x41bf48ce, 0xc821585b, "Blacksmith"),
        (0xbddd74e6, 0x40a023ee, "Carpenter"),
        (0xc86873f9, 0xc6b7ac46, "Alchemist"),
        (0x841ad755, 0x5e2501a3, "Hunter"),
        (0xd9a35a6f, 0x8ec8e195, "Farmer"),
        (0xad433e64, 0xbba5ca64, "Collector"),
        (0xe672b030, 0x8b885dcc, "Bard"),
        (0xc4acc104, 0xb5c45e09, "Fisher"),
        (0xfb819774, 0x8eeee9d1, "Ancient Researcher"),
        (0x8554479a, 0xe3f3102a, "Lunar New Year Trader"),
    ];

    public static int Order(uint workshop)
    {
        int index = Array.FindIndex(Roles, r => r.Workshop == workshop);
        return index < 0 ? Roles.Length : index;
    }

    public static string? Label(uint workshop, Func<uint, string?> text)
    {
        int index = Order(workshop);
        if (index == Roles.Length) return null;
        var role = Roles[index];
        var label = text(role.Tag)?.Replace("<npc>", "").Replace("</npc>", "").Trim();
        return string.IsNullOrEmpty(label) ? role.English : label;
    }
}
