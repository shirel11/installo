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
    {L"Downloading %NAME%", L"מוריד את %NAME%"},
    {L"Installing %NAME%", L"מתקין את %NAME%"},
    {L"Installing %PRODUCT%", L"מתקין את %PRODUCT%"},
    {L"Verifying %NAME%", L"מאמת את %NAME%"},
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
};

static_assert(sizeof(kTable) / sizeof(kTable[0]) == static_cast<size_t>(Str::Count), "string table out of sync with enum Str");

bool g_hebrew = false;

} // namespace

void SetLanguage(bool hebrew) { g_hebrew = hebrew; }

const wchar_t* Tr(Str id)
{
    const size_t i = static_cast<size_t>(id);
    if (i >= static_cast<size_t>(Str::Count))
    {
        return L"";
    }

    return g_hebrew ? kTable[i].he : kTable[i].en;
}

std::wstring Expand(const wchar_t* text, const std::wstring& product, const std::wstring& version)
{
    std::wstring s = text ? text : L"";
    const struct
    {
        const wchar_t* token;
        const std::wstring& value;
    } map[] = {{L"%PRODUCT%", product}, {L"%VERSION%", version}};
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

} // namespace bs
