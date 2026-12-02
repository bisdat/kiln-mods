using Kiln;

namespace EndlessChests;

internal static class ChestCommand
{
    public static CommandRegistration Register(IEnumerable<string> groups, CommandHandler handler)
    {
        var root = Commands.Literal("echest").Executes(handler);
        var groupChoice = Arg.Choice(groups.ToArray());
        foreach (var verb in new[] { "bind", "name", "groups" })
        {
            root.Then(Commands.Literal(verb).Executes(handler)
                .Then(Commands.Argument("group", groupChoice).Executes(handler)));
        }
        foreach (var verb in new[] { "help", "empty", "unbind", "status", "list", "nameprobe", "probe", "refill", "reload" })
            root.Then(Commands.Literal(verb).Executes(handler));
        // Preserve the original handler's token stream for unquoted multi-word
        // groups, item names, aliases, searches and other existing commands.
        root.Then(Commands.Argument("arguments", Arg.Greedy()).Executes(handler));
        return Commands.Register(root, CommandPermission.Admin,
            description: "Bind a nearby chest to a canonical group, item name or numeric item ID.");
    }
}
