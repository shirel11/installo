using System.Globalization;
using Installo.Cli.Sandbox;
using Installo.Core.Diagnostics;
using Installo.Core.Import;

namespace Installo.Cli;

internal static partial class Commands
{
    private const int DefaultRepackageMinutes = 20;

    /// <summary>Extra time on top of the installer timeout for starting the Sandbox, the two snapshots and the export.</summary>
    private const int RepackageOverheadMinutes = 25;

    /// <summary>Runs a setup program or MSI in Windows Sandbox, captures what it changes and writes an Installo project.</summary>
    public static int Repackage(CommandContext ctx)
    {
        if (ctx.Args.Positionals.Count != 1)
        {
            ctx.Err.WriteLine("error: usage: installo repackage <setup.exe|installer.msi> [--args \"<silent args>\"] [--output <folder>] [--timeout <minutes>]");
            return 1;
        }

        var installer = Path.GetFullPath(ctx.Args.Positionals[0]);
        if (!File.Exists(installer))
        {
            ctx.Err.WriteLine($"error: file not found: {ctx.Printer.RelativePath(installer)}");
            return 1;
        }

        if (!installer.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !installer.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Err.WriteLine("error: repackage needs a setup program (.exe) or an .msi file.");
            return 1;
        }

        var minutes = DefaultRepackageMinutes;
        if (ctx.Args.Get("timeout") is { } t && (!int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out minutes) || minutes <= 0))
        {
            ctx.Err.WriteLine("error: --timeout must be a positive number of minutes.");
            return 1;
        }

        var output = Path.GetFullPath(ctx.Args.Get("output") ?? Path.Combine(Directory.GetCurrentDirectory(), Path.GetFileNameWithoutExtension(installer) + "-installo"));
        if (File.Exists(output) || (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any()))
        {
            ctx.Err.WriteLine($"error: the output folder {ctx.Printer.RelativePath(output)} exists and is not empty. Choose another --output.");
            return 1;
        }

        if (!SandboxRunner.IsAvailable())
        {
            ctx.Err.WriteLine($"error: {SandboxRunner.HowToEnable}");
            return 1;
        }

        if (SandboxRunner.IsRunning())
        {
            ctx.Err.WriteLine("error: Windows Sandbox is already running. Only one Sandbox can run at a time, close it and try again.");
            return 1;
        }

        var work = Path.Combine(Path.GetTempPath(), "installo-repackage-" + Guid.NewGuid().ToString("N")[..8]);
        ctx.Progress($"Preparing {work}");
        var wait = TimeSpan.FromMinutes(minutes + RepackageOverheadMinutes);
        string? captureText;
        try
        {
            // The silent arguments can hold secrets: they are never printed and the data file is deleted when the run ends.
            var wsb = RepackageFiles.Prepare(work, installer, ctx.Args.Get("args") ?? "", minutes * 60, ctx.Args.Has("keep-open"));
            ctx.Progress($"Starting Windows Sandbox, waiting up to {wait.TotalMinutes:0} minutes (installer up to {minutes} minutes)");
            captureText = SandboxRunner.Run(wsb, work, RepackageFiles.CaptureName, wait, text =>
            {
                _ = RepackageCapture.Parse(text);
                return text;
            }, ctx.Args.Has("keep-open"));
        }
        finally
        {
            RepackageFiles.DeleteConfig(work);
        }

        var logs = Path.Combine(work, "logs");
        if (captureText is null)
        {
            ctx.Err.WriteLine($"error: timed out after {wait.TotalMinutes:0} minutes without a capture. Logs so far: {logs}");
            return 1;
        }

        var exit = RepackageFromCapture(ctx, Path.Combine(work, RepackageFiles.CaptureName), Path.Combine(work, RepackageFiles.StoreFolder), output);
        if (exit == 0)
        {
            TryDeleteFolder(Path.Combine(work, RepackageFiles.StoreFolder));
            ctx.Progress($"Sandbox logs: {logs}");
        }
        else
        {
            ctx.Progress($"The capture was kept: {work}");
        }

        return exit;
    }

    /// <summary>Converts a finished capture into the output folder and prints the result. No Sandbox involved.</summary>
    /// <param name="ctx">Command context.</param>
    /// <param name="captureJson">Path of <c>capture.json</c>.</param>
    /// <param name="storeFolder">Folder with the stored copies of the captured files.</param>
    /// <param name="output">Output folder.</param>
    internal static int RepackageFromCapture(CommandContext ctx, string captureJson, string storeFolder, string output)
    {
        var options = new RepackageOptions(output);
        var result = RepackageImporter.Import(captureJson, options);
        var diagnostics = result.Diagnostics.ToList();
        if (result.Success)
            diagnostics.AddRange(RepackageImporter.WriteOutput(result, storeFolder, output, options));

        ctx.Print(diagnostics);
        if (!result.Success)
        {
            ctx.Summary(ctx.Printer.Failure("Repackage failed"));
            return 1;
        }

        var yaml = Path.Combine(output, options.YamlFileName);
        var report = Path.Combine(output, "repackage-report.md");
        ctx.Summary(ctx.Printer.Success($"Wrote {ctx.Printer.RelativePath(yaml)}, {ctx.Printer.RelativePath(Path.Combine(output, options.FilesFolderName))}{Path.DirectorySeparatorChar} and {ctx.Printer.RelativePath(report)} ({DiagnosticPrinter.Counts(diagnostics)})"));
        return 0;
    }

    private static void TryDeleteFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Temp folder: leaving it is harmless.
        }
    }
}
