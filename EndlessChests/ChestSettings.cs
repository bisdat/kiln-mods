namespace EndlessChests;

// Per-world chest assignments and scheduling. Item groups, aliases, and global
// filters are configured separately from this state file.
public sealed class ChestSettings
{
    public bool Enabled { get; set; } = true;
    // When enabled, unbound chests named with an exact default group/alias/item
    // replenish automatically using their ECS CustomPlayerString hash.
    public bool AutoNames { get; set; } = true;
    public bool AutoNamesGroupsOnly { get; set; }
    // Destructive by owner request: a game-UI rename clears old contents
    // before refilling the newly recognised selection.
    public bool ClearOnRename { get; set; } = true;
    // A chest already named exactly "Empty" keeps clearing contents on
    // every scheduled scan, without a console preview/confirmation.
    public bool AutoEmpty { get; set; } = true;
    public int RecheckSeconds { get; set; } = 4;
    public double PositionToleranceMeters { get; set; } = 0.75;
    public List<ChestBinding> Chests { get; set; } = [];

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
