// Installo bootstrapper: English and Hebrew strings. Order must match enum class Str in Common.h.
#include "Common.h"

namespace bs
{
namespace
{

struct Entry
{
    const wchar_t* en;
    const wchar_t* he;
};

const Entry kTable[] = {
    {L"&Back", L"&חזור"},
    {L"&Next", L"&הבא"},
    {L"&Install", L"&התקן"},
    {L"&Cancel", L"&ביטול"},
    {L"&Close", L"&סגור"},
    {L"&Restart now", L"&הפעל מחדש עכשיו"},
    {L"&Retry", L"&נסה שוב"},

    {L"Welcome to %PRODUCT% Setup", L"ברוכים הבאים להתקנת %PRODUCT%"},
    {L"This wizard installs %PRODUCT% %VERSION% on your computer. It first checks the required components.",
     L"אשף זה יתקין את %PRODUCT% %VERSION% במחשב שלך. תחילה ייבדקו הרכיבים הנדרשים."},
    {L"Click Next to continue.", L"לחץ על הבא כדי להמשיך."},

    {L"Required components", L"רכיבים נדרשים"},
    {L"%PRODUCT% needs the components below. Missing ones are installed first.", L"%PRODUCT% זקוק לרכיבים שלהלן. רכיבים חסרים יותקנו תחילה."},
    {L"Installed", L"מותקן"},
    {L"Will be installed", L"יותקן"},
    {L"Optional", L"אופציונלי"},
    {L"Skipped", L"דולג"},
    {L"Administrator permission is required. Windows will ask you to confirm.", L"נדרשת הרשאת מנהל. Windows תבקש ממך אישור."},
    {L"All required components are already installed.", L"כל הרכיבים הנדרשים כבר מותקנים."},
    {L"Administrator permission was not granted, so nothing was installed.", L"הרשאת המנהל לא אושרה, ולכן דבר לא הותקן."},

    {L"Installing %PRODUCT%", L"מתקין את %PRODUCT%"},
    {L"Please wait. This can take a few minutes.", L"אנא המתן. פעולה זו עשויה להימשך מספר דקות."},
    {L"Preparing...", L"מתכונן..."},
    {L"Downloading %1", L"מוריד את %1"},
    {L"Installing %1", L"מתקין את %1"},
    {L"Installing %PRODUCT%", L"מתקין את %PRODUCT%"},
    {L"Verifying %1", L"מאמת את %1"},
    {L"Step %1 of %2", L"שלב %1 מתוך %2"},
    {L"The %PRODUCT% installer is running in its own window.", L"מתקין %PRODUCT% פועל בחלון נפרד."},

    {L"%PRODUCT% was installed", L"%PRODUCT% הותקן"},
    {L"Click Close to finish Setup.", L"לחץ על סגור כדי לסיים את ההתקנה."},
    {L"Restart your computer to finish the changes.", L"הפעל מחדש את המחשב כדי להשלים את השינויים."},
    {L"Setup did not finish", L"ההתקנה לא הושלמה"},
    {L"Something went wrong. The log file has the details.", L"אירעה שגיאה. קובץ היומן מכיל את הפרטים."},
    {L"Error code %CODE%", L"קוד שגיאה %CODE%"},
    {L"Setup was cancelled", L"ההתקנה בוטלה"},
    {L"Nothing more was installed.", L"לא הותקן דבר נוסף."},

    {L"Are you sure you want to cancel Setup?", L"האם אתה בטוח שברצונך לבטל את ההתקנה?"},
    {L"Cancel Setup", L"ביטול ההתקנה"},
    {L"Setup", L"התקנה"},
    {L"/s", L"/s"},
    {L"This file does not contain an installer payload.", L"קובץ זה אינו מכיל חבילת התקנה."},

    {L"Waiting for administrator permission...", L"ממתין לאישור מנהל המערכת..."},
    {L"Log file:", L"קובץ יומן:"},
    {L"Usage: setup.exe [/quiet | /passive] [/norestart] [/log <file>] [/layout <dir>] [/uninstall | /repair] [PROPERTY=value ...]",
     L"שימוש: \u202Asetup.exe [/quiet | /passive] [/norestart] [/log <file>] [/layout <dir>] [/uninstall | /repair] [PROPERTY=value ...]\u202C"},
    {L"Unknown argument: %1", L"ארגומנט לא מוכר: %1"},
    {L"Unknown or incomplete option: %1", L"אפשרות לא מוכרת או לא שלמה: %1"},
    {L"Removing %1", L"מסיר את %1"},
    {L"Repairing %1", L"מתקן את %1"},
    {L"Rolling back %1", L"מבטל את התקנת %1"},
    {L"Finishing...", L"מסיים..."},
    {L"Removing %PRODUCT%", L"מסיר את %PRODUCT%"},
    {L"%PRODUCT% was removed", L"%PRODUCT% הוסר"},
    {L"Repairing %PRODUCT%", L"מתקן את %PRODUCT%"},

    {L"Cannot create a protected work folder in %TEMP%.", L"לא ניתן ליצור תיקיית עבודה מוגנת בתיקיית הקבצים הזמניים של Windows."},
    {L"The MSI is missing from the setup file.", L"חבילת ה-MSI חסרה בקובץ ההתקנה."},
    {L"Cancelled.", L"בוטל."},
    {L"The payload '%1' is missing from the setup file.", L"החבילה '%1' חסרה בקובץ ההתקנה."},
    {L"The driver payload '%1' is invalid or missing from the setup file.", L"חבילת מנהל ההתקן '%1' אינה תקינה או חסרה בקובץ ההתקנה."},
    {L"The driver .inf entry is invalid.", L"קובץ ה-inf של מנהל ההתקן אינו תקין."},
    {L"The SHA-256 of '%1' does not match the expected value.", L"ערך ה-SHA-256 של '%1' אינו תואם לערך הצפוי."},
    {L"%1: %2", L"%1: %2"},
    {L"The Authenticode signature is not valid (%1).", L"חתימת Authenticode אינה תקפה (%1)."},
    {L"The file is signed by '%1', which is not an accepted publisher.", L"הקובץ חתום על ידי '%1', שאינו מפרסם מורשה."},
    {L"%1 failed with exit code %2.", L"ההתקנה של %1 נכשלה עם קוד יציאה %2."},
    {L"%1 reported success (exit code %2) but was not found:\n%3", L"%1 דיווח על הצלחה (קוד יציאה %2) אך לא נמצא במחשב:\n%3"},
    {L"The installer returned exit code %1.", L"תוכנית ההתקנה החזירה קוד יציאה %1."},

    {L"Only https download links are allowed: %1", L"מותרים רק קישורי הורדה מסוג https: %1"},
    {L"WinHTTP is not available (error %1).", L"WinHTTP אינו זמין (שגיאה %1)."},
    {L"Cannot connect to %1 (error %2).", L"לא ניתן להתחבר אל %1 (שגיאה %2)."},
    {L"Cannot create the request (error %1).", L"לא ניתן ליצור את בקשת ההורדה (שגיאה %1)."},
    {L"The download request failed (error %1).", L"בקשת ההורדה נכשלה (שגיאה %1)."},
    {L"The server answered HTTP %1.", L"השרת השיב HTTP %1."},
    {L"Cannot create '%1' (error %2).", L"לא ניתן ליצור את '%1' (שגיאה %2)."},
    {L"The download was interrupted (error %1).", L"ההורדה נקטעה (שגיאה %1)."},
    {L"Cannot write the download (error %1).", L"לא ניתן לכתוב את הקובץ שהורד (שגיאה %1)."},
    {L"The payload '%1' does not match its SHA-256 (the setup file is damaged or was modified).", L"החבילה '%1' אינה תואמת לערך ה-SHA-256 שלה (קובץ ההתקנה פגום או שונה)."},
    {L"Cannot extract '%1' (error %2).", L"לא ניתן לחלץ את '%1' (שגיאה %2)."},
    {L"The file is not the expected product (it says '%1').", L"הקובץ אינו המוצר הצפוי (כתוב בו '%1')."},
    {L"The signature does not lead to a Microsoft root certificate.", L"החתימה אינה מובילה לאישור שורש של Microsoft."},
    {L"The download is larger than allowed (%1).", L"ההורדה גדולה מהמותר (%1)."},
    {L"'%1' was changed while setup was running.", L"'%1' שונה בזמן שההתקנה רצה."},
    {L"A newer version (%1) of %2 is already installed. Setup does not install an older version over it.",
     L"גרסה חדשה יותר (%1) של %2 כבר מותקנת. ההתקנה אינה מתקינה גרסה ישנה יותר מעליה."},
    {L"%1 failed with exit code %2. The packages this setup installed were removed again.",
     L"ההתקנה של %1 נכשלה עם קוד יציאה %2. החבילות שהתקנה זו התקינה הוסרו שוב."},
    {L"Cannot register the product in Apps & Features (%1).", L"לא ניתן לרשום את המוצר באפליקציות ותכונות (%1)."},
};

static_assert(sizeof(kTable) / sizeof(kTable[0]) == static_cast<size_t>(Str::Count), "string table out of sync with enum Str");

bool g_hebrew = false;

// Replaces %1 .. %9 with the arguments, each wrapped in a directional embedding (see Isolate) when isolate is set.
std::wstring Fill(const wchar_t* text, std::initializer_list<std::wstring> args, bool isolate)
{
    std::wstring s = text ? text : L"";
    int n = 1;
    for (const auto& a : args)
    {
        if (n > 9) break;
        const std::wstring token = L"%" + std::to_wstring(n++);
        const std::wstring value = isolate ? Isolate(a) : a;
        for (size_t at = s.find(token); at != std::wstring::npos; at = s.find(token, at + value.size()))
        {
            s.replace(at, token.size(), value);
        }
    }

    return s;
}

} // namespace

void SetLanguage(bool hebrew) { g_hebrew = hebrew; }

bool IsHebrew() { return g_hebrew; }

const wchar_t* Tr(Str id)
{
    const size_t i = static_cast<size_t>(id);
    if (i >= static_cast<size_t>(Str::Count))
    {
        return L"";
    }

    return g_hebrew ? kTable[i].he : kTable[i].en;
}

// DirectWrite and the Windows message boxes implement the Unicode 6.0 bidi algorithm: no isolates (FSI/PDI, those came in 6.3), but the
// directional embeddings work. The embedding direction follows the first strong character, so a Hebrew name keeps its word order and a
// Latin one ("Visual C++ 2015-2022 (x64)", ".NET 8.0", a path) keeps its leading and trailing punctuation in place.
std::wstring Isolate(const std::wstring& s)
{
    if (!g_hebrew || s.empty())
    {
        return s;
    }

    bool rtl = false;
    for (wchar_t c : s)
    {
        if ((c >= 0x0590 && c <= 0x08FF) || (c >= 0xFB1D && c <= 0xFDFF) || (c >= 0xFE70 && c <= 0xFEFF))
        {
            rtl = true;
            break;
        }

        if (iswalpha(c))
        {
            break;
        }
    }

    return std::wstring(1, rtl ? L'\u202B' : L'\u202A') + s + L'\u202C'; // RLE or LRE ... PDF
}

std::wstring Expand(const wchar_t* text, const std::wstring& product, const std::wstring& version)
{
    std::wstring s = text ? text : L"";
    const std::wstring p = Isolate(product), v = Isolate(version);
    const struct
    {
        const wchar_t* token;
        const std::wstring& value;
    } map[] = {{L"%PRODUCT%", p}, {L"%VERSION%", v}};
    for (const auto& m : map)
    {
        const size_t len = wcslen(m.token);
        for (size_t at = s.find(m.token); at != std::wstring::npos; at = s.find(m.token, at + m.value.size()))
        {
            s.replace(at, len, m.value);
        }
    }

    return s;
}

std::wstring Trf(Str id, std::initializer_list<std::wstring> args) { return Fill(Tr(id), args, true); }

std::wstring Err(Str id, std::initializer_list<std::wstring> args)
{
    const size_t i = static_cast<size_t>(id);
    if (i < static_cast<size_t>(Str::Count))
    {
        Log(L"error: %s", Fill(kTable[i].en, args, false).c_str());
    }

    return Trf(id, args);
}

UINT MessageBoxDirection() { return g_hebrew ? (MB_RTLREADING | MB_RIGHT) : 0u; }

} // namespace bs
