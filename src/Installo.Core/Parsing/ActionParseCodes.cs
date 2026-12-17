namespace Installo.Core.Parsing;

/// <summary>Diagnostic codes of the screen <c>actions</c> rules and the block <c>id</c> (parser: INS1198 to INS1206; builder: INS3145). See <c>docs/ui-blocks.md</c>, "Actions".</summary>
public static class ActionParseCodes
{
    /// <summary>A rule has no <c>on</c>, or an unknown one (valid: enter, next, change, click).</summary>
    public const string UnknownTrigger = "INS1198";

    /// <summary>The <c>target</c> of a rule is missing (change, click), given where it is not allowed (enter, next), or not found on the screen as a field (change) or as a button or link block (click).</summary>
    public const string InvalidRuleTarget = "INS1199";

    /// <summary>A rule has no action key or several of open, run, goto, copy, set and message, an unknown key, or a key that does not belong to its action (args and wait to run, value to set, title and kind to message).</summary>
    public const string InvalidRuleAction = "INS1200";

    /// <summary>The rule is not allowed on this screen: any <c>actions</c> on progress or features, <c>on: next</c> on maint, <c>goto</c> on finish, fail, cancel or maint, or <c>open</c> of an installed file anywhere but finish.</summary>
    public const string ActionNotAllowedHere = "INS1201";

    /// <summary>A page that is written with <c>fields</c> has a rule in <c>actions</c> (an item with <c>on</c>). Rules need a page written with <c>blocks</c>.</summary>
    public const string RuleOnFieldsPage = "INS1202";

    /// <summary>The property of a <c>set</c> rule is not a valid public property name (upper case letters, digits and underscore, at most 40, not reserved, not INSTALLO_).</summary>
    public const string InvalidSetProperty = "INS1203";

    /// <summary>A block <c>id</c> is not valid: lower case letters, digits, underscore and hyphen, at most 32 characters.</summary>
    public const string InvalidBlockId = "INS1204";

    /// <summary>Two blocks on one screen have the same <c>id</c>.</summary>
    public const string DuplicateBlockId = "INS1205";

    /// <summary>The <c>open</c> of a rule is neither an https address nor a path of an installed file relative to the install folder (no drive, no leading slash, no <c>..</c>, no scheme).</summary>
    public const string InvalidOpenTarget = "INS1206";

    /// <summary>The file of an <c>open: ${asset:Name}</c> (a file carried in the installer) has no extension or is a program, script, installer or shortcut type that the installer window never opens.</summary>
    public const string BundledFileNotOpenable = "INS1213";

    /// <summary><c>flow</c> is given on a screen that has no flows (progress, finish, fail, cancel, maint): only welcome, license, folder, features, ready and custom pages can be skipped in one kind of setup.</summary>
    public const string FlowNotAllowedHere = "INS1214";
}
