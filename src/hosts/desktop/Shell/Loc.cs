using System.Globalization;

namespace Installo.Studio.Shell;

/// <summary>UI strings of the shell, English and Hebrew. The language follows the Windows display language.</summary>
internal static class Loc
{
    private static readonly Dictionary<string, (string En, string He)> Table = new()
    {
        ["app"] = ("Installo Studio", "Installo Studio"),
        ["file"] = ("_File", "_קובץ"),
        ["new"] = ("_New...", "_חדש..."),
        ["open"] = ("_Open...", "_פתח..."),
        ["openRecent"] = ("Open _recent", "פתח _אחרונים"),
        ["noRecent"] = ("(none)", "(ריק)"),
        ["clearRecent"] = ("Clear the list", "נקה את הרשימה"),
        ["save"] = ("_Save", "_שמור"),
        ["saveAs"] = ("Save _as...", "שמור _בשם..."),
        ["close"] = ("_Close", "_סגור"),
        ["exit"] = ("E_xit", "י_ציאה"),
        ["edit"] = ("_Edit", "_עריכה"),
        ["undo"] = ("_Undo", "_בטל"),
        ["redo"] = ("_Redo", "_בצע שוב"),
        ["project"] = ("_Project", "_פרויקט"),
        ["build"] = ("_Build", "_בנה"),
        ["test"] = ("_Test in Sandbox...", "_בדוק ב-Sandbox..."),
        ["diff"] = ("_Diff MSI files...", "_השווה קובצי MSI..."),
        ["preview"] = ("_Preview installer page", "_תצוגה מקדימה של מסך התקנה"),
        ["restartServer"] = ("Restart the _server", "הפעל מחדש את ה_שרת"),
        ["ready"] = ("Ready", "מוכן"),
        ["yamlFilter"] = ("Installo projects (*.yaml)|*.yaml|All files (*.*)|*.*", "פרויקטים של Installo (*.yaml)|*.yaml|כל הקבצים (*.*)|*.*"),
        ["msiFilter"] = ("MSI packages (*.msi)|*.msi", "חבילות MSI (*.msi)|*.msi"),
        ["unsavedTitle"] = ("Unsaved changes", "שינויים שלא נשמרו"),
        ["unsavedText"] = ("Save the changes to {0}?", "לשמור את השינויים ב-{0}?"),
        ["reloadTitle"] = ("File changed on disk", "הקובץ השתנה בדיסק"),
        ["reloadText"] = ("{0} was changed by another program, and you have unsaved changes. Reload it and lose your changes?", "הקובץ {0} שונה על ידי תוכנה אחרת, ויש לך שינויים שלא נשמרו. לטעון מחדש ולאבד אותם?"),
        ["saveConflictText"] = ("{0} was changed by another program since it was loaded.\n\nYes: overwrite it with your version.\nNo: reload it and lose your changes.\nCancel: do nothing.", "הקובץ {0} שונה על ידי תוכנה אחרת מאז שנטען.\n\nכן: לדרוס אותו עם הגרסה שלך.\nלא: לטעון אותו מחדש ולאבד את השינויים.\nביטול: לא לעשות כלום."),
        ["deletedStatus"] = ("{0} was deleted from the disk. Save to create it again.", "הקובץ {0} נמחק מהדיסק. שמירה תיצור אותו מחדש."),
        ["reloadedStatus"] = ("Reloaded {0} from disk.", "הקובץ {0} נטען מחדש מהדיסק."),
        ["openFailed"] = ("Could not open {0}.", "לא ניתן לפתוח את {0}."),
        ["saveFailed"] = ("Could not save {0}.", "לא ניתן לשמור את {0}."),
        ["serverStarting"] = ("Starting the Installo server...", "מפעיל את שרת Installo..."),
        ["serverRunning"] = ("Installo server running", "שרת Installo פועל"),
        ["serverRestarting"] = ("The Installo server stopped. Restarting...", "שרת Installo נעצר. מפעיל מחדש..."),
        ["serverFailed"] = ("The Installo server is not available: {0}", "שרת Installo אינו זמין: {0}"),
        ["serverMissing"] = ("installo was not found. Diagnostics, build and test are off.", "installo לא נמצא. אבחון, בנייה ובדיקה כבויים."),
        ["building"] = ("Building...", "בונה..."),
        ["buildOk"] = ("Built {0}", "נבנה {0}"),
        ["buildFailed"] = ("Build failed ({0} errors)", "הבנייה נכשלה ({0} שגיאות)"),
        ["testing"] = ("Testing in Windows Sandbox...", "בודק ב-Windows Sandbox..."),
        ["testOk"] = ("Install, repair and uninstall passed in Sandbox.", "התקנה, תיקון והסרה עברו ב-Sandbox."),
        ["testFailed"] = ("The Sandbox test failed. {0}", "בדיקת ה-Sandbox נכשלה. {0}"),
        ["testConfirmTitle"] = ("Test in Windows Sandbox?", "לבדוק ב-Windows Sandbox?"),
        ["testConfirmText"] = ("Installo opens Windows Sandbox, a disposable Windows desktop, and runs install, repair and uninstall of the built MSI inside it. Nothing is installed on this computer. This can take several minutes.", "Installo פותח את Windows Sandbox, שולחן עבודה חד-פעמי, ומריץ בו התקנה, תיקון והסרה של ה-MSI שנבנה. דבר לא מותקן במחשב הזה. זה יכול לקחת כמה דקות."),
        ["diffPickOld"] = ("Select the previous (baseline) MSI", "בחר את ה-MSI הקודם (baseline)"),
        ["diffPickNew"] = ("Select the new MSI", "בחר את ה-MSI החדש"),
        ["diffDone"] = ("Upgrade report ready", "דוח השדרוג מוכן"),
        ["previewPage"] = ("Installer page to preview (welcome, license, folder, ready, maint, progress, ok, fail, cancel):", "מסך ההתקנה לתצוגה (welcome, license, folder, ready, maint, progress, ok, fail, cancel):"),
        ["operationFailed"] = ("{0} failed: {1}", "{0} נכשל: {1}"),
        ["filterAccepted"] = ("Supported files", "קבצים נתמכים"),
        ["filterAll"] = ("All files", "כל הקבצים"),
        ["cancel"] = ("Cancel", "ביטול"),
        ["ok"] = ("OK", "אישור"),
        ["startTitle"] = ("Installo Studio", "Installo Studio"),
        ["startSubtitle"] = ("Build MSI packages from a YAML file, no WiX needed.", "בנו חבילות MSI מקובץ YAML, בלי WiX."),
        ["cardNew"] = ("Start a new project", "התחל פרויקט חדש"),
        ["cardNewHint"] = ("Create an installo.yaml from a starter template.", "צור installo.yaml מתבנית התחלה."),
        ["cardOpen"] = ("Open installo.yaml", "פתח installo.yaml"),
        ["cardOpenHint"] = ("Edit an existing project.", "ערוך פרויקט קיים."),
        ["cardImport"] = ("Import", "ייבוא"),
        ["cardImportHint"] = ("From WiX, .vdproj or an existing MSI. Coming soon.", "מ-WiX, .vdproj או MSI קיים. בקרוב."),
        ["recent"] = ("Recent projects", "פרויקטים אחרונים"),
        ["recentMissing"] = ("The file was not found", "הקובץ לא נמצא"),
        ["recentOk"] = ("The file exists", "הקובץ קיים"),
        ["exists"] = ("{0} already exists. Overwrite it?", "הקובץ {0} כבר קיים. לדרוס אותו?"),
        ["webviewMissingTitle"] = ("WebView2 runtime missing", "רכיב WebView2 חסר"),
        ["webviewMissingText"] = ("Installo Studio needs the Microsoft Edge WebView2 Runtime, and it is not installed on this computer.", "Installo Studio דורש את Microsoft Edge WebView2 Runtime, והוא אינו מותקן במחשב הזה."),
        ["webviewDownload"] = ("Download the WebView2 Runtime", "הורדת WebView2 Runtime"),
        ["webviewRetry"] = ("After installing it, restart Installo Studio.", "אחרי ההתקנה, הפעילו מחדש את Installo Studio."),
        ["webviewFailed"] = ("The web view could not start: {0}", "רכיב התצוגה לא הצליח לעלות: {0}"),
        ["dropHint"] = ("Drop an installo.yaml here", "גררו לכאן קובץ installo.yaml"),
        ["revealMsi"] = ("Show in folder", "הצג בתיקייה"),
        ["revealText"] = ("Line {0}, column {1} (edit the YAML text in your editor)", "שורה {0}, עמודה {1} (ערכו את טקסט ה-YAML בעורך שלכם)"),
        ["autoSave"] = ("_Auto save", "שמירה _אוטומטית"),
        ["stateSaved"] = ("Saved", "נשמר"),
        ["stateSaving"] = ("Saving...", "שומר..."),
        ["stateUnsaved"] = ("Unsaved changes", "שינויים שלא נשמרו"),
        ["readOnlyFile"] = ("The file is read-only.", "הקובץ הוא לקריאה בלבד."),
    };

    /// <summary>The language code of the UI: <c>he</c> or <c>en</c>.</summary>
    public static string Locale { get; private set; } = Detect();

    private static string Detect() =>
        Environment.GetEnvironmentVariable("INSTALLO_STUDIO_LANG") is { } forced && forced is "he" or "en" ? forced : FromCulture(CultureInfo.CurrentUICulture);

    /// <summary>True when the UI is Hebrew (right to left).</summary>
    public static bool IsHebrew => Locale == "he";

    /// <summary>Picks the locale from a culture: Hebrew for <c>he</c> or <c>iw</c>, else English.</summary>
    public static string FromCulture(CultureInfo culture) =>
        culture.TwoLetterISOLanguageName is "he" or "iw" ? "he" : "en";

    /// <summary>Overrides the locale (used by tests).</summary>
    public static void Use(string locale) => Locale = locale == "he" ? "he" : "en";

    /// <summary>The text for a key. Unknown keys return the key itself.</summary>
    public static string T(string key) =>
        Table.TryGetValue(key, out (string En, string He) v) ? (IsHebrew ? v.He : v.En) : key;

    /// <summary>The text for a key with <see cref="string.Format(string, object[])"/> arguments.</summary>
    public static string T(string key, params object[] args) =>
        string.Format(CultureInfo.CurrentCulture, T(key), args);

    /// <summary>All keys, for tests.</summary>
    public static IEnumerable<string> Keys => Table.Keys;

    /// <summary>True when every key has an English and a Hebrew text.</summary>
    public static bool IsComplete => Table.Values.All(v => v.En.Length > 0 && v.He.Length > 0);
}
