namespace Installo.Core.Build;

/// <summary>Diagnostic codes of the <c>steps</c> section: INS1230-INS1241 (YAML), INS3230-INS3243 (builder), INS4175-INS4176 and INS4219-INS4221 (lint).</summary>
public static class StepCodes
{
    /// <summary>A step <c>id</c> is missing or not <c>^[a-z0-9_-]{1,32}$</c>.</summary>
    public const string InvalidId = "INS1230";

    /// <summary>A step <c>id</c> is used twice.</summary>
    public const string DuplicateId = "INS1231";

    /// <summary>A step has no kind key, or more than one (exactly one of copy, createFolder, delete, writeFile, run, closeApp must be given).</summary>
    public const string KindCount = "INS1232";

    /// <summary>The <c>on</c> list is empty, repeats a value, or has a value other than install, upgrade, repair, uninstall.</summary>
    public const string InvalidOn = "INS1233";

    /// <summary>A key that the kind of the step needs is missing (<c>copy</c> needs <c>to</c>, <c>writeFile</c> needs <c>content</c>).</summary>
    public const string MissingKey = "INS1234";

    /// <summary>A key is given that the kind of the step does not use (warning).</summary>
    public const string UnusedKey = "INS1235";

    /// <summary>The <c>when</c> of a step is not a well formed condition.</summary>
    public const string InvalidCondition = "INS1236";

    /// <summary>The file of <c>run</c> or <c>rollback</c> is not a relative installed path or a bundled asset, or is not a <c>.ps1</c>, <c>.exe</c>, <c>.cmd</c> or <c>.bat</c>.</summary>
    public const string InvalidRunFile = "INS1237";

    /// <summary>An <c>include</c> or <c>exclude</c> pattern is empty or contains a character Windows paths do not allow.</summary>
    public const string InvalidGlob = "INS1238";

    /// <summary>The <c>arguments</c>, <c>content</c> or <c>status</c> of a step contain a control character the installer cannot pass on.</summary>
    public const string InvalidText = "INS1239";

    /// <summary>The program name of <c>closeApp</c> is not a plain file name such as <c>Mill.exe</c>.</summary>
    public const string InvalidProgram = "INS1240";

    /// <summary><c>rollbackArguments</c> is given without <c>rollback</c>, or <c>asUser</c> is used with a bundled script.</summary>
    public const string InvalidRunOption = "INS1241";

    /// <summary>The file of <c>run</c> or <c>rollback</c> is not among the installed files and is not a bundled asset.</summary>
    public const string RunNotInstalled = "INS3230";

    /// <summary>An installed file is run in the stage <c>beforeFiles</c>, when it does not exist yet.</summary>
    public const string RunBeforeFiles = "INS3231";

    /// <summary>A path that a step deletes, or into which it copies or writes, is a drive root, the Windows folder, a Program Files root or a user profile root.</summary>
    public const string UnsafeTarget = "INS3232";

    /// <summary>A bundled script of a step was not found, is a folder, or is larger than 64 KB.</summary>
    public const string ScriptFile = "INS3233";

    /// <summary>More steps than a package carries (200), or a step command line longer than the table allows.</summary>
    public const string TooMany = "INS3235";

    /// <summary>A step uses <c>on: upgrade</c> in a package with a fixed <c>productCode</c> (minor upgrade or patch mode), where no major upgrade happens.</summary>
    public const string UpgradeNeedsMajorUpgrade = "INS3236";

    /// <summary>Steps are used with <c>ui.style</c> <c>none</c>: the progress status text is not shown (information).</summary>
    public const string StatusNotShown = "INS3239";

    /// <summary>A step that runs in a repair or uninstall uses a secret (a hidden property), which is not saved, so the step fails or is skipped there (warning).</summary>
    public const string SecretNotSaved = "INS4175";

    /// <summary>A <c>writeFile</c> step replaces a file in a repair with a text that needs a secret, which a repair does not have.</summary>
    public const string SecretInRepairedFile = "INS4176";

    /// <summary>A <c>delete</c> step cannot be undone (information).</summary>
    public const string DeleteHasNoUndo = "INS4219";

    /// <summary>A step created in a first install is not repeated or undone by an upgrade: the new version takes ownership (information).</summary>
    public const string InstallStepStays = "INS4220";

    /// <summary>A step with an <c>on: uninstall</c> that is also listed for install cannot be both: <c>copy</c>, <c>createFolder</c> and <c>writeFile</c> are removed on uninstall automatically (information).</summary>
    public const string UninstallAutomatic = "INS4221";
}
