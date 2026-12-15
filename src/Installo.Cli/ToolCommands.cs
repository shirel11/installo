using Installo.Core.Authoring;
using Installo.Core.Diagnostics;
using Installo.Core.Lint;
using Installo.Core.Outputs;
using Installo.Core.Parsing;
using Installo.Core.Pipeline;
using Installo.Core.Signing;

namespace Installo.Cli;

internal static partial class Commands
{
    /// <summary>Compares two MSIs with the Upgrade Guard.</summary>
    public static int Diff(CommandContext ctx)
    {
        if (ctx.Args.Positionals.Count != 2)
        {
            ctx.Err.WriteLine("error: diff needs two arguments: <old.msi> <new.msi>.");
            return 1;
        }

        var oldMsi = Path.GetFullPath(ctx.Args.Positionals[0]);
        var newMsi = Path.GetFullPath(ctx.Args.Positionals[1]);
        foreach (var file in new[] { oldMsi, newMsi })
        {
            if (!File.Exists(file))
            {
                ctx.Err.WriteLine($"error: file not found: {ctx.Printer.RelativePath(file)}");
                return 1;
            }
        }

        var found = UpgradeGuard.Compare(oldMsi, newMsi).ToList();
        if (ctx.Args.Get("report") is { } report)
        {
            var path = Path.GetFullPath(report);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, UpgradeReport.ToMarkdown(oldMsi, newMsi, found));
            ctx.Progress($"Wrote {ctx.Printer.RelativePath(path)}");
        }

        ctx.Print(found);
        var failed = HasErrors(found, false);
        ctx.Summary(failed
            ? ctx.Printer.Failure($"Upgrade check failed ({DiagnosticPrinter.Counts(found)})")
            : ctx.Printer.Success($"Upgrade check passed ({DiagnosticPrinter.Counts(found)})"));
        return failed ? 1 : 0;
    }

    /// <summary>Regenerates Intune, winget and the deployment guide for an existing MSI.</summary>
    public static int Outputs(CommandContext ctx)
    {
        if (ctx.Args.Positionals.Count is < 1 or > 2)
        {
            ctx.Err.WriteLine("error: outputs needs an .msi file and optionally an installo.yaml: outputs <msi> [<yaml>].");
            return 1;
        }

        var msi = Path.GetFullPath(ctx.Args.Positionals[0]);
        if (!File.Exists(msi))
        {
            ctx.Err.WriteLine($"error: file not found: {ctx.Printer.RelativePath(msi)}");
            return 1;
        }

        var all = new List<Diagnostic>();
        Installo.Core.Model.InstalloProject? project = null;
        SigningOptions? signing = null;
        if (ctx.Args.Positionals.Count == 2)
        {
            if (!TryResolveYaml(ctx, ctx.Args.Positionals[1], out var yaml))
                return 1;
            if (!TryParseOptions(ctx, out var parseOptions))
                return 1;
            var parse = ProjectLoader.LoadFile(yaml, parseOptions);
            all.AddRange(parse.Diagnostics);
            if (parse.HasErrors || parse.Project is null)
            {
                ctx.Print(all);
                ctx.Summary(ctx.Printer.Failure($"Outputs failed ({DiagnosticPrinter.Counts(all)})"));
                return 1;
            }

            project = parse.Project;
            if (project.Signing is not null && !ctx.Args.Has("no-sign"))
            {
                var (options, error) = SigningMapper.Map(project.Signing, Path.GetDirectoryName(yaml)!);
                if (error is not null)
                    all.Add(error);
                signing = options;
            }
        }

        var folder = Path.GetFullPath(ctx.Args.Get("output") ?? Path.Combine(Path.GetDirectoryName(msi)!, "outputs"));
        ctx.Progress($"Writing outputs for {Path.GetFileName(msi)}");
        var outcome = OutputsOperation.Run(new OutputsRequest(msi)
        {
            Project = project,
            Folder = folder,
            Sbom = ctx.Args.Has("sbom"),
            Psadt = ctx.Args.Has("psadt"),
            Answers = ctx.Args.Has("answers"),
            GuidePdf = ctx.Args.Has("pdf"),
            Msix = ctx.Args.Has("msix"),
            Signing = signing,
        });
        var result = outcome.Result;
        all.AddRange(result.Diagnostics);

        ctx.Print(all);
        foreach (var file in result.Files)
            ctx.Summary($"  output: {ctx.Printer.RelativePath(file)}");
        var failed = HasErrors(all, false);
        ctx.Summary(failed
            ? ctx.Printer.Failure($"Outputs failed ({DiagnosticPrinter.Counts(all)})")
            : ctx.Printer.Success($"Outputs written to {ctx.Printer.RelativePath(folder)} ({DiagnosticPrinter.Counts(all)})"));
        return failed ? 1 : 0;
    }

    /// <summary>Signs files with the signing settings of a project.</summary>
    public static int Sign(CommandContext ctx)
    {
        var positionals = ctx.Args.Positionals.ToList();
        string? yamlArg = null;
        if (positionals.Count > 0 && IsYamlArgument(positionals[^1]))
        {
            yamlArg = positionals[^1];
            positionals.RemoveAt(positionals.Count - 1);
        }

        yamlArg ??= ".";
        if (positionals.Count == 0)
        {
            ctx.Err.WriteLine("error: sign needs at least one file: sign <file...> [<installo.yaml>].");
            return 1;
        }

        if (!TryResolveYaml(ctx, yamlArg, out var yaml))
            return 1;

        if (!TryParseOptions(ctx, out var parseOptions))
            return 1;
        var all = new List<Diagnostic>();
        var parse = ProjectLoader.LoadFile(yaml, parseOptions);
        all.AddRange(parse.Diagnostics);
        var missingSection = false;
        if (!parse.HasErrors && parse.Project is { } project)
        {
            var files = positionals.Select(Path.GetFullPath).ToList();
            ctx.Progress($"Signing {files.Count} file{(files.Count == 1 ? "" : "s")}");
            var outcome = SignOperation.Run(project, Path.GetDirectoryName(yaml)!, files);
            if (!outcome.HasSigningSection)
            {
                missingSection = true;
                ctx.Err.WriteLine($"error: {ctx.Printer.RelativePath(yaml)} has no signing section.");
            }

            all.AddRange(outcome.Diagnostics);
        }

        ctx.Print(all);
        var failed = parse.HasErrors || missingSection || HasErrors(all, false);
        ctx.Summary(failed
            ? ctx.Printer.Failure($"Signing failed ({DiagnosticPrinter.Counts(all)})")
            : ctx.Printer.Success($"Signing succeeded ({DiagnosticPrinter.Counts(all)})"));
        return failed ? 1 : 0;
    }

    private static bool IsYamlArgument(string arg) =>
        Directory.Exists(arg) || arg.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase) || arg.EndsWith(".yml", StringComparison.OrdinalIgnoreCase);
}
