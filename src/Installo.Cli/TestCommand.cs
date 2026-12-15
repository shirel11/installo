using System.Text.Json;
using Installo.Cli.Sandbox;
using Installo.Core.Diagnostics;
using Installo.Core.Lifecycle;
using Installo.Core.Model;
using Installo.Core.Outputs;
using Installo.Core.Parsing;

namespace Installo.Cli;

internal static partial class Commands
{
    private const int DefaultTimeoutMinutes = 15;
    private const int MaxLeftoversShown = 50;

    /// <summary>Runs the install, repair and uninstall lifecycle in Windows Sandbox and reports leftovers.</summary>
    public static int Test(CommandContext ctx)
    {
        var arg = ctx.Args.Positionals.Count > 0 ? ctx.Args.Positionals[0] : ".";
        string? msi = null;
        string? baseline = ctx.Args.Get("baseline") is { } b ? Path.GetFullPath(b) : null;
        InstalloProject? project = null;
        if (arg.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
            msi = Path.GetFullPath(arg);
        else
        {
            if (!TryResolveYaml(ctx, arg, out var yaml))
                return 1;
            if (!TryParseOptions(ctx, out var parseOptions))
                return 1;
            var parse = ProjectLoader.LoadFile(yaml, parseOptions);
            if (parse.HasErrors || parse.Project is not { } parsed)
            {
                ctx.Print(parse.Diagnostics.ToList());
                ctx.Summary(ctx.Printer.Failure($"Test not started ({DiagnosticPrinter.Counts(parse.Diagnostics)})"));
                return 1;
            }

            project = parsed;
            var yamlDir = Path.GetDirectoryName(yaml)!;
            msi = DefaultMsiPath(project, yamlDir);
            if (baseline is null && project.Upgrade.Baseline is { Length: > 0 } rel)
                baseline = Path.GetFullPath(Path.Combine(yamlDir, rel));
            if (File.Exists(msi) && File.GetLastWriteTimeUtc(msi) < File.GetLastWriteTimeUtc(yaml))
                ctx.Err.WriteLine($"warning: {ctx.Printer.RelativePath(msi)} is older than {ctx.Printer.RelativePath(yaml)}. Run 'installo build' first to test the current project.");
        }

        foreach (var file in new[] { msi, baseline }.OfType<string>())
        {
            if (!File.Exists(file))
            {
                ctx.Err.WriteLine($"error: file not found: {ctx.Printer.RelativePath(file)}. Run 'installo build' first.");
                return 1;
            }
        }

        // Each msiexec run in the offline Sandbox can wait about 2 minutes on the signature check; the extra steps need more time.
        var minutes = DefaultTimeoutMinutes + (ctx.Args.Has("modify") ? 10 : 0) + (ctx.Args.Has("rollback") ? 5 : 0);
        if (ctx.Args.Get("timeout") is { } t && (!int.TryParse(t, out minutes) || minutes <= 0))
        {
            ctx.Err.WriteLine("error: --timeout must be a positive number of minutes.");
            return 1;
        }

        if (SandboxProperties.Parse(ctx.Args.GetAll("property"), out var properties) is { } propertyError)
        {
            ctx.Err.WriteLine($"error: {propertyError}");
            return 1;
        }

        SandboxModifyPlan? modifyPlan = null;
        if (ctx.Args.Has("modify"))
        {
            try
            {
                modifyPlan = SandboxMatrix.PlanModify(msi, project?.Features, out var skipped);
                if (modifyPlan is null)
                    ctx.Err.WriteLine($"warning: --modify skipped, {skipped}.");
            }
            catch (Core.Msi.MsiException ex)
            {
                ctx.Err.WriteLine($"error: could not read the features of {ctx.Printer.RelativePath(msi)}: {ex.Message}");
                return 1;
            }
        }

        var rollback = ctx.Args.Has("rollback");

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

        var manufacturer = MsiInfo.Read(msi).Manufacturer;
        var work = Path.Combine(Path.GetTempPath(), "installo-test-" + Guid.NewGuid().ToString("N")[..8]);
        ctx.Progress($"Preparing {work}");
        string logs;
        SandboxResult? result;
        try
        {
            var wsb = SandboxRunner.Prepare(work, msi, baseline, manufacturer, ctx.Args.Has("keep-open"),
                project?.Expect, project?.Platform ?? Platform.X64, project?.Scope ?? InstallScope.PerMachine, properties, modifyPlan, rollback);
            ctx.Progress($"Starting Windows Sandbox, waiting up to {minutes} minutes");
            result = SandboxRunner.Run(wsb, work, TimeSpan.FromMinutes(minutes), ctx.Args.Has("keep-open"));
            logs = Path.Combine(work, "logs");
        }
        catch (InvalidOperationException ex)
        {
            ctx.Err.WriteLine($"error: {ex.Message}");
            return 1;
        }
        finally
        {
            // Property values can be secrets: never leave them in the host temp folder.
            SandboxProperties.Delete(work);
        }

        if (result is null)
        {
            var message = $"error: timed out after {minutes} minutes without results.{(ctx.Args.Has("keep-open") ? "" : " The Sandbox was closed.")} Logs so far: {logs}";
            ctx.Err.WriteLine(message);
            WriteFinalReport(work, message); // a run without a console still leaves a readable verdict
            return 1;
        }

        var exit = ReportTest(ctx, result, logs);
        WriteFinalReport(work, exit == 0 ? "Test passed." : "Test failed. See results.json and the logs in this folder.");
        return exit;
    }

    /// <summary>Writes <c>installo-test-result.txt</c> in the work folder, so the verdict exists even when the command ran without a console.</summary>
    private static void WriteFinalReport(string work, string text)
    {
        try
        {
            File.WriteAllText(Path.Combine(work, "installo-test-result.txt"), text + Environment.NewLine);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The report is a convenience; the exit code remains the result.
        }
    }

    internal static int ReportTest(CommandContext ctx, SandboxResult result, string logs)
    {
        var diagnostics = new List<Diagnostic>();
        foreach (var step in result.Steps.Where(s => !s.Succeeded))
            diagnostics.Add(new Diagnostic(SandboxCodes.StepFailed, Severity.Error, step.Name == SandboxMatrix.RollbackStep
                ? $"The forced failure was expected to end with exit code {SandboxMatrix.RollbackExitCode} but msiexec returned {step.ExitCode}. See {Path.Combine(logs, step.Log)}."
                : $"Step '{step.Name}' failed with exit code {step.ExitCode}. See {Path.Combine(logs, step.Log)}."));
        if (result.Error.Length > 0)
            diagnostics.Add(new Diagnostic(SandboxCodes.ScriptFailed, Severity.Error, $"The test script failed: {result.Error}"));
        foreach (var item in result.Leftovers)
            diagnostics.Add(new Diagnostic(SandboxCodes.LeftBehind, Severity.Warning, $"Left behind after uninstall: {item}"));
        AddMatrixDiagnostics(diagnostics, result);
        diagnostics.AddRange(result.Assertions.Select(a => a.ToDiagnostic()).OfType<Diagnostic>());

        if (ctx.Json)
        {
            var payload = new
            {
                success = result.Success,
                logsFolder = logs,
                steps = result.Steps.Select(s => new { name = s.Name, exitCode = s.ExitCode, succeeded = s.Succeeded, log = s.Log }),
                installed = result.Installed,
                leftovers = result.Leftovers,
                modify = result.Modify is { } m ? new { removed = m.Removed, filesGone = m.FilesGone, stillPresent = m.StillPresent, notRestored = m.NotRestored } : null,
                rollback = result.Rollback is { } rb ? new { triggered = rb.Triggered, leftovers = rb.Leftovers } : null,
                assertions = result.Assertions.Select(a => new { index = a.Index, description = a.Description, phase = a.Phase, status = a.Status, actual = a.Actual, message = a.Message }),
                error = result.Error,
            };
            ctx.Out.WriteLine(JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
            return result.Success ? 0 : 1;
        }

        ctx.Out.WriteLine($"{"Step",-18} {"Exit code",9}  Result");
        foreach (var step in result.Steps)
            ctx.Out.WriteLine($"{step.Name,-18} {step.ExitCode,9}  {(step.Succeeded ? "ok" : "FAILED")}");

        if (result.Modify is { } modify)
            ctx.Out.WriteLine($"Modify: removed {string.Join(", ", modify.Removed)}; {modify.FilesGone.Count} file(s) gone after remove, {modify.StillPresent.Count} still present, {modify.NotRestored.Count} not restored by add.");
        if (result.Rollback is { } rollback)
            ctx.Out.WriteLine($"Rollback: forced failure {(rollback.Triggered ? "ran" : "did NOT run")}, {rollback.Leftovers.Count} item(s) left behind.");

        PrintAssertions(ctx, result.Assertions);
        foreach (var d in diagnostics.Where(d => d.Severity == Severity.Error))
            ctx.Out.WriteLine(ctx.Printer.FormatText(d));
        foreach (var d in diagnostics.Where(d => d.Severity == Severity.Warning).Take(MaxLeftoversShown))
            ctx.Out.WriteLine(ctx.Printer.FormatText(d));
        if (result.Leftovers.Count > MaxLeftoversShown)
            ctx.Out.WriteLine($"... and {result.Leftovers.Count - MaxLeftoversShown} more leftovers (see results.json in the logs folder).");

        if (result.Installed.Count > 0)
            ctx.Out.WriteLine($"Installed: {result.InstalledSummary}");
        ctx.Out.WriteLine($"Logs: {logs}");
        ctx.Out.WriteLine(result.Success
            ? ctx.Printer.Success("Test passed: install, repair and uninstall succeeded and nothing was left behind"
                + (result.Assertions.Count(a => a.Passed) is var passed and > 0 ? $", {passed} assertion(s) held." : "."))
            : ctx.Printer.Failure($"Test failed ({DiagnosticPrinter.Counts(diagnostics)})"));
        return result.Success ? 0 : 1;
    }

    /// <summary>Failures of the <c>--modify</c> and <c>--rollback</c> checks (INS7020 to INS7023).</summary>
    internal static void AddMatrixDiagnostics(List<Diagnostic> diagnostics, SandboxResult result)
    {
        if (result.Modify is { } modify)
        {
            foreach (var file in modify.StillPresent)
                diagnostics.Add(new Diagnostic(SandboxCodes.ModifyStillPresent, Severity.Error, $"Still present after removing the optional features: {file}"));
            foreach (var file in modify.NotRestored)
                diagnostics.Add(new Diagnostic(SandboxCodes.ModifyNotRestored, Severity.Error, $"Removed with the optional features and not brought back by ADDLOCAL: {file}"));
        }

        if (result.Rollback is { } rollback)
        {
            if (!rollback.Triggered)
                diagnostics.Add(new Diagnostic(SandboxCodes.RollbackNotTested, Severity.Error, "The forced failure did not run in the rollback step, so the rollback was not tested. See rollback.log in the logs folder."));
            foreach (var item in rollback.Leftovers)
                diagnostics.Add(new Diagnostic(SandboxCodes.RollbackLeftBehind, Severity.Error, $"Left behind after the rolled back install: {item}"));
        }
    }

    /// <summary>Prints one line per assertion outcome: PASS, FAIL, ERROR or SKIP, the step, the description and what was found.</summary>
    internal static void PrintAssertions(CommandContext ctx, IReadOnlyList<SandboxAssertion> assertions)
    {
        if (assertions.Count == 0)
            return;
        ctx.Out.WriteLine("Assertions");
        foreach (var a in assertions)
        {
            var label = a.Status switch { "pass" => "PASS", "fail" => "FAIL", "error" => "ERROR", _ => "SKIP" };
            var detail = a.Status is "error" or "skip" ? a.Message : a.Actual;
            ctx.Out.WriteLine($"  {label,-5} {a.Phase,-9} {a.Description}" + (detail.Length > 0 ? $"  ({detail})" : ""));
        }
    }
}
