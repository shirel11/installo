using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Pipeline;

namespace Installo.Cli;

internal static partial class Commands
{
    /// <summary>
    /// The full build pipeline: parse, signing options, sign or scan binaries, build the MSI, ICE, Upgrade Guard,
    /// sign the MSI, outputs (after signing, so hashes match the signed file), summary.
    /// It stops at the first step that produced errors, after printing everything found so far.
    /// The steps live in <see cref="BuildPipeline"/> (Core) so MSBuild runs the very same pipeline.
    /// </summary>
    public static int Build(CommandContext ctx)
    {
        if (!TryResolveYaml(ctx, out var yaml))
            return 1;

        if (!TryParseOptions(ctx, out var parseOptions))
            return 1;
        var warnAsError = ctx.Args.Has("warnaserror");
        var result = BuildPipeline.Run(new BuildPipelineOptions(yaml)
        {
            OutputPath = ctx.Args.Get("output"),
            IntermediateDirectory = ctx.Args.Get("intermediate"),
            Validate = !ctx.Args.Has("no-validate"),
            WarningsAsErrors = warnAsError,
            Sign = !ctx.Args.Has("no-sign"),
            WriteOutputs = !ctx.Args.Has("no-outputs"),
            BaselinePath = ctx.Args.Get("baseline"),
            Progress = ctx.Progress,
            DisplayPath = ctx.Printer.RelativePath,
        });

        ctx.Print(result.Diagnostics.ToList());
        if (result.NotImplementedMessage is not null)
        {
            ctx.Err.WriteLine($"error: not implemented yet: {result.NotImplementedMessage}");
            return 1;
        }

        if (result.Succeeded)
        {
            foreach (var file in result.OutputFiles)
                ctx.Summary($"  output: {ctx.Printer.RelativePath(file)}");
            ctx.Summary(ctx.Printer.Success($"Build succeeded: {ctx.Printer.RelativePath(result.MsiPath!)} ({DiagnosticPrinter.Counts(result.Diagnostics.ToList())})"));
            return 0;
        }

        ctx.Summary(ctx.Printer.Failure($"Build failed ({DiagnosticPrinter.Counts(result.Diagnostics.ToList(), warnAsError)})"));
        return 1;
    }

    /// <summary>Default MSI path: <c>out/&lt;name&gt;-&lt;version&gt;-&lt;platform&gt;.msi</c> next to the YAML file.</summary>
    internal static string DefaultMsiPath(InstalloProject project, string yamlDir) => BuildPipeline.DefaultMsiPath(project, yamlDir);
}
