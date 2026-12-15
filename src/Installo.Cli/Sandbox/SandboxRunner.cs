using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Installo.Core.Model;

namespace Installo.Cli.Sandbox;

/// <summary>One lifecycle step and its msiexec exit code.</summary>
/// <param name="Name">baseline-install, install, upgrade, modify-remove, modify-add, repair, uninstall or rollback.</param>
/// <param name="ExitCode">msiexec exit code; 0 and 3010 (reboot required) count as success, except for the rollback step, which must end with 1603.</param>
/// <param name="Log">Verbose log file name inside the logs folder.</param>
internal sealed record SandboxStep(string Name, int ExitCode, string Log)
{
    /// <summary>True for exit codes 0 and 3010; for the rollback step (a forced failure) true for 1603.</summary>
    public bool Succeeded => Name == SandboxMatrix.RollbackStep ? ExitCode == SandboxMatrix.RollbackExitCode : ExitCode is 0 or 3010;
}

/// <summary>What the <c>--modify</c> steps found.</summary>
/// <param name="Removed">Feature ids that were removed and added back.</param>
/// <param name="FilesGone">Installed files that were gone after the remove step.</param>
/// <param name="StillPresent">Files of the removed features that were still there after the remove step (a failure).</param>
/// <param name="NotRestored">Files that the remove step deleted and the add step did not bring back (a failure).</param>
internal sealed record SandboxModify(IReadOnlyList<string> Removed, IReadOnlyList<string> FilesGone, IReadOnlyList<string> StillPresent, IReadOnlyList<string> NotRestored);

/// <summary>What the <c>--rollback</c> run found.</summary>
/// <param name="Triggered">True when the forced failure ran (the log shows the custom action failing).</param>
/// <param name="Leftovers">Items present after the rolled back install that were not there before it.</param>
internal sealed record SandboxRollback(bool Triggered, IReadOnlyList<string> Leftovers);

/// <summary>What the script inside the sandbox reported.</summary>
/// <param name="Steps">Lifecycle steps in order.</param>
/// <param name="InstalledCount">Number of items the install added.</param>
/// <param name="Leftovers">Items present after uninstall that were not present before the first install.</param>
/// <param name="Error">Script level failure, empty when none.</param>
internal sealed record SandboxResult(IReadOnlyList<SandboxStep> Steps, int InstalledCount, IReadOnlyList<string> Leftovers, string Error)
{
    /// <summary>Items the install added, as <c>kind:name</c> (file, reg, uninstall, service, task, env, firewall).</summary>
    public IReadOnlyList<string> Installed { get; init; } = [];

    /// <summary>Outcomes of the <c>expect</c> assertions, empty when the project has none.</summary>
    public IReadOnlyList<SandboxAssertion> Assertions { get; init; } = [];

    /// <summary>Result of the modify steps, or null when <c>--modify</c> was not used.</summary>
    public SandboxModify? Modify { get; init; }

    /// <summary>Result of the rollback run, or null when <c>--rollback</c> was not used.</summary>
    public SandboxRollback? Rollback { get; init; }

    /// <summary>Installed items counted by kind, for example "file 9, service 1, task 1".</summary>
    public string InstalledSummary => string.Join(", ", Installed
        .GroupBy(i => i.Split(':', 2)[0])
        .OrderBy(g => g.Key, StringComparer.Ordinal)
        .Select(g => $"{g.Key} {g.Count()}"));

    /// <summary>True when every step succeeded, nothing is left behind, no assertion failed and the script did not fail.</summary>
    public bool Success => Error.Length == 0 && Steps.Count > 0 && Steps.All(s => s.Succeeded) && Leftovers.Count == 0 && !Assertions.Any(a => a.Failed)
        && (Modify is null || (Modify.StillPresent.Count == 0 && Modify.NotRestored.Count == 0))
        && (Rollback is null || (Rollback.Triggered && Rollback.Leftovers.Count == 0));

    /// <summary>Parses <c>results.json</c>.</summary>
    public static SandboxResult Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var steps = root.GetProperty("steps").EnumerateArray()
            .Select(s => new SandboxStep(s.GetProperty("name").GetString() ?? "", s.GetProperty("exitCode").GetInt32(), s.GetProperty("log").GetString() ?? ""))
            .ToList();
        var leftovers = root.GetProperty("leftovers").EnumerateArray().Select(e => e.GetString() ?? "").ToList();
        var installed = root.TryGetProperty("installedCount", out var c) ? c.GetInt32() : 0;
        var error = root.TryGetProperty("error", out var e) ? e.GetString() ?? "" : "";
        var items = root.TryGetProperty("installed", out var i) && i.ValueKind == JsonValueKind.Array
            ? i.EnumerateArray().Select(x => x.GetString() ?? "").ToList()
            : [];
        var assertions = root.TryGetProperty("assertions", out var a) && a.ValueKind == JsonValueKind.Array
            ? a.EnumerateArray().Select(x => new SandboxAssertion(
                x.TryGetProperty("index", out var index) ? index.GetInt32() : 0,
                Text(x, "description"), Text(x, "phase"), Text(x, "status"), Text(x, "actual"), Text(x, "message"))).ToList()
            : [];
        SandboxModify? modify = root.TryGetProperty("modify", out var m) && m.ValueKind == JsonValueKind.Object
            ? new SandboxModify(Strings(m, "removed"), Strings(m, "filesGone"), Strings(m, "stillPresent"), Strings(m, "notRestored"))
            : null;
        SandboxRollback? rollback = root.TryGetProperty("rollback", out var r) && r.ValueKind == JsonValueKind.Object
            ? new SandboxRollback(r.TryGetProperty("triggered", out var t) && t.ValueKind == JsonValueKind.True, Strings(r, "leftovers"))
            : null;
        return new SandboxResult(steps, installed, leftovers, error) { Installed = items, Assertions = assertions, Modify = modify, Rollback = rollback };
    }

    private static List<string> Strings(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().Select(x => x.GetString() ?? "").ToList()
            : [];

    private static string Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";
}

/// <summary>Prepares the shared folder, starts Windows Sandbox and waits for the result file.</summary>
internal static class SandboxRunner
{
    /// <summary>Path of <c>WindowsSandbox.exe</c> on this machine.</summary>
    public static string ExecutablePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "WindowsSandbox.exe");

    /// <summary>True when Windows Sandbox is installed.</summary>
    public static bool IsAvailable() => File.Exists(ExecutablePath);

    /// <summary>True when a Sandbox instance already runs (only one is allowed at a time).</summary>
    public static bool IsRunning() =>
        Process.GetProcessesByName("WindowsSandbox").Length > 0 || Process.GetProcessesByName("WindowsSandboxClient").Length > 0;

    /// <summary>Text that explains how to turn Windows Sandbox on.</summary>
    public const string HowToEnable =
        "Windows Sandbox is not installed. Enable it: Windows Features > \"Windows Sandbox\" (or run in an elevated PowerShell: " +
        "Enable-WindowsOptionalFeature -Online -FeatureName Containers-DisposableClientVM -All), then restart. " +
        "It needs Windows Pro or Enterprise and hardware virtualization turned on in the BIOS.";

    /// <summary>Copies the MSI files, writes the script, the optional <c>expect.json</c> and the <c>.wsb</c>. Returns the <c>.wsb</c> path.</summary>
    /// <param name="workFolder">Host folder that is mapped into the Sandbox.</param>
    /// <param name="msi">MSI under test.</param>
    /// <param name="baseline">Older MSI to install first, or null.</param>
    /// <param name="manufacturer">Manufacturer, used to scope the registry snapshot.</param>
    /// <param name="keepOpen">True to leave the Sandbox running after the script ends.</param>
    /// <param name="expect">Assertions from the YAML, or null. Written as JSON data, never as script text.</param>
    /// <param name="platform">Platform of the project, used to resolve <c>[ProgramFiles]</c>.</param>
    /// <param name="scope">Scope of the project, used to resolve <c>[ProgramFiles]</c>.</param>
    /// <param name="properties">Public properties for the install and upgrade steps, or null. Written as <c>properties.json</c>; callers must call <see cref="SandboxProperties.Delete"/> when the run ends.</param>
    /// <param name="modify">Features for the modify steps, or null. Written as <c>modify.json</c>.</param>
    /// <param name="rollback">True to add the rollback run; writes <c>rollback.mst</c> (throws <see cref="InvalidOperationException"/> when it cannot be built).</param>
    public static string Prepare(string workFolder, string msi, string? baseline, string manufacturer, bool keepOpen,
        IReadOnlyList<ExpectSpec>? expect = null, Platform platform = Platform.X64, InstallScope scope = InstallScope.PerMachine,
        IReadOnlyDictionary<string, string>? properties = null, SandboxModifyPlan? modify = null, bool rollback = false)
    {
        Directory.CreateDirectory(workFolder);
        Directory.CreateDirectory(Path.Combine(workFolder, "logs"));
        var msiName = Path.GetFileName(msi);
        File.Copy(msi, Path.Combine(workFolder, msiName), overwrite: true);

        string? baselineName = null;
        if (baseline is not null)
        {
            baselineName = "baseline-" + Path.GetFileName(baseline);
            File.Copy(baseline, Path.Combine(workFolder, baselineName), overwrite: true);
        }

        if (expect is { Count: > 0 })
        {
            File.WriteAllText(Path.Combine(workFolder, SandboxExpect.FileName), SandboxExpect.BuildJson(expect, platform, scope), new UTF8Encoding(false));
        }

        SandboxProperties.Write(workFolder, properties);
        SandboxMatrix.Write(workFolder, msi, modify, rollback);
        File.WriteAllText(Path.Combine(workFolder, SandboxFiles.ScriptName),
            SandboxFiles.BuildScript(msiName, baselineName, manufacturer, keepOpen, modify is not null, rollback), SandboxFiles.ScriptEncoding);
        var wsb = Path.Combine(workFolder, "installo-test.wsb");
        File.WriteAllText(wsb, SandboxFiles.BuildWsb(workFolder));
        return wsb;
    }

    /// <summary>Starts the sandbox and waits up to <paramref name="timeout"/> for <c>results.json</c>. Returns null on timeout.</summary>
    public static SandboxResult? Run(string wsb, string workFolder, TimeSpan timeout, bool keepOpen = false) =>
        Run(wsb, workFolder, SandboxFiles.ResultName, timeout, SandboxResult.Parse, keepOpen);

    /// <summary>Process names of Windows Sandbox (host side) that <see cref="Close"/> ends.</summary>
    private static readonly string[] SandboxProcessNames = ["WindowsSandboxRemoteSession", "WindowsSandboxClient", "WindowsSandbox"];

    /// <summary>
    /// Closes the Sandbox this tool started: waits up to <paramref name="grace"/> for the guest shutdown to finish on its own,
    /// then ends the host processes. <see cref="Run{T}"/> refuses to start while another Sandbox runs, so these processes are ours.
    /// </summary>
    public static void Close(TimeSpan grace)
    {
        var clock = Stopwatch.StartNew();
        while (IsRunning() && clock.Elapsed < grace)
            Thread.Sleep(1000);
        foreach (var name in SandboxProcessNames)
        {
            foreach (var process in Process.GetProcessesByName(name))
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
                {
                    // Already gone or not ours to end.
                }
                finally
                {
                    process.Dispose();
                }
            }
        }
    }

    /// <summary>
    /// Starts the sandbox and waits up to <paramref name="timeout"/> for the result file <paramref name="resultName"/>
    /// (relative to the work folder). The text is handed to <paramref name="parse"/>; a <see cref="JsonException"/> means the file is still
    /// being written, so the next poll tries again. Returns null on timeout.
    /// </summary>
    public static T? Run<T>(string wsb, string workFolder, string resultName, TimeSpan timeout, Func<string, T> parse, bool keepOpen = false) where T : class
    {
        // No console is needed: no handles are inherited or redirected, so a hidden or detached start behaves the same.
        using var started = Process.Start(new ProcessStartInfo(ExecutablePath, $"\"{wsb}\"") { UseShellExecute = false, CreateNoWindow = false });
        try
        {
            return WaitForResult(workFolder, resultName, timeout, parse);
        }
        finally
        {
            // Success, timeout or an exception: the Sandbox does not outlive the command unless --keep-open was given.
            if (!keepOpen)
                Close(TimeSpan.FromSeconds(30));
        }
    }

    private static T? WaitForResult<T>(string workFolder, string resultName, TimeSpan timeout, Func<string, T> parse) where T : class
    {
        var resultPath = Path.Combine(workFolder, resultName);
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < timeout)
        {
            if (File.Exists(resultPath))
            {
                try
                {
                    // Never deny writes: the sandbox writes through the mapped folder, and a read handle that
                    // denies writing makes that write fail and leaves an empty file.
                    using var stream = new FileStream(resultPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    var text = new StreamReader(stream).ReadToEnd();
                    if (text.Length > 0)
                        return parse(text);
                }
                catch (Exception ex) when (ex is IOException or JsonException)
                {
                    // Partially written or locked: try again on the next poll.
                }
            }

            Thread.Sleep(2000);
        }

        return null;
    }
}
