namespace Installo.Core.Build;

/// <summary>Diagnostic codes of the custom wizard pages in the builder (INS3050 to INS3069).</summary>
public static class PageBuildCodes
{
    /// <summary>A field or page cannot be used: its id collides with another property, is reserved, or is too long.</summary>
    public const string InvalidPage = "INS3050";

    /// <summary>The fields of a page do not fit in the classic dialog; split the page.</summary>
    public const string PageTooTall = "INS3051";

    /// <summary>The navigation conditions of the pages are longer than the 255 characters a Windows Installer condition allows.</summary>
    public const string ConditionTooLong = "INS3052";

    /// <summary>Warning: the pages are not shown (ui.style none), or page actions run only in the modern UI.</summary>
    public const string PagesNotShown = "INS3053";

    /// <summary>Warning: an action argument refers to a property that no field defines.</summary>
    public const string UnknownPropertyInAction = "INS3054";

    /// <summary>The page definition for the modern UI could not be written.</summary>
    public const string PagesResourceFailed = "INS3055";

    /// <summary>Info: a page with blocks is too tall for one classic dialog and is split into several classic dialogs.</summary>
    public const string PageSplit = "INS3071";

    /// <summary>Info: the blocks of the standard screens are used only by the modern UI.</summary>
    public const string StandardScreenBlocks = "INS3070";

    /// <summary>Info: custom footer buttons that the classic dialogs cannot show (open, run, copy, a goto without a classic dialog, or too many) are left out. One per screen or page.</summary>
    public const string ClassicButtonsOmitted = "INS3142";

    /// <summary>Info: the <c>actions</c> rules of pages and screens run only in the modern UI; the classic dialogs ignore them. One per build.</summary>
    public const string ClassicActionsIgnored = "INS3145";

    /// <summary>Info: a page or screen has a button, divider, callout or list block, a multiline field or an <c>appearance</c>, which the classic dialogs show in a simpler form or not at all.</summary>
    public const string ClassicBlocksSimplified = "INS3146";

    /// <summary>A file that an <c>open: ${asset:Name}</c> carries in the installer was not found or is a folder.</summary>
    public const string BundledFileProblem = "INS3143";

    /// <summary>Warning: a file carried for <c>open: ${asset:Name}</c> is larger than 5 MB (it is stored inside the MSI).</summary>
    public const string BundledFileLarge = "INS3144";

    /// <summary>The finish screen opens or runs a file by a path relative to the install folder that is not among the installed files.</summary>
    public const string FinishFileNotInstalled = "INS3147";

    /// <summary>Info: the <c>flow</c> of the standard screens is used only by the modern UI (custom pages keep it in the classic dialogs as a condition).</summary>
    public const string ClassicFlowIgnored = "INS3149";

    /// <summary>Warning: a page that is shown in a new install only has a password field; passwords are never remembered for the upgrade.</summary>
    public const string PasswordNotRemembered = "INS3153";

    /// <summary>Warning: a rule of the finish screen starts the same file as <c>ui.launchAfterInstall</c>, so the program would start twice.</summary>
    public const string LaunchStartedTwice = "INS3148";
}
