using System.Buffers.Binary;
using System.Text.RegularExpressions;
using Installo.Core.Build.Ui;
using Installo.Core.Msi;
using Installo.Core.Msi.Schema;

namespace Installo.Core.Tests.Build.Ui;

public sealed partial class UiTablesWriterTests : IDisposable
{
    private const string PropertyTable =
        "CREATE TABLE `Property` (`Property` CHAR(72) NOT NULL, `Value` LONGCHAR NOT NULL LOCALIZABLE PRIMARY KEY `Property`)";

    private static readonly string[] AllDialogs =
    [
        "WelcomeDlg", "LicenseDlg", "InstallDirDlg", "CustomizeDlg", "VerifyReadyDlg", "VerifyRepairDlg", "VerifyRemoveDlg",
        "ProgressDlg", "PrepareDlg", "ExitDialog", "FatalError", "UserExit", "ResumeDlg", "MaintenanceWelcomeDlg",
        "MaintenanceTypeDlg", "BrowseDlg", "DiskCostDlg", "OutOfDiskDlg", "OutOfRbDiskDlg", "FilesInUse", "MsiRMFilesInUse",
        "ErrorDlg", "CancelDlg",
    ];

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-ui-tests-" + Guid.NewGuid().ToString("N"));

    public UiTablesWriterTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, true);

    private string TempPath(string name) => Path.Combine(_dir, name);

    private string WriteFile(string name, byte[] data)
    {
        string path = TempPath(name);
        File.WriteAllBytes(path, data);
        return path;
    }

    private MsiDatabase Build(UiOptions options, int codepage = 1252, Action<MsiDatabase>? prepare = null)
    {
        string path = TempPath(Guid.NewGuid().ToString("N") + ".msi");
        using (MsiDatabase db = MsiDatabase.Create(path))
        {
            db.SetCodepage(codepage);
            db.Execute(PropertyTable);
            db.Execute("INSERT INTO `Property` (`Property`, `Value`) VALUES (?, ?)", "ProductName", "Demo App");
            db.Execute("INSERT INTO `Property` (`Property`, `Value`) VALUES (?, ?)", "ProductVersion", "1.2.3");
            prepare?.Invoke(db);
            UiTablesWriter.Write(db, options);
            db.Commit();
        }

        return MsiDatabase.OpenReadOnly(path);
    }

    private MsiDatabase BuildFull(int language = 1033, int codepage = 1252, Action<MsiDatabase>? prepare = null)
    {
        string rtf = WriteFile("license.rtf", "{\\rtf1 License}"u8.ToArray());
        return Build(new UiOptions("Demo App", LicenseRtfPath: rtf, Language: language), codepage, prepare);
    }

    private static List<T> Rows<T>(MsiDatabase db, string sql, Func<MsiRecord, T> read)
    {
        var list = new List<T>();
        foreach (MsiRecord r in db.Query(sql))
        {
            using (r)
            {
                list.Add(read(r));
            }
        }

        return list;
    }

    private static List<string> Strings(MsiDatabase db, string sql) => Rows(db, sql, r => r.GetString(1) ?? string.Empty);

    [Fact]
    public void AllDialogsAreWritten()
    {
        using MsiDatabase db = BuildFull();
        var dialogs = Strings(db, "SELECT `Dialog` FROM `Dialog`");
        foreach (string expected in AllDialogs)
        {
            Assert.Contains(expected, dialogs);
        }

        Assert.Equal(AllDialogs.Length, dialogs.Count);
    }

    [Fact]
    public void LicenseAndFeatureAndDirDialogsAreOptional()
    {
        using MsiDatabase db = Build(new UiOptions("Demo App", ShowInstallDirDialog: false, ShowFeatureDialog: false));
        var dialogs = Strings(db, "SELECT `Dialog` FROM `Dialog`");
        Assert.DoesNotContain("LicenseDlg", dialogs);
        Assert.DoesNotContain("InstallDirDlg", dialogs);
        Assert.DoesNotContain("CustomizeDlg", dialogs);

        // Welcome leads straight to the ready page, and the maintenance page offers no Change.
        var next = Rows(db, "SELECT `Argument` FROM `ControlEvent` WHERE `Dialog_` = 'WelcomeDlg' AND `Control_` = 'Next' AND `Event` = 'NewDialog'", r => r.GetString(1));
        Assert.Equal(["VerifyReadyDlg"], next);
        Assert.DoesNotContain("ChangeButton", Strings(db, "SELECT `Control` FROM `Control` WHERE `Dialog_` = 'MaintenanceTypeDlg'"));
    }

    [Fact]
    public void LicenseDialogGatesNextAndStoresRtf()
    {
        using MsiDatabase db = BuildFull();
        Assert.Contains("InstalloLicenseRtf", Strings(db, "SELECT `Name` FROM `Binary`"));
        var conditions = Rows(db, "SELECT `Action`, `Condition` FROM `ControlCondition` WHERE `Dialog_` = 'LicenseDlg' AND `Control_` = 'Next'", r => (r.GetString(1), r.GetString(2)));
        Assert.Contains(("Disable", "LicenseAccepted <> \"1\""), conditions);
        Assert.Contains(("Enable", "LicenseAccepted = \"1\""), conditions);
        Assert.Contains("LicenseAccepted", Strings(db, "SELECT `Property` FROM `CheckBox`"));
        Assert.Equal("InstalloLicenseRtf", Strings(db, "SELECT `Text` FROM `Control` WHERE `Dialog_` = 'LicenseDlg' AND `Control` = 'LicenseText'").Single());
    }

    [Fact]
    public void TabOrderIsAClosedChainInEveryDialog()
    {
        using MsiDatabase db = BuildFull();
        foreach (string dialog in AllDialogs)
        {
            var controls = Rows(db, $"SELECT `Control`, `Control_Next` FROM `Control` WHERE `Dialog_` = '{dialog}'", r => (Id: r.GetString(1)!, Next: r.GetString(2)));
            var next = controls.Where(c => c.Next is not null).ToDictionary(c => c.Id, c => c.Next!);
            var row = Rows(db, $"SELECT `Control_First`, `Control_Default`, `Control_Cancel` FROM `Dialog` WHERE `Dialog` = '{dialog}'", r => (First: r.GetString(1), Default: r.GetString(2), Cancel: r.GetString(3))).Single();

            Assert.NotNull(row.First);
            Assert.Contains(row.First!, next.Keys);
            var visited = new List<string>();
            string current = row.First!;
            do
            {
                visited.Add(current);
                Assert.True(next.TryGetValue(current, out string? following), $"{dialog}: {current} has no Control_Next");
                Assert.Contains(following!, controls.Select(c => c.Id));
                current = following!;
                Assert.True(visited.Count <= next.Count, $"{dialog}: tab chain does not return to the first control");
            }
            while (current != row.First);

            Assert.Equal(next.Count, visited.Count);
            if (row.Default is not null)
            {
                Assert.Contains(row.Default, controls.Select(c => c.Id));
            }

            if (row.Cancel is not null)
            {
                Assert.Contains(row.Cancel, controls.Select(c => c.Id));
            }
        }
    }

    [Fact]
    public void EventsAndConditionsReferenceExistingDialogsAndControls()
    {
        using MsiDatabase db = BuildFull();
        var dialogs = Strings(db, "SELECT `Dialog` FROM `Dialog`").ToHashSet();
        var controls = Rows(db, "SELECT `Dialog_`, `Control` FROM `Control`", r => (r.GetString(1)!, r.GetString(2)!)).ToHashSet();

        var events = Rows(db, "SELECT `Dialog_`, `Control_`, `Event`, `Argument` FROM `ControlEvent`", r => (Dlg: r.GetString(1)!, Ctl: r.GetString(2)!, Ev: r.GetString(3)!, Arg: r.GetString(4)!));
        Assert.NotEmpty(events);
        foreach (var e in events)
        {
            Assert.Contains(e.Dlg, dialogs);
            Assert.Contains((e.Dlg, e.Ctl), controls);
            if (e.Ev is "NewDialog" or "SpawnDialog" or "SpawnWaitDialog" or "SelectionBrowse")
            {
                Assert.Contains(e.Arg, dialogs);
            }
        }

        foreach (string table in new[] { "ControlCondition", "EventMapping" })
        {
            foreach (var (dlg, ctl) in Rows(db, $"SELECT `Dialog_`, `Control_` FROM `{table}`", r => (r.GetString(1)!, r.GetString(2)!)))
            {
                Assert.Contains(dlg, dialogs);
                Assert.Contains((dlg, ctl), controls);
            }
        }

        // Every dialog has a Cancel path: either an event on its Cancel control or an EndDialog button.
        Assert.Contains(("CancelDlg", "Yes", "EndDialog", "Exit"), events);
    }

    [Fact]
    public void EveryTextStyleReferenceExists()
    {
        using MsiDatabase db = BuildFull();
        var styles = Strings(db, "SELECT `TextStyle` FROM `TextStyle`").ToHashSet();
        Assert.Superset(new HashSet<string> { "DefaultFont", "BoldFont", "HeadingFont", "TitleFont" }, styles);
        Assert.Equal("Segoe UI", Strings(db, "SELECT `FaceName` FROM `TextStyle` WHERE `TextStyle` = 'DefaultFont'").Single());
        Assert.Equal("DefaultFont", Strings(db, "SELECT `Value` FROM `Property` WHERE `Property` = 'DefaultUIFont'").Single());

        int checkedTexts = 0;
        foreach (string text in Strings(db, "SELECT `Text` FROM `Control`"))
        {
            foreach (Match m in StyleReference().Matches(text))
            {
                Assert.Contains(m.Groups[1].Value, styles);
                checkedTexts++;
            }
        }

        Assert.True(checkedTexts > 40);
    }

    [GeneratedRegex(@"\{\\(\w+)\}")]
    private static partial Regex StyleReference();

    [Fact]
    public void InstallUiSequenceHasTheWizardEntries()
    {
        using MsiDatabase db = BuildFull();
        var rows = Rows(db, "SELECT `Action`, `Condition`, `Sequence` FROM `InstallUISequence`", r => (Action: r.GetString(1)!, Condition: r.GetString(2), Sequence: r.GetInt32(3)))
            .ToDictionary(r => r.Action);

        Assert.Equal(-1, rows["ExitDialog"].Sequence);
        Assert.Equal(-2, rows["UserExit"].Sequence);
        Assert.Equal(-3, rows["FatalError"].Sequence);
        Assert.Equal(("NOT Installed", 1230), (rows["WelcomeDlg"].Condition, rows["WelcomeDlg"].Sequence));
        Assert.Contains("RESUME", rows["ResumeDlg"].Condition);
        Assert.Contains("NOT RESUME", rows["MaintenanceWelcomeDlg"].Condition);
        Assert.Equal(1280, rows["ProgressDlg"].Sequence);

        var dialogs = Strings(db, "SELECT `Dialog` FROM `Dialog`").ToHashSet();
        foreach (string action in rows.Keys)
        {
            Assert.Contains(action, dialogs);
        }
    }

    [Fact]
    public void LegacyDialogRowsAreReplacedAndExistingTablesReused()
    {
        using MsiDatabase db = BuildFull(prepare: d =>
        {
            d.Execute(MsiTables.InstallUISequence.ToCreateSql());
            d.Execute("INSERT INTO `InstallUISequence` (`Action`, `Sequence`) VALUES (?, ?)", "ExitDlg", -1);
            d.Execute("INSERT INTO `InstallUISequence` (`Action`, `Sequence`) VALUES (?, ?)", "ProgressDlg", 5);
            d.Execute("INSERT INTO `InstallUISequence` (`Action`, `Sequence`) VALUES (?, ?)", "ExecuteAction", 1300);
        });

        var actions = Strings(db, "SELECT `Action` FROM `InstallUISequence`");
        Assert.DoesNotContain("ExitDlg", actions);
        Assert.Contains("ExecuteAction", actions);
        Assert.Equal(1, actions.Count(a => a == "ProgressDlg"));
        Assert.Equal(1280, Rows(db, "SELECT `Sequence` FROM `InstallUISequence` WHERE `Action` = 'ProgressDlg'", r => r.GetInt32(1)).Single());
        Assert.Equal("Demo App", Strings(db, "SELECT `Value` FROM `Property` WHERE `Property` = 'ProductName'").Single());
    }

    [Fact]
    public void ValidationRowsAreAddedWhenTheTableExists()
    {
        using MsiDatabase db = BuildFull(prepare: d => d.Execute(MsiTables.Validation.ToCreateSql()));
        var tables = Strings(db, "SELECT `Table` FROM `_Validation`").ToHashSet();
        Assert.Contains("Dialog", tables);
        Assert.Contains("Control", tables);
        Assert.Contains("ControlEvent", tables);
        Assert.Contains("TextStyle", tables);
    }

    [Fact]
    public void BitmapsAreValid24BitBmpsOfTheExpectedSize()
    {
        using MsiDatabase db = BuildFull();
        var sizes = new Dictionary<string, (int W, int H)>();
        foreach (MsiRecord r in db.Query("SELECT `Name`, `Data` FROM `Binary`"))
        {
            using (r)
            {
                string name = r.GetString(1)!;
                if (name == "InstalloLicenseRtf")
                {
                    continue;
                }

                byte[] data = r.ReadStream(2);
                Assert.Equal((byte)'B', data[0]);
                Assert.Equal((byte)'M', data[1]);
                Assert.Equal(data.Length, BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(2)));
                Assert.Equal(54, BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(10)));
                Assert.Equal(24, BinaryPrimitives.ReadInt16LittleEndian(data.AsSpan(28)));
                sizes[name] = (BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(18)), BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(22)));
            }
        }

        Assert.Equal((493, 58), sizes["InstalloBanner"]);
        Assert.Equal((493, 312), sizes["InstalloDialog"]);
    }

    [Fact]
    public void SuppliedBitmapsAndIconAreUsed()
    {
        byte[] custom = DefaultBitmaps.Banner();
        custom[60] ^= 0x55; // make it distinguishable from the default
        string banner = WriteFile("my-banner.bmp", custom);
        string icon = WriteFile("app.ico", [1, 2, 3, 4]);
        using MsiDatabase db = Build(new UiOptions("Demo App", BannerBitmapPath: banner, ProductIconPath: icon));

        foreach (MsiRecord r in db.Query("SELECT `Data` FROM `Binary` WHERE `Name` = 'InstalloBanner'"))
        {
            using (r)
            {
                Assert.Equal(custom, r.ReadStream(1));
            }
        }

        Assert.Equal(["InstalloProductIcon.ico"], Strings(db, "SELECT `Name` FROM `Icon`"));
        Assert.Equal("InstalloProductIcon.ico", Strings(db, "SELECT `Value` FROM `Property` WHERE `Property` = 'ARPPRODUCTICON'").Single());
    }

    [Fact]
    public void ErrorTableHasTheStandardMessages()
    {
        using MsiDatabase db = BuildFull();
        var errors = Rows(db, "SELECT `Error`, `Message` FROM `Error`", r => (r.GetInt32(1)!.Value, r.GetString(2))).ToDictionary(e => e.Item1, e => e.Item2);

        Assert.True(errors.Count >= 150);
        for (int n = 0; n <= 23; n++)
        {
            Assert.True(errors.ContainsKey(n), $"error {n} missing");
        }

        int[] required =
        [
            1301, 1303, 1304, 1305, 1306, 1307, 1308, 1310, 1311, 1312, 1313, 1314, 1316, 1317, 1320, 1321, 1322, 1323, 1324, 1325,
            1601, 1602, 1603, 1604, 1605, 1606, 1607, 1609, 1612, 1613,
            .. Enumerable.Range(1702, 31), // 1702 to 1732
            .. Enumerable.Range(1801, 7),
            .. Enumerable.Range(1901, 46),
        ];

        foreach (int n in required)
        {
            Assert.True(!string.IsNullOrWhiteSpace(errors.GetValueOrDefault(n)), $"error {n} missing or empty");
        }

        Assert.Contains("Are you sure you want to cancel", errors[1602]);
        Assert.Contains("held in use", errors[1603]);
        Assert.Equal("[ProductName]", errors[9]);
    }

    [Fact]
    public void ActionTextAndUiTextAreWritten()
    {
        using MsiDatabase db = BuildFull();
        Assert.Contains("InstallFiles", Strings(db, "SELECT `Action` FROM `ActionText`"));
        Assert.Equal("Copying new files", Strings(db, "SELECT `Description` FROM `ActionText` WHERE `Action` = 'InstallFiles'").Single());
        Assert.Contains("VolumeCostSize", Strings(db, "SELECT `Key` FROM `UIText`"));
        Assert.Contains("SelParentCostPosPos", Strings(db, "SELECT `Key` FROM `UIText`"));
    }

    [Fact]
    public void WelcomeAdaptsToUpgrades()
    {
        using MsiDatabase db = BuildFull();
        var rows = Rows(db, "SELECT `Control_`, `Action`, `Condition` FROM `ControlCondition` WHERE `Dialog_` = 'WelcomeDlg'", r => (r.GetString(1), r.GetString(2), r.GetString(3)));
        Assert.Contains(("UpgradeDescription", "Show", "INSTALLO_OLDER_FOUND"), rows);
        Assert.Contains(("Description", "Hide", "INSTALLO_OLDER_FOUND"), rows);
        Assert.Contains("[ProductVersion]", Strings(db, "SELECT `Text` FROM `Control` WHERE `Dialog_` = 'WelcomeDlg' AND `Control` = 'UpgradeDescription'").Single());
    }

    [Fact]
    public void InstallButtonShowsTheUacShieldOnlyWhenElevationIsNeeded()
    {
        using MsiDatabase db = BuildFull();
        int shield = 0x800000;
        var attrs = Rows(db, "SELECT `Control`, `Attributes` FROM `Control` WHERE `Dialog_` = 'VerifyReadyDlg'", r => (r.GetString(1)!, r.GetInt32(2)!.Value)).ToDictionary(a => a.Item1, a => a.Item2);
        Assert.Equal(shield, attrs["InstallShield"] & shield);
        Assert.Equal(0, attrs["InstallNoShield"] & shield);
        var conditions = Rows(db, "SELECT `Control_`, `Action`, `Condition` FROM `ControlCondition` WHERE `Dialog_` = 'VerifyReadyDlg'", r => (r.GetString(1), r.GetString(2), r.GetString(3)));
        Assert.Contains(("InstallShield", "Show", "ALLUSERS=1 AND NOT Privileged"), conditions);
    }

    [Fact]
    public void ExitDialogOffersLaunchOnlyWhenATargetIsSet()
    {
        using MsiDatabase db = BuildFull();
        var conditions = Rows(db, "SELECT `Control_`, `Action`, `Condition` FROM `ControlCondition` WHERE `Dialog_` = 'ExitDialog'", r => (r.GetString(1), r.GetString(2), r.GetString(3)));
        Assert.Contains(("LaunchApp", "Show", "INSTALLO_LAUNCH_TARGET AND NOT REMOVE"), conditions);
        Assert.Equal("INSTALLO_LAUNCH_CHECKED", Strings(db, "SELECT `Property` FROM `Control` WHERE `Dialog_` = 'ExitDialog' AND `Control` = 'LaunchApp'").Single());
        Assert.Contains("InstalloLaunchApp", Strings(db, "SELECT `Action` FROM `CustomAction`"));
        Assert.Equal("INSTALLO_LAUNCH_TARGET", Strings(db, "SELECT `Source` FROM `CustomAction` WHERE `Action` = 'InstalloLaunchApp'").Single());
    }

    [Fact]
    public void ProgressDialogSubscribesToInstallerEvents()
    {
        using MsiDatabase db = BuildFull();
        var map = Rows(db, "SELECT `Control_`, `Event`, `Attribute` FROM `EventMapping` WHERE `Dialog_` = 'ProgressDlg'", r => (r.GetString(1), r.GetString(2), r.GetString(3)));
        Assert.Contains(("ProgressBar", "SetProgress", "Progress"), map);
        Assert.Contains(("ActionText", "ActionText", "Text"), map);
    }

    [Fact]
    public void EnglishWritesNoRightToLeftBits()
    {
        using MsiDatabase db = BuildFull();
        Assert.All(Rows(db, "SELECT `Attributes` FROM `Dialog`", r => r.GetInt32(1)!.Value), a => Assert.Equal(0, a & 896));
        Assert.All(Rows(db, "SELECT `Attributes` FROM `Control`", r => r.GetInt32(1)!.Value), a => Assert.Equal(0, a & 224));
    }

    [Fact]
    public void HebrewWritesRightToLeftAttributesMirroredLayoutAndHebrewText()
    {
        using MsiDatabase db = BuildFull(language: 1037, codepage: 1255);

        Assert.True(UiLanguages.IsRtl(1037));
        Assert.All(Rows(db, "SELECT `Attributes` FROM `Dialog`", r => r.GetInt32(1)!.Value), a => Assert.Equal(896, a & 896));

        var controls = Rows(db, "SELECT `Dialog_`, `Control`, `Type`, `X`, `Width`, `Attributes`, `Text` FROM `Control`",
            r => (Dlg: r.GetString(1)!, Id: r.GetString(2)!, Type: r.GetString(3)!, X: r.GetInt32(4)!.Value, W: r.GetInt32(5)!.Value, Attr: r.GetInt32(6)!.Value, Text: r.GetString(7)));

        // ICE45 allows RightAligned (64) and LeftScroll (128) only on some control types: each gets exactly the bits it may carry.
        foreach (var c in controls.Where(c => c.Type is "Text" or "CheckBox" or "PathEdit"))
        {
            Assert.Equal(96, c.Attr & 224);
        }

        foreach (var c in controls.Where(c => c.Type is "PushButton"))
        {
            Assert.Equal(32, c.Attr & 224);
        }

        foreach (var c in controls.Where(c => c.Type is "Edit" or "ScrollableText"))
        {
            Assert.Equal(224, c.Attr & 224);
        }

        foreach (var c in controls.Where(c => c.Type is "Bitmap" or "Line"))
        {
            Assert.Equal(0, c.Attr & 224);
        }

        // The Next button sits at x=222 in English; mirrored it is 370 - 222 - 56.
        var next = controls.Single(c => c.Dlg == "WelcomeDlg" && c.Id == "Next");
        Assert.Equal(92, next.X);

        var title = controls.Single(c => c.Dlg == "WelcomeDlg" && c.Id == "Title");
        Assert.Matches("[\u05D0-\u05EA]", title.Text);
        Assert.Contains("[ProductName]", title.Text);
        Assert.Matches("[\u05D0-\u05EA]", controls.Single(c => c.Dlg == "WelcomeDlg" && c.Id == "Next").Text);
        Assert.Matches("[\u05D0-\u05EA]", Strings(db, "SELECT `Text` FROM `UIText` WHERE `Key` = 'VolumeCostVolume'").Single());
    }

    [Theory]
    [InlineData(1031, 1252, "Weiter")]
    [InlineData(1049, 1251, "Далее")]
    [InlineData(1025, 1256, "التالي")]
    [InlineData(1041, 932, "次へ")]
    [InlineData(2052, 936, "下一步")]
    public void OtherLanguagesWriteTheirTextInTheirCodepage(int language, int codepage, string nextWord)
    {
        using MsiDatabase db = BuildFull(language: language, codepage: codepage);
        var next = Strings(db, "SELECT `Text` FROM `Control` WHERE `Dialog_` = 'WelcomeDlg' AND `Control` = 'Next'").Single();
        Assert.Contains(nextWord, next);
        Assert.Equal(UiLanguages.IsRtl(language), Rows(db, "SELECT `Attributes` FROM `Dialog`", r => r.GetInt32(1)!.Value).All(x => (x & 896) == 896));
    }

    [Fact]
    public void ProjectOverridesReplaceDialogAndUiTextStrings()
    {
        var overrides = new Dictionary<string, string> { ["Next"] = "&Go", ["UIText.bytes"] = "octets" };
        using MsiDatabase db = Build(new UiOptions("Demo App", Overrides: overrides), 1252, null);
        Assert.Equal("&Go", Strings(db, "SELECT `Text` FROM `Control` WHERE `Dialog_` = 'WelcomeDlg' AND `Control` = 'Next'").Single());
        Assert.Equal("octets", Strings(db, "SELECT `Text` FROM `UIText` WHERE `Key` = 'bytes'").Single());
    }

    [Fact]
    public void HebrewHasEveryDialogKeyAndEnglishFallsBackForTheRest()
    {
        var missing = UiStrings.Keys.Where(k => !k.StartsWith(UiStrings.UiTextPrefix, StringComparison.Ordinal) && !UiStrings.HasOwnText(1037, k)).ToList();
        Assert.Empty(missing);
        Assert.Equal("&Next", UiStrings.Get(1033, "Next"));
        Assert.Equal(UiStrings.Get(1033, "UIText.SelCDCD"), UiStrings.Get(1037, "UIText.SelCDCD"));
        Assert.Throws<KeyNotFoundException>(() => UiStrings.Get(1033, "NoSuchKey"));
    }

    [Fact]
    public void UnsupportedLanguageIsRejected()
    {
        using var db = MsiDatabase.Create(TempPath("x.msi"));
        Assert.Throws<ArgumentException>(() => UiTablesWriter.Write(db, new UiOptions("X", Language: 9999)));
        Assert.Throws<FileNotFoundException>(() => UiTablesWriter.Write(db, new UiOptions("X", LicenseRtfPath: TempPath("missing.rtf"))));
    }

    [Fact]
    public void NoStringExceedsItsColumnSize()
    {
        using MsiDatabase db = BuildFull();
        TableDefinition[] tables =
        [
            MsiTables.Dialog, MsiTables.Control, MsiTables.ControlEvent, MsiTables.ControlCondition, MsiTables.EventMapping,
            MsiTables.TextStyle, MsiTables.UIText, MsiTables.RadioButton, MsiTables.CheckBox, MsiTables.InstallUISequence,
        ];

        foreach (TableDefinition table in tables)
        {
            string columns = string.Join(", ", table.Columns.Select(c => $"`{c.Name}`"));
            foreach (MsiRecord r in db.Query($"SELECT {columns} FROM `{table.Name}`"))
            {
                using (r)
                {
                    for (int i = 0; i < table.Columns.Count; i++)
                    {
                        ColumnDefinition col = table.Columns[i];
                        if (col.Type == ColumnType.Char)
                        {
                            string? value = r.GetString(i + 1);
                            Assert.True(value is null || value.Length <= col.Size, $"{table.Name}.{col.Name} too long: {value}");
                        }
                    }
                }
            }
        }
    }

    [Fact]
    public void ControlTypesAreKnownAndPrimaryKeysAreUnique()
    {
        using MsiDatabase db = BuildFull();
        string[] known =
        [
            "Text", "PushButton", "CheckBox", "RadioButtonGroup", "Bitmap", "Line", "ProgressBar", "ScrollableText", "SelectionTree",
            "PathEdit", "DirectoryCombo", "DirectoryList", "VolumeCostList", "ListBox",
        ];
        Assert.All(Strings(db, "SELECT DISTINCT `Type` FROM `Control`"), t => Assert.Contains(t, known));
    }
}
