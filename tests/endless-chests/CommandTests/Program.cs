using System.Text.Json;
using EndlessChests;
using Kiln;

using var data = JsonDocument.Parse(File.ReadAllText("EndlessChests/defaults/catalogue.json"));
var names = data.RootElement.GetProperty("groups").EnumerateObject().Select(p => p.Name).ToArray();
string[]? received = null;
using var command = ChestCommand.Register(names, c => received = c.Args.ToArray());
foreach (var verb in new[] { "bind", "name", "groups" })
{
    var suggestions = Commands.Complete(CommandSource.Console, $"/echest {verb} -", names.Length + 1);
    if (!suggestions.Suggestions.SequenceEqual(names))
        throw new Exception($"Incomplete group discovery for {verb}");
    foreach (var name in new[] { "-Blocks", "-Building Materials", "-Seedlings 1" })
    {
        var prefix = $"/echest {verb} {name[..3].ToLowerInvariant()}";
        var match = Commands.Complete(CommandSource.Console, prefix);
        if (!match.Suggestions.Contains(name))
            throw new Exception($"Cannot complete {prefix} to {name}");
        Execute(prefix[..match.Start] + name, verb, name);
    }
}
Execute("echest bind -bLoCkS", "bind", "-bLoCkS");
Execute("echest bind \"-Building Materials\"", "bind", "-Building Materials");
Execute("echest bind My Alias", "bind", "My Alias");
Execute("echest bind Unknown Name", "bind", "Unknown Name");
Execute("echest empty confirm", "empty", "confirm");
Console.WriteLine("PASS: Kiln command dispatch and completion for prefixed groups");

void Execute(string line, string verb, string expected)
{
    received = null;
    var result = Commands.Execute(CommandSource.Console, line);
    if (!result.Ok || received?.FirstOrDefault() != verb || string.Join(" ", received.Skip(1)) != expected)
        throw new Exception($"Command dispatch changed for {line}: {result.Error}");
}
