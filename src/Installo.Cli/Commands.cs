using System.Text.RegularExpressions;
using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Parsing;
using Installo.Core.Validation;

namespace Installo.Cli;

/// <summary>Thin handlers for each command. Each returns the process exit code.</summary>
internal static class Commands
{
    /// <summary>Prints the tool version.</summary>
    public static int Version(CommandContext ctx)
    {
        ctx.Out.WriteLine($"installo {Program.ToolVersion()}");
        return 0;
    }

    /// <summary>Writes a starter installo.yaml.</summary>
    public static int Init(CommandContext ctx)
    {
        var dir = Path.GetFullPath(ctx.Args.Get("dir") ?? ".");
        var file = Path.Combine(dir, "installo.yaml");
        if (File.Exists(file) && !ctx.Args.Has("force"))
        {
            ctx.Err.WriteLine($"error: {ctx.Printer.RelativePath(file)} already exists. Use --force to overwrite it.");
            return 1;
        }

        var name = ctx.Args.Get("name") ?? new DirectoryInfo(dir).Name;
        var manufacturer = ctx.Args.Get("manufacturer") ?? "My Company";
        Directory.CreateDirectory(dir);
        File.WriteAllText(file, InitTemplate.Render(name, manufacturer, Guid.NewGuid()));

        ctx.Out.WriteLine($"Created {ctx.Printer.RelativePath(file)}");
        ctx.Out.WriteLine("Next steps:");
        ctx.Out.WriteLine("  1. Publish your app (for example: dotnet publish -c Release).");
        ctx.Out.WriteLine("  2. Edit installo.yaml: product name, version and files.");
        ctx.Out.WriteLine("  3. Run: installo lint");
        ctx.Out.WriteLine("  4. Run: installo build");
        return 0;
    }

    /// <summary>Parses only and prints diagnostics.</summary>
    public static int Lint(CommandContext ctx)
    {
        if (!TryResolveYaml(ctx, out var yaml))
            return 1;

        var parse = ProjectParser.ParseFile(yaml);
        ctx.Print(parse.Diagnostics.ToList());
        var failed = parse.HasErrors;
        ctx.Summary(failed
            ? ctx.Printer.Failure($"Lint failed ({DiagnosticPrinter.Counts(parse.Diagnostics)})")
            : ctx.Printer.Success($"Lint passed ({DiagnosticPrinter.Counts(parse.Diagnostics)})"));
        return failed ? 1 : 0;
    }

    /// <summary>Parses, builds and (unless disabled) validates.</summary>
    public static int Build(CommandContext ctx)
    {
        if (!TryResolveYaml(ctx, out var yaml))
            return 1;

        var warnAsError = ctx.Args.Has("warnaserror");
        var all = new List<Diagnostic>();
        var parse = ProjectParser.ParseFile(yaml);
        all.AddRange(parse.Diagnostics);

        string? output = null;
        if (!parse.HasErrors && parse.Project is { } project)
        {
            var yamlDir = Path.GetDirectoryName(yaml)!;
            var msi = Path.GetFullPath(ctx.Args.Get("output") ?? Path.Combine(
                yamlDir,
                "out",
                SafeFileName($"{project.Product.Name}-{project.Product.Version}-{project.Platform.ToString().ToLowerInvariant()}.msi")));
            var intermediate = Path.GetFullPath(ctx.Args.Get("intermediate") ?? Path.Combine(yamlDir, "obj", "installo"));

            try
            {
                var result = MsiBuilder.Build(project, new BuildOptions(msi, intermediate));
                all.AddRange(result.Diagnostics);
                if (result.Success && !HasErrors(all, false))
                {
                    output = result.OutputPath ?? msi;
                    if (!ctx.Args.Has("no-validate"))
                        all.AddRange(IceValidator.Validate(output));
                }
            }
            catch (NotImplementedException ex)
            {
                ctx.Print(all);
                ctx.Err.WriteLine($"error: not implemented yet: {ex.Message}");
                return 1;
            }
        }

        ctx.Print(all);
        var failed = output is null || HasErrors(all, warnAsError);
        ctx.Summary(failed
            ? ctx.Printer.Failure($"Build failed ({DiagnosticPrinter.Counts(all, warnAsError)})")
            : ctx.Printer.Success($"Build succeeded: {ctx.Printer.RelativePath(output!)} ({DiagnosticPrinter.Counts(all)})"));
        return failed ? 1 : 0;
    }

    /// <summary>Runs ICE validation on an existing MSI.</summary>
    public static int Validate(CommandContext ctx)
    {
        if (ctx.Args.Positionals.Count != 1)
        {
            ctx.Err.WriteLine("error: validate needs exactly one argument: the path of an .msi file.");
            return 1;
        }

        var msi = Path.GetFullPath(ctx.Args.Positionals[0]);
        if (!File.Exists(msi))
        {
            ctx.Err.WriteLine($"error: file not found: {ctx.Printer.RelativePath(msi)}");
            return 1;
        }

        IReadOnlyList<Diagnostic> diagnostics;
        try
        {
            diagnostics = IceValidator.Validate(msi, ctx.Args.Get("cub"));
        }
        catch (NotImplementedException ex)
        {
            ctx.Err.WriteLine($"error: not implemented yet: {ex.Message}");
            return 1;
        }

        var suppressed = (ctx.Args.Get("suppress") ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => new Regex($@"\b{Regex.Escape(s)}\b", RegexOptions.IgnoreCase))
            .ToList();
        var shown = diagnostics.Where(d => !suppressed.Any(r => r.IsMatch(d.Message) || r.IsMatch(d.Code))).ToList();

        ctx.Print(shown);
        var failed = HasErrors(shown, false);
        ctx.Summary(failed
            ? ctx.Printer.Failure($"Validation failed ({DiagnosticPrinter.Counts(shown)})")
            : ctx.Printer.Success($"Validation passed ({DiagnosticPrinter.Counts(shown)})"));
        return failed ? 1 : 0;
    }

    private static bool HasErrors(IEnumerable<Diagnostic> diagnostics, bool warningsAreErrors) =>
        diagnostics.Any(d => d.Severity == Severity.Error || (warningsAreErrors && d.Severity == Severity.Warning));

    private static string SafeFileName(string name) =>
        string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

    private static bool TryResolveYaml(CommandContext ctx, out string yaml)
    {
        yaml = "";
        var arg = ctx.Args.Positionals.Count > 0 ? ctx.Args.Positionals[0] : ".";
        var full = Path.GetFullPath(arg);
        if (Directory.Exists(full))
        {
            var found = new[] { "installo.yaml", "installo.yml" }.Select(n => Path.Combine(full, n)).FirstOrDefault(File.Exists);
            if (found is null)
            {
                ctx.Err.WriteLine($"error: no installo.yaml found in {ctx.Printer.RelativePath(full)}. Run 'installo init' to create one.");
                return false;
            }

            full = found;
        }
        else if (!File.Exists(full))
        {
            ctx.Err.WriteLine($"error: file not found: {ctx.Printer.RelativePath(full)}");
            return false;
        }

        yaml = full;
        return true;
    }
}
