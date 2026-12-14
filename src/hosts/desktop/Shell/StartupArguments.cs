namespace Installo.Studio.Shell;

/// <summary>The command line of the app: the project file to open, if any.</summary>
/// <param name="Files">Existing-or-not full paths of the files named on the command line, in order.</param>
internal sealed record StartupArguments(IReadOnlyList<string> Files)
{
    /// <summary>The file to open (the first one), or null.</summary>
    public string? FileToOpen => Files.Count > 0 ? Files[0] : null;

    /// <summary>
    /// Parses the command line. Options (starting with <c>-</c> or <c>/</c> followed by a letter) are ignored; every other
    /// argument is a file, made absolute against <paramref name="workingDirectory"/>. An argument may be quoted.
    /// </summary>
    public static StartupArguments Parse(IEnumerable<string> args, string workingDirectory)
    {
        var files = new List<string>();
        foreach (string raw in args)
        {
            string arg = raw.Trim().Trim('"');
            if (arg.Length == 0 || IsOption(arg))
            {
                continue;
            }

            try
            {
                files.Add(Path.GetFullPath(arg, workingDirectory));
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
            {
                // not a path: ignore it
            }
        }

        return new StartupArguments(files);
    }

    private static bool IsOption(string arg) =>
        arg.Length > 1 && (arg[0] == '-' || (arg[0] == '/' && arg.IndexOfAny(['/', '\\', ':'], 1) < 0));
}
