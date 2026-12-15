// Installo Embedded UI: English and Hebrew strings. Order must match enum class Str in Common.h.
#include "Common.h"

#include <cstring>

#include "LanguageMatch.h"

namespace eui
{
namespace
{

struct Entry
{
    const char* key;
    const wchar_t* en;
    const wchar_t* he;
};

const Entry kTable[] = {
    {"Back", L"&Back", L"&חזור"},
    {"Next", L"&Next", L"&הבא"},
    {"Install", L"&Install", L"&התקן"},
    {"Repair", L"&Repair", L"&תיקון"},
    {"Remove", L"Re&move", L"ה&סרה"},
    {"Cancel", L"&Cancel", L"&ביטול"},
    {"Finish", L"&Finish", L"&סיום"},
    {"Browse", L"B&rowse...", L"&עיון..."},
    {"CopyDetails", L"Copy &details", L"העתק &פרטים"},
    {"Copied", L"Copied", L"הועתק"},

    {"WelcomeTitle", L"Welcome to %PRODUCT% Setup", L"ברוכים הבאים להתקנת %PRODUCT%"},
    {"WelcomeText", L"This wizard installs %PRODUCT% %VERSION% on your computer.",
     L"אשף זה יתקין את %PRODUCT% %VERSION% במחשב שלך."},
    {"UpgradeText", L"Version %OLD% is already installed. Setup will upgrade it to version %VERSION% and keep your settings.",
     L"גרסה %OLD% כבר מותקנת. האשף ישדרג אותה לגרסה %VERSION% וישמור על ההגדרות שלך."},
    {"WelcomeHint", L"Click %NEXT% to continue.", L"לחץ על %NEXT% כדי להמשיך."},

    {"LicenseTitle", L"License agreement", L"הסכם רישיון"},
    {"LicenseSub", L"Please read the license terms before you continue.", L"אנא קרא את תנאי הרישיון לפני שתמשיך."},
    {"LicenseAccept", L"I &accept the terms in the license agreement", L"אני &מסכים לתנאי הסכם הרישיון"},
    {"LicenseMissing", L"The license text could not be displayed.", L"לא ניתן להציג את טקסט הרישיון."},

    {"FolderTitle", L"Install location", L"תיקיית התקנה"},
    {"FolderSub", L"Choose the folder where %PRODUCT% will be installed.", L"בחר את התיקייה שבה יותקן %PRODUCT%."},
    {"FolderLabel", L"Install folder", L"תיקיית יעד"},
    {"FolderEmpty", L"Enter a folder path.", L"הזן נתיב תיקייה."},
    {"FolderRelative", L"Enter a full path, for example C:\\Program Files\\App.", L"הזן נתיב מלא, למשל C:\\Program Files\\App."},
    {"FolderInvalid", L"The path contains characters that are not allowed.", L"הנתיב מכיל תווים שאינם מותרים."},
    {"FolderLong", L"The path is too long.", L"הנתיב ארוך מדי."},
    {"BrowseTitle", L"Choose the install folder", L"בחירת תיקיית ההתקנה"},

    {"ReadyTitle", L"Ready to install", L"מוכן להתקנה"},
    {"ReadySub", L"Review your choices, then click %NEXT% to begin.", L"בדוק את הבחירות שלך ולחץ על %NEXT% כדי להתחיל."},
    {"ReadyFolder", L"Install location", L"מיקום ההתקנה"},
    {"ReadyProduct", L"Product", L"מוצר"},
    {"ReadyAdmin", L"Administrator permission is required. Windows will ask you to confirm.",
     L"נדרשת הרשאת מנהל. Windows תבקש ממך אישור."},
    {"ReadyRepairTitle", L"Ready to repair", L"מוכן לתיקון"},
    {"ReadyRepairSub", L"Click %NEXT% to fix missing or damaged files in %PRODUCT%.",
     L"לחץ על %NEXT% כדי לתקן קבצים חסרים או פגומים ב-%PRODUCT%."},
    {"ReadyRemoveTitle", L"Ready to remove", L"מוכן להסרה"},
    {"ReadyRemoveSub", L"Click %NEXT% to uninstall %PRODUCT% from your computer.",
     L"לחץ על %NEXT% כדי להסיר את %PRODUCT% מהמחשב."},

    {"MaintTitle", L"Repair or remove %PRODUCT%", L"תיקון או הסרה של %PRODUCT%"},
    {"MaintSub", L"%PRODUCT% is already installed. What would you like to do?", L"%PRODUCT% כבר מותקן. מה ברצונך לעשות?"},
    {"MaintRepair", L"&Repair", L"&תיקון"},
    {"MaintRepairDesc", L"Fix missing or damaged files, shortcuts and settings.", L"תיקון קבצים, קיצורי דרך והגדרות חסרים או פגומים."},
    {"MaintRemove", L"Re&move", L"ה&סרה"},
    {"MaintRemoveDesc", L"Uninstall %PRODUCT% from this computer.", L"הסרת %PRODUCT% מהמחשב."},

    {"ProgressInstall", L"Installing %PRODUCT%", L"מתקין את %PRODUCT%"},
    {"ProgressRepair", L"Repairing %PRODUCT%", L"מתקן את %PRODUCT%"},
    {"ProgressRemove", L"Removing %PRODUCT%", L"מסיר את %PRODUCT%"},
    {"ProgressPrepare", L"Preparing...", L"מתכונן..."},
    {"ProgressCancelling", L"Cancelling and restoring your computer...", L"מבטל ומשחזר את המחשב..."},
    {"ProgressSub", L"Please wait. This can take a few minutes.", L"אנא המתן. פעולה זו עשויה להימשך מספר דקות."},

    {"DoneInstall", L"%PRODUCT% was installed", L"%PRODUCT% הותקן"},
    {"DoneRepair", L"%PRODUCT% was repaired", L"%PRODUCT% תוקן"},
    {"DoneRemove", L"%PRODUCT% was removed", L"%PRODUCT% הוסר"},
    {"DoneSub", L"Click %NEXT% to close Setup.", L"לחץ על %NEXT% כדי לסגור את האשף."},
    {"DoneReboot", L"Restart your computer to finish the changes.", L"הפעל מחדש את המחשב כדי להשלים את השינויים."},
    {"Launch", L"&Launch %PRODUCT%", L"&הפעל את %PRODUCT%"},

    {"FailTitle", L"Setup did not finish", L"ההתקנה לא הושלמה"},
    {"FailSub", L"Something went wrong. Changes were rolled back where possible.",
     L"אירעה שגיאה. השינויים בוטלו ככל שניתן."},
    {"FailCode", L"Error code %CODE%", L"קוד שגיאה %CODE%"},
    {"FailNoDetail", L"No further details are available.", L"אין פרטים נוספים."},

    {"CancelledTitle", L"Setup was cancelled", L"ההתקנה בוטלה"},
    {"CancelledSub", L"Your computer was restored to its previous state.", L"המחשב שוחזר למצבו הקודם."},

    {"CancelConfirm", L"Are you sure you want to cancel Setup?", L"האם אתה בטוח שברצונך לבטל את ההתקנה?"},
    {"CancelConfirmTitle", L"Cancel Setup", L"ביטול ההתקנה"},

    {"FilesInUseText",
     L"These applications are using files that Setup must update:\n\n%DIR%\n\nClose them and choose Retry, or choose Ignore to continue (a restart may be needed).",
     L"היישומים הבאים משתמשים בקבצים שיש לעדכן:\n\n%DIR%\n\nסגור אותם ובחר נסה שוב, או בחר התעלם כדי להמשיך (ייתכן שיידרש אתחול)."},
    {"RmFilesInUseText",
     L"These applications are using files that Setup must update:\n\n%DIR%\n\nYes: close them and restart them afterwards.\nNo: continue without closing them (a restart will be needed).\nCancel: stop Setup.",
     L"היישומים הבאים משתמשים בקבצים שיש לעדכן:\n\n%DIR%\n\nכן: סגור אותם והפעל אותם מחדש בסיום.\nלא: המשך בלי לסגור (יידרש אתחול).\nביטול: עצור את ההתקנה."},
    {"SetupSuffix", L"Setup", L"התקנה"},
};

static_assert(sizeof(kTable) / sizeof(kTable[0]) == static_cast<size_t>(Str::Count), "string table out of sync with enum Str");

bool g_hebrew = false;
std::wstring g_overrides[static_cast<size_t>(Str::Count)];

// Validation messages of the field pages (kPageText in Ui.cpp): the keys of the strings resource, in the order of enum PageStr.
const char* const kPageKeys[] = {
    "Page.Required", "Page.Pattern", "Page.NotNumber", "Page.RangeBoth", "Page.RangeMin", "Page.RangeMax", "Page.Port", "Page.Email",
    "Page.Url", "Page.Show", "Page.Hide", "Page.Testing", "Page.OkPort", "Page.OkHttp", "Page.OkPath", "Page.OkSql", "Page.FailGeneric",
    "Page.FailArgs", "Page.FailTimeout", "Page.FailNoDriver", "Page.FailHttp", "Page.FailLogin", "Page.FailNotFound",
    "Page.FailNotWritable", "Page.FailInsecure", "Page.DiskFree", "Page.FeaturesTitle", "Page.FeaturesSub", "Page.FeatureSpace",
};
constexpr size_t kPageKeyCount = sizeof(kPageKeys) / sizeof(kPageKeys[0]);
std::wstring g_pageOverrides[kPageKeyCount];
std::map<std::wstring, std::wstring> g_projectTexts; // Text.<key> lines of the strings resource: the project texts (texts: in the YAML) in the chosen language
LanguageMeta g_meta;

std::wstring Utf8ToWide(const std::string& s)
{
    if (s.empty())
    {
        return {};
    }

    const int n = MultiByteToWideChar(CP_UTF8, 0, s.data(), static_cast<int>(s.size()), nullptr, 0);
    if (n <= 0)
    {
        return {};
    }

    std::wstring w(static_cast<size_t>(n), L'\0');
    MultiByteToWideChar(CP_UTF8, 0, s.data(), static_cast<int>(s.size()), w.data(), n);
    return w;
}

} // namespace

void SetLanguage(bool hebrew) { g_hebrew = hebrew; }

const LanguageMeta& OverrideMeta() { return g_meta; }

bool ProjectText(const std::wstring& key, std::wstring& value)
{
    const auto it = g_projectTexts.find(key);
    if (it == g_projectTexts.end())
    {
        return false;
    }

    value = it->second;
    return true;
}

const wchar_t* PageTextOverride(int id)
{
    return id >= 0 && static_cast<size_t>(id) < kPageKeyCount && !g_pageOverrides[id].empty() ? g_pageOverrides[id].c_str() : nullptr;
}

std::wstring ChooseCulture(const std::string& languagesUtf8, const std::wstring& requested)
{
    std::vector<std::wstring> available;
    size_t pos = languagesUtf8.compare(0, 3, "\xEF\xBB\xBF") == 0 ? 3 : 0;
    while (pos < languagesUtf8.size())
    {
        size_t end = languagesUtf8.find('\n', pos);
        if (end == std::string::npos)
        {
            end = languagesUtf8.size();
        }

        std::string line = languagesUtf8.substr(pos, end - pos);
        pos = end + 1;
        while (!line.empty() && (line.back() == '\r' || line.back() == ' '))
        {
            line.pop_back();
        }

        if (!line.empty() && line[0] != '#')
        {
            available.push_back(Utf8ToWide(line));
        }
    }

    if (available.empty())
    {
        return L"";
    }

    // 1. the property INSTALLO_LANG (msiexec ... INSTALLO_LANG=de), 2. the Windows display languages in order, 3. the default (first) language.
    if (!requested.empty())
    {
        if (const std::wstring m = MatchLanguage({requested}, available); !m.empty())
        {
            return m;
        }
    }

    ULONG count = 0;
    ULONG size = 0;
    std::vector<std::wstring> preferred;
    if (GetUserPreferredUILanguages(MUI_LANGUAGE_NAME, &count, nullptr, &size) && size > 0)
    {
        std::wstring buffer(size, L'\0');
        if (GetUserPreferredUILanguages(MUI_LANGUAGE_NAME, &count, buffer.data(), &size))
        {
            for (const wchar_t* p = buffer.c_str(); *p; p += wcslen(p) + 1)
            {
                preferred.emplace_back(p);
            }
        }
    }

    if (const std::wstring m = MatchLanguage(preferred, available); !m.empty())
    {
        return m;
    }

    return available.front();
}

void LoadOverrides(const std::string& utf8Text)
{
    std::string text = utf8Text;
    if (text.size() >= 3 && static_cast<unsigned char>(text[0]) == 0xEF && static_cast<unsigned char>(text[1]) == 0xBB
        && static_cast<unsigned char>(text[2]) == 0xBF)
    {
        text.erase(0, 3);
    }

    size_t pos = 0;
    while (pos < text.size())
    {
        size_t end = text.find('\n', pos);
        if (end == std::string::npos)
        {
            end = text.size();
        }

        std::string line = text.substr(pos, end - pos);
        pos = end + 1;
        while (!line.empty() && (line.back() == '\r' || line.back() == ' '))
        {
            line.pop_back();
        }

        if (line.empty() || line[0] == '#')
        {
            continue;
        }

        const size_t eq = line.find('=');
        if (eq == std::string::npos)
        {
            continue;
        }

        const std::string key = line.substr(0, eq);
        if (key[0] == '_')
        {
            // language data of the resource: _Culture, _Lcid, _Rtl (1 = right to left), _Base (en or he: the built-in table to start from)
            const std::string v = line.substr(eq + 1);
            if (key == "_Rtl")
            {
                g_meta.hasRtl = true;
                g_meta.rtl = v == "1";
            }
            else if (key == "_Base")
            {
                g_meta.hasBase = true;
                g_meta.baseHebrew = v == "he";
            }

            continue;
        }

        std::wstring value = Utf8ToWide(line.substr(eq + 1));
        for (size_t at = value.find(L"\\n"); at != std::wstring::npos; at = value.find(L"\\n", at + 1))
        {
            value.replace(at, 2, L"\n");
        }

        if (key.compare(0, 5, "Text.") == 0)
        {
            g_projectTexts[Utf8ToWide(key.substr(5))] = value;
            continue;
        }

        for (size_t i = 0; i < static_cast<size_t>(Str::Count); i++)
        {
            if (std::strcmp(kTable[i].key, key.c_str()) == 0)
            {
                g_overrides[i] = value;
                break;
            }
        }

        for (size_t i = 0; i < kPageKeyCount; i++)
        {
            if (std::strcmp(kPageKeys[i], key.c_str()) == 0)
            {
                g_pageOverrides[i] = value;
                break;
            }
        }
    }
}

const wchar_t* Tr(Str id)
{
    const size_t i = static_cast<size_t>(id);
    if (i >= static_cast<size_t>(Str::Count))
    {
        return L"";
    }

    if (!g_overrides[i].empty())
    {
        return g_overrides[i].c_str();
    }

    return g_hebrew ? kTable[i].he : kTable[i].en;
}

std::wstring Expand(const wchar_t* text, const std::wstring& product, const std::wstring& version, const std::wstring& old,
                    const std::wstring& dir, const std::wstring& code)
{
    std::wstring s = text ? text : L"";
    const struct
    {
        const wchar_t* token;
        const std::wstring& value;
    } map[] = {{L"%PRODUCT%", product}, {L"%VERSION%", version}, {L"%OLD%", old}, {L"%DIR%", dir}, {L"%CODE%", code}};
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

} // namespace eui
