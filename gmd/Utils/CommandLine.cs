namespace gmd.Utils;

// Reads the options of gmd's command line, for the commands handled before the UI runs
// (ProgramCommands) and for the options the UI takes itself, e.g. '-d <path>'
static class CommandLine
{
    public static bool HasOptions(string[] args, params string[] options) => options.Any(args.Contains);

    // The argument after an option, unless it is missing or is another option
    public static string? OptionValue(string[] args, string option)
    {
        var index = Array.IndexOf(args, option);
        return index >= 0 && index + 1 < args.Length && !args[index + 1].StartsWith('-') ? args[index + 1] : null;
    }
}
