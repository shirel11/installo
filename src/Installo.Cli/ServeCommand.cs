using System.Diagnostics;
using System.Text.Json;
using Installo.Cli.Sandbox;
using Installo.Core.Outputs;
using Installo.Server;

namespace Installo.Cli;

internal static partial class Commands
{
    /// <summary>
    /// Runs the Installo language and automation server (JSON-RPC over stdin and stdout, LSP framing) until the editor
    /// closes the pipe or sends <c>exit</c>. Standard output carries only the protocol; logs go to standard error.
    /// </summary>
    public static int Serve(CommandContext ctx)
    {
        using var input = Console.OpenStandardInput();
        using var output = Console.OpenStandardOutput();
        var server = new InstalloServer(input, output, new ServerOptions { Log = ctx.Err, Hooks = ServeHooks.Create() });
        return server.RunAsync().GetAwaiter().GetResult();
    }
}

/// <summary>Connects the server library to the parts of the CLI that it cannot reference: signing, outputs and the Sandbox.</summary>
internal static class ServeHooks
{
    private const int PollMilliseconds = 2000;

    /// <summary>Creates the hooks that give <c>installo serve</c> the same behavior as <c>installo build</c> and <c>installo test</c>.</summary>
    public static ServerHooks Create() => new()
    {
        RunSandboxTest = RunSandboxTest,
    };

    private static SandboxTestResult RunSandboxTest(SandboxTestRequest request, IProgress<string> progress, CancellationToken cancellationToken)
    {
        if (!SandboxRunner.IsAvailable())
        {
            throw new InvalidOperationException(SandboxRunner.HowToEnable);
        }

        if (SandboxRunner.IsRunning())
        {
            throw new InvalidOperationException("Windows Sandbox is already running. Only one Sandbox can run at a time, close it and try again.");
        }

        var manufacturer = MsiInfo.Read(request.MsiPath).Manufacturer;
        var work = Path.Combine(Path.GetTempPath(), "installo-test-" + Guid.NewGuid().ToString("N")[..8]);
        progress.Report("Preparing " + work);
        try
        {
            return RunPrepared(request, progress, cancellationToken, work, manufacturer);
        }
        finally
        {
            // Property values can be secrets: never leave them in the host temp folder.
            SandboxProperties.Delete(work);
        }
    }

    private static SandboxTestResult RunPrepared(SandboxTestRequest request, IProgress<string> progress, CancellationToken cancellationToken, string work, string manufacturer)
    {
        SandboxModifyPlan? modifyPlan = null;
        if (request.Modify)
        {
            try
            {
                modifyPlan = SandboxMatrix.PlanModify(request.MsiPath, request.Features, out var skipped);
                if (modifyPlan is null)
                {
                    progress.Report($"Modify skipped, {skipped}");
                }
            }
            catch (Core.Msi.MsiException ex)
            {
                throw new InvalidOperationException($"Could not read the features of the MSI: {ex.Message}", ex);
            }
        }

        var wsb = SandboxRunner.Prepare(work, request.MsiPath, request.BaselinePath, manufacturer, request.KeepOpen,
            request.Expect, request.Platform, request.Scope, request.Properties, modifyPlan, request.Rollback);
        progress.Report($"Starting Windows Sandbox, waiting up to {request.TimeoutMinutes} minutes");

        using var started = Process.Start(new ProcessStartInfo(SandboxRunner.ExecutablePath, $"\"{wsb}\"") { UseShellExecute = false });
        var resultPath = Path.Combine(work, SandboxFiles.ResultName);
        var logs = Path.Combine(work, "logs");
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < TimeSpan.FromMinutes(request.TimeoutMinutes))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (File.Exists(resultPath))
            {
                try
                {
                    return Convert(SandboxResult.Parse(File.ReadAllText(resultPath)), logs);
                }
                catch (Exception ex) when (ex is IOException or JsonException)
                {
                    // Partially written or locked: try again on the next poll.
                }
            }

            cancellationToken.WaitHandle.WaitOne(PollMilliseconds);
        }

        throw new InvalidOperationException($"The test timed out after {request.TimeoutMinutes} minutes without results. Logs so far: {logs}");
    }

    private static SandboxTestResult Convert(SandboxResult result, string logs) => new(
        result.Success,
        logs,
        result.Steps.Select(s => new SandboxTestStep(s.Name, s.ExitCode, s.Succeeded, s.Log)).ToList(),
        result.Leftovers,
        result.Error)
    {
        Assertions = result.Assertions.Select(a => new SandboxTestAssertion(a.Index, a.Description, a.Phase, a.Status, a.Actual, a.Message)).ToList(),
        Modify = result.Modify is { } m ? new SandboxTestModify(m.Removed, m.FilesGone, m.StillPresent, m.NotRestored) : null,
        Rollback = result.Rollback is { } r ? new SandboxTestRollback(r.Triggered, r.Leftovers) : null,
    };
}
