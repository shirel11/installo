using Installo.Core.Build.EmbeddedUi;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Cli;

internal static partial class Commands
{
    /// <summary>
    /// Opens the interactive trial of the installer UI: the real native window with the project's pages, navigation, validation and rules. Nothing is
    /// installed and nothing on the machine changes (the progress is simulated, a <c>run</c> only shows a notice). Returns when the window is closed.
    /// </summary>
    public static int Try(CommandContext ctx)
    {
        if (!TryResolveYaml(ctx, out var yaml))
            return 1;
        if (!TryParseOptions(ctx, out var parseOptions))
            return 1;

        var mode = ctx.Args.Get("mode") ?? "install";
        if (mode is not ("install" or "upgrade"))
        {
            ctx.Err.WriteLine("error: --mode must be install or upgrade.");
            return 1;
        }

        var theme = ctx.Args.Get("theme");
        if (theme is not (null or "light" or "dark"))
        {
            ctx.Err.WriteLine("error: --theme must be light or dark.");
            return 1;
        }

        var parse = ProjectLoader.LoadFile(yaml, parseOptions);
        if (parse.HasErrors || parse.Project is not { } project)
        {
            ctx.Print(parse.Diagnostics.ToList());
            ctx.Summary(ctx.Printer.Failure($"Trial not started ({DiagnosticPrinter.Counts(parse.Diagnostics)})"));
            return 1;
        }

        // the steps do not run in a trial: print what the real setup would do, in the order it runs the steps
        var steps = project.Steps.Where(x => x.On.Contains(mode == "upgrade" ? StepPhase.Upgrade : StepPhase.Install)).OrderBy(x => x.At).ToList();
        foreach (var step in steps)
        {
            ctx.Out.WriteLine($"would do ({StepStageText(step.At)}): {step.Id}: {TrialStep.Describe(step)}");
        }

        if (project.Checks.Count + project.Pages.Sum(p => p.Fields.Sum(f => f.Checks.Count)) > 0)
        {
            ctx.Out.WriteLine("The checks run for real in this trial: a folder, a file, a port or a script is tested on this computer.");
        }

        var result = TrialLauncher.Start(EmbeddedUiPreviewData.Create(project), mode == "upgrade" ? TrialMode.Upgrade : TrialMode.Install,
            ctx.Args.Get("language"), theme is null ? null : theme == "dark");
        if (!result.Started || result.Process is not { } process)
        {
            ctx.Err.WriteLine($"error: {result.Error}");
            return 1;
        }

        ctx.Out.WriteLine($"Trial window open ({mode}). Nothing is installed. Close the window to finish.");
        process.WaitForExit();
        process.Dispose();
        return 0;
    }

    private static string StepStageText(StepStage stage) => stage switch
    {
        StepStage.BeforeFiles => "before the files",
        StepStage.End => "at the end",
        _ => "after the files",
    };
}
