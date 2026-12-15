using Installo.Core.Msi;
using Installo.Core.Msi.Schema;

namespace Installo.Core.Build.Ui;

/// <summary>
/// Writes the native MSI wizard (the fallback UI that runs for <c>/qr</c> and when no embedded UI loads) into an
/// open database: text styles, UI text, error and action texts, bitmaps, dialogs and their InstallUISequence rows.
/// </summary>
public static class UiTablesWriter
{
    private const string BannerName = DialogCatalog.BannerBinary;
    private const string IconName = "InstalloProductIcon.ico";

    /// <summary>
    /// Creates any missing UI table (with <c>_Validation</c> rows when that table exists) and inserts the wizard.
    /// Call it after the builder has created its own tables and before committing. The database codepage must be
    /// able to hold the dialog language (1252 for English, 1255 for Hebrew).
    /// </summary>
    /// <exception cref="ArgumentException">The language has no string table.</exception>
    /// <exception cref="FileNotFoundException">A bitmap, license or icon file does not exist.</exception>
    public static void Write(MsiDatabase db, UiOptions options)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(options);
        if (!UiStrings.Has(options.Language))
        {
            throw new ArgumentException(
                $"Language {options.Language} has no UI strings. Supported: {string.Join(", ", UiLanguages.Supported)}.", nameof(options));
        }

        foreach (string? path in new[] { options.BannerBitmapPath, options.DialogBitmapPath, options.LicenseRtfPath, options.ProductIconPath })
        {
            if (path is not null && !File.Exists(path))
            {
                throw new FileNotFoundException("UI resource file not found.", path);
            }
        }

        bool rtl = UiLanguages.IsRtl(options.Language);
        var catalog = new DialogCatalog(options, options.ShowFeatureDialog);
        var dialogs = catalog.Build();

        bool validation = db.TableExists(MsiTables.Validation.Name);
        foreach (TableDefinition table in RequiredTables(options, dialogs.Any(d => d.ComboItems.Count > 0)))
        {
            EnsureTable(db, table, validation);
        }

        WriteProperties(db, options);
        WriteTextStyles(db, options);
        WriteUiText(db, options.Language, options.Overrides);
        WriteErrors(db);
        WriteActionText(db);
        WriteBinaries(db, options, rtl);
        WriteLaunchAction(db, options);
        foreach (DialogSpec dialog in dialogs)
        {
            WriteDialog(db, dialog, rtl);
        }

        WriteSequence(db);
    }

    private static IEnumerable<TableDefinition> RequiredTables(UiOptions options, bool comboBoxes)
    {
        yield return MsiTables.Property;
        yield return MsiTables.Binary;
        if (options.ProductIconPath is not null)
        {
            yield return MsiTables.Icon;
        }

        yield return MsiTables.CustomAction;
        yield return MsiTables.InstallUISequence;
        yield return MsiTables.Error;
        yield return MsiTables.ActionText;
        yield return MsiTables.UIText;
        yield return MsiTables.TextStyle;
        yield return MsiTables.Dialog;
        yield return MsiTables.Control;
        yield return MsiTables.ControlEvent;
        yield return MsiTables.ControlCondition;
        yield return MsiTables.EventMapping;
        yield return MsiTables.ListBox; // ICE20: FilesInUse needs the table even when empty.
        yield return MsiTables.AdminUISequence;
        yield return MsiTables.RadioButton;
        yield return MsiTables.CheckBox;
        if (comboBoxes)
        {
            yield return MsiTables.ComboBox;
        }
    }

    private static void EnsureTable(MsiDatabase db, TableDefinition table, bool validation)
    {
        if (db.TableExists(table.Name))
        {
            return;
        }

        db.Execute(table.ToCreateSql());
        if (!validation)
        {
            return;
        }

        foreach (ValidationRow row in table.ValidationRows())
        {
            Insert(db, MsiTables.Validation, row.Table, row.Column, row.Nullable, ToInt(row.MinValue), ToInt(row.MaxValue),
                row.KeyTable, row.KeyColumn, row.Category, row.Set, row.Description);
        }
    }

    private static object? ToInt(long? value) => value is null ? null : (int)value.Value;

    // ---- plain tables ----

    private static void WriteProperties(MsiDatabase db, UiOptions options)
    {
        SetProperty(db, "ProductName", options.ProductName, overwrite: false);
        SetProperty(db, "DefaultUIFont", "DefaultFont", overwrite: true);
        SetProperty(db, "ErrorDialog", "ErrorDlg", overwrite: true);
        SetProperty(db, "RestartManagerOption", "CloseRestart", overwrite: false);
        SetProperty(db, "INSTALLO_LAUNCH_CHECKED", "1", overwrite: false);
        if (options.ProductIconPath is not null)
        {
            SetProperty(db, "ARPPRODUCTICON", IconName, overwrite: false);
        }
    }

    private static void SetProperty(MsiDatabase db, string name, string value, bool overwrite)
    {
        if (Exists(db, "SELECT `Property` FROM `Property` WHERE `Property` = ?", name))
        {
            if (!overwrite)
            {
                return;
            }

            db.Execute("DELETE FROM `Property` WHERE `Property` = ?", name);
        }

        Insert(db, MsiTables.Property, name, value);
    }

    private static void WriteTextStyles(MsiDatabase db, UiOptions options)
    {
        const int bold = 1;
        const int gray = 0x555555;
        (string Name, int Size, int Color, int Bits)[] styles =
        [
            ("DefaultFont", 9, 0, 0),
            ("BoldFont", 9, 0, bold),
            ("HeadingFont", 12, 0, bold),
            ("TitleFont", 14, 0, bold),
            ("DescFont", 9, gray, 0),
            ("ErrorFont", 9, 0x0000FF, bold), // 0xBBGGRR: red
        ];

        foreach (var (name, size, color, bits) in styles)
        {
            Insert(db, MsiTables.TextStyle, name, options.FontFace, size, color, bits);
        }
    }

    private static void WriteUiText(MsiDatabase db, int language, IReadOnlyDictionary<string, string>? overrides)
    {
        foreach (string key in UiStrings.Keys.Where(k => k.StartsWith(UiStrings.UiTextPrefix, StringComparison.Ordinal)))
        {
            string text = overrides is not null && overrides.TryGetValue(key, out var own) ? own : UiStrings.Get(language, key);
            Insert(db, MsiTables.UIText, key[UiStrings.UiTextPrefix.Length..], text.Length == 0 ? null : text);
        }
    }

    private static void WriteErrors(MsiDatabase db)
    {
        foreach (var (number, text) in ErrorMessages.English)
        {
            Insert(db, MsiTables.Error, number, text);
        }
    }

    private static void WriteActionText(MsiDatabase db)
    {
        foreach (var (action, description, template) in ActionTexts.English)
        {
            Insert(db, MsiTables.ActionText, action, description, template);
        }
    }

    private static void WriteBinaries(MsiDatabase db, UiOptions options, bool rtl)
    {
        string folder = Path.Combine(Path.GetTempPath(), "installo-ui-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            AddBinary(db, BannerName, options.BannerBitmapPath ?? WriteTemp(folder, "banner.bmp", DefaultBitmaps.Banner(rtl)));
            AddBinary(db, DialogCatalog.ImageBinary, options.DialogBitmapPath ?? WriteTemp(folder, "dialog.bmp", DefaultBitmaps.Welcome(rtl)));
            if (options.LicenseRtfPath is not null)
            {
                AddBinary(db, DialogCatalog.LicenseBinary, options.LicenseRtfPath);
            }

            if (options.ProductIconPath is not null)
            {
                db.Execute("DELETE FROM `Icon` WHERE `Name` = ?", IconName);
                Insert(db, MsiTables.Icon, IconName, new FileInfo(options.ProductIconPath));
            }
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private static string WriteTemp(string folder, string name, byte[] data)
    {
        string path = Path.Combine(folder, name);
        File.WriteAllBytes(path, data);
        return path;
    }

    private static void AddBinary(MsiDatabase db, string name, string path)
    {
        db.Execute("DELETE FROM `Binary` WHERE `Name` = ?", name);
        Insert(db, MsiTables.Binary, name, new FileInfo(path));
    }

    /// <summary>Custom action that starts the launch target and does not wait for it (type 50 + continue + async, or type 34 when the target is a formatted command line).</summary>
    private static void WriteLaunchAction(MsiDatabase db, UiOptions options)
    {
        db.Execute("DELETE FROM `CustomAction` WHERE `Action` = ?", DialogCatalog.LaunchAction);
        if (options.LaunchTarget is null)
        {
            Insert(db, MsiTables.CustomAction, DialogCatalog.LaunchAction, 242, "INSTALLO_LAUNCH_TARGET", null, null);
            return;
        }

        // Type 34 + continue + async: the target is formatted when it runs, so [#FileKey] is the path the user chose.
        Insert(db, MsiTables.CustomAction, DialogCatalog.LaunchAction, 226, options.InstallDirProperty, options.LaunchTarget, null);
    }

    private static void WriteSequence(MsiDatabase db)
    {
        // Rows of the generic standard-action list that point at dialogs this wizard does not have.
        foreach (string legacy in new[] { "ExitDlg", "FatalErrorDlg", "UserExitDlg" })
        {
            db.Execute("DELETE FROM `InstallUISequence` WHERE `Action` = ?", legacy);
        }

        (string Action, string? Condition, int Sequence)[] rows =
        [
            ("FatalError", null, -3),
            ("UserExit", null, -2),
            ("ExitDialog", null, -1),
            ("PrepareDlg", "Installed AND (RESUME OR Preselected) AND NOT PATCH", 140),
            ("WelcomeDlg", "NOT Installed", 1230),
            ("ResumeDlg", "Installed AND (RESUME OR Preselected)", 1240),
            ("MaintenanceWelcomeDlg", "Installed AND NOT RESUME AND NOT Preselected", 1250),
            ("ProgressDlg", null, 1280),
        ];

        foreach (var (action, condition, sequence) in rows)
        {
            db.Execute("DELETE FROM `InstallUISequence` WHERE `Action` = ?", action);
            Insert(db, MsiTables.InstallUISequence, action, condition, sequence);
        }

        // ICE20: the admin UI sequence must show the same exit dialogs.
        foreach (var (action, condition, sequence) in rows.Where(r => r.Sequence < 0))
        {
            db.Execute("DELETE FROM `AdminUISequence` WHERE `Action` = ?", action);
            Insert(db, MsiTables.AdminUISequence, action, condition, sequence);
        }
    }

    // ---- dialogs ----

    private static void WriteDialog(MsiDatabase db, DialogSpec d, bool rtl)
    {
        var tabs = d.Controls.Where(c => c.Tab).Select(c => c.Id).ToList();
        int dialogAttributes = rtl ? d.Attributes | UiAttributes.DlgBiDi : d.Attributes;
        Insert(db, MsiTables.Dialog, d.Name, 50, 50, d.DialogWidth, d.DialogHeight, dialogAttributes, d.Title,
            d.FirstControl, d.DefaultControl, d.CancelControl);

        foreach (ControlSpec c in d.Controls)
        {
            int x = c.X;
            int attributes = c.Attributes;
            if (rtl)
            {
                x = d.DialogWidth - c.X - c.Width;
                attributes |= UiAttributes.ControlBiDiFor(c.Type);
            }

            string? next = null;
            if (c.Tab)
            {
                int index = tabs.IndexOf(c.Id);
                next = tabs[(index + 1) % tabs.Count];
            }

            Insert(db, MsiTables.Control, d.Name, c.Id, c.Type, x, c.Y, c.Width, c.Height, attributes, c.Property, c.Text, next, null);
        }

        foreach (EventSpec e in d.Events)
        {
            Insert(db, MsiTables.ControlEvent, d.Name, e.Control, e.Event, e.Argument, e.Condition, e.Ordering);
        }

        foreach (ConditionSpec c in d.Conditions)
        {
            Insert(db, MsiTables.ControlCondition, d.Name, c.Control, c.Action, c.Condition);
        }

        foreach (MappingSpec m in d.Mappings)
        {
            Insert(db, MsiTables.EventMapping, d.Name, m.Control, m.Event, m.Attribute);
        }

        foreach (RadioSpec r in d.Radios)
        {
            int x = rtl ? r.GroupWidth - r.X - r.Width : r.X;
            Insert(db, MsiTables.RadioButton, r.Property, r.Order, r.Value, x, r.Y, r.Width, r.Height, r.Text, null);
        }

        foreach (var (property, order, value, text) in d.ComboItems)
        {
            Insert(db, MsiTables.ComboBox, property, order, value, text);
        }

        foreach (var (property, value) in d.CheckBoxes)
        {
            if (!Exists(db, "SELECT `Property` FROM `CheckBox` WHERE `Property` = ?", property))
            {
                Insert(db, MsiTables.CheckBox, property, value);
            }
        }
    }

    // ---- helpers ----

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> InsertSql = new();

    private static void Insert(MsiDatabase db, TableDefinition table, params object?[] values)
    {
        string sql = InsertSql.GetOrAdd(table.Name, _ =>
        {
            string columns = string.Join(", ", table.Columns.Select(c => $"`{c.Name}`"));
            string markers = string.Join(", ", table.Columns.Select(_ => "?"));
            return $"INSERT INTO `{table.Name}` ({columns}) VALUES ({markers})";
        });

        db.Execute(sql, values);
    }

    private static bool Exists(MsiDatabase db, string sql, params object?[] args)
    {
        foreach (MsiRecord record in db.Query(sql, args))
        {
            record.Dispose();
            return true;
        }

        return false;
    }
}
