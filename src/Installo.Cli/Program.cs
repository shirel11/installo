using System.Reflection;
using Installo.Core.Diagnostics;

namespace Installo.Cli;

/// <summary>Entry point of the <c>installo</c> command line tool.</summary>
public static class Program
{
    private const string Usage = """
        installo - build MSI packages from YAML

        Usage:
          installo init [--name <n>] [--manufacturer <m>] [--dir <folder>] [--template <t>] [--exe <file>] [--force]
          installo init --list-templates
          installo build [<installo.yaml or folder>] [-o|--output <msi>] [--intermediate <dir>]
                         [--no-validate] [--warnaserror] [--no-sign] [--no-outputs] [--baseline <old.msi>]
                         [--profile <name>] [--var name=value]...
          installo diff <old.msi> <new.msi> [--report <md>]
          installo outputs <msi> [<installo.yaml>] [-o|--output <dir>] [--sbom] [--psadt] [--answers] [--pdf] [--msix] [--no-sign]
                         [--profile <name>] [--var name=value]...
          installo sign <file...> [<installo.yaml or folder>] [--profile <name>] [--var name=value]...
          installo test [<installo.yaml or msi>] [--baseline <old.msi>] [--keep-open] [--timeout <minutes>]
                         [--modify] [--rollback] [--property NAME=VALUE]... [--profile <name>] [--var name=value]...
          installo try [<installo.yaml or folder>] [--mode install|upgrade] [--language <culture>] [--theme light|dark]
                       [--profile <name>] [--var name=value]...
          installo validate <msi> [--cub <path>] [--suppress ICE03,ICE61]
          installo lint [<installo.yaml or folder>] [--profile <name>] [--var name=value]...
          installo import wix|msi|inno|vdproj <input> [-o <installo.yaml>]
          installo repackage <setup.exe|installer.msi> [--args "<silent args>"] [--output <folder>] [--timeout <minutes>] [--keep-open]
          installo log <msi-log> [--format json]
          installo doctor [<productCode|upgradeCode|name>] [--format json]
          installo suggest <publish folder> [--project <.sln|.csproj>] [--yaml-dir <folder>] [--format json]
          installo explain <msi> [--format json]
          installo transform <product.msi> -o <custom.mst> [--set PROP=value]... [--disable-feature <f>] [--from <edited.msi>]
                             [--applies-to exact|family|any] [--no-ice]   |   transform show <mst> --msi <product.msi>
                             |   transform <installo.yaml>   (builds the MSI and its 'transforms:')
          installo patch --baseline <v1.msi> [--baseline <v1.0.1.msi>]... --target <v1.1.msi> -o <update.msp> [--align-product-code]
                         [--family <name>] [--sequence <version>] [--no-supersede] [--no-validate]   |   patch show <msp>
                         |   patch <installo.yaml>   (builds the MSI and its 'patch:')
          installo feed <msi> --url <https msi url> (--key-env <NAME> | --key-file <pem>) [--channel stable] [--product <n>] [--version <v>]
                        [--notes <text> | --notes-file <file>] [--minimum-version <v>] [--rollback] [-o <feed.json>]
          installo serve [--stdio]
          installo version

        Global options:
          --verbose              show exception details
          --no-color             disable colored output
          --format text|json     diagnostics format (default text)
          --version, -h, --help
        """;

    private static readonly Dictionary<string, string> GlobalValues = new() { ["--format"] = "format" };

    private static readonly Dictionary<string, string> GlobalFlags = new()
    {
        ["--verbose"] = "verbose",
        ["--no-color"] = "no-color",
        ["-h"] = "help",
        ["--help"] = "help",
    };

    private static Task<int> Main(string[] args) =>
        RunAsync(args, new SafeWriter(Console.Out), new SafeWriter(Console.Error), ansiCapable: !Console.IsOutputRedirected && Environment.UserInteractive);

    /// <summary>Runs the tool in-process and returns the exit code (0 success, 1 errors, 2 unexpected failure).</summary>
    /// <param name="args">Command line arguments.</param>
    /// <param name="stdout">Receives normal output.</param>
    /// <param name="stderr">Receives usage errors and unexpected failures.</param>
    /// <param name="ansiCapable">True when stdout is a terminal that understands ANSI colors.</param>
    /// <param name="getEnvironmentVariable">Environment lookup; defaults to the process environment.</param>
    public static Task<int> RunAsync(
        string[] args,
        TextWriter stdout,
        TextWriter stderr,
        bool ansiCapable = false,
        Func<string, string?>? getEnvironmentVariable = null)
    {
        var getEnv = getEnvironmentVariable ?? Environment.GetEnvironmentVariable;
        var verbose = args.Contains("--verbose");
        try
        {
            return Task.FromResult(Run(args, stdout, stderr, ansiCapable, getEnv));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            stderr.WriteLine($"error: unexpected failure: {ex.Message}");
            if (verbose)
                stderr.WriteLine(ex.ToString());
            else
                stderr.WriteLine("Run with --verbose for details.");
            return Task.FromResult(2);
        }
    }

    private static int Run(string[] args, TextWriter stdout, TextWriter stderr, bool ansiCapable, Func<string, string?> getEnv)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help" or "/?")
        {
            stdout.WriteLine(Usage);
            return args.Length == 0 ? 1 : 0;
        }

        if (args[0] == "--version")
            args = ["version"];

        var command = args[0];
        if (command.StartsWith('-'))
            return UsageError($"Unknown command or option {command}.", stderr);

        var (values, flags) = OptionsFor(command);
        if (values is null || flags is null)
            return UsageError($"Unknown command '{command}'.", stderr);

        var parsed = ParsedArgs.Parse(args.Skip(1), values, flags);
        // Help wins over everything else on the line; there is one usage text for all commands.
        if (parsed.Has("help"))
        {
            stdout.WriteLine(Usage);
            return 0;
        }

        if (parsed.Error is not null)
            return UsageError(parsed.Error, stderr);

        if (command is "build" or "lint" && parsed.Positionals.Count > 1)
            return UsageError($"Unexpected argument '{parsed.Positionals[1]}': {command} takes one installo.yaml or folder.", stderr);

        var format = parsed.Get("format") ?? "text";
        if (format is not ("text" or "json"))
            return UsageError("--format must be 'text' or 'json'.", stderr);

        var color = ansiCapable && !parsed.Has("no-color") && string.IsNullOrEmpty(getEnv("NO_COLOR")) && format == "text";
        var ctx = new CommandContext(
            stdout,
            stderr,
            new DiagnosticPrinter(color, Directory.GetCurrentDirectory()),
            format == "json",
            parsed.Has("verbose"),
            parsed);

        return command switch
        {
            "init" => Commands.Init(ctx),
            "build" => Commands.Build(ctx),
            "validate" => Commands.Validate(ctx),
            "lint" => Commands.Lint(ctx),
            "diff" => Commands.Diff(ctx),
            "outputs" => Commands.Outputs(ctx),
            "sign" => Commands.Sign(ctx),
            "test" => Commands.Test(ctx),
            "try" => Commands.Try(ctx),
            "log" => Commands.Log(ctx),
            "doctor" => Commands.Doctor(ctx),
            "suggest" => Commands.Suggest(ctx),
            "explain" => Commands.Explain(ctx),
            "serve" => Commands.Serve(ctx),
            "import" => Commands.Import(ctx),
            "repackage" => Commands.Repackage(ctx),
            "transform" => Commands.Transform(ctx),
            "patch" => Commands.Patch(ctx),
            "feed" => Commands.Feed(ctx),
            _ => Commands.Version(ctx),
        };
    }

    private static int UsageError(string message, TextWriter stderr)
    {
        stderr.WriteLine($"error: {message}");
        stderr.WriteLine("Run 'installo --help' for usage.");
        return 1;
    }

    private static (Dictionary<string, string>? Values, Dictionary<string, string>? Flags) OptionsFor(string command)
    {
        var values = new Dictionary<string, string>(GlobalValues);
        var flags = new Dictionary<string, string>(GlobalFlags);
        switch (command)
        {
            case "init":
                values["--name"] = "name";
                values["--manufacturer"] = "manufacturer";
                values["--dir"] = "dir";
                values["--template"] = "template";
                values["--exe"] = "exe";
                flags["--list-templates"] = "list-templates";
                flags["--force"] = "force";
                break;
            case "build":
                AddProfileOptions(values);
                values["-o"] = "output";
                values["--output"] = "output";
                values["--intermediate"] = "intermediate";
                flags["--no-validate"] = "no-validate";
                flags["--warnaserror"] = "warnaserror";
                flags["--no-sign"] = "no-sign";
                flags["--no-outputs"] = "no-outputs";
                values["--baseline"] = "baseline";
                break;
            case "import":
                values["-o"] = "output";
                values["--output"] = "output";
                break;
            case "repackage":
                values["--args"] = "args";
                values["-o"] = "output";
                values["--output"] = "output";
                values["--timeout"] = "timeout";
                flags["--keep-open"] = "keep-open";
                break;
            case "diff":
                values["--report"] = "report";
                break;
            case "outputs":
                AddProfileOptions(values);
                flags["--sbom"] = "sbom";
                flags["--psadt"] = "psadt";
                flags["--answers"] = "answers";
                flags["--pdf"] = "pdf";
                flags["--msix"] = "msix";
                flags["--no-sign"] = "no-sign";
                values["-o"] = "output";
                values["--output"] = "output";
                break;
            case "sign":
                AddProfileOptions(values);
                break;
            case "test":
                AddProfileOptions(values);
                values["--baseline"] = "baseline";
                values["--timeout"] = "timeout";
                values["--property"] = "property";
                flags["--keep-open"] = "keep-open";
                flags["--modify"] = "modify";
                flags["--rollback"] = "rollback";
                break;
            case "try":
                AddProfileOptions(values);
                values["--mode"] = "mode";
                values["--language"] = "language";
                values["--theme"] = "theme";
                break;
            case "validate":
                values["--cub"] = "cub";
                values["--suppress"] = "suppress";
                break;
            case "transform":
                AddProfileOptions(values);
                values["-o"] = "output";
                values["--output"] = "output";
                values["--set"] = "set";
                values["--from"] = "from";
                values["--disable-feature"] = "disable-feature";
                values["--msi"] = "msi";
                values["--applies-to"] = "applies-to";
                values["--cub"] = "cub";
                flags["--no-ice"] = "no-ice";
                break;
            case "patch":
                values["-o"] = "output";
                values["--output"] = "output";
                values["--baseline"] = "baseline";
                values["--target"] = "target";
                values["--display-name"] = "display-name";
                values["--description"] = "description";
                values["--more-info-url"] = "more-info-url";
                values["--classification"] = "classification";
                values["--patchwiz"] = "patchwiz";
                values["--family"] = "family";
                values["--sequence"] = "sequence";
                flags["--no-supersede"] = "no-supersede";
                AddProfileOptions(values);
                flags["--align-product-code"] = "align-product-code";
                flags["--no-validate"] = "no-validate";
                break;
            case "feed":
                values["--url"] = "url";
                values["--product"] = "product";
                values["--channel"] = "channel";
                values["--version"] = "version";
                values["--notes"] = "notes";
                values["--notes-file"] = "notes-file";
                values["--minimum-version"] = "minimum-version";
                values["--key-env"] = "key-env";
                values["--key-file"] = "key-file";
                values["-o"] = "output";
                values["--output"] = "output";
                flags["--rollback"] = "rollback";
                break;
            case "serve":
                flags["--stdio"] = "stdio";
                break;
            case "lint":
                AddProfileOptions(values);
                break;
            case "suggest":
                values["--project"] = "project";
                values["--yaml-dir"] = "yaml-dir";
                break;
            case "log":
            case "doctor":
            case "explain":
            case "version":
                break;
            default:
                return (null, null);
        }

        return (values, flags);
    }

    private static void AddProfileOptions(Dictionary<string, string> values)
    {
        values["--profile"] = "profile";
        values["--var"] = "var";
    }

    internal static string ToolVersion()
    {
        var info = typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return (info ?? "0.0.0").Split('+')[0];
    }

    /// <summary>
    /// Console writer that ignores I/O errors. A command started without a console (hidden or detached, for example from a
    /// script) can get invalid standard handles; progress output must not end such a long running command half way.
    /// </summary>
    private sealed class SafeWriter(TextWriter inner) : TextWriter
    {
        public override System.Text.Encoding Encoding => inner.Encoding;

        public override void Write(char value) => Try(() => inner.Write(value));

        public override void Write(string? value) => Try(() => inner.Write(value));

        public override void WriteLine(string? value) => Try(() => inner.WriteLine(value));

        public override void Flush() => Try(inner.Flush);

        private static void Try(Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or UnauthorizedAccessException)
            {
            }
        }
    }
}

/// <summary>Everything a command handler needs.</summary>
internal sealed record CommandContext(
    TextWriter Out,
    TextWriter Err,
    DiagnosticPrinter Printer,
    bool Json,
    bool Verbose,
    ParsedArgs Args)
{
    /// <summary>Prints diagnostics in the selected format.</summary>
    public void Print(IReadOnlyCollection<Diagnostic> diagnostics)
    {
        if (Json)
            Printer.WriteJson(Out, diagnostics);
        else
            Printer.WriteText(Out, diagnostics);
    }

    /// <summary>Prints one calm progress line; skipped in JSON mode so stdout stays valid JSON.</summary>
    public void Progress(string line)
    {
        if (!Json)
            Out.WriteLine(line);
    }

    /// <summary>Prints a human summary line; skipped in JSON mode so stdout stays valid JSON.</summary>
    public void Summary(string line)
    {
        if (!Json)
            Out.WriteLine(line);
    }
}
