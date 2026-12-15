namespace Installo.Core.Build.Ui;

/// <summary>Attribute bit values of the <c>Dialog</c> and <c>Control</c> tables.</summary>
internal static class UiAttributes
{
    // Dialog attributes.
    public const int DlgVisible = 1;
    public const int DlgModal = 2;
    public const int DlgMinimize = 4;
    public const int DlgKeepModeless = 16;
    public const int DlgTrackDiskSpace = 32;
    public const int DlgBiDi = 128 | 256 | 512; // RTLRO | RightAligned | LeftScroll
    public const int DlgError = 65536;

    /// <summary>Visible, modal, minimizable.</summary>
    public const int DlgStandard = DlgVisible | DlgModal | DlgMinimize;

    // Control attributes (common).
    public const int Visible = 1;
    public const int Enabled = 2;
    public const int Sunken = 4;
    public const int Indirect = 8;
    public const int ControlBiDi = 32 | 64 | 128; // RTLRO | RightAligned | LeftScroll

    /// <summary>
    /// The right to left bits (RTLRO 32, RightAligned 64, LeftScroll 128) a control of this type may carry. ICE45 reports reserved bits
    /// when a type gets one it does not define: RightAligned is not defined for push buttons, and LeftScroll is defined only for the
    /// controls that scroll (edit and list controls, scrollable text, the tree), not for text, buttons, check boxes, radio groups or path edits.
    /// Bitmaps, lines and progress bars have no reading order.
    /// </summary>
    public static int ControlBiDiFor(string type) => type switch
    {
        "Bitmap" or "Line" or "ProgressBar" => 0,
        "Text" or "CheckBox" or "RadioButtonGroup" or "PathEdit" => 32 | 64,
        "Edit" or "MaskedEdit" or "ComboBox" or "ListBox" or "ListView" or "DirectoryCombo" or "DirectoryList" or "VolumeCostList"
            or "VolumeSelectCombo" or "SelectionTree" or "ScrollableText" => ControlBiDi,
        _ => 32,
    };

    /// <summary>Visible and enabled.</summary>
    public const int On = Visible | Enabled;

    // Control specific.
    public const int Transparent = 0x10000;
    public const int ComboList = 0x20000;   // ComboBox: drop-down list only
    public const int PasswordInput = 0x200000; // Edit: show bullets
    public const int NoPrefix = 0x20000;
    public const int ProgressBlocks = 0x10000;
    public const int Sorted = 0x10000;
    public const int VolumeFixed = 0x20000;
    public const int VolumeRemote = 0x40000;
    public const int ShowRollbackCost = 0x400000;
    public const int ElevationShield = 0x800000;
}
