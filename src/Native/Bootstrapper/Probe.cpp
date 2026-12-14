// Installo bootstrapper: the real machine behind the detection rules (registry, files, MSI products, services, drivers, .NET, MSIX).
// The rule logic itself is in Detect.cpp, so it can be tested with fake probes (SelfTest.cpp).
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

HKEY HiveOf(const std::wstring& hive) { return hive == L"HKCU" ? HKEY_CURRENT_USER : HKEY_LOCAL_MACHINE; }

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

bool CheckDotnet(const std::wstring& framework, int major, const std::wstring& arch)
{
    // 1. Registry written by the installers: SOFTWARE\dotnet\Setup\InstalledVersions\<arch>\sharedfx\<framework>, value names are versions.
    {
        HKEY key = nullptr;
        const std::wstring path = L"SOFTWARE\\dotnet\\Setup\\InstalledVersions\\" + arch + L"\\sharedfx\\" + framework;
        const REGSAM view = arch == L"x86" ? KEY_WOW64_32KEY : KEY_WOW64_64KEY;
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

                if (MajorMatches(name, major))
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
    if (arch == L"x86")
    {
        const std::wstring x86 = EnvVar(L"ProgramFiles(x86)");
        roots.push_back((x86.empty() ? EnvVar(L"ProgramFiles") : x86) + L"\\dotnet");
    }
    else
    {
        const std::wstring native = EnvVar(L"ProgramW6432");
        const std::wstring root = (native.empty() ? EnvVar(L"ProgramFiles") : native) + L"\\dotnet";
        roots.push_back(root);
        if (arch == L"x64")
        {
            roots.push_back(root + L"\\x64"); // x64 runtime on an ARM64 machine
        }
    }

    for (const auto& root : roots)
    {
        WIN32_FIND_DATAW fd;
        HANDLE h = FindFirstFileExW((root + L"\\shared\\" + framework + L"\\*").c_str(), FindExInfoBasic, &fd, FindExSearchNameMatch, nullptr, 0);
        if (h == INVALID_HANDLE_VALUE)
        {
            continue;
        }

        bool found = false;
        do
        {
            if ((fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) && MajorMatches(fd.cFileName, major))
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

bool CheckAppx(const std::wstring& packageFamily)
{
    using Fn = LONG(WINAPI*)(PCWSTR, UINT32*, PWSTR*, UINT32*, PWSTR);
    static const Fn fn = reinterpret_cast<Fn>(GetProcAddress(GetModuleHandleW(L"kernel32.dll"), "GetPackagesByPackageFamily"));
    if (!fn)
    {
        return false;
    }

    UINT32 count = 0, chars = 0;
    const LONG rc = fn(packageFamily.c_str(), &count, nullptr, &chars, nullptr);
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


class SystemProbeImpl final : public IProbe
{
public:
    bool RegistryKeyExists(const std::wstring& hive, const std::wstring& view, const std::wstring& key) const override
    {
        HKEY k = nullptr;
        if (RegOpenKeyExW(HiveOf(hive), key.c_str(), 0, KEY_QUERY_VALUE | ViewFlag(view), &k) != ERROR_SUCCESS)
        {
            return false;
        }

        RegCloseKey(k);
        return true;
    }

    bool RegistryValue(const std::wstring& hive, const std::wstring& view, const std::wstring& key, const std::wstring& value, std::wstring& text) const override
    {
        text.clear();
        HKEY k = nullptr;
        if (RegOpenKeyExW(HiveOf(hive), key.c_str(), 0, KEY_QUERY_VALUE | ViewFlag(view), &k) != ERROR_SUCCESS)
        {
            return false;
        }

        DWORD type = 0, size = 0;
        bool exists = RegQueryValueExW(k, value.c_str(), nullptr, &type, nullptr, &size) == ERROR_SUCCESS;
        if (exists && type == REG_DWORD && size == sizeof(DWORD))
        {
            DWORD v = 0;
            if (RegQueryValueExW(k, value.c_str(), nullptr, nullptr, reinterpret_cast<LPBYTE>(&v), &size) == ERROR_SUCCESS)
            {
                text = std::to_wstring(v);
            }
        }
        else if (exists && (type == REG_SZ || type == REG_EXPAND_SZ))
        {
            std::wstring buf(size / sizeof(wchar_t) + 1, L'\0');
            DWORD bytes = static_cast<DWORD>(buf.size() * sizeof(wchar_t));
            if (RegQueryValueExW(k, value.c_str(), nullptr, nullptr, reinterpret_cast<LPBYTE>(buf.data()), &bytes) == ERROR_SUCCESS)
            {
                text.assign(buf.c_str());
            }
        }

        RegCloseKey(k);
        return exists;
    }

    bool FileVersion(const std::wstring& rawPath, std::wstring& version) const override
    {
        const std::wstring path = ExpandPath(rawPath);
        const DWORD attr = GetFileAttributesW(path.c_str());
        if (attr == INVALID_FILE_ATTRIBUTES || (attr & FILE_ATTRIBUTE_DIRECTORY))
        {
            return false;
        }

        version = VersionOfFile(path);
        return true;
    }

    std::vector<std::wstring> MsiProductVersions(const std::wstring& productCode, const std::wstring& upgradeCode) const override
    {
        std::vector<std::wstring> versions;
        auto versionOf = [](const wchar_t* product)
        {
            wchar_t version[64];
            DWORD len = _countof(version);
            return MsiGetProductInfoW(product, INSTALLPROPERTY_VERSIONSTRING, version, &len) == ERROR_SUCCESS ? std::wstring(version) : std::wstring();
        };

        if (!productCode.empty())
        {
            if (MsiQueryProductStateW(productCode.c_str()) == INSTALLSTATE_DEFAULT) versions.push_back(versionOf(productCode.c_str()));
            return versions;
        }

        wchar_t product[39];
        for (DWORD i = 0; MsiEnumRelatedProductsW(upgradeCode.c_str(), 0, i, product) == ERROR_SUCCESS; i++)
        {
            versions.push_back(versionOf(product));
        }

        return versions;
    }

    bool ServiceState(const std::wstring& name, std::wstring& state) const override
    {
        SC_HANDLE scm = OpenSCManagerW(nullptr, nullptr, SC_MANAGER_CONNECT);
        if (!scm) return false;
        bool exists = false;
        if (SC_HANDLE svc = OpenServiceW(scm, name.c_str(), SERVICE_QUERY_STATUS))
        {
            SERVICE_STATUS status{};
            exists = true;
            state = QueryServiceStatus(svc, &status) && status.dwCurrentState == SERVICE_RUNNING ? L"running" : L"stopped";
            CloseServiceHandle(svc);
        }

        CloseServiceHandle(scm);
        return exists;
    }

    // Driver Store lookup through documented SetupAPI calls (not by parsing pnputil output, which is localized): every package
    // that is installed from a third party .inf is published as <windows>\INF\oemNN.inf. SetupQueryInfOriginalFileInformation gives the
    // name the package had when it was added and DriverVer in [Version] gives its version.
    std::vector<std::wstring> DriverVersions(const std::wstring& inf) const override
    {
        std::vector<std::wstring> versions;
        const std::wstring dir = WindowsDir() + L"\\INF\\";
        WIN32_FIND_DATAW fd;
        HANDLE h = FindFirstFileExW((dir + L"oem*.inf").c_str(), FindExInfoBasic, &fd, FindExSearchNameMatch, nullptr, 0);
        if (h == INVALID_HANDLE_VALUE) return versions;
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
            if (!SetupQueryInfOriginalFileInformationW(info, 0, nullptr, &original) || !EqualsNoCase(original.OriginalInfName, inf)) continue;
            wchar_t value[128] = {};
            DWORD needed = 0;
            const wchar_t* comma = nullptr;
            if (SetupQueryInfVersionInformationW(info, 0, L"DriverVer", value, _countof(value), &needed)) comma = wcschr(value, L',');
            versions.push_back(comma ? std::wstring(comma + 1) : std::wstring());
        } while (FindNextFileW(h, &fd));

        FindClose(h);
        return versions;
    }

    bool DotnetShared(const std::wstring& framework, int major, const std::wstring& arch) const override { return CheckDotnet(framework, major, arch); }
    bool AppxInstalled(const std::wstring& packageFamily) const override { return CheckAppx(packageFamily); }
};

} // namespace

const IProbe& SystemProbe()
{
    static const SystemProbeImpl probe;
    return probe;
}

} // namespace bs
