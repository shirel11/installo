namespace Installo.Core.Build;

/// <summary>Diagnostic codes of the <c>checks</c> section: INS1215-INS1224 (YAML), INS3215-INS3219 (builder), INS4218 (lint).</summary>
public static class CheckCodes
{
    /// <summary>A check has no kind key, or more than one (exactly one of folderExists, fileExists, contains, ... must be given).</summary>
    public const string KindCount = "INS1215";

    /// <summary>A top-level check has no <c>value</c>, or a check on a field has one (its value is the field).</summary>
    public const string ValueKey = "INS1216";

    /// <summary>A check <c>id</c> is not <c>^[a-z0-9_-]{1,32}$</c> or is used twice.</summary>
    public const string InvalidId = "INS1217";

    /// <summary>The <c>on</c> of a top-level check is not a screen name (welcome, license, folder, features, ready) or a page id.</summary>
    public const string InvalidOn = "INS1218";

    /// <summary>The regular expression of <c>matches</c> is not valid, or is longer than the installer UI accepts.</summary>
    public const string InvalidPattern = "INS1219";

    /// <summary>The <c>script</c> of a check is not a relative <c>.ps1</c> path.</summary>
    public const string InvalidScript = "INS1220";

    /// <summary>The <c>when</c> of a check is not a well formed condition.</summary>
    public const string InvalidCondition = "INS1221";

    /// <summary>A <c>contains</c> or <c>notContains</c> entry is not a relative path (no drive, no '..', no characters Windows does not allow).</summary>
    public const string InvalidPath = "INS1222";

    /// <summary>The value of a check kind has the wrong form (for example <c>writable: false</c>, or a negative <c>freeSpaceMb</c>).</summary>
    public const string InvalidKindValue = "INS1223";

    /// <summary>The <c>arguments</c> of a script check contain a control character, or <c>arguments</c> is used with another kind.</summary>
    public const string InvalidArguments = "INS1224";

    /// <summary>The <c>script</c> file of a check was not found or is a folder.</summary>
    public const string ScriptFile = "INS3215";

    /// <summary>More checks than one install-start action can carry (200).</summary>
    public const string TooMany = "INS3218";

    /// <summary>A check on a page that has no flow of its own runs in an upgrade as well; information that the check runs again at the start of the install.</summary>
    public const string RunsAgainAtStart = "INS3219";

    /// <summary>Checks run in the classic UI only when the install starts (information).</summary>
    public const string ClassicStartOnly = "INS4218";
}
