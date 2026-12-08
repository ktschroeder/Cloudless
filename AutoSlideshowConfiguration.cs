namespace Cloudless;

internal static class AutoSlideshowConfiguration
{
    internal static string? Command { get; private set; }

    internal static bool TrySet(string command)
    {
        if (!CommandSyntaxValidator.TryParseAutoSlideshowCommand(command, out _))
            return false;

        Command = command.Trim();
        return true;
    }

    internal static bool Load(string? command)
    {
        Command = null;
        if (command == null)
            return true;

        if (!CommandSyntaxValidator.TryParseAutoSlideshowCommand(command, out _))
            return false;

        Command = command.Trim();
        return true;
    }

    internal static void Clear() => Command = null;

    internal static bool TryGetParsedCommand(out CommandParseResult? parsed)
    {
        if (CommandSyntaxValidator.TryParseAutoSlideshowCommand(Command, out parsed))
            return true;

        parsed = null;
        return false;
    }
}
