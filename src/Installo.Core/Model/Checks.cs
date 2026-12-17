namespace Installo.Core.Model;

/// <summary>What a <see cref="CheckSpec"/> tests (YAML key of a check).</summary>
public enum CheckKind
{
    /// <summary><c>folderExists</c>: the value is (not) an existing folder.</summary>
    FolderExists,
    /// <summary><c>fileExists</c>: the value is (not) an existing file.</summary>
    FileExists,
    /// <summary><c>contains</c>: every listed relative path (wildcards allowed) exists inside the folder.</summary>
    Contains,
    /// <summary><c>notContains</c>: none of the listed relative paths exists inside the folder.</summary>
    NotContains,
    /// <summary><c>empty</c>: the folder is (not) empty.</summary>
    Empty,
    /// <summary><c>writable</c>: a file can be created in the folder.</summary>
    Writable,
    /// <summary><c>freeSpaceMb</c>: the drive of the path has at least that many megabytes free.</summary>
    FreeSpaceMb,
    /// <summary><c>matches</c>: the value matches a regular expression.</summary>
    Matches,
    /// <summary><c>equals</c>: the value equals the text (case-insensitive).</summary>
    EqualTo,
    /// <summary><c>notEquals</c>: the value differs from the text (case-insensitive).</summary>
    NotEqualTo,
    /// <summary><c>portFree</c>: the TCP port number in the value is free on this machine.</summary>
    PortFree,
    /// <summary><c>reachable</c>: an http(s) GET of the value answers below 400 within 5 seconds.</summary>
    Reachable,
    /// <summary><c>script</c>: a PowerShell script exits with code 0.</summary>
    Script,
}

/// <summary>What happens when a check does not pass.</summary>
public enum CheckSeverity
{
    /// <summary>The setup cannot continue (default).</summary>
    Error,
    /// <summary>The message is shown and the user can continue anyway; a silent install is not stopped.</summary>
    Warning,
}

/// <summary>
/// A validation that changes nothing on the machine (YAML <c>checks</c>, on a field or at the top level). Exactly one kind applies; the
/// kind-specific members are only meaningful for that kind. See <c>docs/steps.md</c>.
/// </summary>
/// <param name="Kind">What is tested.</param>
/// <param name="Message">Text shown when the check fails; may be a <c>${text:key}</c> reference and may use <c>[PROPERTY]</c>.</param>
public sealed record CheckSpec(CheckKind Kind, string Message)
{
    /// <summary>Optional identifier (<c>^[a-z0-9_-]{1,32}$</c>).</summary>
    public string? Id { get; init; }

    /// <summary>Top-level checks: the value that is tested (text with <c>[PROPERTY]</c>). Null for a check on a field (the value is the field).</summary>
    public string? Value { get; init; }

    /// <summary>Top-level checks: the screen name (welcome, license, folder, features, ready) or the page id whose Next runs the check. Null means <c>ready</c>.</summary>
    public string? On { get; init; }

    /// <summary>Optional MSI condition; the check is skipped when it does not hold.</summary>
    public string? When { get; init; }

    /// <summary>Error (default) or warning.</summary>
    public CheckSeverity Severity { get; init; }

    /// <summary>For the boolean kinds (<c>folderExists</c>, <c>fileExists</c>, <c>empty</c>, <c>writable</c>, <c>portFree</c>, <c>reachable</c>): the expected answer. Default true.</summary>
    public bool Expect { get; init; } = true;

    /// <summary>For <see cref="CheckKind.Contains"/> and <see cref="CheckKind.NotContains"/>: the relative paths.</summary>
    public IReadOnlyList<string> Paths { get; init; } = [];

    /// <summary>For <see cref="CheckKind.FreeSpaceMb"/>: the megabytes needed.</summary>
    public long Number { get; init; }

    /// <summary>For <see cref="CheckKind.Matches"/> (the regular expression), <see cref="CheckKind.EqualTo"/> and <see cref="CheckKind.NotEqualTo"/> (the text).</summary>
    public string? Text { get; init; }

    /// <summary>For <see cref="CheckKind.Script"/>: the path of the <c>.ps1</c> file (an <c>${asset:Name}</c> reference is already replaced by its path).</summary>
    public string? Script { get; init; }

    /// <summary>For <see cref="CheckKind.Script"/>: arguments with <c>[PROPERTY]</c> references; each space separated token becomes one quoted argument. Null: the value is the only argument.</summary>
    public string? Arguments { get; init; }

    /// <summary>YAML key of <paramref name="kind"/>.</summary>
    public static string KeyOf(CheckKind kind) => kind switch
    {
        CheckKind.EqualTo => "equals",
        CheckKind.NotEqualTo => "notEquals",
        _ => char.ToLowerInvariant(kind.ToString()[0]) + kind.ToString()[1..],
    };
}
