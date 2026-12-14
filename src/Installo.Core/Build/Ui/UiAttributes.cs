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
