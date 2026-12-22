using Installo.Core.Authoring;
using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Parsing;
using Installo.Core.Validation;

namespace Installo.Cli;

/// <summary>Thin handlers for each command. Each returns the process exit code.</summary>
internal static partial class Commands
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
        if (ctx.Args.Has("list-templates"))
        {
            foreach (var (templateName, description) in ProjectTemplates.All)
                ctx.Out.WriteLine($"{templateName,-20} {description}");
            return 0;
        }

        var template = ctx.Args.Get("template");
        if (template is not null && !ProjectTemplates.Exists(template))
        {
            ctx.Err.WriteLine($"error: unknown template '{template}'. Run 'installo init --list-templates' to see the names.");
            return 1;
        }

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
        var exe = ctx.Args.Get("exe") ?? ProjectTemplates.Identifier(name) + ".exe";
        File.WriteAllText(file, template is null
            ? ProjectTemplates.RenderBlank(name, manufacturer, Guid.NewGuid())
            : ProjectTemplates.Render(template, name, manufacturer, Guid.NewGuid(), exe));

        ctx.Out.WriteLine($"Created {ctx.Printer.RelativePath(file)}");
        ctx.Out.WriteLine("Next steps:");
        ctx.Out.WriteLine("  1. Publish your app (for example: dotnet publish -c Release).");
        ctx.Out.WriteLine("  2. Edit installo.yaml: product name, version and files.");
        ctx.Out.WriteLine("  3. Run: installo lint");
        ctx.Out.WriteLine("  4. Run: installo build");
        return 0;
    }

    /// <summary>Parses the YAML, runs the build's checks without writing anything and prints diagnostics.</summary>
    public static int Lint(CommandContext ctx)
    {
        if (!TryResolveYaml(ctx, out var yaml))
            return 1;

        if (!TryParseOptions(ctx, out var parseOptions))
            return 1;
        var parse = ProjectLoader.LoadFile(yaml, parseOptions);
        var diagnostics = parse.Diagnostics.ToList();
        if (!parse.HasErrors && parse.Project is { } project)
        {
            var baseline = project.Upgrade.Baseline is { Length: > 0 } rel ? Path.GetFullPath(Path.Combine(Path.GetDirectoryName(yaml)!, rel)) : null;
            diagnostics.AddRange(MsiBuilder.Check(project, File.Exists(baseline) ? baseline : null));
        }

        ctx.Print(diagnostics);
        var failed = HasErrors(diagnostics, false);
        ctx.Summary(failed
            ? ctx.Printer.Failure($"Lint failed ({DiagnosticPrinter.Counts(diagnostics)})")
            : ctx.Printer.Success($"Lint passed ({DiagnosticPrinter.Counts(diagnostics)})"));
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

        var suppress = (ctx.Args.Get("suppress") ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        IReadOnlyList<Diagnostic> shown;
        try
        {
            shown = IceValidator.Validate(msi, ctx.Args.Get("cub"), includeInfo: false, suppress);
        }
        catch (FileNotFoundException ex)
        {
            ctx.Err.WriteLine($"error: {ex.Message}");
            return 1;
        }

        ctx.Print(shown);
        var failed = HasErrors(shown, false);
        ctx.Summary(failed
            ? ctx.Printer.Failure($"Validation failed ({DiagnosticPrinter.Counts(shown)})")
            : ctx.Printer.Success($"Validation passed ({DiagnosticPrinter.Counts(shown)})"));
        return failed ? 1 : 0;
    }

    /// <summary>Reads <c>--profile</c> and the repeatable <c>--var name=value</c> into parser options; prints a usage error and returns false when malformed.</summary>
    internal static bool TryParseOptions(CommandContext ctx, out ParseOptions options)
    {
        var error = ParseOptions.TryParseAssignments(ctx.Args.GetAll("var"), out var variables);
        if (error is not null)
        {
            ctx.Err.WriteLine($"error: {error}");
            options = new ParseOptions();
            return false;
        }

        options = new ParseOptions { Profile = ctx.Args.Get("profile"), Variables = variables };
        return true;
    }

    internal static bool HasErrors(IEnumerable<Diagnostic> diagnostics, bool warningsAreErrors) =>
        diagnostics.Any(d => d.Severity == Severity.Error || (warningsAreErrors && d.Severity == Severity.Warning));

    internal static string SafeFileName(string name) =>
        string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

    private static bool TryResolveYaml(CommandContext ctx, out string yaml) =>
        TryResolveYaml(ctx, ctx.Args.Positionals.Count > 0 ? ctx.Args.Positionals[0] : ".", out yaml);

    private static bool TryResolveYaml(CommandContext ctx, string arg, out string yaml)
    {
        yaml = "";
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
