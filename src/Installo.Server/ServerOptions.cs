using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Outputs;
using Installo.Core.Signing;

namespace Installo.Server;

/// <summary>What the host (the CLI) can do that this library cannot: the Windows Sandbox test lives in the command line project.</summary>
public sealed class ServerHooks
{
    /// <summary>
    /// Runs the Windows Sandbox lifecycle test. It reports short progress texts and throws
    /// <see cref="InvalidOperationException"/> with a user readable message when the test cannot start or times out. Null makes
    /// <c>installo/test</c> answer with an error.
    /// </summary>
    public Func<SandboxTestRequest, IProgress<string>, CancellationToken, SandboxTestResult>? RunSandboxTest { get; init; }
}

/// <summary>Input of a Sandbox test.</summary>
/// <param name="MsiPath">The MSI to install.</param>
/// <param name="BaselinePath">Older MSI to install first (upgrade test), or null.</param>
/// <param name="TimeoutMinutes">How long to wait for the Sandbox to finish.</param>
/// <param name="KeepOpen">Leave the Sandbox open afterwards.</param>
public sealed record SandboxTestRequest(string MsiPath, string? BaselinePath, int TimeoutMinutes, bool KeepOpen)
{
    /// <summary>The <c>expect</c> assertions of the project, evaluated inside the Sandbox; empty when the MSI is tested without a project.</summary>
    public IReadOnlyList<ExpectSpec> Expect { get; init; } = [];

    /// <summary>Platform of the project, used to resolve <c>[ProgramFiles]</c> in assertions.</summary>
    public Platform Platform { get; init; } = Platform.X64;

    /// <summary>Scope of the project, used to resolve <c>[ProgramFiles]</c> in assertions.</summary>
    public InstallScope Scope { get; init; } = InstallScope.PerMachine;

    /// <summary>MSI public properties (upper case names) for the install and upgrade steps; values can be secrets and are never echoed.</summary>
    public IReadOnlyDictionary<string, string> Properties { get; init; } = new Dictionary<string, string>();

    /// <summary>Features of the project, empty when a bare MSI is tested (then the Feature table of the MSI is used).</summary>
    public IReadOnlyList<FeatureSpec> Features { get; init; } = [];

    /// <summary>Add the modify steps: remove the optional features, then add them back.</summary>
    public bool Modify { get; init; }

    /// <summary>Add the rollback run: a forced late failure, then a check that the machine is clean.</summary>
    public bool Rollback { get; init; }
}

/// <summary>One lifecycle step of the Sandbox test.</summary>
/// <param name="Name">baseline-install, install, upgrade, modify-remove, modify-add, repair, uninstall or rollback.</param>
/// <param name="ExitCode">msiexec exit code.</param>
/// <param name="Succeeded">True for exit codes 0 and 3010 (1603 for the rollback step).</param>
/// <param name="Log">Log file name in the logs folder.</param>
public sealed record SandboxTestStep(string Name, int ExitCode, bool Succeeded, string Log);

/// <summary>Outcome of a Sandbox test.</summary>
/// <param name="Success">True when every step passed and nothing was left behind.</param>
/// <param name="LogsFolder">Folder with the msiexec logs.</param>
/// <param name="Steps">Lifecycle steps in order.</param>
/// <param name="Leftovers">Items still present after uninstall.</param>
/// <param name="Error">Script level failure, empty when none.</param>
public sealed record SandboxTestResult(bool Success, string LogsFolder, IReadOnlyList<SandboxTestStep> Steps, IReadOnlyList<string> Leftovers, string Error)
{
    /// <summary>Outcomes of the <c>expect</c> assertions.</summary>
    public IReadOnlyList<SandboxTestAssertion> Assertions { get; init; } = [];

    /// <summary>Result of the modify steps, or null when they did not run.</summary>
    public SandboxTestModify? Modify { get; init; }

    /// <summary>Result of the rollback run, or null when it did not run.</summary>
    public SandboxTestRollback? Rollback { get; init; }
}

/// <summary>Outcome of the modify steps of a Sandbox test.</summary>
/// <param name="Removed">Feature ids that were removed and added back.</param>
/// <param name="FilesGone">Installed files that were gone after the remove step.</param>
/// <param name="StillPresent">Files of the removed features that were still there (a failure).</param>
/// <param name="NotRestored">Files deleted by the remove step and not restored by the add step (a failure).</param>
public sealed record SandboxTestModify(IReadOnlyList<string> Removed, IReadOnlyList<string> FilesGone, IReadOnlyList<string> StillPresent, IReadOnlyList<string> NotRestored);

/// <summary>Outcome of the rollback run of a Sandbox test.</summary>
/// <param name="Triggered">True when the forced failure ran.</param>
/// <param name="Leftovers">Items left behind by the rolled back install (a failure).</param>
public sealed record SandboxTestRollback(bool Triggered, IReadOnlyList<string> Leftovers);

/// <summary>Outcome of one <c>expect</c> assertion in the Sandbox test.</summary>
/// <param name="Index">Position in the <c>expect</c> list.</param>
/// <param name="Description">Human readable description.</param>
/// <param name="Phase">install, upgrade, repair or uninstall.</param>
/// <param name="Status">pass, fail, error or skip.</param>
/// <param name="Actual">What was found.</param>
/// <param name="Message">Explanation for fail, error and skip.</param>
public sealed record SandboxTestAssertion(int Index, string Description, string Phase, string Status, string Actual, string Message);

/// <summary>Settings of one server instance.</summary>
public sealed class ServerOptions
{
    /// <summary>Quiet time after the last edit before diagnostics are recomputed.</summary>
    public TimeSpan DiagnosticsDebounce { get; init; } = TimeSpan.FromMilliseconds(250);

    /// <summary>Quiet time before a preview render starts; a newer request for the same page replaces an older one.</summary>
    public TimeSpan PreviewDebounce { get; init; } = TimeSpan.FromMilliseconds(150);

    /// <summary>A preview render that takes longer than this is killed and reported as a timeout.</summary>
    public TimeSpan PreviewTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Repository URL that diagnostic documentation links point into (<c>docs/diagnostics.md#insXXXX</c>).</summary>
    public string DocsBaseUrl { get; init; } = "https://github.com/shirel11/installo/blob/main";

    /// <summary>Where log lines go. Must never be standard output, which carries the protocol. Null discards them.</summary>
    public TextWriter? Log { get; init; }

    /// <summary>Host capabilities (signing, outputs, Sandbox).</summary>
    public ServerHooks Hooks { get; init; } = new();

    /// <summary>Folder that holds <c>x86</c>, <c>x64</c> and <c>arm64</c> subfolders with the preview build of the UI DLL; when set it is the only place searched, when null the usual places are.</summary>
    public string? PreviewDllDirectory { get; init; }
}

