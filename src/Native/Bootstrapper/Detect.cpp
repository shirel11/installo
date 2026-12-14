// Installo bootstrapper: prerequisite detection (registry values, .NET shared frameworks, MSIX package families).
#include "Common.h"

#include <cstdlib>

#include <msi.h>
#include <setupapi.h>
#include <winsvc.h>

namespace bs
{
namespace
{

REGSAM ViewFlag(const std::wstring& view)
{
    if (view == L"64") return KEY_WOW64_64KEY;
    if (view == L"32") return KEY_WOW64_32KEY;
    return 0;
}

// Parses "v14.30.1.0" into up to four numbers; missing parts are 0.
void ParseVersion(const std::wstring& text, uint64_t out[4])
{
    out[0] = out[1] = out[2] = out[3] = 0;
    size_t i = 0;
    while (i < text.size() && !iswdigit(text[i]))
    {
        i++;
    }

    for (int part = 0; part < 4 && i < text.size(); part++)
    {
        uint64_t v = 0;
        while (i < text.size() && iswdigit(text[i]))
        {
            v = v * 10 + static_cast<uint64_t>(text[i] - L'0');
            i++;
        }

        out[part] = v;
        if (i < text.size() && text[i] == L'.')
        {
            i++;
        }
        else
        {
            break;
        }
    }
}

bool VersionAtLeast(const std::wstring& actual, const std::wstring& wanted)
{
    uint64_t a[4], w[4];
    ParseVersion(actual, a);
    ParseVersion(wanted, w);
    for (int i = 0; i < 4; i++)
    {
        if (a[i] != w[i])
        {
            return a[i] > w[i];
        }
    }

    return true;
}

HKEY HiveOf(const std::wstring& hive) { return hive == L"HKCU" ? HKEY_CURRENT_USER : HKEY_LOCAL_MACHINE; }

bool CheckRegistryValue(const Rule& r)
{
    HKEY key = nullptr;
    if (RegOpenKeyExW(HiveOf(r.hive), r.key.c_str(), 0, KEY_QUERY_VALUE | ViewFlag(r.view), &key) != ERROR_SUCCESS)
    {
        return false;
    }

    if (r.value.empty())
    {
        RegCloseKey(key); // no value name: the key itself is the evidence
        return true;
    }

    DWORD type = 0, size = 0;
    LONG rc = RegQueryValueExW(key, r.value.c_str(), nullptr, &type, nullptr, &size);
    bool result = false;
    if (rc == ERROR_SUCCESS)
    {
        if (r.op == L"exists")
        {
            result = true;
        }
        else if (type == REG_DWORD && size == sizeof(DWORD))
        {
            DWORD v = 0;
            RegQueryValueExW(key, r.value.c_str(), nullptr, nullptr, reinterpret_cast<LPBYTE>(&v), &size);
            const unsigned long long wanted = _wcstoui64(r.data.c_str(), nullptr, 10);
            result = (r.op == L"dwordEquals" || r.op == L"stringEquals") ? v == wanted : r.op == L"dwordAtLeast" ? v >= wanted : false;
        }
        else if (type == REG_SZ || type == REG_EXPAND_SZ)
        {
            std::wstring text(size / sizeof(wchar_t) + 1, L'\0');
            DWORD bytes = static_cast<DWORD>(text.size() * sizeof(wchar_t));
            if (RegQueryValueExW(key, r.value.c_str(), nullptr, nullptr, reinterpret_cast<LPBYTE>(text.data()), &bytes) == ERROR_SUCCESS)
            {
                text.resize(wcslen(text.c_str()));
                if (r.op == L"versionAtLeast")
                {
                    result = !text.empty() && VersionAtLeast(text, r.data);
                }
                else if (r.op == L"stringEquals")
                {
                    result = EqualsNoCase(text, r.data);
                }
                else if (r.op == L"exists")
                {
                    result = true;
                }
                else if (r.op == L"dwordEquals")
                {
                    result = _wcstoui64(text.c_str(), nullptr, 10) == _wcstoui64(r.data.c_str(), nullptr, 10);
                }
            }
        }
    }

    RegCloseKey(key);
    return result;
}

std::wstring EnvVar(const wchar_t* name)
{
    wchar_t buf[MAX_PATH * 2];
    const DWORD n = GetEnvironmentVariableW(name, buf, _countof(buf));
    return n > 0 && n < _countof(buf) ? std::wstring(buf, n) : std::wstring();
}

bool MajorMatches(const std::wstring& version, int major)
{
    return version.compare(0, std::to_wstring(major).size() + 1, std::to_wstring(major) + L".") == 0;
}

bool CheckDotnet(const Rule& r)
{
    // 1. Registry written by the installers: SOFTWARE\dotnet\Setup\InstalledVersions\<arch>\sharedfx\<framework>, value names are versions.
    {
        HKEY key = nullptr;
        const std::wstring path = L"SOFTWARE\\dotnet\\Setup\\InstalledVersions\\" + r.arch + L"\\sharedfx\\" + r.framework;
        const REGSAM view = r.arch == L"x86" ? KEY_WOW64_32KEY : KEY_WOW64_64KEY;
        if (RegOpenKeyExW(HKEY_LOCAL_MACHINE, path.c_str(), 0, KEY_QUERY_VALUE | view, &key) == ERROR_SUCCESS)
        {
            for (DWORD i = 0;; i++)
            {
                wchar_t name[128];
                DWORD len = _countof(name);
                if (RegEnumValueW(key, i, name, &len, nullptr, nullptr, nullptr, nullptr) != ERROR_SUCCESS)
                {
                    break;
                }

                if (MajorMatches(name, r.major))
                {
                    RegCloseKey(key);
                    return true;
                }
            }

            RegCloseKey(key);
        }
    }

    // 2. Folder layout documented on Learn: <Program Files>\dotnet\shared\<framework>\<version>.
    std::vector<std::wstring> roots;
    if (r.arch == L"x86")
    {
        const std::wstring x86 = EnvVar(L"ProgramFiles(x86)");
        roots.push_back((x86.empty() ? EnvVar(L"ProgramFiles") : x86) + L"\\dotnet");
    }
    else
    {
        const std::wstring native = EnvVar(L"ProgramW6432");
        const std::wstring root = (native.empty() ? EnvVar(L"ProgramFiles") : native) + L"\\dotnet";
        roots.push_back(root);
        if (r.arch == L"x64")
        {
            roots.push_back(root + L"\\x64"); // x64 runtime on an ARM64 machine
        }
    }

    for (const auto& root : roots)
    {
        WIN32_FIND_DATAW fd;
        HANDLE h = FindFirstFileExW((root + L"\\shared\\" + r.framework + L"\\*").c_str(), FindExInfoBasic, &fd, FindExSearchNameMatch, nullptr, 0);
        if (h == INVALID_HANDLE_VALUE)
        {
            continue;
        }

        bool found = false;
        do
        {
            if ((fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) && MajorMatches(fd.cFileName, r.major))
            {
                found = true;
            }
        } while (!found && FindNextFileW(h, &fd));

        FindClose(h);
        if (found)
        {
            return true;
        }
    }

    return false;
}

bool CheckAppx(const Rule& r)
{
    using Fn = LONG(WINAPI*)(PCWSTR, UINT32*, PWSTR*, UINT32*, PWSTR);
    static const Fn fn = reinterpret_cast<Fn>(GetProcAddress(GetModuleHandleW(L"kernel32.dll"), "GetPackagesByPackageFamily"));
    if (!fn)
    {
        return false;
    }

    UINT32 count = 0, chars = 0;
    const LONG rc = fn(r.packageFamily.c_str(), &count, nullptr, &chars, nullptr);
    return rc == ERROR_INSUFFICIENT_BUFFER || (rc == ERROR_SUCCESS && count > 0);
}

// ---- folder tokens, file, MSI product, service and driver rules

std::wstring WindowsDir()
{
    wchar_t dir[MAX_PATH];
    const UINT n = GetWindowsDirectoryW(dir, _countof(dir));
    return std::wstring(dir, n);
}

bool IsWow64()
{
    BOOL wow = FALSE;
    IsWow64Process(GetCurrentProcess(), &wow);
    return wow != FALSE;
}

std::wstring FirstEnv(std::initializer_list<const wchar_t*> names)
{
    for (const wchar_t* n : names)
    {
        const std::wstring v = EnvVar(n);
        if (!v.empty()) return v;
    }

    return L"";
}

// Windows Installer style folder tokens, for example [ProgramFiles64Folder]. Folders end with a backslash.
std::wstring FolderToken(const std::wstring& name)
{
    std::wstring dir;
    if (name == L"ProgramFilesFolder") dir = FirstEnv({L"ProgramFiles(x86)", L"ProgramFiles"});
    else if (name == L"ProgramFiles64Folder") dir = FirstEnv({L"ProgramW6432", L"ProgramFiles"});
    else if (name == L"CommonFilesFolder") dir = FirstEnv({L"CommonProgramFiles(x86)", L"CommonProgramFiles"});
    else if (name == L"CommonFiles64Folder") dir = FirstEnv({L"CommonProgramW6432", L"CommonProgramFiles"});
    else if (name == L"WindowsFolder") dir = WindowsDir();
    else if (name == L"System64Folder") dir = WindowsDir() + (IsWow64() ? L"\\Sysnative" : L"\\System32");
    else if (name == L"SystemFolder")
    {
        wchar_t buf[MAX_PATH];
        const UINT n = GetSystemWow64DirectoryW(buf, _countof(buf));
        dir = n ? std::wstring(buf, n) : WindowsDir() + L"\\System32";
    }
    else if (name == L"CommonAppDataFolder") dir = EnvVar(L"ProgramData");
    else if (name == L"AppDataFolder") dir = EnvVar(L"APPDATA");
    else if (name == L"LocalAppDataFolder") dir = EnvVar(L"LOCALAPPDATA");
    else if (name == L"TempFolder") dir = EnvVar(L"TEMP");
    else return L"[" + name + L"]";
    return dir.empty() || dir.back() == L'\\' ? dir : dir + L"\\";
}

std::wstring ExpandPath(const std::wstring& input)
{
    std::wstring out;
    for (size_t i = 0; i < input.size();)
    {
        const size_t close = input[i] == L'[' ? input.find(L']', i) : std::wstring::npos;
        if (close != std::wstring::npos)
        {
            out += FolderToken(input.substr(i + 1, close - i - 1));
            i = close + 1;
        }
        else
        {
            out.push_back(input[i++]);
        }
    }

    wchar_t buf[MAX_PATH * 2];
    const DWORD n = ExpandEnvironmentStringsW(out.c_str(), buf, _countof(buf));
    return n > 0 && n <= _countof(buf) ? std::wstring(buf, n - 1) : out;
}

std::wstring VersionOfFile(const std::wstring& path)
{
    DWORD handle = 0;
    const DWORD size = GetFileVersionInfoSizeW(path.c_str(), &handle);
    if (!size) return L"";
    std::vector<unsigned char> data(size);
    if (!GetFileVersionInfoW(path.c_str(), 0, size, data.data())) return L"";
    VS_FIXEDFILEINFO* info = nullptr;
    UINT len = 0;
    if (!VerQueryValueW(data.data(), L"\\", reinterpret_cast<LPVOID*>(&info), &len) || !info || len < sizeof(VS_FIXEDFILEINFO)) return L"";
    return Format(L"%u.%u.%u.%u", HIWORD(info->dwFileVersionMS), LOWORD(info->dwFileVersionMS), HIWORD(info->dwFileVersionLS), LOWORD(info->dwFileVersionLS));
}

bool CheckFile(const Rule& r)
{
    const std::wstring path = ExpandPath(r.path);
    const DWORD attr = GetFileAttributesW(path.c_str());
    if (attr == INVALID_FILE_ATTRIBUTES || (attr & FILE_ATTRIBUTE_DIRECTORY)) return false;
    if (r.minVersion.empty()) return true;
    const std::wstring v = VersionOfFile(path);
    return !v.empty() && VersionAtLeast(v, r.minVersion);
}

bool CheckMsiProduct(const Rule& r)
{
    auto versionOk = [&](const wchar_t* product)
    {
        if (r.minVersion.empty()) return true;
        wchar_t version[64];
        DWORD len = _countof(version);
        return MsiGetProductInfoW(product, INSTALLPROPERTY_VERSIONSTRING, version, &len) == ERROR_SUCCESS && VersionAtLeast(version, r.minVersion);
    };

    if (!r.productCode.empty())
    {
        return MsiQueryProductStateW(r.productCode.c_str()) == INSTALLSTATE_DEFAULT && versionOk(r.productCode.c_str());
    }

    wchar_t product[39];
    for (DWORD i = 0; MsiEnumRelatedProductsW(r.upgradeCode.c_str(), 0, i, product) == ERROR_SUCCESS; i++)
    {
        if (versionOk(product)) return true;
    }

    return false;
}

bool CheckService(const Rule& r)
{
    SC_HANDLE scm = OpenSCManagerW(nullptr, nullptr, SC_MANAGER_CONNECT);
    if (!scm) return false;
    bool ok = false;
    if (SC_HANDLE svc = OpenServiceW(scm, r.serviceName.c_str(), SERVICE_QUERY_STATUS))
    {
        SERVICE_STATUS status{};
        ok = r.state != L"running" || (QueryServiceStatus(svc, &status) && status.dwCurrentState == SERVICE_RUNNING);
        CloseServiceHandle(svc);
    }

    CloseServiceHandle(scm);
    return ok;
}

// Driver Store lookup through documented SetupAPI calls (not by parsing pnputil output, which is localized): every package
// that is installed from a third party .inf is published as <windows>\INF\oemNN.inf. SetupQueryInfOriginalFileInformation gives the
// name the package had when it was added and DriverVer in [Version] gives its version.
bool CheckDriver(const Rule& r)
{
    const std::wstring dir = WindowsDir() + L"\\INF\\";
    WIN32_FIND_DATAW fd;
    HANDLE h = FindFirstFileExW((dir + L"oem*.inf").c_str(), FindExInfoBasic, &fd, FindExSearchNameMatch, nullptr, 0);
    if (h == INVALID_HANDLE_VALUE) return false;
    bool found = false;
    do
    {
        const std::wstring path = dir + fd.cFileName;
        DWORD size = 0;
        SetupGetInfInformationW(path.c_str(), INFINFO_INF_NAME_IS_ABSOLUTE, nullptr, 0, &size);
        if (!size) continue;
        std::vector<unsigned char> buf(size);
        auto* info = reinterpret_cast<PSP_INF_INFORMATION>(buf.data());
        if (!SetupGetInfInformationW(path.c_str(), INFINFO_INF_NAME_IS_ABSOLUTE, info, size, nullptr)) continue;
        SP_ORIGINAL_FILE_INFO_W original{};
        original.cbSize = sizeof(original);
        if (!SetupQueryInfOriginalFileInformationW(info, 0, nullptr, &original) || !EqualsNoCase(original.OriginalInfName, r.inf)) continue;
        if (r.minVersion.empty())
        {
            found = true;
            break;
        }

        wchar_t value[128] = {};
        DWORD needed = 0;
        if (SetupQueryInfVersionInformationW(info, 0, L"DriverVer", value, _countof(value), &needed))
        {
            const wchar_t* comma = wcschr(value, L',');
            found = comma && VersionAtLeast(comma + 1, r.minVersion);
        }
    } while (!found && FindNextFileW(h, &fd));

    FindClose(h);
    return found;
}

} // namespace

static std::wstring Describe(const Rule& r)
{
    if (r.type == L"registryValue")
    {
        std::wstring s = (r.hive.empty() ? L"HKLM" : r.hive) + L"\\" + r.key + (r.value.empty() ? L"" : L"\\" + r.value);
        if (r.op == L"versionAtLeast") s += L" >= " + r.data;
        else if (r.op == L"stringEquals") s += L" = " + r.data;
        return s;
    }

    if (r.type == L"dotnetSharedFramework") return Format(L"%s %d.x (%s)", r.framework.c_str(), r.major, r.arch.c_str());
    if (r.type == L"appxPackageFamily") return L"package " + r.packageFamily;
    if (r.type == L"file") return L"file " + r.path + (r.minVersion.empty() ? L"" : L" >= " + r.minVersion);
    if (r.type == L"msiProduct") return L"MSI product " + (r.productCode.empty() ? r.upgradeCode : r.productCode) + (r.minVersion.empty() ? L"" : L" >= " + r.minVersion);
    if (r.type == L"service") return L"service " + r.serviceName + L" (" + (r.state.empty() ? L"exists" : r.state) + L")";
    if (r.type == L"driver") return L"driver " + r.inf + (r.minVersion.empty() ? L"" : L" >= " + r.minVersion);
    return r.type;
}

bool IsInstalled(const Prereq& p, std::wstring* failed)
{
    if (p.rules.empty())
    {
        return false;
    }

    bool all = true, any = false;
    std::wstring missing;
    for (const auto& r : p.rules)
    {
        bool ok = false;
        if (r.type == L"registryValue") ok = CheckRegistryValue(r);
        else if (r.type == L"dotnetSharedFramework") ok = CheckDotnet(r);
        else if (r.type == L"appxPackageFamily") ok = CheckAppx(r);
        else if (r.type == L"file") ok = CheckFile(r);
        else if (r.type == L"msiProduct") ok = CheckMsiProduct(r);
        else if (r.type == L"service") ok = CheckService(r);
        else if (r.type == L"driver") ok = CheckDriver(r);
        Log(L"detect %s: rule %s -> %s", p.id.c_str(), r.type.c_str(), ok ? L"true" : L"false");
        all = all && ok;
        any = any || ok;
        if (!ok)
        {
            missing += (missing.empty() ? L"" : L"; ") + Describe(r);
        }
    }

    const bool result = p.matchAny ? any : all;
    if (failed)
    {
        *failed = result ? L"" : missing;
    }

    return result;
}

} // namespace bs
