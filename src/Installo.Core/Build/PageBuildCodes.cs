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
}
