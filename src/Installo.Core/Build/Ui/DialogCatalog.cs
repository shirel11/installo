using Installo.Core.Model;
using static Installo.Core.Build.Ui.UiAttributes;

namespace Installo.Core.Build.Ui;

/// <summary>
/// Describes every dialog of the wizard (layout, controls, events) for one language and one set of options.
/// Layout grid: 370x270 dialog units, banner 370x44, bottom line at y 234, buttons at y 243 (56x17), 20 unit margins.
/// </summary>
internal sealed partial class DialogCatalog
{
    public const string BannerBinary = "InstalloBanner";
    public const string ImageBinary = "InstalloDialog";
    public const string LicenseBinary = "InstalloLicenseRtf";
    public const string LaunchAction = "InstalloLaunchApp";

    private const int ButtonY = 243;
    private const int ButtonWidth = 56;
    private const int ButtonHeight = 17;
    private const int BackX = 162;
    private const int NextX = 222;
    private const int CancelX = 294;
    private const string Shielded = "ALLUSERS=1 AND NOT Privileged";

    private readonly UiOptions _options;
    private readonly int _lang;
    private readonly bool _license;
    private readonly bool _installDir;
    private readonly bool _features;
    private readonly List<string> _pages = [];
    private readonly IReadOnlyList<PageSpec> _customPages;

    public DialogCatalog(UiOptions options, bool showFeatures)
    {
        _options = options;
        _lang = options.Language;
        _license = options.LicenseRtfPath is not null;
        _installDir = options.ShowInstallDirDialog;
        _features = showFeatures;
        _customPages = options.Pages ?? [];

        _pages.Add("WelcomeDlg");
        if (_license)
        {
            _pages.Add("LicenseDlg");
        }

        if (_installDir)
        {
            _pages.Add("InstallDirDlg");
        }

        if (_features)
        {
            _pages.Add("CustomizeDlg");
        }

        _pages.AddRange(_customPages.Select(PageDialogName));
        _pages.Add("VerifyReadyDlg");
    }

    /// <summary>Names of the dialogs in install order (Welcome first, VerifyReady last).</summary>
    public IReadOnlyList<string> Pages => _pages;

    public bool HasLicense => _license;

    public IReadOnlyList<DialogSpec> Build()
    {
        var all = new List<DialogSpec> { Welcome() };
        if (_license)
        {
            all.Add(License());
        }

        if (_installDir)
        {
            all.Add(InstallDir());
        }

        if (_features)
        {
            all.Add(Customize());
        }

        all.AddRange(_customPages.Select(CustomPage));
        all.Add(Verify("VerifyReadyDlg", "VerifyReadyTitle", "VerifyReadyDesc", "VerifyReadyText", "Install", DlgStandard | DlgTrackDiskSpace));
        all.Add(Verify("VerifyRepairDlg", "VerifyRepairTitle", "VerifyRepairDesc", "VerifyRepairText", "Repair", DlgStandard));
        all.Add(Verify("VerifyRemoveDlg", "VerifyRemoveTitle", "VerifyRemoveDesc", "VerifyRemoveText", "Remove", DlgStandard));
        all.Add(Progress());
        all.Add(Prepare());
        all.Add(Finish("ExitDialog", "ExitTitle", "ExitText", true));
        all.Add(Finish("FatalError", "FatalTitle", "FatalText", false, "FatalFinish"));
        all.Add(Finish("UserExit", "UserExitTitle", "UserExitText", false));
        all.Add(Resume());
        all.Add(MaintenanceWelcome());
        all.Add(MaintenanceType());
        all.Add(Browse());
        all.Add(DiskCost());
        all.Add(OutOfDisk());
        all.Add(OutOfRbDisk());
        all.Add(FilesInUse());
        all.Add(MsiRMFilesInUse());
        all.Add(Error());
        all.Add(Cancel());
        return all;
    }

    private string S(string key) => (_options.Overrides is { } o && o.TryGetValue(key, out var own) ? own : UiStrings.Get(_lang, key)).Replace("[INSTALLDIR]", "[" + _options.InstallDirProperty + "]");

    private string Title => "[ProductName] " + S("Setup");

    private string Previous(string page) => _pages[_pages.IndexOf(page) - 1];

    private string NextPage(string page) => _pages[_pages.IndexOf(page) + 1];

    // ---- shared building blocks ----

    /// <summary>A dialog with the banner, its title and description.</summary>
    private DialogSpec Page(string name, string titleKey, string descKey, int attributes = DlgStandard)
    {
        var d = new DialogSpec(name, DialogSpec.Width, DialogSpec.Height, attributes, Title);
        d.Bitmap("BannerBitmap", 0, 0, 370, 44, BannerBinary);
        d.Label("Title", 15, 6, 340, 17, "HeadingFont", S(titleKey), Transparent | NoPrefix);
        d.Label("Description", 25, 24, 320, 14, "DescFont", S(descKey), Transparent | NoPrefix);
        d.Line("BannerLine", 0, 44, 370);
        return d;
    }

    /// <summary>A dialog with the full-height welcome image on the left and a title and text on the right.</summary>
    private DialogSpec Wide(string name, string titleKey, string textKey)
    {
        var d = new DialogSpec(name, DialogSpec.Width, DialogSpec.Height, DlgStandard, Title);
        d.Bitmap("Bitmap", 0, 0, 370, 234, ImageBinary);
        d.Label("Title", 180, 20, 170, 64, "TitleFont", S(titleKey), Transparent | NoPrefix);
        d.Label("Description", 180, 92, 170, 72, "DefaultFont", S(textKey), Transparent);
        return d;
    }

    /// <summary>Bottom line and the Back, Next and Cancel buttons. Events are left to the caller except Cancel.</summary>
    private void Navigation(DialogSpec d, string nextKey = "Next", bool back = true, bool next = true, bool cancel = true)
    {
        d.Line("BottomLine", 0, 234, 370);
        d.Button("Back", BackX, ButtonY, ButtonWidth, ButtonHeight, S("Back"), back ? On : Visible);
        d.Button("Next", NextX, ButtonY, ButtonWidth, ButtonHeight, S(nextKey), next ? On : Visible);
        d.Button("Cancel", CancelX, ButtonY, ButtonWidth, ButtonHeight, S("Cancel"), cancel ? On : Visible);
        if (cancel)
        {
            d.Event("Cancel", "SpawnDialog", "CancelDlg");
        }

        d.DefaultControl = "Next";
        d.CancelControl = "Cancel";
        ApplyButtons(d);
    }

    /// <summary>
    /// The install button twice: a plain one and one with the UAC shield. Which one shows depends on whether the
    /// package installs per machine and the wizard is not yet elevated.
    /// </summary>
    private void InstallButtons(DialogSpec d, string textKey)
    {
        d.Button("InstallNoShield", NextX, ButtonY, ButtonWidth, ButtonHeight, S(textKey), On);
        d.Button("InstallShield", NextX, ButtonY, ButtonWidth, ButtonHeight, S(textKey), Enabled | ElevationShield);
        d.Condition("InstallNoShield", "Show", $"NOT ({Shielded})");
        d.Condition("InstallNoShield", "Hide", Shielded);
        d.Condition("InstallNoShield", "Default", $"NOT ({Shielded})");
        d.Condition("InstallShield", "Show", Shielded);
        d.Condition("InstallShield", "Hide", $"NOT ({Shielded})");
        d.Condition("InstallShield", "Default", Shielded);
        d.DefaultControl = "InstallNoShield";
    }

    private void CommonInstallEvent(DialogSpec d, string ev, string argument)
    {
        d.Event("InstallNoShield", ev, argument);
        d.Event("InstallShield", ev, argument);
    }

    // ---- install flow ----

    private DialogSpec Welcome()
    {
        var d = Wide("WelcomeDlg", "WelcomeTitle", "WelcomeText");
        d.Label("UpgradeDescription", 180, 92, 170, 72, "DefaultFont", S("UpgradeText"), Transparent, visible: false);
        d.Condition("UpgradeDescription", "Show", "INSTALLO_OLDER_FOUND");
        d.Condition("UpgradeDescription", "Hide", "NOT INSTALLO_OLDER_FOUND");
        d.Condition("Description", "Show", "NOT INSTALLO_OLDER_FOUND");
        d.Condition("Description", "Hide", "INSTALLO_OLDER_FOUND");
        Navigation(d, back: false);
        Route(d, "Next", "WelcomeDlg", 1);
        return d;
    }

    private DialogSpec License()
    {
        var d = Page("LicenseDlg", "LicenseTitle", "LicenseDesc");
        d.Add(new ControlSpec("LicenseText", "ScrollableText", 20, 56, 330, 142, On | Sunken, null, LicenseBinary, true));
        d.Add(new ControlSpec("LicenseAccepted", "CheckBox", 20, 206, 330, 18, On, "LicenseAccepted", S("LicenseAccept"), true));
        d.CheckBoxes.Add(("LicenseAccepted", "1"));
        Navigation(d);
        d.Event("Back", "NewDialog", Previous("LicenseDlg"));
        Route(d, "Next", "LicenseDlg", 1);
        d.Condition("Next", "Disable", "LicenseAccepted <> \"1\"");
        d.Condition("Next", "Enable", "LicenseAccepted = \"1\"");
        return d;
    }

    private DialogSpec InstallDir()
    {
        string dir = _options.InstallDirProperty;
        var d = Page("InstallDirDlg", "InstallDirTitle", "InstallDirDesc", DlgStandard | DlgTrackDiskSpace);
        d.Label("FolderText", 20, 62, 330, 30, "DefaultFont", S("InstallDirText"));
        d.Add(new ControlSpec("Folder", "PathEdit", 20, 98, 252, 17, On | Sunken, dir, null, true));
        d.Button("ChangeFolder", 278, 98, 72, ButtonHeight, S("Browse"));
        d.Button("DiskUsage", 20, 124, 90, ButtonHeight, S("DiskUsage"));
        Navigation(d);
        d.Event("ChangeFolder", "[_BrowseProperty]", dir, null, 1);
        d.Event("ChangeFolder", "SpawnDialog", "BrowseDlg", null, 2);
        d.Event("DiskUsage", "SpawnDialog", "DiskCostDlg");
        d.Event("Back", "NewDialog", Previous("InstallDirDlg"));
        d.Event("Next", "SetTargetPath", "[" + dir + "]", null, 1);
        Route(d, "Next", "InstallDirDlg", 1, null, 2);
        return d;
    }

    private DialogSpec Customize()
    {
        var d = Page("CustomizeDlg", "CustomizeTitle", "CustomizeDesc", DlgStandard | DlgTrackDiskSpace);
        d.Label("HelpText", 20, 54, 330, 22, "DefaultFont", S("CustomizeHelp"));
        d.Add(new ControlSpec("Tree", "SelectionTree", 20, 80, 170, 122, On | Sunken, "_BrowseProperty", "Tree of selections", true));
        d.Label("DescriptionLabel", 205, 80, 145, 12, "BoldFont", S("FeatureDescLabel"));
        d.Label("ItemDescription", 205, 94, 145, 46, "DefaultFont", string.Empty);
        d.Label("ItemSize", 205, 142, 145, 24, "DefaultFont", string.Empty);
        d.Label("LocationLabel", 205, 168, 145, 12, "BoldFont", S("LocationLabel"));
        d.Label("Location", 205, 182, 145, 20, "DefaultFont", string.Empty, NoPrefix);
        d.Map("ItemDescription", "SelectionDescription", "Text");
        d.Map("ItemSize", "SelectionSize", "Text");
        d.Map("Location", "SelectionPath", "Text");
        d.Button("DiskUsage", 20, 208, 90, ButtonHeight, S("DiskUsage"));
        d.Button("Reset", 116, 208, 60, ButtonHeight, S("Reset"));
        d.Button("Browse", 280, 208, 70, ButtonHeight, S("Browse"));
        Navigation(d);
        d.Event("DiskUsage", "SpawnDialog", "DiskCostDlg");
        d.Event("Reset", "Reset", "0");
        d.Event("Browse", "SelectionBrowse", "BrowseDlg");
        d.Condition("Browse", "Hide", "Installed");
        d.Event("Back", "NewDialog", "MaintenanceTypeDlg", "Installed");
        d.Event("Back", "NewDialog", Previous("CustomizeDlg"), "NOT Installed");
        Route(d, "Next", "CustomizeDlg", 1);
        return d;
    }

    private DialogSpec Verify(string name, string titleKey, string descKey, string textKey, string buttonKey, int attributes)
    {
        bool install = name == "VerifyReadyDlg";
        var d = Page(name, titleKey, descKey, attributes);
        d.Label("Text", 25, 64, 320, 56, "DefaultFont", S(textKey));
        if (install && _installDir)
        {
            d.Label("Folder", 25, 126, 320, 30, "BoldFont", S("VerifyFolderText"));
        }

        d.Line("BottomLine", 0, 234, 370);
        d.Button("Back", BackX, ButtonY, ButtonWidth, ButtonHeight, S("Back"));
        InstallButtons(d, buttonKey);
        d.Button("Cancel", CancelX, ButtonY, ButtonWidth, ButtonHeight, S("Cancel"));
        d.Event("Cancel", "SpawnDialog", "CancelDlg");
        d.CancelControl = "Cancel";
        CommonInstallEvent(d, "EndDialog", "Return");
        ApplyButtons(d);

        if (install)
        {
            Route(d, "Back", name, -1, "NOT Installed");
            d.Event("Back", "NewDialog", _features ? "CustomizeDlg" : "MaintenanceTypeDlg", "Installed");
        }
        else
        {
            d.Event("Back", "[REMOVE]", "{}", null, 1);
            d.Event("Back", "NewDialog", "MaintenanceTypeDlg", null, 2);
        }

        return d;
    }

    // ---- progress ----

    private DialogSpec Progress()
    {
        var d = new DialogSpec("ProgressDlg", DialogSpec.Width, DialogSpec.Height, DlgVisible | DlgMinimize, Title);
        d.Bitmap("BannerBitmap", 0, 0, 370, 44, BannerBinary);

        (string Name, string Condition)[] modes =
        [
            ("Installing", "NOT Installed"),
            ("Changing", "Installed AND NOT REINSTALL AND NOT REMOVE"),
            ("Repairing", "Installed AND REINSTALL AND NOT REMOVE"),
            ("Removing", "Installed AND REMOVE=\"ALL\""),
        ];

        foreach (var (mode, condition) in modes)
        {
            bool first = mode == "Installing";
            d.Label("Title" + mode, 15, 6, 340, 17, "HeadingFont", S($"Progress{mode}Title"), Transparent | NoPrefix, first);
            d.Label("Description" + mode, 25, 24, 320, 14, "DescFont", S($"Progress{mode}Desc"), Transparent | NoPrefix, first);
            foreach (string id in new[] { "Title" + mode, "Description" + mode })
            {
                d.Condition(id, "Show", condition);
                d.Condition(id, "Hide", $"NOT ({condition})");
            }
        }

        d.Line("BannerLine", 0, 44, 370);
        d.Label("StatusLabel", 20, 72, 52, 12, "BoldFont", S("ProgressStatus"));
        d.Label("ActionText", 74, 72, 276, 12, "DefaultFont", string.Empty, NoPrefix);
        d.Add(new ControlSpec("ProgressBar", "ProgressBar", 20, 92, 330, 14, On, null, "Progress done", false));
        d.Label("ActionData", 20, 114, 330, 24, "DescFont", string.Empty, NoPrefix);
        d.Map("ActionText", "ActionText", "Text");
        d.Map("ActionData", "ActionData", "Text");
        d.Map("ProgressBar", "SetProgress", "Progress");

        d.Line("BottomLine", 0, 234, 370);
        d.Button("Back", BackX, ButtonY, ButtonWidth, ButtonHeight, S("Back"), Visible);
        d.Button("Next", NextX, ButtonY, ButtonWidth, ButtonHeight, S("Next"), Visible);
        d.Button("Cancel", CancelX, ButtonY, ButtonWidth, ButtonHeight, S("Cancel"));
        d.Event("Cancel", "SpawnDialog", "CancelDlg");
        d.CancelControl = "Cancel";
        return d;
    }

    private DialogSpec Prepare()
    {
        var d = new DialogSpec("PrepareDlg", DialogSpec.Width, DialogSpec.Height, DlgVisible | DlgMinimize, Title);
        d.Bitmap("BannerBitmap", 0, 0, 370, 44, BannerBinary);
        d.Label("Title", 15, 6, 340, 17, "HeadingFont", S("PrepareTitle"), Transparent | NoPrefix);
        d.Label("Description", 25, 24, 320, 14, "DescFont", S("PrepareText"), Transparent | NoPrefix);
        d.Line("BannerLine", 0, 44, 370);
        d.Label("ActionText", 20, 72, 330, 12, "DefaultFont", string.Empty, NoPrefix);
        d.Map("ActionText", "ActionText", "Text");
        d.Line("BottomLine", 0, 234, 370);
        d.Button("Cancel", CancelX, ButtonY, ButtonWidth, ButtonHeight, S("Cancel"));
        d.Event("Cancel", "SpawnDialog", "CancelDlg");
        d.CancelControl = "Cancel";
        return d;
    }

    // ---- finish pages ----

    private DialogSpec Finish(string name, string titleKey, string textKey, bool success, string? textKey2 = null)
    {
        var d = Wide(name, titleKey, textKey);
        if (textKey2 is not null)
        {
            d.Label("Description2", 180, 170, 170, 30, "DefaultFont", S(textKey2), Transparent);
        }

        if (success)
        {
            d.Add(new ControlSpec("LaunchApp", "CheckBox", 180, 170, 170, 18, Enabled | Transparent, "INSTALLO_LAUNCH_CHECKED", S("ExitLaunch"), true));
            d.CheckBoxes.Add(("INSTALLO_LAUNCH_CHECKED", "1"));
            d.Condition("LaunchApp", "Show", "INSTALLO_LAUNCH_TARGET AND NOT REMOVE");
            d.Condition("LaunchApp", "Hide", "NOT INSTALLO_LAUNCH_TARGET OR REMOVE");
        }

        d.Line("BottomLine", 0, 234, 370);
        d.Button("Back", BackX, ButtonY, ButtonWidth, ButtonHeight, S("Back"), Visible);
        d.Button("Finish", NextX, ButtonY, ButtonWidth, ButtonHeight, S("Finish"));
        d.Button("Cancel", CancelX, ButtonY, ButtonWidth, ButtonHeight, S("Cancel"), Visible);
        d.DefaultControl = "Finish";
        d.CancelControl = "Finish";
        if (success)
        {
            d.Event("Finish", "DoAction", LaunchAction, "INSTALLO_LAUNCH_TARGET AND INSTALLO_LAUNCH_CHECKED=\"1\" AND NOT REMOVE", 1);
            d.Event("Finish", "EndDialog", "Return", null, 2);
        }
        else
        {
            d.Event("Finish", "EndDialog", "Exit");
        }

        return d;
    }

    private DialogSpec Resume()
    {
        var d = Wide("ResumeDlg", "ResumeTitle", "ResumeText");
        d.Line("BottomLine", 0, 234, 370);
        d.Button("Back", BackX, ButtonY, ButtonWidth, ButtonHeight, S("Back"), Visible);
        InstallButtons(d, "Install");
        d.Button("Cancel", CancelX, ButtonY, ButtonWidth, ButtonHeight, S("Cancel"));
        d.Event("Cancel", "SpawnDialog", "CancelDlg");
        d.CancelControl = "Cancel";
        CommonInstallEvent(d, "EndDialog", "Return");
        return d;
    }

    // ---- maintenance ----

    private DialogSpec MaintenanceWelcome()
    {
        var d = Wide("MaintenanceWelcomeDlg", "WelcomeTitle", "MaintWelcomeText");
        Navigation(d, back: false);
        d.Event("Next", "NewDialog", "MaintenanceTypeDlg");
        return d;
    }

    private DialogSpec MaintenanceType()
    {
        var d = Page("MaintenanceTypeDlg", "MaintTypeTitle", "MaintTypeDesc");
        int y = 62;
        if (_features)
        {
            d.Button("ChangeButton", 20, y, 80, ButtonHeight, S("Change"));
            d.Label("ChangeText", 110, y, 240, 34, "DefaultFont", S("ChangeDesc"));
            d.Event("ChangeButton", "NewDialog", "CustomizeDlg");
            y += 52;
        }

        d.Button("RepairButton", 20, y, 80, ButtonHeight, S("Repair"));
        d.Label("RepairText", 110, y, 240, 34, "DefaultFont", S("RepairDesc"));
        d.Event("RepairButton", "[REINSTALL]", "ALL", null, 1);
        d.Event("RepairButton", "[REINSTALLMODE]", "ecmus", null, 2);
        d.Event("RepairButton", "NewDialog", "VerifyRepairDlg", null, 3);
        y += 52;

        d.Button("RemoveButton", 20, y, 80, ButtonHeight, S("Remove"));
        d.Label("RemoveText", 110, y, 240, 34, "DefaultFont", S("RemoveDesc"));
        d.Event("RemoveButton", "Remove", "ALL", null, 1);
        d.Event("RemoveButton", "NewDialog", "VerifyRemoveDlg", null, 2);

        d.Line("BottomLine", 0, 234, 370);
        d.Button("Back", BackX, ButtonY, ButtonWidth, ButtonHeight, S("Back"));
        d.Button("Cancel", CancelX, ButtonY, ButtonWidth, ButtonHeight, S("Cancel"));
        d.Event("Cancel", "SpawnDialog", "CancelDlg");
        d.Event("Back", "NewDialog", "MaintenanceWelcomeDlg");
        d.DefaultControl = "Back";
        d.CancelControl = "Cancel";
        return d;
    }

    // ---- browse and disk space ----

    private DialogSpec Browse()
    {
        var d = Page("BrowseDlg", "BrowseTitle", "BrowseDesc", DlgStandard);
        d.Label("LookInLabel", 20, 58, 46, 12, "DefaultFont", S("LookIn"));
        d.Add(new ControlSpec("PathCombo", "DirectoryCombo", 68, 56, 192, 80, On | Sunken | Indirect | VolumeFixed | VolumeRemote, "_BrowseProperty", null, true));
        d.Button("Up", 264, 56, 40, 18, S("Up"));
        d.Button("NewFolder", 308, 56, 42, 18, S("NewFolder"));
        d.Add(new ControlSpec("DirectoryList", "DirectoryList", 20, 82, 330, 100, On | Sunken | Indirect, "_BrowseProperty", null, true));
        d.Label("FolderLabel", 20, 188, 330, 12, "DefaultFont", S("FolderName"));
        d.Add(new ControlSpec("PathEdit", "PathEdit", 20, 202, 330, 17, On | Sunken | Indirect, "_BrowseProperty", null, true));
        d.Line("BottomLine", 0, 234, 370);
        d.Button("OK", NextX, ButtonY, ButtonWidth, ButtonHeight, S("Ok"));
        d.Button("Cancel", CancelX, ButtonY, ButtonWidth, ButtonHeight, S("Cancel"));
        d.Event("Up", "DirectoryListUp", "0");
        d.Event("NewFolder", "DirectoryListNew", "0");
        d.Event("OK", "SetTargetPath", "[_BrowseProperty]", null, 1);
        d.Event("OK", "EndDialog", "Return", null, 2);
        d.Event("Cancel", "EndDialog", "Return");
        d.DefaultControl = "OK";
        d.CancelControl = "Cancel";
        return d;
    }

    private static ControlSpec VolumeList(int y, int height, int extra) =>
        new("VolumeList", "VolumeCostList", 20, y, 330, height, On | Sunken | VolumeFixed | VolumeRemote | extra, null, "{100}{60}{60}{60}{50}", true);

    private DialogSpec DiskCost()
    {
        var d = Page("DiskCostDlg", "DiskCostTitle", "DiskCostDesc", DlgStandard | DlgTrackDiskSpace);
        d.Label("Text", 20, 56, 330, 40, "DefaultFont", S("DiskCostText"));
        d.Add(VolumeList(104, 120, ShowRollbackCost));
        SingleButton(d, "Ok", "EndDialog", "Return");
        return d;
    }

    private DialogSpec OutOfDisk()
    {
        var d = Page("OutOfDiskDlg", "OutOfDiskTitle", "OutOfDiskDesc", DlgStandard | DlgTrackDiskSpace);
        d.Label("Text", 20, 56, 330, 44, "DefaultFont", S("OutOfDiskText"));
        d.Add(VolumeList(108, 116, 0));
        SingleButton(d, "Ok", "EndDialog", "Return");
        return d;
    }

    private DialogSpec OutOfRbDisk()
    {
        var d = Page("OutOfRbDiskDlg", "OutOfDiskTitle", "OutOfDiskDesc", DlgStandard | DlgTrackDiskSpace);
        d.Label("Text", 20, 56, 330, 56, "DefaultFont", S("OutOfRbDiskText"));
        d.Add(VolumeList(118, 106, ShowRollbackCost));
        d.Line("BottomLine", 0, 234, 370);
        d.Button("NoRollback", 188, ButtonY, 100, ButtonHeight, S("NoRollback"));
        d.Button("OK", CancelX, ButtonY, ButtonWidth, ButtonHeight, S("Ok"));
        d.Event("NoRollback", "EnableRollback", "False", null, 1);
        d.Event("NoRollback", "EndDialog", "Ignore", null, 2);
        d.Event("OK", "EndDialog", "Return");
        d.DefaultControl = "OK";
        d.CancelControl = "OK";
        return d;
    }

    /// <summary>Bottom line and one OK button in the right-most slot.</summary>
    private void SingleButton(DialogSpec d, string textKey, string ev, string argument)
    {
        d.Line("BottomLine", 0, 234, 370);
        d.Button("OK", CancelX, ButtonY, ButtonWidth, ButtonHeight, S(textKey));
        d.Event("OK", ev, argument);
        d.DefaultControl = "OK";
        d.CancelControl = "OK";
    }

    // ---- files in use ----

    private DialogSpec FilesInUse()
    {
        var d = Page("FilesInUse", "FilesInUseTitle", "FilesInUseDesc", DlgVisible | DlgModal | DlgKeepModeless);
        d.Label("Text", 20, 54, 330, 36, "DefaultFont", S("FilesInUseText"));
        d.Add(new ControlSpec("List", "ListBox", 20, 96, 330, 126, On | Sunken | Sorted, "FileInUseProcess", null, true));
        d.Line("BottomLine", 0, 234, 370);
        d.Button("Retry", BackX, ButtonY, ButtonWidth, ButtonHeight, S("Retry"));
        d.Button("Ignore", NextX, ButtonY, ButtonWidth, ButtonHeight, S("Ignore"));
        d.Button("Exit", CancelX, ButtonY, ButtonWidth, ButtonHeight, S("Exit"));
        d.Event("Retry", "EndDialog", "Retry");
        d.Event("Ignore", "EndDialog", "Ignore");
        d.Event("Exit", "EndDialog", "Exit");
        d.DefaultControl = "Retry";
        d.CancelControl = "Exit";
        return d;
    }

    private DialogSpec MsiRMFilesInUse()
    {
        var d = Page("MsiRMFilesInUse", "FilesInUseTitle", "FilesInUseDesc", DlgVisible | DlgModal | DlgKeepModeless);
        d.Label("Text", 20, 54, 330, 36, "DefaultFont", S("RMFilesInUseText"));
        d.Add(new ControlSpec("List", "ListBox", 20, 94, 330, 82, On | Sunken | Sorted, "FileInUseProcess", null, true));
        d.Add(new ControlSpec("RestartOption", "RadioButtonGroup", 20, 184, 330, 40, On, "RestartManagerOption", null, true));
        d.Radios.Add(new RadioSpec("RestartManagerOption", 1, "CloseRestart", 0, 0, 330, 18, S("RMClose"), 330));
        d.Radios.Add(new RadioSpec("RestartManagerOption", 2, "Disable", 0, 20, 330, 18, S("RMDontClose"), 330));
        d.Line("BottomLine", 0, 234, 370);
        d.Button("OK", NextX, ButtonY, ButtonWidth, ButtonHeight, S("Ok"));
        d.Button("Cancel", CancelX, ButtonY, ButtonWidth, ButtonHeight, S("Cancel"));
        d.Event("OK", "EndDialog", "Return");
        d.Event("Cancel", "EndDialog", "Exit");
        d.DefaultControl = "OK";
        d.CancelControl = "Cancel";
        return d;
    }

    // ---- small dialogs ----

    private DialogSpec Error()
    {
        var d = new DialogSpec("ErrorDlg", 270, 105, DlgError | DlgVisible | DlgModal, Title) { FirstControlOverride = "ErrorText" };
        d.Add(new ControlSpec("ErrorText", "Text", 48, 15, 205, 60, On | NoPrefix, null, "{\\DefaultFont}Information text", true));
        (string Id, string Key, string Argument)[] buttons =
        [
            ("Y", "Yes", "ErrorYes"),
            ("A", "Abort", "ErrorAbort"),
            ("C", "Cancel", "ErrorCancel"),
            ("I", "Ignore", "ErrorIgnore"),
            ("N", "No", "ErrorNo"),
            ("O", "Ok", "ErrorOk"),
            ("R", "Retry", "ErrorRetry"),
        ];

        // The installer shows only the buttons the message needs and lays them out itself.
        foreach (var (id, key, argument) in buttons)
        {
            d.Button(id, 100, 80, ButtonWidth, ButtonHeight, S(key));
            d.Event(id, "EndDialog", argument);
        }

        d.DefaultControl = "O";
        d.CancelControl = "C";
        return d;
    }

    private DialogSpec Cancel()
    {
        var d = new DialogSpec("CancelDlg", 260, 85, DlgStandard, Title);
        d.Label("Text", 48, 15, 194, 30, "DefaultFont", S("CancelText"));
        d.Button("Yes", 72, 57, ButtonWidth, ButtonHeight, S("Yes"));
        d.Button("No", 132, 57, ButtonWidth, ButtonHeight, S("No"));
        d.Event("Yes", "EndDialog", "Exit");
        d.Event("No", "EndDialog", "Return");
        d.DefaultControl = "No";
        d.CancelControl = "No";
        return d;
    }
}
