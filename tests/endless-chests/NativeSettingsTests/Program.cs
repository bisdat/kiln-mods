using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Kiln;
using Kiln.TestKit;

const string modId = "endless-chests-kiln";
const string configId = modId + "-server";
var package = Directory.CreateTempSubdirectory("endless-package-");
try
{
    var modFolder = ExtractMod(args.Single(), package.FullName);
    UpgradeAndLiveChanges(modFolder);
    ManualBindingRoundTrip(modFolder);
    FailedImportAndRetry(modFolder);
    FreshInstall(modFolder);
    Console.WriteLine("PASS: packaged mod migration, native menu schema, live edits and binding persistence");
}
finally { package.Delete(true); }

static string ExtractMod(string zipPath, string destination)
{
    using var release = ZipFile.OpenRead(zipPath);
    var folder = Path.Combine(destination, modId);
    if (release.GetEntry(modId + "/kiln.mod.json") is not null)
    {
        release.ExtractToDirectory(destination);
    }
    else
    {
        // Newer SDKs wrap a root-level mod payload in a single .kiln archive.
        if (release.Entries.Count != 1 || !release.Entries[0].FullName.EndsWith(".kiln", StringComparison.Ordinal))
            throw new InvalidDataException("Expected a mod directory or a single .kiln payload in " + zipPath);
        using var stream = release.Entries[0].Open();
        using var payload = new ZipArchive(stream, ZipArchiveMode.Read);
        payload.ExtractToDirectory(folder);
    }
    using var manifest = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(folder, "kiln.mod.json")));
    Check(manifest.RootElement.GetProperty("id").GetString() == modId, "Unexpected packaged mod");
    return folder;
}

static void Check(bool passed, string message)
{
    if (!passed) throw new InvalidOperationException(message);
}

static string Command(KilnHarness kit, string command)
{
    var result = kit.RunCommand("echest " + command);
    Check(result.Ok, result.Error ?? command);
    return string.Join("\n", result.Output);
}

static void Set(KilnHarness kit, string key, object value) =>
    kit.Run(() => Config.Find(configId)!.Set(key, value));

static void UpgradeAndLiveChanges(string modFolder)
{
    using var kit = new KilnHarness(new() { WallDeltaMs = 1000 });
    var data = Directory.CreateDirectory(Path.Combine(kit.DataDirectory, modId)).FullName;
    var state = Path.Combine(data, "chests.json");
    var ini = Path.Combine(data, "endless-chests.ini");
    const string legacy = """
        { "enabled": false, "AutoNames": false, "AutoNamesGroupsOnly": true,
          "clearOnRename": false, "autoEmpty": false, "RecheckSeconds": 11,
          "PositionToleranceMeters": 1.234, "Chests": [
          { "WorldId":"saved-world", "X":1.25, "Y":2.5, "Z":-3, "Selection":"-Arrows" }] }
        """;
    File.WriteAllText(state, legacy);
    File.WriteAllText(ini, "[Options]\nAllowMagicChests=0\n[Aliases]\nWorkshop=-Blocks\n");
    var handle = kit.LoadFolder(modFolder);
    kit.Step();
    var cfg = kit.Run(() => Config.Find(configId))!;
    Check(cfg.Kind == ConfigKind.Server && cfg.Entries.Count == 8 && File.Exists(cfg.SnapshotPath),
        "expected eight native server settings and an offline schema");
    foreach (var (key, expected) in new Dictionary<string, object>
    {
        ["enabled"] = false, ["autoNames"] = false, ["autoNamesGroupsOnly"] = true,
        ["clearOnRename"] = false, ["autoEmpty"] = false, ["allowMagicChests"] = false,
        ["recheckSeconds"] = 11, ["positionToleranceMeters"] = 1.234
    })
        Check(Equals(cfg.Get(key), expected), "legacy value lost: " + key);
    Check(File.ReadAllText(state) == legacy, "upgrade rewrote manual bindings");
    Check(Command(kit, "status").Contains("bindings=1"), "binding missing after upgrade");

    Set(kit, "enabled", true);
    Set(kit, "autoNames", true);
    Set(kit, "autoEmpty", true);
    Set(kit, "clearOnRename", true);
    Set(kit, "recheckSeconds", 2);
    Set(kit, "allowMagicChests", true);
    Check(!kit.Run(() => cfg.TrySet("recheckSeconds", 1, out _)), "invalid interval accepted");
    Check(!kit.Run(() => cfg.TrySet("positionToleranceMeters", 2.1, out _)), "invalid distance accepted");

    const string template = "Prop_Storage_Magic_Test";
    kit.Spawned.AddTemplate(template, TemplateKind.Prop);
    var spawn = kit.As(handle, () => Spawn.Entity(template, new WorldPosition(1, 0, 1)));
    kit.Step();
    var chest = spawn.GetAwaiter().GetResult();
    var inv = kit.Items.AddContainer(chest, inventories: 3);
    var item = kit.Items.AddItem("test deposit", 1);
    inv.Put(item, 8);
    kit.Entities.SetBytes(chest, "CustomPlayerString", NameBytes("Empty"));
    kit.Step(5);
    Check(inv.Count(item) == 8, "group-only mode cleared Empty");
    Set(kit, "autoNamesGroupsOnly", false);
    kit.StepUntil(() => inv.Count(item) < 8, 12);
    Set(kit, "autoNamesGroupsOnly", true);
    var remaining = inv.Count(item);
    kit.Step(8);
    Check(inv.Count(item) >= remaining - 1 && inv.Count(item) > 0,
        "outstanding clear continued after live switch to group-only");
    kit.Entities.SetBytes(chest, "CustomPlayerString", NameBytes("-Arrows"));
    Set(kit, "allowMagicChests", false);
    kit.Step(4);
    Set(kit, "allowMagicChests", true);
    remaining = inv.Count(item);
    kit.Step(4);
    Check(inv.Count(item) == remaining, "new baseline treated as a destructive rename");

    kit.Entities.SetBytes(chest, "CustomPlayerString", NameBytes("-Blocks"));
    kit.StepUntil(() => inv.Count(item) < remaining, 12);
    Set(kit, "recheckSeconds", 3);
    kit.Step(16);
    Check(inv.Count(item) == 0, "editing the scan interval interrupted an accepted group rename");

    File.WriteAllText(ini, "[Options]\nAllowMagicChests=0\n");
    Command(kit, "reload");
    var status = Command(kit, "status");
    Check(status.Contains("enabled=True") && status.Contains("allowMagicChests=True") &&
        status.Contains("recheckSeconds=3") && status.Contains("bindings=1"), "reload reimported old settings");
    Check(File.ReadAllText(state) == legacy, "menu edits changed binding file");
    kit.Reload(handle, checkCollected: false);
    Check(Command(kit, "status").Contains("allowMagicChests=True"), "restart lost native settings");
}

static byte[] NameBytes(string name)
{
    ulong hash = 14695981039346656037UL;
    foreach (var value in Encoding.UTF8.GetBytes(name)) hash = unchecked((hash ^ value) * 1099511628211UL);
    return BitConverter.GetBytes(hash);
}

static void ManualBindingRoundTrip(string modFolder)
{
    using var kit = new KilnHarness();
    var data = Directory.CreateDirectory(Path.Combine(kit.DataDirectory, modId)).FullName;
    var state = Path.Combine(data, "chests.json");
    File.WriteAllText(state, $$"""
        { "AutoNames":false, "AutoNamesGroupsOnly":true, "Chests":[
          {"worldId":"{{kit.World.Id:D}}","x":1,"y":0,"z":1,"selection":"-Arrows"},
          {"worldId":"other","x":-10,"y":5,"z":4,"selection":"-Blocks"}] }
        """);
    var mod = kit.LoadFolder(modFolder);
    var player = kit.Players.Join("Owner", 76561198000000001, PlayerPermissions.KickBan,
        position: new WorldPosition(1, 0, 1));
    kit.Step();
    Check(Command(kit, "list").Contains("-Arrows"), "world binding did not survive import");
    const string template = "Prop_Storage_Test";
    kit.Spawned.AddTemplate(template, TemplateKind.Prop);
    var spawned = kit.As(mod, () => Spawn.Entity(template, new WorldPosition(1, 0, 1)));
    kit.Step();
    kit.Items.AddContainer(spawned.GetAwaiter().GetResult(), inventories: 3);
    Set(kit, "autoNamesGroupsOnly", false);
    var result = kit.RunCommand(player, "echest unbind");
    Check(result.Ok, result.Error ?? "unbind failed");
    using var written = JsonDocument.Parse(File.ReadAllText(state));
    var binding = written.RootElement.GetProperty("Chests").EnumerateArray().Single();
    Check(binding.GetProperty("WorldId").GetString() == "other" &&
        binding.GetProperty("Selection").GetString() == "-Blocks" && binding.GetProperty("X").GetDouble() == -10,
        "unbinding one chest damaged another world's binding");
    Check(written.RootElement.GetProperty("AutoNamesGroupsOnly").GetBoolean(),
        "binding save replaced the settings another profile still needs to import");
}

static void FailedImportAndRetry(string modFolder)
{
    using var kit = new KilnHarness();
    var data = Directory.CreateDirectory(Path.Combine(kit.DataDirectory, modId)).FullName;
    var state = Path.Combine(data, "chests.json");
    File.WriteAllText(state, """{"RecheckSeconds":1,"AutoNamesGroupsOnly":true}""");
    kit.LoadFolder(modFolder);
    kit.Step();
    Check(!File.Exists(Path.Combine(kit.ConfigDirectory, configId + ".json")) &&
        Command(kit, "status").Contains("enabled=False"), "failed import left active defaults");
    File.WriteAllText(state, """{"RecheckSeconds":5,"AutoNamesGroupsOnly":true}""");
    Command(kit, "reload");
    Check(Command(kit, "status").Contains("autoNamesGroupsOnly=True"), "repair did not retry import");
    File.WriteAllText(state, """{"Chests":[null]}""");
    Command(kit, "reload");
    Set(kit, "autoNamesGroupsOnly", false);
    Check(Command(kit, "status").Contains("enabled=False"), "native edit resumed invalid state");
}

static void FreshInstall(string modFolder)
{
    using var kit = new KilnHarness();
    kit.LoadFolder(modFolder);
    kit.Step();
    var status = Command(kit, "status");
    foreach (var value in new[] { "enabled=True", "autoNames=True", "autoNamesGroupsOnly=False",
        "clearOnRename=True", "autoEmpty=True", "allowMagicChests=True", "recheckSeconds=4",
        "positionToleranceMeters=0.75", "bindings=0" })
        Check(status.Contains(value), "fresh default missing: " + value);
}
