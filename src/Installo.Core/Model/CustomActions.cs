namespace Installo.Core.Model;

/// <summary>What a <see cref="CustomActionSpec"/> runs.</summary>
public enum CustomActionKind
{
    /// <summary>An exported function of a native DLL that is stored in the package (custom action type 1).</summary>
    Dll,
    /// <summary>An executable that is stored in the package and not installed (custom action type 2).</summary>
    Exe,
    /// <summary>A static method of a .NET assembly, run out of process by the Installo managed host.</summary>
    DotNet,
    /// <summary>Sets a property to a formatted value (custom action type 51).</summary>
    SetProperty,
    /// <summary>Sets a directory to a formatted path (custom action type 35).</summary>
    SetDirectory,
}

/// <summary>When, relative to the install script, a custom action runs.</summary>
public enum CustomActionExecution
{
    /// <summary>Right away, while the sequence is processed, as the installing user. It can read and set properties but must not change the system.</summary>
    Immediate,
    /// <summary>In the install script, with the rights of the install (LocalSystem unless impersonated). It reads only <c>CustomActionData</c>.</summary>
    Deferred,
    /// <summary>Only when the install fails after this point and rolls back.</summary>
    Rollback,
    /// <summary>Only after the install script completed successfully.</summary>
    Commit,
}

/// <summary>The sequence table of a custom action.</summary>
public enum CustomActionSequence
{
    /// <summary><c>InstallExecuteSequence</c> (the default; always runs, also in silent installs).</summary>
    Execute,
    /// <summary><c>InstallUISequence</c> (only with a full or reduced user interface; immediate actions only).</summary>
    Ui,
    /// <summary>Both tables; the action runs once (immediate actions only, with the msidbCustomActionTypeFirstSequence option).</summary>
    Both,
}

/// <summary>
/// A user custom action (YAML <c>customActions:</c>). Exactly one of the kinds is set; see <see cref="Kind"/>.
/// </summary>
/// <param name="Id">MSI action name: letters, digits, '_' and '.', starting with a letter or '_', at most 72 characters, unique.</param>
/// <param name="Kind">What the action runs.</param>
/// <param name="Source">
/// For <see cref="CustomActionKind.Dll"/> and <see cref="CustomActionKind.Exe"/>: the file, relative to the YAML file. For
/// <see cref="CustomActionKind.DotNet"/>: the assembly; the files next to it (its build output folder) are packed with it.
/// For <see cref="CustomActionKind.SetProperty"/>: the property name. For <see cref="CustomActionKind.SetDirectory"/>: the directory id.
/// </param>
/// <param name="Target">
/// For <see cref="CustomActionKind.Dll"/>: the exported function. For <see cref="CustomActionKind.Exe"/>: the command line arguments (may be null).
/// For <see cref="CustomActionKind.DotNet"/>: <c>Namespace.Type.Method</c>. For the set kinds: the formatted value.
/// </param>
/// <param name="Execute">When the action runs relative to the install script.</param>
public sealed record CustomActionSpec(string Id, CustomActionKind Kind, string Source, string? Target, CustomActionExecution Execute)
{
    /// <summary>Sequence table. Default: execute.</summary>
    public CustomActionSequence Sequence { get; init; } = CustomActionSequence.Execute;

    /// <summary>Runs right before this action (a standard action or the id of another custom action). Null when not set.</summary>
    public string? Before { get; init; }

    /// <summary>Runs right after this action. Null when not set. When neither is set, a default slot is used.</summary>
    public string? After { get; init; }

    /// <summary>Phases in which the action runs. Empty: every time the sequence runs (only <see cref="Condition"/> decides).</summary>
    public IReadOnlyList<ScriptPhase> When { get; init; } = [];

    /// <summary>Extra MSI condition, combined with the phase condition using AND. Null for none.</summary>
    public string? Condition { get; init; }

    /// <summary>Feature whose install state also decides (with <see cref="When"/>). Null: the whole product.</summary>
    public string? Feature { get; init; }

    /// <summary>For deferred, rollback and commit actions: run as the installing user instead of LocalSystem.</summary>
    public bool Impersonate { get; init; }

    /// <summary>When true, a failure (or a non-zero exit code) does not fail the install.</summary>
    public bool ContinueOnError { get; init; }

    /// <summary>
    /// For deferred, rollback and commit actions: formatted text passed as <c>CustomActionData</c> (for example <c>[INSTALLDIR];[DB_SERVER]</c>).
    /// Null for none. Its value is hidden from the log.
    /// </summary>
    public string? Data { get; init; }

    /// <summary>With <c>when: uninstall</c>: also run when a major upgrade removes the product (default: skipped then).</summary>
    public bool DuringUpgrade { get; init; }

    /// <summary>For <see cref="CustomActionKind.DotNet"/>: the .NET major version the code needs (read from the assembly when null).</summary>
    public int? DotNetVersion { get; init; }
}
