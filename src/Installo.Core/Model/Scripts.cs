namespace Installo.Core.Model;

/// <summary>When a <see cref="ScriptSpec"/> runs.</summary>
public enum ScriptPhase
{
    /// <summary>During a first install (and when the feature of the script is added later).</summary>
    Install,
    /// <summary>When the product (or the feature of the script) is removed.</summary>
    Uninstall,
    /// <summary>During a repair (reinstall of an installed product).</summary>
    Repair,
    /// <summary>Only when this install replaces an older version (major upgrade). <see cref="Install"/> also runs then, so list one or the other.</summary>
    Upgrade,
}

/// <summary>
/// A PowerShell script or an executable that runs during install, uninstall or repair (YAML <c>scripts:</c>). It becomes a deferred
/// custom action that starts the installed file; it runs as LocalSystem unless <see cref="Impersonate"/> is set.
/// </summary>
/// <param name="Run">Installed file to run, relative to the install folder: <c>.ps1</c>, <c>.exe</c>, <c>.cmd</c> or <c>.bat</c>.</param>
/// <param name="Arguments">Command line arguments; may use <c>[PROPERTY]</c> formatting. Null for none.</param>
/// <param name="IgnoreExitCode">When true, a non-zero exit code does not fail the install (custom action type 64).</param>
/// <param name="Impersonate">When true, the script runs as the installing user instead of LocalSystem.</param>
/// <param name="DuringUpgrade">For <see cref="ScriptPhase.Uninstall"/>: also run when the product is removed by a major upgrade (default: skipped).</param>
/// <param name="Condition">Extra MSI condition, combined with the condition of the phase using AND. Null for none.</param>
/// <param name="Feature">Feature whose install state also decides (null: the whole product).</param>
public sealed record ScriptSpec(
    string Run,
    string? Arguments = null,
    bool IgnoreExitCode = false,
    bool Impersonate = false,
    bool DuringUpgrade = false,
    string? Condition = null,
    string? Feature = null)
{
    /// <summary>Phases in which the script runs. Default: install only.</summary>
    public IReadOnlyList<ScriptPhase> When { get; init; } = [ScriptPhase.Install];

    /// <summary>
    /// Installed file that undoes the step when the install (or uninstall) fails later and rolls back: <c>.ps1</c>, <c>.exe</c>, <c>.cmd</c> or
    /// <c>.bat</c>. It runs once for each phase of the script, as a rollback custom action scheduled just before the action it undoes. Null for none.
    /// </summary>
    public string? Rollback { get; init; }

    /// <summary>Command line arguments of the rollback file. Null: the same as <c>Arguments</c>.</summary>
    public string? RollbackArguments { get; init; }
}
