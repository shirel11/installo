namespace Installo.Core.Parsing;

/// <summary>Diagnostic codes of the footer <c>buttons</c> of pages and standard screens (parser: INS1153, INS1165 to INS1169; builder: INS3142 to INS3144).</summary>
public static class ButtonParseCodes
{
    /// <summary>A standard button (back, next, cancel) or a custom button id is listed twice on one screen.</summary>
    public const string DuplicateButton = "INS1153";

    /// <summary>An item of <c>buttons</c> has the wrong shape: no <c>button</c> and no <c>id</c>, both, an unknown standard name, a bad id, a missing or too long text.</summary>
    public const string InvalidButton = "INS1165";

    /// <summary>The <c>action</c> of a custom button is missing, has more than one of open, run, goto and copy, or has an unknown key.</summary>
    public const string UnknownButtonAction = "INS1166";

    /// <summary>The standard <c>next</c> button is hidden: it is the only way forward.</summary>
    public const string ButtonNotAvailable = "INS1167";

    /// <summary>A <c>goto</c> target is neither the id of a page nor the name of a standard screen that comes before the install.</summary>
    public const string UnknownButtonTarget = "INS1168";

    /// <summary>The <c>run</c> command of a button is empty or has control characters.</summary>
    public const string InvalidButtonCommand = "INS1169";
}
