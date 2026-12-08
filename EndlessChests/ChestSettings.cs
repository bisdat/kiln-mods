using System.Text.Json;
using System.Text.Json.Serialization;
using Kiln;

namespace EndlessChests;

public sealed class ChestSettings
{
    [Comment("Enable chest refills and automatic name processing.")]
    public bool Enabled { get; set; } = true;

    [Comment("Recognise in-game chest names automatically. Manual bindings also work with this off.")]
    public bool AutoNames { get; set; } = true;

    [Comment("Recognise only enabled, hyphen-prefixed catalogue groups. Ordinary labels and Empty have no automatic effect.")]
    public bool AutoNamesGroupsOnly { get; set; }

    [Comment("Permanently clear old contents when a chest is renamed to a recognised selection.")]
    public bool ClearOnRename { get; set; } = true;

    [Comment("Repeatedly clear chests named Empty in unrestricted automatic mode, including on startup.")]
    public bool AutoEmpty { get; set; } = true;

    [Comment("Include Magic Chests in scans and nearby chest commands.")]
    public bool AllowMagicChests { get; set; } = true;

    [Comment("Seconds between chest scans."), Range(2, 120)]
    public int RecheckSeconds { get; set; } = 4;

    [Comment("Maximum distance in metres from the saved position of a manually bound chest."), Range(0.25, 2)]
    public double PositionToleranceMeters { get; set; } = 0.75;

    internal AutomaticName ObserveName(ItemCatalogue catalogue, ulong hash, bool renamed)
    {
        if (!AutoNames) return default;

        var selection = catalogue.AutomaticSelection(hash, AutoNamesGroupsOnly);
        var empty = selection == "Empty";
        return new AutomaticName(selection, empty,
            ClearOnRename && renamed && selection is not null,
            empty || (renamed && (!AutoNamesGroupsOnly || selection is not null)));
    }
}

internal readonly record struct AutomaticName(string? Selection, bool IsEmpty, bool ClearOnRename, bool DetachBinding);

internal sealed class ChestState
{
    public List<ChestBinding> Chests { get; set; } = [];

    // Other profiles can share this data directory and still need their first import.
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? LegacyFields { get; set; }
}

public sealed class ChestBinding
{
    public string WorldId { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public double Z { get; set; }
    // Exact name of an item or group in the supplied INI file. This is a mod
    // binding, not the in-game chest name (Kiln has no name reader yet).
    public string Selection { get; set; } = "";
}
