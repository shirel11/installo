using Installo.Core.Msi.Schema;

namespace Installo.Core.Build.CustomActions;

/// <summary>One validation that the native action <c>Installo_Checks</c> runs when the install starts (a row of <c>InstalloCheck</c>).</summary>
/// <param name="Id">Row key (MSI identifier).</param>
/// <param name="Position">Order of the checks (1 and up).</param>
/// <param name="Kind">YAML key of the kind (<c>folderExists</c>, <c>contains</c>, ...).</param>
/// <param name="Message">Text shown when it fails; may use <c>[PROPERTY]</c>; already in the default language.</param>
public sealed record CheckRowSpec(string Id, int Position, string Kind, string Message)
{
    /// <summary>The tested value (text with <c>[PROPERTY]</c>).</summary>
    public string Value { get; init; } = "";

    /// <summary>Expected text of <c>equals</c> and <c>notEquals</c> (with <c>[PROPERTY]</c>).</summary>
    public string? Expected { get; init; }

    /// <summary>Regular expression of <c>matches</c> (literal).</summary>
    public string? Pattern { get; init; }

    /// <summary>Relative paths of <c>contains</c> and <c>notContains</c>, one per line.</summary>
    public string? Paths { get; init; }

    /// <summary>Megabytes of <c>freeSpaceMb</c>.</summary>
    public long Number { get; init; }

    /// <summary>The expected answer of the boolean kinds.</summary>
    public bool Expect { get; init; } = true;

    /// <summary>True for a warning (never fails an install).</summary>
    public bool Warning { get; init; }

    /// <summary>MSI condition; the check is skipped when it does not hold.</summary>
    public string? Condition { get; init; }

    /// <summary>The kinds of setup the check runs in: <c>install</c> (not when an older version is found), <c>upgrade</c> or <c>both</c>.</summary>
    public string Flow { get; init; } = "both";

    /// <summary>Name of the Binary row that holds the script of <c>script</c>.</summary>
    public string? BinaryName { get; init; }

    /// <summary>The script file (becomes the Binary stream).</summary>
    public FileInfo? ScriptFile { get; init; }

    /// <summary>Arguments of the script (with <c>[PROPERTY]</c>).</summary>
    public string? Arguments { get; init; }
}

/// <summary>One step of the install (a row of <c>InstalloStep</c>), run by the native step actions.</summary>
/// <param name="Id">Row key (MSI identifier, for example <c>Step1</c>).</param>
/// <param name="Position">Order of the steps (1 and up).</param>
/// <param name="Stage">0 before the files, 1 after the files, 2 end.</param>
/// <param name="Kind">YAML key of the kind (<c>copy</c>, <c>createFolder</c>, ...).</param>
public sealed record StepRowSpec(string Id, int Position, int Stage, string Kind)
{
    /// <summary>The step id of the YAML file (<c>^[a-z0-9_-]{1,32}$</c>): names what the step created in the manifest.</summary>
    public string Name { get; init; } = Id;

    /// <summary>Comma separated phases: any of install, upgrade, repair, uninstall.</summary>
    public string On { get; init; } = "install";

    /// <summary>MSI condition.</summary>
    public string? Condition { get; init; }

    /// <summary>Progress text (default language, with <c>[PROPERTY]</c>).</summary>
    public string? Status { get; init; }

    /// <summary>True to roll back when the step fails.</summary>
    public bool FailOnError { get; init; } = true;

    /// <summary>Source of <c>copy</c>, folder of <c>createFolder</c>, path of <c>delete</c> and <c>writeFile</c>, file of <c>run</c>, program of <c>closeApp</c> (with <c>[PROPERTY]</c>).</summary>
    public string Source { get; init; } = "";

    /// <summary>Destination of <c>copy</c> (with <c>[PROPERTY]</c>).</summary>
    public string? Target { get; init; }

    /// <summary>Include globs, one per line.</summary>
    public string? Include { get; init; }

    /// <summary>Exclude globs, one per line.</summary>
    public string? Exclude { get; init; }

    /// <summary>Always, Never or Newer.</summary>
    public string Overwrite { get; init; } = "Always";

    /// <summary>Text of <c>writeFile</c> (with <c>[PROPERTY]</c>).</summary>
    public string? Content { get; init; }

    /// <summary>Utf8, Utf8Bom, Utf16 or Ansi.</summary>
    public string Encoding { get; init; } = "Utf8";

    /// <summary>Arguments of <c>run</c> (with <c>[PROPERTY]</c>).</summary>
    public string? Arguments { get; init; }

    /// <summary>Rollback file of <c>run</c> (path with <c>[PROPERTY]</c>, or empty when <see cref="RollbackBinary"/> is used).</summary>
    public string? Rollback { get; init; }

    /// <summary>Arguments of the rollback file.</summary>
    public string? RollbackArguments { get; init; }

    /// <summary>Run as the installing user.</summary>
    public bool AsUser { get; init; }

    /// <summary>False to keep what the step created when the product is removed.</summary>
    public bool Remove { get; init; } = true;

    /// <summary>Binary row of the bundled script that <c>run</c> starts.</summary>
    public string? Binary { get; init; }

    /// <summary>The bundled script file.</summary>
    public FileInfo? ScriptFile { get; init; }

    /// <summary>Binary row of the bundled rollback script.</summary>
    public string? RollbackBinary { get; init; }

    /// <summary>The bundled rollback script file.</summary>
    public FileInfo? RollbackScriptFile { get; init; }
}
