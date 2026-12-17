// Installo Embedded UI: the three Windows Installer exports and the message handler.
//
// Contract (Microsoft docs "Using an Embedded UI", MsiEmbeddedUI table, Windows Installer 4.5 blog):
//  * The DLL is stored in the MsiEmbeddedUI table (Attributes 1 + 2, MessageFilter = all message bits) next to its
//    resource files (logo.png, license.rtf, strings.txt). Windows Installer extracts them to szResourcePath.
//  * InitializeEmbeddedUI runs first. hInstall is only valid inside it and can read and set properties, so every
//    choice made on the pre-install pages is applied here with MsiSetProperty before returning.
//  * Return values: ERROR_SUCCESS = initialised, Windows Installer now sends messages to EmbeddedUIHandler.
//    ERROR_INSTALL_USEREXIT = user cancelled, installation ends.
//    ERROR_INSTALL_FAILURE = the handler did not initialise. Per the docs, the installation then continues with the
//    internal (authored) UI at its original level, which is how Installo's generated native dialogs act as the
//    fallback. A crash or an undocumented return value makes the install fail with ERROR_INSTALL_FAILURE instead, so
//    every export is wrapped in SEH and C++ try/catch and maps any internal failure to ERROR_INSTALL_FAILURE during
//    initialisation and to 0 ("not handled, let Windows Installer decide") afterwards.
//  * *pdwInternalUILevel must not be raised above the incoming level. We set INSTALLUILEVEL_NONE so the internal
//    dialogs do not appear on top of ours.
//  * EmbeddedUIHandler works like the MsiSetExternalUIRecord callback: 0 = not handled, otherwise an ID* button value.
//  * ShutdownEmbeddedUI is called after the installation. We keep the Finish page up here until the user closes it,
//    because the DLL and its window are torn down right after this function returns.
#include "Common.h"

#include <shlobj.h>
#include <shlwapi.h>

#include <cstdlib>

#pragma comment(lib, "msi.lib")
#pragma comment(lib, "shlwapi.lib")
#pragma comment(lib, "shell32.lib")
#pragma comment(lib, "ole32.lib")

namespace eui
{
namespace
{

std::atomic<bool> g_active{false};   // handler is live (UI created and Init succeeded)
std::atomic<bool> g_interactive{false};
std::atomic<bool> g_finishPosted{false};
std::atomic<bool> g_initialized{false};
Action g_action = Action::Install;

// ---------------------------------------------------------------- helpers

std::wstring GetProp(MSIHANDLE h, const wchar_t* name)
{
    DWORD len = 0;
    wchar_t empty[1] = {L'\0'};
    UINT r = MsiGetPropertyW(h, name, empty, &len);
    if (r != ERROR_MORE_DATA)
    {
        return L"";
    }

    std::wstring s(static_cast<size_t>(len) + 1, L'\0');
    DWORD cap = len + 1;
    r = MsiGetPropertyW(h, name, s.data(), &cap);
    if (r != ERROR_SUCCESS)
    {
        return L"";
    }

    s.resize(cap);
    return s;
}

std::wstring RecString(MSIHANDLE rec, UINT field)
{
    DWORD len = 0;
    wchar_t empty[1] = {L'\0'};
    const UINT r = MsiRecordGetStringW(rec, field, empty, &len);
    if (r != ERROR_MORE_DATA)
    {
        return L"";
    }

    std::wstring s(static_cast<size_t>(len) + 1, L'\0');
    DWORD cap = len + 1;
    if (MsiRecordGetStringW(rec, field, s.data(), &cap) != ERROR_SUCCESS)
    {
        return L"";
    }

    s.resize(cap);
    return s;
}

int RecInt(MSIHANDLE rec, UINT field)
{
    const int v = MsiRecordGetInteger(rec, field);
    return v == MSI_NULL_INTEGER ? 0 : v;
}

std::wstring FormatRec(MSIHANDLE rec)
{
    DWORD len = 0;
    wchar_t empty[1] = {L'\0'};
    UINT r = MsiFormatRecordW(0, rec, empty, &len);
    if (r != ERROR_MORE_DATA)
    {
        return L"";
    }

    std::wstring s(static_cast<size_t>(len) + 1, L'\0');
    DWORD cap = len + 1;
    r = MsiFormatRecordW(0, rec, s.data(), &cap);
    if (r != ERROR_SUCCESS)
    {
        return L"";
    }

    s.resize(cap);
    return s;
}

std::string ReadFileBytes(const std::wstring& path)
{
    std::string data;
    HANDLE f = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (f == INVALID_HANDLE_VALUE)
    {
        return data;
    }

    LARGE_INTEGER size{};
    if (GetFileSizeEx(f, &size) && size.QuadPart > 0 && size.QuadPart < 8 * 1024 * 1024)
    {
        data.resize(static_cast<size_t>(size.QuadPart));
        DWORD read = 0;
        if (!ReadFile(f, data.data(), static_cast<DWORD>(data.size()), &read, nullptr))
        {
            data.clear();
        }
        else
        {
            data.resize(read);
        }
    }

    CloseHandle(f);
    return data;
}

bool FileExists(const std::wstring& path)
{
    const DWORD a = GetFileAttributesW(path.c_str());
    return a != INVALID_FILE_ATTRIBUTES && !(a & FILE_ATTRIBUTE_DIRECTORY);
}

bool IsElevated()
{
    HANDLE token = nullptr;
    bool elevated = false;
    if (OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &token))
    {
        TOKEN_ELEVATION e{};
        DWORD size = 0;
        if (GetTokenInformation(token, TokenElevation, &e, sizeof(e), &size))
        {
            elevated = e.TokenIsElevated != 0;
        }

        CloseHandle(token);
    }

    return elevated;
}

int CompareVersions(const std::wstring& a, const std::wstring& b)
{
    auto next = [](const std::wstring& s, size_t& pos) -> unsigned long long
    {
        while (pos < s.size() && !iswdigit(s[pos]))
        {
            pos++;
        }

        unsigned long long v = 0;
        while (pos < s.size() && iswdigit(s[pos]))
        {
            v = v * 10 + static_cast<unsigned long long>(s[pos] - L'0');
            pos++;
        }

        return v;
    };

    size_t pa = 0, pb = 0;
    for (int i = 0; i < 4; i++)
    {
        const auto x = next(a, pa), y = next(b, pb);
        if (x != y)
        {
            return x < y ? -1 : 1;
        }
    }

    return 0;
}

std::wstring ProductVersionOf(const std::wstring& productCode)
{
    DWORD len = 0;
    wchar_t empty[1] = {L'\0'};
    if (MsiGetProductInfoW(productCode.c_str(), INSTALLPROPERTY_VERSIONSTRING, empty, &len) != ERROR_MORE_DATA)
    {
        return L"";
    }

    std::wstring s(static_cast<size_t>(len) + 1, L'\0');
    DWORD cap = len + 1;
    if (MsiGetProductInfoW(productCode.c_str(), INSTALLPROPERTY_VERSIONSTRING, s.data(), &cap) != ERROR_SUCCESS)
    {
        return L"";
    }

    s.resize(cap);
    return s;
}

/// Version of an older installed product: from INSTALLO_OLDER_FOUND (product codes, ';' separated, or a plain
/// version) or, when the property is not set yet (FindRelatedProducts has not run), by asking Windows Installer.
/// productCode, when given, receives the code of that product (empty when only a plain version was found).
std::wstring FindOlderVersion(MSIHANDLE h, const std::wstring& productVersion, std::wstring* productCode = nullptr)
{
    const std::wstring found = GetProp(h, L"INSTALLO_OLDER_FOUND");
    if (!found.empty())
    {
        size_t pos = 0;
        while (pos <= found.size())
        {
            size_t end = found.find(L';', pos);
            if (end == std::wstring::npos)
            {
                end = found.size();
            }

            const std::wstring token = found.substr(pos, end - pos);
            pos = end + 1;
            if (token.empty())
            {
                continue;
            }

            if (token[0] == L'{')
            {
                const std::wstring v = ProductVersionOf(token);
                if (!v.empty())
                {
                    if (productCode)
                    {
                        *productCode = token;
                    }

                    return v;
                }
            }
            else if (iswdigit(token[0]) && token.size() > 1)
            {
                return token;
            }
        }

        return L"";
    }

    const std::wstring upgradeCode = GetProp(h, L"UpgradeCode");
    const std::wstring ownCode = GetProp(h, L"ProductCode");
    if (upgradeCode.empty())
    {
        return L"";
    }

    for (DWORD i = 0; i < 16; i++)
    {
        wchar_t code[39] = {};
        if (MsiEnumRelatedProductsW(upgradeCode.c_str(), 0, i, code) != ERROR_SUCCESS)
        {
            break;
        }

        if (_wcsicmp(code, ownCode.c_str()) == 0)
        {
            continue;
        }

        const std::wstring v = ProductVersionOf(code);
        if (!v.empty() && CompareVersions(v, productVersion) < 0)
        {
            if (productCode)
            {
                *productCode = code;
            }

            return v;
        }
    }

    return L"";
}

/// "InstallLocation" (ARPINSTALLLOCATION) of an installed product, as an absolute folder with a trailing backslash; empty when it has none.
/// A per-machine package only trusts a product installed per-machine: a per-user product could carry any folder chosen by the user, which an
/// elevated install must not follow. Same rules as Installo_InheritInstallDir in the custom action DLL (the classic dialogs and silent installs).
std::wstring InstalledLocationOf(const std::wstring& productCode, bool perMachine)
{
    const MSIINSTALLCONTEXT contexts[] = {perMachine ? MSIINSTALLCONTEXT_MACHINE : MSIINSTALLCONTEXT_USERUNMANAGED, MSIINSTALLCONTEXT_USERMANAGED};
    for (size_t i = 0; i < (perMachine ? 1u : 2u); i++)
    {
        DWORD len = 0;
        wchar_t empty[1] = {L'\0'};
        if (MsiGetProductInfoExW(productCode.c_str(), nullptr, contexts[i], INSTALLPROPERTY_INSTALLLOCATION, empty, &len) != ERROR_MORE_DATA)
        {
            continue;
        }

        std::wstring s(static_cast<size_t>(len) + 1, L'\0');
        DWORD cap = len + 1;
        if (MsiGetProductInfoExW(productCode.c_str(), nullptr, contexts[i], INSTALLPROPERTY_INSTALLLOCATION, s.data(), &cap) != ERROR_SUCCESS)
        {
            continue;
        }

        s.resize(cap);
        const size_t first = s.find_first_not_of(L" \t\r\n");
        const size_t last = s.find_last_not_of(L" \t\r\n");
        s = first == std::wstring::npos ? L"" : s.substr(first, last - first + 1);
        const bool drive = s.size() >= 3 && ((s[0] >= L'A' && s[0] <= L'Z') || (s[0] >= L'a' && s[0] <= L'z')) && s[1] == L':' && (s[2] == L'\\' || s[2] == L'/');
        const bool unc = s.size() >= 3 && s[0] == L'\\' && s[1] == L'\\' && s[2] != L'\\';
        if ((!drive && !unc) || s.find_first_of(L"<>\"|*?") != std::wstring::npos)
        {
            continue;
        }

        if (s.back() != L'\\')
        {
            s.push_back(L'\\');
        }

        return s;
    }

    return L"";
}

std::wstring KnownFolder(REFKNOWNFOLDERID id)
{
    PWSTR p = nullptr;
    std::wstring s;
    if (SUCCEEDED(SHGetKnownFolderPath(id, 0, nullptr, &p)) && p)
    {
        s = p;
    }

    CoTaskMemFree(p);
    return s;
}

std::wstring SafeName(std::wstring s)
{
    for (auto& c : s)
    {
        if (c < 32 || wcschr(L"<>:\"/\\|?*", c))
        {
            c = L'_';
        }
    }

    while (!s.empty() && (s.back() == L'.' || s.back() == L' '))
    {
        s.pop_back();
    }

    return s;
}

/// Folder shown on the folder page. Order: INSTALLDIR as costed by Windows Installer, INSTALLO_DEFAULT_DIR from the
/// package, then a best guess (Program Files or per-user Programs, plus Manufacturer and product name).
/// An upgrade proposes the folder of the installed older version (olderProductCode, from FindOlderVersion) when INSTALLDIR was not given: it is
/// set as INSTALLDIR so that the dialogs, the costing and the install all use it (the user can still change it on the folder page).
std::wstring DefaultInstallDir(MSIHANDLE h, const Config& cfg, bool perMachine, const std::wstring& olderProductCode)
{
    std::wstring dir = GetProp(h, L"INSTALLDIR");
    if (dir.empty() && !olderProductCode.empty())
    {
        const std::wstring installed = InstalledLocationOf(olderProductCode, perMachine);
        if (!installed.empty() && MsiSetPropertyW(h, L"INSTALLDIR", installed.c_str()) == ERROR_SUCCESS)
        {
            dir = installed;
        }
    }

    if (dir.empty())
    {
        // Costing normally runs in the UI sequence, which is skipped at INSTALLUILEVEL_NONE. Run it now so INSTALLDIR
        // is resolved; it runs again in the execute sequence exactly like in a normal full UI install.
        MsiDoActionW(h, L"CostInitialize");
        MsiDoActionW(h, L"FileCost");
        MsiDoActionW(h, L"CostFinalize");
        dir = GetProp(h, L"INSTALLDIR");
    }

    if (dir.empty())
    {
        dir = GetProp(h, L"INSTALLO_DEFAULT_DIR");
    }

    if (dir.empty())
    {
        std::wstring root = perMachine ? KnownFolder(FOLDERID_ProgramFiles) : KnownFolder(FOLDERID_LocalAppData) + L"\\Programs";
        if (!root.empty())
        {
            if (!cfg.manufacturer.empty())
            {
                root += L"\\" + SafeName(cfg.manufacturer);
            }

            dir = root + L"\\" + SafeName(cfg.productName) + L"\\";
        }
    }

    // The page must always show a full path. GetProp returns INSTALLO_DEFAULT_DIR as the template it was written as
    // ("[ProgramFiles64Folder]Acme\\Agent\\"), so expand its references: the value of this session first, the known folder otherwise.
    dir = ResolveFolderTemplate(dir, h);
    if (!dir.empty() && dir.back() != L'\\')
    {
        dir.push_back(L'\\');
    }

    return dir;
}

/// Reads pages.json (custom wizard pages) and takes the snapshots the pages need while the installer handle is valid:
/// the current value of every field (a value passed on the command line or the default from the Property table), the
/// properties that conditions refer to, and the result of feature conditions such as "&Server=3".
/// The value a field was left at by the previous install (pages.json "remember"): a REG_SZ named like the field under Software\\Manufacturer\\Product\\Settings
/// of HKLM or HKCU. The registry view is the one of the package (the DLL has the bitness of the package platform). Empty when there is none.
std::wstring ReadRemembered(HKEY root, const std::wstring& key, const std::wstring& name)
{
#ifdef _WIN64
    const REGSAM view = KEY_WOW64_64KEY;
#else
    const REGSAM view = 0;
#endif
    HKEY k = nullptr;
    if (RegOpenKeyExW(root, key.c_str(), 0, KEY_QUERY_VALUE | view, &k) != ERROR_SUCCESS)
    {
        return L"";
    }

    DWORD type = 0, size = 0;
    std::wstring value;
    if (RegQueryValueExW(k, name.c_str(), nullptr, &type, nullptr, &size) == ERROR_SUCCESS && type == REG_SZ && size >= sizeof(wchar_t) && size <= 32768)
    {
        value.assign(size / sizeof(wchar_t) + 1, L'\0');
        DWORD cap = size;
        if (RegQueryValueExW(k, name.c_str(), nullptr, &type, reinterpret_cast<LPBYTE>(value.data()), &cap) == ERROR_SUCCESS)
        {
            value.resize(wcslen(value.c_str()));
        }
        else
        {
            value.clear();
        }
    }

    RegCloseKey(k);
    return value;
}

/// True for a name that can be a public property: upper case letters, digits and underscore, starting with a letter or underscore.
bool IsPublicPropertyName(const std::wstring& name)
{
    if (name.empty() || name.size() > 72 || !((name[0] >= L'A' && name[0] <= L'Z') || name[0] == L'_'))
    {
        return false;
    }

    return std::all_of(name.begin(), name.end(), [](wchar_t c) { return (c >= L'A' && c <= L'Z') || (c >= L'0' && c <= L'9') || c == L'_'; });
}

/// An upgrade skips the pages that are limited to a new install (flow), so their fields would fall back to the defaults. The builder wrote the values of
/// those fields under the product's registry key at the old install; they are read back here, before the UI needs them, and applied as properties like a
/// choice made on a page. A value passed on the command line (the property differs from the field's default) always wins. Passwords are never stored.
void RestoreRemembered(MSIHANDLE h, bool perMachine, pages::Model& model)
{
    const pages::RememberDef& r = model.remember;
    if (r.fields.empty() || r.key.rfind(L"Software\\", 0) != 0 || r.key.find(L"..") != std::wstring::npos)
    {
        return;
    }

    const std::vector<const pages::Field*> fields = pages::AllFields(model);
    for (const std::wstring& id : r.fields)
    {
        if (!IsPublicPropertyName(id))
        {
            continue;
        }

        std::wstring value = ReadRemembered(perMachine ? HKEY_LOCAL_MACHINE : HKEY_CURRENT_USER, r.key, id);
        if (value.empty())
        {
            value = ReadRemembered(perMachine ? HKEY_CURRENT_USER : HKEY_LOCAL_MACHINE, r.key, id);
        }

        if (value.empty())
        {
            continue;
        }

        std::wstring fallback; // what the property has when nobody set it: the default of the field (a choice without a default starts on its first option)
        for (const pages::Field* f : fields)
        {
            if (f->id == id)
            {
                fallback = !f->def.empty() || f->type != pages::FieldType::Choice || f->options.empty() ? f->def : f->options[0];
                break;
            }
        }

        if (GetProp(h, id.c_str()) != fallback)
        {
            continue; // set on the command line
        }

        if (MsiSetPropertyW(h, id.c_str(), value.c_str()) == ERROR_SUCCESS)
        {
            model.props[id] = value;
        }
    }
}

void LoadPages(MSIHANDLE h, const std::wstring& res, Config& cfg, bool perMachine)
{
    pages::Model model;
    if (!pages::ParseModel(ReadFileBytes(res + L"pages.json"), model, &ProjectText) || model.Empty())
    {
        return; // unreadable definition: the wizard continues without the custom pages
    }

    // conditions and [PROPERTY] references of every page, block and screen; the fields of pages written with fields or with blocks
    std::set<std::wstring> identifiers, atoms;
    pages::CollectModelReferences(model, identifiers, atoms);
    for (const pages::Field* field : pages::AllFields(model))
    {
        model.props[field->id] = GetProp(h, field->id.c_str());
    }

    for (const auto& name : identifiers)
    {
        if (model.props.find(name) == model.props.end())
        {
            model.props[name] = GetProp(h, name.c_str());
        }
    }

    // INSTALLO_OLDER_FOUND is not empty in an upgrade (an older version was found): the flow of pages and screens, and the conditions that read it, rely on it.
    // FindRelatedProducts has not run yet at this point, so the detection of the UI (FindOlderVersion) is the source.
    if (cfg.oldVersionKnown)
    {
        model.props[L"INSTALLO_OLDER_FOUND"] = cfg.olderFound.empty() ? cfg.oldVersion : cfg.olderFound;
        RestoreRemembered(h, perMachine, model);
    }

    if (!model.features.empty())
    {
        // a selection from the command line (msiexec /i app.msi ADDLOCAL=... REMOVE=...) is where the features screen starts
        model.props[L"ADDLOCAL"] = GetProp(h, L"ADDLOCAL");
        model.props[L"REMOVE"] = GetProp(h, L"REMOVE");
    }

    if (!atoms.empty() && GetProp(h, L"CostingComplete") != L"1")
    {
        // feature states exist only after costing; see DefaultInstallDir for why it can run here
        MsiDoActionW(h, L"CostInitialize");
        MsiDoActionW(h, L"FileCost");
        MsiDoActionW(h, L"CostFinalize");
    }

    for (const auto& atom : atoms)
    {
        model.atoms[atom] = MsiEvaluateConditionW(h, atom.c_str()) == MSICONDITION_TRUE;
    }

    cfg.pageModel = std::move(model);
}

/// The features the user checked go to ADDLOCAL and the ones left unchecked to REMOVE (a default feature must be removed
/// explicitly, ADDLOCAL alone would leave it on), exactly what the standard feature tree dialog ends up with. An empty list
/// removes the property. When costing already ran in this session the states are also set directly, so the choice holds
/// whether or not the install sequence costs again.
void ApplyFeatureChoice(MSIHANDLE h, const Choice& choice)
{
    MsiSetPropertyW(h, L"ADDLOCAL", choice.addLocal.c_str());
    MsiSetPropertyW(h, L"REMOVE", choice.removeFeatures.c_str());
    if (GetProp(h, L"CostingComplete") != L"1")
    {
        return;
    }

    const auto apply = [&](const std::wstring& list, INSTALLSTATE state)
    {
        size_t pos = 0;
        while (pos <= list.size())
        {
            size_t end = list.find(L',', pos);
            if (end == std::wstring::npos)
            {
                end = list.size();
            }

            if (end > pos)
            {
                MsiSetFeatureStateW(h, list.substr(pos, end - pos).c_str(), state); // the result is not needed: the properties above decide
            }

            pos = end + 1;
        }
    };
    apply(choice.addLocal, INSTALLSTATE_LOCAL);
    apply(choice.removeFeatures, INSTALLSTATE_ABSENT);
}

// ---------------------------------------------------------------- Initialize

struct InitCtx
{
    MSIHANDLE h;
    LPCWSTR res;
    LPDWORD level;
    int result;
};

int DoInitialize(MSIHANDLE h, LPCWSTR resourcePath, LPDWORD level)
{
    if (!level)
    {
        return ERROR_INSTALL_FAILURE;
    }

    const DWORD incoming = *level & kUiLevelMask;
    if (incoming < INSTALLUILEVEL_BASIC)
    {
        // Silent or default UI level: the embedded UI must not run. Leave everything to Windows Installer.
        return ERROR_SUCCESS;
    }

    Config cfg;
    cfg.productName = GetProp(h, L"ProductName");
    cfg.productVersion = GetProp(h, L"ProductVersion");
    cfg.manufacturer = GetProp(h, L"Manufacturer");
    if (cfg.productName.empty())
    {
        cfg.productName = L"Setup";
    }

    std::wstring res = resourcePath ? resourcePath : L"";
    if (!res.empty() && res.back() != L'\\')
    {
        res.push_back(L'\\');
    }

    cfg.resourcePath = res;
    cfg.accent = ParseAccent(GetProp(h, L"INSTALLO_UI_ACCENT"));
    cfg.launchPath = GetProp(h, L"INSTALLO_LAUNCH_PATH");
    const int lang = _wtoi(GetProp(h, L"ProductLanguage").c_str());
    const int primary = lang & 0x3FF;
    cfg.hebrew = primary == LANG_HEBREW; // built-in table of packages written before the strings resources carried language data
    {
        // Right to left comes from Windows' locale data for the product language; the strings resource (_Rtl) overrides it.
        DWORD layout = 0;
        if (GetLocaleInfoW(MAKELCID(static_cast<LANGID>(lang), SORT_DEFAULT), LOCALE_IREADINGLAYOUT | LOCALE_RETURN_NUMBER, reinterpret_cast<LPWSTR>(&layout),
                           sizeof(layout) / sizeof(wchar_t)) > 0)
        {
            cfg.rtl = layout == 1;
        }
    }

    // languages.txt (ui.languages with several languages): strings.<culture>.txt of the language that fits the user, else strings.txt.
    std::wstring stringsFile = L"strings.txt";
    if (FileExists(res + L"languages.txt"))
    {
        const std::wstring culture = ChooseCulture(ReadFileBytes(res + L"languages.txt"), GetProp(h, L"INSTALLO_LANG"));
        if (!culture.empty())
        {
            stringsFile = L"strings." + culture + L".txt";
        }
    }

    if (FileExists(res + stringsFile))
    {
        LoadOverrides(ReadFileBytes(res + stringsFile));
    }

    if (OverrideMeta().hasBase)
    {
        cfg.hebrew = OverrideMeta().baseHebrew;
    }

    if (OverrideMeta().hasRtl)
    {
        cfg.rtl = OverrideMeta().rtl;
    }

    SetLanguage(cfg.hebrew);

    if (FileExists(res + L"logo.png"))
    {
        cfg.logoPath = res + L"logo.png";
    }

    if (FileExists(res + L"icon.ico"))
    {
        cfg.iconPath = res + L"icon.ico";
    }

    if (FileExists(res + L"license.rtf"))
    {
        cfg.licenseRtf = ReadFileBytes(res + L"license.rtf");
    }

    const bool full = incoming == INSTALLUILEVEL_FULL;
    const bool patch = !GetProp(h, L"PATCH").empty();
    const bool admin = MsiGetMode(h, MSIRUNMODE_ADMIN) != FALSE;
    const bool removeSet = !GetProp(h, L"REMOVE").empty();
    const bool reinstallSet = !GetProp(h, L"REINSTALL").empty();
    const bool installed = !GetProp(h, L"Installed").empty() || MsiGetMode(h, MSIRUNMODE_MAINTENANCE) != FALSE;

    if (!full || patch || admin)
    {
        cfg.flow = Flow::None;
    }
    else if (removeSet)
    {
        cfg.flow = Flow::RemoveReady;
    }
    else if (reinstallSet)
    {
        cfg.flow = Flow::RepairReady;
    }
    else if (installed)
    {
        cfg.flow = Flow::Maintenance;
    }
    else
    {
        cfg.flow = Flow::Install;
    }

    cfg.initialAction = removeSet ? Action::Remove : reinstallSet ? Action::Repair : (cfg.flow == Flow::Maintenance ? Action::Repair : Action::Install);
    g_action = cfg.initialAction;
    cfg.interactiveFinish = full;

    const std::wstring allUsers = GetProp(h, L"ALLUSERS");
    const bool perUserHint = GetProp(h, L"MSIINSTALLPERUSER") == L"1";
    const bool perMachine = allUsers == L"1" || (allUsers == L"2" && !perUserHint);
    cfg.needsElevation = allUsers == L"1" && GetProp(h, L"Privileged").empty() && !IsElevated();

    if (cfg.flow == Flow::Install)
    {
        std::wstring olderProductCode;
        cfg.oldVersion = FindOlderVersion(h, cfg.productVersion, &olderProductCode);
        cfg.oldVersionKnown = !cfg.oldVersion.empty();
        cfg.olderFound = olderProductCode;
        cfg.installDir = DefaultInstallDir(h, cfg, perMachine, olderProductCode);
        if (FileExists(res + L"pages.json"))
        {
            LoadPages(h, res, cfg, perMachine);
        }
    }

    if (!UiStart(cfg))
    {
        return ERROR_INSTALL_FAILURE; // fall back to the native dialogs
    }

    if (cfg.flow != Flow::None)
    {
        Choice choice;
        if (!UiPreflow(choice))
        {
            UiPostClose();
            UiJoin(3000);
            return ERROR_INSTALL_FAILURE;
        }

        if (choice.cancelled)
        {
            UiPostClose();
            UiJoin(3000);
            return ERROR_INSTALL_USEREXIT;
        }

        g_action = choice.action;
        if (cfg.flow == Flow::Install)
        {
            if (choice.dirChanged && !choice.installDir.empty())
            {
                std::wstring dir = choice.installDir;
                if (dir.back() != L'\\')
                {
                    dir.push_back(L'\\');
                }

                MsiSetPropertyW(h, L"INSTALLDIR", dir.c_str());
            }

            for (const auto& property : choice.properties)
            {
                MsiSetPropertyW(h, property.first.c_str(), property.second.c_str()); // an empty value removes the property
            }

            if (choice.featuresChosen)
            {
                ApplyFeatureChoice(h, choice);
            }
        }
        else if (cfg.flow == Flow::Maintenance)
        {
            if (choice.action == Action::Remove)
            {
                MsiSetPropertyW(h, L"REMOVE", L"ALL");
            }
            else
            {
                MsiSetPropertyW(h, L"REINSTALL", L"ALL");
                MsiSetPropertyW(h, L"REINSTALLMODE", L"vomus");
            }
        }
    }

    g_interactive = cfg.interactiveFinish;
    g_finishPosted = false;
    g_initialized = true;
    g_active = true;
    *level = INSTALLUILEVEL_NONE;
    return ERROR_SUCCESS;
}

// ---------------------------------------------------------------- message handling

bool RollingBack()
{
    std::lock_guard<std::mutex> g(State().lock);
    return State().rollingBack;
}

int OkOrCancel()
{
    return State().cancelRequested.load() && !RollingBack() ? IDCANCEL : IDOK;
}

void AddMessage(const std::wstring& text, bool failure)
{
    if (text.empty())
    {
        return;
    }

    std::lock_guard<std::mutex> g(State().lock);
    if (State().messages.size() < 200)
    {
        State().messages.push_back(text);
    }

    if (failure)
    {
        State().failText = text;
    }
}

std::wstring ListFields(MSIHANDLE rec)
{
    std::wstring list;
    const UINT count = MsiRecordGetFieldCount(rec);
    int lines = 0;
    for (UINT i = 1; i <= count && lines < 12; i++)
    {
        const std::wstring s = RecString(rec, i);
        if (s.empty() || s.find_first_not_of(L"0123456789") == std::wstring::npos)
        {
            continue;
        }

        if (list.find(s) != std::wstring::npos)
        {
            continue;
        }

        list += s + L"\n";
        lines++;
    }

    return list;
}

void FinalizeResult(bool haveCode, int code)
{
    Result r;
    bool reboot = false;
    {
        std::lock_guard<std::mutex> g(State().lock);
        if (State().result != Result::Pending)
        {
            return;
        }

        const bool cancel = State().cancelRequested.load();
        if (haveCode)
        {
            const bool success = code == 0 || code == 1 || code == 3010 || code == 1641;
            reboot = code == 3010 || code == 1641;
            r = success ? Result::Success : (code == ERROR_INSTALL_USEREXIT || cancel) ? Result::Cancelled : Result::Failed;
        }
        else
        {
            r = cancel ? Result::Cancelled : State().fatalSeen ? Result::Failed : Result::Success;
        }

        State().result = r;
        State().resultCode = haveCode ? code : (r == Result::Failed ? ERROR_INSTALL_FAILURE : 0);
        State().rebootNeeded = reboot;
        if (r == Result::Failed && State().failText.empty())
        {
            State().failText = L"Windows Installer error " + std::to_wstring(State().resultCode) + L".";
        }
    }

    if (r == Result::Success && !g_interactive)
    {
        UiPostClose();
    }
    else
    {
        g_finishPosted = true;
        UiPostFinish();
    }
}

int HandleMessage(UINT messageType, MSIHANDLE rec)
{
    if (!g_active)
    {
        return 0;
    }

    const UINT mt = messageType & 0xFF000000u;
    const UINT flags = messageType & 0x00FFFFFFu;

    switch (mt)
    {
    case INSTALLMESSAGE_FATALEXIT:
    {
        const std::wstring text = FormatRec(rec);
        {
            std::lock_guard<std::mutex> g(State().lock);
            State().fatalSeen = true;
        }

        AddMessage(text, true);
        return IDOK;
    }
    case INSTALLMESSAGE_ERROR:
    case INSTALLMESSAGE_WARNING:
    case INSTALLMESSAGE_USER:
    {
        std::wstring text = FormatRec(rec);
        if (text.empty())
        {
            const int code = RecInt(rec, 1);
            text = (mt == INSTALLMESSAGE_ERROR ? L"Error " : L"Message ") + std::to_wstring(code);
        }

        AddMessage(text, mt == INSTALLMESSAGE_ERROR);
        if ((flags & MB_TYPEMASK) == MB_OK)
        {
            return OkOrCancel(); // shown on the Finish page if it matters
        }

        const int answer = UiModal(ModalKind::MessageBox, flags & (MB_TYPEMASK | MB_ICONMASK | MB_DEFMASK), text);
        return answer;
    }
    case INSTALLMESSAGE_OUTOFDISKSPACE:
    {
        std::wstring text = FormatRec(rec);
        if (text.empty())
        {
            text = L"There is not enough free disk space to continue.";
        }

        AddMessage(text, true);
        return UiModal(ModalKind::MessageBox, (flags & (MB_TYPEMASK | MB_ICONMASK | MB_DEFMASK)) | MB_ICONWARNING, text);
    }
    case INSTALLMESSAGE_INFO:
        return OkOrCancel();
    case INSTALLMESSAGE_FILESINUSE:
        return UiModal(ModalKind::FilesInUse, 0, ListFields(rec));
    case INSTALLMESSAGE_RMFILESINUSE:
        return UiModal(ModalKind::RmFilesInUse, 0, ListFields(rec));
    case INSTALLMESSAGE_RESOLVESOURCE:
        return 0; // the engine must handle source resolution itself
    case INSTALLMESSAGE_ACTIONSTART:
    {
        std::wstring text = RecString(rec, 2);
        if (text.empty())
        {
            text = RecString(rec, 1);
        }

        while (!text.empty() && (text.back() == L'.' || text.back() == L' '))
        {
            text.pop_back();
        }

        {
            std::lock_guard<std::mutex> g(State().lock);
            State().actionTitle = text;
            State().actionDetail.clear();
            State().stepPercent = -1.0; // the bar goes back to the progress of the whole install
        }

        UiPostUpdate();
        return OkOrCancel();
    }
    case INSTALLMESSAGE_ACTIONDATA:
    {
        static DWORD lastFormat = 0;
        const DWORD now = GetTickCount();
        const bool format = now - lastFormat >= 40;
        std::wstring text;
        if (format)
        {
            lastFormat = now;
            text = FormatRec(rec);
        }

        // An Installo step says how far it is: fields 2 and 3 are "index of total", marked by field 4.
        double stepPercent = -2.0;
        if (MsiRecordGetFieldCount(rec) == 4 && RecString(rec, 4) == L"InstalloStepProgress")
        {
            const long index = RecInt(rec, 2), total = RecInt(rec, 3);
            if (total > 0 && index >= 0)
            {
                stepPercent = std::min(100.0, static_cast<double>(index) * 100.0 / static_cast<double>(total));
            }
        }

        {
            std::lock_guard<std::mutex> g(State().lock);
            State().tracker.OnActionData();
            if (stepPercent > -2.0)
            {
                State().stepPercent = stepPercent;
            }

            if (format)
            {
                State().actionDetail = text;
            }
        }

        UiPostUpdate();
        return OkOrCancel();
    }
    case INSTALLMESSAGE_PROGRESS:
    {
        const long sub = RecInt(rec, 1);
        const long f2 = RecInt(rec, 2), f3 = RecInt(rec, 3), f4 = RecInt(rec, 4);
        {
            std::lock_guard<std::mutex> g(State().lock);
            State().tracker.OnProgress(sub, f2, f3, f4);
            if (sub == 0)
            {
                State().rollingBack = (f3 == 1);
            }
        }

        UiPostUpdate();
        return OkOrCancel();
    }
    case INSTALLMESSAGE_COMMONDATA:
    {
        const int sub = RecInt(rec, 1);
        if (sub == 2)
        {
            std::lock_guard<std::mutex> g(State().lock);
            State().cancelVisible = RecInt(rec, 2) != 0;
            UiPostUpdate();
        }

        // Language (0) and Caption (1) need no action: the window uses ProductLanguage and ProductName.
        return IDOK;
    }
    case INSTALLMESSAGE_INITIALIZE:
    case INSTALLMESSAGE_TERMINATE:
    case INSTALLMESSAGE_SHOWDIALOG:
        return IDOK;
    case INSTALLMESSAGE_INSTALLSTART:
    {
        std::lock_guard<std::mutex> g(State().lock);
        State().installing = true;
        return IDOK;
    }
    case INSTALLMESSAGE_INSTALLEND:
    {
        // Record: [1] ProductName, [2] ProductCode, [3] return value (inferred from logs, verified by field presence).
        const int raw = MsiRecordGetInteger(rec, 3);
        FinalizeResult(raw != MSI_NULL_INTEGER, raw);
        return IDOK;
    }
    default:
        return 0;
    }
}

struct MsgCtx
{
    UINT type;
    MSIHANDLE rec;
    int result;
};

int DoShutdown()
{
    if (!g_initialized)
    {
        return 0;
    }

    g_active = false;
    if (State().result == Result::Pending)
    {
        FinalizeResult(false, 0);
    }

    if (g_finishPosted && g_interactive)
    {
        UiJoin(INFINITE); // the user closes the Finish page
    }
    else
    {
        UiPostClose();
        UiJoin(5000);
    }

    g_initialized = false;
    return 0;
}

// SEH guard: no C++ objects with destructors in these frames.
template <typename Ctx>
bool Guarded(void (*fn)(Ctx*), Ctx* ctx)
{
    __try
    {
        fn(ctx);
        return true;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        return false;
    }
}

void InitThunk(InitCtx* c)
{
    try
    {
        c->result = DoInitialize(c->h, c->res, c->level);
    }
    catch (...)
    {
        c->result = ERROR_INSTALL_FAILURE;
    }
}

void MsgThunk(MsgCtx* c)
{
    try
    {
        c->result = HandleMessage(c->type, c->rec);
    }
    catch (...)
    {
        c->result = 0;
    }
}

struct ShutCtx
{
    int result;
};

void ShutThunk(ShutCtx* c)
{
    try
    {
        c->result = DoShutdown();
    }
    catch (...)
    {
        c->result = 0;
    }
}

} // namespace
} // namespace eui

extern "C" int __stdcall InitializeEmbeddedUI(MSIHANDLE hInstall, LPCWSTR szResourcePath, LPDWORD pdwInternalUILevel)
{
    eui::InitCtx ctx{hInstall, szResourcePath, pdwInternalUILevel, ERROR_INSTALL_FAILURE};
    if (!eui::Guarded(&eui::InitThunk, &ctx))
    {
        // a crash in Init: make sure no half built UI stays behind, then let Windows Installer fall back
        eui::g_active = false;
        eui::UiPostClose();
        return ERROR_INSTALL_FAILURE;
    }

    if (ctx.result != ERROR_SUCCESS)
    {
        eui::g_active = false;
    }

    return ctx.result;
}

extern "C" int __stdcall EmbeddedUIHandler(UINT iMessageType, MSIHANDLE hRecord)
{
    eui::MsgCtx ctx{iMessageType, hRecord, 0};
    if (!eui::Guarded(&eui::MsgThunk, &ctx))
    {
        return 0;
    }

    return ctx.result;
}

extern "C" DWORD __stdcall ShutdownEmbeddedUI()
{
    eui::ShutCtx ctx{0};
    eui::Guarded(&eui::ShutThunk, &ctx);
    return 0;
}

#ifdef INSTALLO_EUI_PREVIEW
#ifdef _M_IX86
// a 32-bit __stdcall export is decorated (_PreviewEmbeddedUIW@16), which rundll32 does not find by its plain name
#pragma comment(linker, "/EXPORT:PreviewEmbeddedUIW=_PreviewEmbeddedUIW@16")
#endif
extern "C" __declspec(dllexport) void CALLBACK PreviewEmbeddedUIW(HWND, HINSTANCE, LPWSTR commandLine, int)
{
    eui::UiPreviewRun(commandLine);
}
#endif
