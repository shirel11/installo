using Installo.Core.Diagnostics;

namespace Installo.Core.Analysis;

/// <summary>Overall outcome of the logged operation.</summary>
public enum LogOutcome
{
    /// <summary>The log does not say (truncated or not a verbose log).</summary>
    Unknown,
    /// <summary>Completed successfully.</summary>
    Succeeded,
    /// <summary>Completed successfully but a restart is required (3010).</summary>
    SucceededRebootRequired,
    /// <summary>Failed or rolled back.</summary>
    Failed,
}

/// <summary>One timed action from the log.</summary>
/// <param name="Name">Action name.</param>
/// <param name="Elapsed">Time between "Action start" and "Action ended" (one second resolution).</param>
/// <param name="ReturnValue">Return value (1 success, 3 failure), when the action ended.</param>
/// <param name="StartLine">1-based line of the "Action start" line.</param>
public sealed record LogAction(string Name, TimeSpan Elapsed, int? ReturnValue, int StartLine);

/// <summary>An error or internal note found in the log.</summary>
/// <param name="Code">Message number.</param>
/// <param name="Message">Message text (secrets redacted).</param>
/// <param name="Line">1-based line number.</param>
public sealed record LogError(int Code, string Message, int Line);

/// <summary>A file reported as held by a running process.</summary>
/// <param name="File">File path.</param>
/// <param name="Process">Process name, when known.</param>
/// <param name="ProcessId">Process id, when known.</param>
public sealed record FileInUse(string File, string? Process, int? ProcessId);

/// <summary>One side of the installer: the client (UI) process or the server (service) process.</summary>
/// <param name="Name">"Client" or "Server".</param>
/// <param name="Lines">Number of log lines written by this side.</param>
/// <param name="ReturnCode">Value of "MainEngineThread is returning N" for this side, when present.</param>
public sealed record LogPhase(string Name, int Lines, int? ReturnCode);

/// <summary>A property from the final property dump.</summary>
/// <param name="Scope">"S" (server) or "C" (client).</param>
/// <param name="Name">Property name.</param>
/// <param name="Value">Value, or <c>********</c> when redacted.</param>
/// <param name="Redacted">True when the value was hidden.</param>
public sealed record LogProperty(string Scope, string Name, string Value, bool Redacted);

/// <summary>Structured result of <see cref="MsiLogAnalyzer"/>.</summary>
public sealed record MsiLogAnalysis
{
    /// <summary>Path of the analyzed log.</summary>
    public string LogPath { get; init; } = "";
    /// <summary>Product name, when found.</summary>
    public string? Product { get; init; }
    /// <summary>Product version, when found.</summary>
    public string? ProductVersion { get; init; }
    /// <summary>Overall outcome.</summary>
    public LogOutcome Outcome { get; init; }
    /// <summary>Final installer status (process exit code), when found.</summary>
    public int? ExitCode { get; init; }
    /// <summary>Client and server phases.</summary>
    public IReadOnlyList<LogPhase> Phases { get; init; } = [];
    /// <summary>The action that returned value 3, when any.</summary>
    public string? FailingAction { get; init; }
    /// <summary>The custom action involved in the failure, when identified.</summary>
    public string? FailingCustomAction { get; init; }
    /// <summary>Library or program of the failing custom action, when known.</summary>
    public string? FailingCustomActionLocation { get; init; }
    /// <summary>Line of the "Return value 3" line, 0 when none.</summary>
    public int FailureLine { get; init; }
    /// <summary>The error chosen as the most likely cause.</summary>
    public LogError? PrimaryError { get; init; }
    /// <summary>All errors found (without the harmless optional table notes), capped at 20.</summary>
    public IReadOnlyList<LogError> Errors { get; init; } = [];
    /// <summary>Plain-language explanation of the primary error, or of the exit code.</summary>
    public ErrorExplanation? Explanation { get; init; }
    /// <summary>Explanation of the exit code when it differs from <see cref="Explanation"/>.</summary>
    public ErrorExplanation? ExitCodeExplanation { get; init; }
    /// <summary>Files reported in use.</summary>
    public IReadOnlyList<FileInUse> FilesInUse { get; init; } = [];
    /// <summary>Restart Manager log lines (capped at 20).</summary>
    public IReadOnlyList<string> RestartManager { get; init; } = [];
    /// <summary>True when the log says a restart is required.</summary>
    public bool RebootRequired { get; init; }
    /// <summary>The ten slowest actions.</summary>
    public IReadOnlyList<LogAction> SlowestActions { get; init; } = [];
    /// <summary>Properties from the final dump, secrets redacted.</summary>
    public IReadOnlyList<LogProperty> Properties { get; init; } = [];
    /// <summary>Up to 30 log lines before the failure (secrets redacted).</summary>
    public IReadOnlyList<string> LinesBeforeFailure { get; init; } = [];
    /// <summary>Findings as diagnostics (INS8xxx).</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; init; } = [];

    /// <summary>True when the operation succeeded (including success with restart).</summary>
    public bool Succeeded => Outcome is LogOutcome.Succeeded or LogOutcome.SucceededRebootRequired;
}
