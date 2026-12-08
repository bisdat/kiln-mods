using System.Reflection;
using System.Text.Json;
using EndlessChests;
using Kiln;

var checks = 0;
void Check(bool condition, string message)
{
    checks++;
    if (!condition) throw new Exception(message);
}
using var stream = Assembly.GetExecutingAssembly()
    .GetManifestResourceStream("EndlessChests.CatalogueJson")!;
using var data = JsonDocument.Parse(stream);
foreach (var item in data.RootElement.GetProperty("items").EnumerateObject())
{
    var id = uint.Parse(item.Name);
    Items.Registry.Add(id, new(new(id), item.Value.GetProperty("debugName").GetString()!,
        item.Value.GetProperty("displayName").GetString(),
        item.Value.GetProperty("category").GetString()!));
}
var settings = Path.Combine(Path.GetTempPath(), $"endless-identity-{Guid.NewGuid():N}.ini");
try
{
    File.WriteAllText(settings, ItemCatalogue.DefaultSettingsText());
    var catalogue = ItemCatalogue.LoadOrCreate(settings);
    const uint id = 3509012331; // Mycelium material, distinct from overgrowth.
    var original = Items.Registry[id];
    var baseline = catalogue.Resolve("-Crafting G-O", 72).Items.Select(i => i.Id.Value).ToArray();
    Check(baseline.Contains(id), "fixture must contain Mycelium");
    foreach (var display in new string?[] { original.DisplayName, "Updated catalogue name",
        "Kupfererz", "菌糸体", null, "", "Copper Ore (T2)", "Item d127476b" })
    {
        Items.Registry[id] = original with { DisplayName = display };
        Check(catalogue.Resolve(id.ToString(), 72).Items.Single().Id.Value == id,
            $"numeric selection rejected display '{display}'");
        Check(catalogue.Resolve(original.DisplayName!, 72).Items.Count == 0,
            "ambiguous Mycelium label must still require ID or group");
        Check(catalogue.Resolve("-Crafting G-O", 72).Items.Select(i => i.Id.Value).SequenceEqual(baseline),
            "display change altered group output");
    }
    foreach (var bad in new[] { original with { Id = new(id + 1) },
        original with { Name = original.Name.ToLowerInvariant() },
        original with { Name = "Wrong_Debug_Name" },
        original with { Category = "WrongCategory" },
        original with { Category = original.Category.ToLowerInvariant() },
        original with { IsBlueprint = true } })
    {
        Items.Registry[id] = bad;
        var rejected = catalogue.Resolve(id.ToString(), 72);
        Check(rejected.Items.Count == 0 && rejected.Unknown.Single().Contains(original.DisplayName!),
            "incorrect identity accepted or stored diagnostic label lost");
    }
    Items.Registry.Remove(id);
    Check(catalogue.Resolve(id.ToString(), 72).Unknown.Count == 1, "missing item accepted");
    Check(catalogue.Resolve("0", 72).Items.Count == 0, "unknown catalogue ID accepted");
    Items.Registry[id] = original;

    foreach (var (changedId, group, oldDebugName) in new[]
    {
        (2318148753u, "-Crafting S-V", "Material_TX_Trophy_Scavenger_Deep_Forest_Heavy_head"),
        (2799025465u, "-Sparkworks", "Prop_Logic_Trap_Lightning"),
    })
    {
        var current = Items.Registry[changedId];
        Check(catalogue.Resolve(group, 72).Items.Any(i => i.Id.Value == changedId),
            $"updated identity {changedId} missing from {group}");
        Items.Registry[changedId] = current with { Name = oldDebugName };
        Check(!catalogue.Resolve(group, 72).Items.Any(i => i.Id.Value == changedId),
            $"stale internal name accepted for {changedId}");
        Items.Registry[changedId] = current;
    }

    Check(catalogue.Groups.Count == 230 && Items.Registry.Count == 3470, "catalogue counts changed");
    foreach (var group in data.RootElement.GetProperty("groups").EnumerateObject())
    {
        Check(group.Name.StartsWith('-') && !group.Name.StartsWith("--"), $"invalid prefix: {group.Name}");
        var old = group.Name[1..];
        Check(!catalogue.Groups.ContainsKey(old) && !catalogue.Aliases.ContainsKey(old), $"old group registered: {old}");
        var directItems = Items.Registry.Values.Where(i =>
            string.Equals(i.DisplayName, old, StringComparison.OrdinalIgnoreCase)).ToList();
        var oldPlan = catalogue.Resolve(old, 72);
        if (directItems.Count == 1)
            Check(oldPlan.Items.Single().Id == directItems[0].Id, $"direct item shadowed: {old}");
        else
            Check(oldPlan.Unknown.SequenceEqual([old]) && oldPlan.Items.Count == 0, $"legacy fallback: {old}");
        var expected = group.Value.EnumerateArray().SelectMany(e => e.ValueKind == JsonValueKind.Number
            ? new[] { e.GetUInt32() } : e.GetProperty("variants").EnumerateArray().Select(v => v.GetUInt32()))
            .Distinct().ToArray();
        Check(expected.Length <= 72, $"capacity exceeded: {group.Name}");
        foreach (var capacity in new[] { 1, 24, 72 })
            Check(catalogue.Resolve(group.Name.ToLowerInvariant(), capacity).Items.Select(i => i.Id.Value)
                .SequenceEqual(expected.Take(capacity)), $"order/IDs/capacity changed: {group.Name}");
    }
    var unique = Items.Registry.Values.GroupBy(i => i.DisplayName, StringComparer.OrdinalIgnoreCase)
        .First(g => g.Count() == 1).Single();
    Items.Registry[unique.Id.Value] = unique with { DisplayName = "Localised replacement" };
    Check(catalogue.Resolve(unique.DisplayName!, 72).Items.Single().Id == unique.Id,
        "unique stored display selection changed");
    Items.Registry[unique.Id.Value] = unique;
    Check(catalogue.Aliases.Count == 2, "alias count changed");
    foreach (var alias in catalogue.Aliases)
        Check(catalogue.Resolve(alias.Key, 72).Items.Select(i => i.Id.Value).SequenceEqual(
            catalogue.Resolve(alias.Value, 72).Items.Select(i => i.Id.Value)), "alias selection changed");

    var saved = JsonSerializer.Deserialize<ChestState>(
        """{"Chests":[{"WorldId":"example","X":1,"Y":2,"Z":3,"Selection":"Blocks"}]}""")!;
    var binding = saved.Chests.Single();
    Check(catalogue.Resolve(binding.Selection, 72).Unknown.SequenceEqual(["Blocks"]), "old binding unexpectedly resolves");
    Check(binding.Selection == "Blocks" && saved.Chests.Single() == binding, "unknown selection mutated a binding");

    const string userIni = "[Aliases]\nWorkshop=-Building Materials\nLegacy=Building Materials\n[DisabledGroups]\nBlocks=1\n";
    File.WriteAllText(settings, userIni);
    var custom = ItemCatalogue.LoadOrCreate(settings);
    Check(custom.Resolve("workshop", 72).Items.SequenceEqual(catalogue.Resolve("-Building Materials", 72).Items),
        "explicit group alias failed");
    Check(custom.Resolve("Legacy", 72).Unknown.Single() == "Building Materials", "legacy target migrated");
    Check(custom.Resolve("-bLoCkS", 72).Items.Count == 69, "legacy disable key affected the new group");
    Check(File.ReadAllText(settings) == userIni, "existing INI was rewritten");

    File.WriteAllText(settings, $"[DisabledItems]\n{id}=1\n");
    var disabled = ItemCatalogue.LoadOrCreate(settings);
    Check(disabled.Resolve(id.ToString(), 72).Blocked.Single().Contains(original.DisplayName!),
        "disabled item or diagnostic changed");
    Check(!disabled.Resolve("-Crafting G-O", 72).Items.Any(i => i.Id.Value == id), "disabled item in group");
    File.WriteAllText(settings, "[DisabledGroups]\n-Crafting G-O=1\n");
    disabled = ItemCatalogue.LoadOrCreate(settings);
    Check(disabled.Resolve("-Crafting G-O", 72).Items.Count == 0, "disabled group accepted");
    Check(disabled.Resolve(id.ToString(), 72).Blocked.Count == 1, "disabled group not global");
    foreach (var group in catalogue.Groups.Keys)
        Check(!disabled.Resolve(group, 72).Items.Any(i => baseline.Contains(i.Id.Value)),
            "disabled group item leaked through overlapping group");
    File.WriteAllText(settings, $"[DisabledGroups]\n-Crafting G-O=0\n[DisabledItems]\n{id}=0\n");
    Check(ItemCatalogue.LoadOrCreate(settings).Resolve(id.ToString(), 72).Items.Count == 1,
        "false disable setting blocked item");
    File.WriteAllText(settings, "[Aliases]\n-Blocks=-Arrows\n-Workshop=-Arrows\n[DisabledGroups]\n-Tools=1\n");
    var overridden = ItemCatalogue.LoadOrCreate(settings);
    var groupsOnly = new ChestSettings { AutoNamesGroupsOnly = true };
    AutomaticName Observe(ChestSettings mode, string label, bool renamed) =>
        mode.ObserveName(overridden, ChestNames.Hash(label), renamed);

    foreach (var label in new[] { "Blocks", "Stone Blocks", "Weapons", "eMpTy", "--Blocks",
        "-Unknown", "-Tools", "-Workshop", "Daggers", id.ToString() })
    {
        Check(Observe(groupsOnly, label, false) == default, $"startup acted on {label}");
        Check(Observe(groupsOnly, label, true) == default, $"rename scheduled work or detached binding for {label}");
    }
    foreach (var (label, canonical) in new[] { ("-bLoCkS", "-Blocks"), ("-Melee Armor 1", "-Melee Armor 1"),
        ("-Arrows", "-Arrows") })
    {
        Check(Observe(groupsOnly, label, false) == new AutomaticName(canonical, false, false, false),
            $"first observation cleared or took over {label}");
        Check(Observe(groupsOnly, label, true) == new AutomaticName(canonical, false, true, true),
            $"group rename did not clear and take over {label}");
    }
    groupsOnly.ClearOnRename = false;
    Check(Observe(groupsOnly, "-Arrows", true) == new AutomaticName("-Arrows", false, false, true),
        "non-destructive group takeover lost");
    Check(overridden.Resolve("-Blocks", 72, canonicalGroup: true).Items.SequenceEqual(catalogue.Resolve("-Blocks", 72).Items),
        "automatic group refill followed shadowing alias");
    Check(overridden.Resolve("-Blocks", 72).Items.SequenceEqual(overridden.Resolve("-Arrows", 72).Items),
        "manual selection lost alias resolution");
    var legacyDefaults = JsonSerializer.Deserialize<ChestSettings>("{}")!;
    Check(!legacyDefaults.AutoNamesGroupsOnly, "legacy save enabled the new mode");
    foreach (var mode in new[] { legacyDefaults, new ChestSettings { AutoNamesGroupsOnly = false } })
    {
        Check(Observe(mode, "EmPtY", false) == new AutomaticName("Empty", true, false, true), "legacy Empty startup changed");
        Check(Observe(mode, "ordinary", true).DetachBinding, "unrestricted rename kept binding");
        foreach (var label in new[] { "-Workshop", "Daggers", id.ToString() })
            Check(Observe(mode, label, true).ClearOnRename, $"unrestricted mode lost {label}");
    }
    foreach (var restrict in new[] { false, true })
        Check(Observe(new ChestSettings { AutoNames = false, AutoNamesGroupsOnly = restrict }, "-Blocks", true) == default,
            "autoNames=false allowed group takeover");
    Console.WriteLine($"PASS: {checks} executable catalogue assertions (fake registry; no game/TestKit).");
}
finally { File.Delete(settings); }
