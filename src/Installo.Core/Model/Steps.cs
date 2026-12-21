namespace Installo.Core.Model;

/// <summary>Where in the install a <see cref="StepSpec"/> runs.</summary>
public enum StepStage
{
    /// <summary>After the install started, before the product files are copied (on uninstall: before the product files are removed).</summary>
    BeforeFiles,
    /// <summary>Right after the product files are in place (default).</summary>
    AfterFiles,
    /// <summary>Last, with the scripts.</summary>
    End,
}

/// <summary>In which kind of setup a <see cref="StepSpec"/> runs.</summary>
public enum StepPhase
{
    /// <summary>A first install (not when an older version is replaced).</summary>
    Install,
    /// <summary>An install that replaces an older version (major upgrade).</summary>
    Upgrade,
    /// <summary>A repair of the installed product.</summary>
    Repair,
    /// <summary>The removal of the product (not when an upgrade removes the old version).</summary>
    Uninstall,
}

/// <summary>What a step does.</summary>
public enum StepKind
{
    /// <summary><c>copy</c>: copies a file or a whole folder tree.</summary>
    Copy,
    /// <summary><c>createFolder</c>: creates a folder (and its parents).</summary>
    CreateFolder,
    /// <summary><c>delete</c>: deletes a file or the content of a folder.</summary>
    Delete,
    /// <summary><c>writeFile</c>: writes a text file.</summary>
    WriteFile,
    /// <summary><c>run</c>: runs an installed file or a bundled script.</summary>
    Run,
    /// <summary><c>closeApp</c>: asks a running program to close.</summary>
    CloseApp,
}

/// <summary>What <c>copy</c> does with a file that already exists.</summary>
public enum StepOverwrite
{
    /// <summary>Replace it (default).</summary>
    Always,
    /// <summary>Keep the existing file.</summary>
    Never,
    /// <summary>Replace it when the source is newer.</summary>
    Newer,
}

/// <summary>Text encoding of <c>writeFile</c>.</summary>
public enum StepEncoding
{
    /// <summary>UTF-8 without a byte order mark (default).</summary>
    Utf8,
    /// <summary>UTF-8 with a byte order mark.</summary>
    Utf8Bom,
    /// <summary>UTF-16 little endian with a byte order mark.</summary>
    Utf16,
    /// <summary>The ANSI code page of the machine.</summary>
    Ansi,
}

/// <summary>
/// An operation during the install (YAML <c>steps</c>): copy a folder the user chose, create a folder, write a file, run a script, close a
/// program. Runs elevated like the rest of the install and is undone by rollback and (for what it created) by uninstall. See <c>docs/steps.md</c>.
/// </summary>
/// <param name="Id">Unique identifier (<c>^[a-z0-9_-]{1,32}$</c>); the manifest of what the step created is keyed by it.</param>
/// <param name="Kind">What the step does.</param>
/// <param name="Target">The main value of the kind: the source of <c>copy</c>, the folder of <c>createFolder</c>, the path of <c>delete</c> and <c>writeFile</c>, the file of <c>run</c> (installed file or bundled script), the program name of <c>closeApp</c>.</param>
public sealed record StepSpec(string Id, StepKind Kind, string Target)
{
    /// <summary>Where the step runs (default <see cref="StepStage.AfterFiles"/>).</summary>
    public StepStage At { get; init; } = StepStage.AfterFiles;

    /// <summary>The kinds of setup the step runs in (default: install only).</summary>
    public IReadOnlyList<StepPhase> On { get; init; } = [StepPhase.Install];

    /// <summary>Optional MSI condition.</summary>
    public string? When { get; init; }

    /// <summary>Optional text of the progress screen; may be a <c>${text:key}</c> reference.</summary>
    public string? Status { get; init; }

    /// <summary>True (default) to roll the install back when the step fails; false to log the failure and continue.</summary>
    public bool FailOnError { get; init; } = true;

    /// <summary><c>copy</c>: destination folder (<c>createFolder</c> and <c>writeFile</c> use <see cref="Target"/>).</summary>
    public string? To { get; init; }

    /// <summary><c>copy</c> and <c>delete</c>: only entries that match one of these globs.</summary>
    public IReadOnlyList<string> Include { get; init; } = [];

    /// <summary><c>copy</c> and <c>delete</c>: skip entries that match one of these globs.</summary>
    public IReadOnlyList<string> Exclude { get; init; } = [];

    /// <summary><c>copy</c> and <c>writeFile</c>: what to do with an existing file.</summary>
    public StepOverwrite Overwrite { get; init; }

    /// <summary><c>writeFile</c>: the text, with <c>[PROPERTY]</c> references.</summary>
    public string? Content { get; init; }

    /// <summary><c>writeFile</c>: the encoding.</summary>
    public StepEncoding Encoding { get; init; }

    /// <summary><c>run</c>: arguments; every space separated token becomes one quoted argument after the <c>[PROPERTY]</c> references are replaced.</summary>
    public string? Arguments { get; init; }

    /// <summary><c>run</c>: file that undoes the step on rollback and uninstall (installed file or bundled script).</summary>
    public string? Rollback { get; init; }

    /// <summary><c>run</c>: arguments of the rollback file (default: <see cref="Arguments"/>).</summary>
    public string? RollbackArguments { get; init; }

    /// <summary><c>run</c>: true when <see cref="Target"/> is a bundled script (an <c>${asset:Name}</c> reference, already replaced by the asset path) instead of an installed file.</summary>
    public bool TargetIsAsset { get; init; }

    /// <summary><c>run</c>: true when <see cref="Rollback"/> is a bundled script.</summary>
    public bool RollbackIsAsset { get; init; }

    /// <summary><c>run</c>: true to run as the installing user instead of LocalSystem.</summary>
    public bool AsUser { get; init; }

    /// <summary><c>copy</c>, <c>createFolder</c>, <c>writeFile</c>: false (<c>onUninstall: keep</c>) to leave what the step created in place when the product is removed. Default true (remove).</summary>
    public bool RemoveOnUninstall { get; init; } = true;

    /// <summary>YAML key of <paramref name="kind"/>.</summary>
    public static string KeyOf(StepKind kind) => char.ToLowerInvariant(kind.ToString()[0]) + kind.ToString()[1..];

    /// <summary>True for the kinds that record what they created in the manifest (<c>copy</c>, <c>createFolder</c>, <c>writeFile</c>).</summary>
    public bool Owns => Kind is StepKind.Copy or StepKind.CreateFolder or StepKind.WriteFile;
}
