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
}

/// <summary>One lifecycle step of the Sandbox test.</summary>
/// <param name="Name">baseline-install, install, upgrade, repair or uninstall.</param>
/// <param name="ExitCode">msiexec exit code.</param>
/// <param name="Succeeded">True for exit codes 0 and 3010.</param>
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
}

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
    public string DocsBaseUrl { get; init; } = "https://github.com/installo/installo/blob/main";

    /// <summary>Where log lines go. Must never be standard output, which carries the protocol. Null discards them.</summary>
    public TextWriter? Log { get; init; }

    /// <summary>Host capabilities (signing, outputs, Sandbox).</summary>
    public ServerHooks Hooks { get; init; } = new();

    /// <summary>Folder that holds <c>x86</c>, <c>x64</c> and <c>arm64</c> subfolders with the preview build of the UI DLL; when set it is the only place searched, when null the usual places are.</summary>
    public string? PreviewDllDirectory { get; init; }
}

