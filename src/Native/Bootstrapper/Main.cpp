// Installo bootstrapper (setup.exe): entry point, command line, elevation contract.
//
// Command line:  /quiet (/q)  /passive  /norestart  /log <file>  /layout <dir>  PROPERTY=value (passed to msiexec)
// Internal:      /elevated /autostart /skip=<id,id>  (second, elevated instance started by the first one)
// Developer:     /preview page=... (only in a build made with build-native.ps1 -Preview, see Preview.cpp)
// Exit code:     the MSI exit code, or the first failing prerequisite's code; 3010 when only a restart is pending.
#include "Common.h"

#include <shellapi.h>

namespace bs
{
namespace
{

bool IsPropertyName(const std::wstring& s)
{
    if (s.empty() || !(iswalpha(s[0]) || s[0] == L'_'))
    {
        return false;
    }

    for (wchar_t c : s)
    {
        if (!(iswalnum(c) || c == L'_' || c == L'.'))
        {
            return false;
        }
    }

    return true;
}

std::vector<std::wstring> Split(const std::wstring& s, wchar_t sep)
{
    std::vector<std::wstring> out;
    size_t start = 0;
    while (start <= s.size())
    {
        const size_t at = s.find(sep, start);
        out.push_back(s.substr(start, at == std::wstring::npos ? std::wstring::npos : at - start));
        if (at == std::wstring::npos) break;
        start = at + 1;
    }

    return out;
}

} // namespace

Options ParseCommandLine()
{
    Options o;
    int argc = 0;
    LPWSTR* argv = CommandLineToArgvW(GetCommandLineW(), &argc);
    if (!argv)
    {
        return o;
    }

#ifdef INSTALLO_BS_PREVIEW
    for (int i = 1; i < argc; i++)
    {
        if (Lower(argv[i]) == L"/preview")
        {
            o.preview = true;
        }
    }

    if (o.preview)
    {
        for (int i = 1; i < argc; i++)
        {
            const std::wstring arg = argv[i];
            const size_t eq = arg.find(L'=');
            if (eq != std::wstring::npos && arg[0] != L'/')
            {
                o.previewArgs.emplace_back(Lower(arg.substr(0, eq)), arg.substr(eq + 1));
            }
        }

        LocalFree(argv);
        return o;
    }
#endif

    for (int i = 1; i < argc; i++)
    {
        const std::wstring arg = argv[i];
        const bool flag = !arg.empty() && (arg[0] == L'/' || arg[0] == L'-');
        const std::wstring name = Lower(flag ? arg.substr(arg[0] == L'-' && arg.size() > 1 && arg[1] == L'-' ? 2 : 1) : arg);
        if (flag && (name == L"quiet" || name == L"q" || name == L"qn")) o.quiet = true;
        else if (flag && name == L"passive") o.passive = true;
        else if (flag && name == L"norestart") o.norestart = true;
        else if (flag && name == L"elevated") o.elevated = true;
        else if (flag && name == L"autostart") o.autostart = true;
        else if (flag && (name == L"?" || name == L"help" || name == L"h")) o.help = true;
        else if (flag && name == L"log" && i + 1 < argc) o.logFile = argv[++i];
        else if (flag && name == L"layout" && i + 1 < argc) o.layoutDir = argv[++i];
        else if (flag && name.compare(0, 5, L"skip=") == 0)
        {
            for (const auto& id : Split(arg.substr(arg.find(L'=') + 1), L','))
            {
                if (!id.empty()) o.skip.push_back(id);
            }
        }
        else if (!flag)
        {
            const size_t eq = arg.find(L'=');
            if (eq == std::wstring::npos || !IsPropertyName(arg.substr(0, eq)))
            {
                o.error = L"Unknown argument: " + arg;
                o.errorArg = arg;
                break;
            }

            o.properties.emplace_back(arg.substr(0, eq), arg.substr(eq + 1));
        }
        else
        {
            o.error = L"Unknown or incomplete option: " + arg;
            o.errorArg = arg;
            o.errorIncomplete = true;
            break;
        }
    }

    LocalFree(argv);
    return o;
}

uint32_t RelaunchElevated(const Engine& engine, bool& denied, const std::function<void()>& started)
{
    denied = false;
    // Everything after the program name is forwarded unchanged, then the internal contract options are added.
    std::wstring tail = GetCommandLineW();
    if (!tail.empty() && tail[0] == L'"')
    {
        const size_t close = tail.find(L'"', 1);
        tail = close == std::wstring::npos ? L"" : tail.substr(close + 1);
    }
    else
    {
        const size_t space = tail.find(L' ');
        tail = space == std::wstring::npos ? L"" : tail.substr(space);
    }

    std::wstring skip;
    for (const auto& p : engine.manifest.prereqs)
    {
        if (!p.selected)
        {
            skip += (skip.empty() ? L"" : L",") + p.id;
        }
    }

    std::wstring params = tail + L" /elevated /autostart";
    if (!skip.empty()) params += L" /skip=" + skip;
    if (!LogPath().empty()) params += L" /log \"" + LogPath() + L"\"";
    Log(L"starting an elevated instance: %s", params.c_str());

    const std::wstring self = SelfPath();
    SHELLEXECUTEINFOW sei{sizeof(sei)};
    sei.fMask = SEE_MASK_NOCLOSEPROCESS | SEE_MASK_NOASYNC;
    sei.lpVerb = L"runas";
    sei.lpFile = self.c_str();
    sei.lpParameters = params.c_str();
    sei.nShow = SW_SHOWNORMAL;
    if (!ShellExecuteExW(&sei) || !sei.hProcess)
    {
        const DWORD err = GetLastError();
        Log(L"elevation failed (%lu)", err);
        denied = true;
        return err == ERROR_CANCELLED ? kExitUserCancel : kExitFailure;
    }

    if (started) started();
    for (;;)
    {
        const DWORD r = MsgWaitForMultipleObjects(1, &sei.hProcess, FALSE, INFINITE, QS_ALLINPUT);
        if (r == WAIT_OBJECT_0)
        {
            break;
        }

        MSG msg;
        while (PeekMessageW(&msg, nullptr, 0, 0, PM_REMOVE))
        {
            TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }
    }

    DWORD code = 0;
    GetExitCodeProcess(sei.hProcess, &code);
    CloseHandle(sei.hProcess);
    Log(L"elevated instance exit code %lu", code);
    return code;
}

bool RestartComputer()
{
    HANDLE token = nullptr;
    if (OpenProcessToken(GetCurrentProcess(), TOKEN_ADJUST_PRIVILEGES | TOKEN_QUERY, &token))
    {
        TOKEN_PRIVILEGES tp{};
        tp.PrivilegeCount = 1;
        tp.Privileges[0].Attributes = SE_PRIVILEGE_ENABLED;
        if (LookupPrivilegeValueW(nullptr, SE_SHUTDOWN_NAME, &tp.Privileges[0].Luid))
        {
            AdjustTokenPrivileges(token, FALSE, &tp, 0, nullptr, nullptr);
        }

        CloseHandle(token);
    }

    return ExitWindowsEx(EWX_REBOOT, SHTDN_REASON_MAJOR_APPLICATION | SHTDN_REASON_MINOR_INSTALLATION | SHTDN_REASON_FLAG_PLANNED) != 0;
}

} // namespace bs

int WINAPI wWinMain(HINSTANCE, HINSTANCE, LPWSTR, int)
{
    // First thing: only System32 is searched for DLLs, so a DLL planted next to setup.exe (for example in Downloads) is never loaded.
    SetDefaultDllDirectories(LOAD_LIBRARY_SEARCH_SYSTEM32);
    SetDllDirectoryW(L"");
    HeapSetInformation(nullptr, HeapEnableTerminationOnCorruption, nullptr, 0);

    using namespace bs;
    Options options = ParseCommandLine();
#ifdef INSTALLO_BS_PREVIEW
    if (options.preview)
    {
        return RunPreview(options);
    }
#endif

    Engine engine;
    engine.container = std::make_unique<Container>();
    std::wstring error;
    Json root;
    std::string manifestBytes;
    const bool bundleOk = engine.container->Open(SelfPath(), error) && engine.container->ManifestEntry() != nullptr
        && engine.container->ReadAll(*engine.container->ManifestEntry(), manifestBytes, error)
        && ParseJson(manifestBytes, root, error) && LoadManifest(root, engine.manifest, error);
    if (!bundleOk)
    {
        if (error.empty()) error = L"The bundle manifest was not found.";
        if (!options.quiet)
        {
            // No manifest, so no product language: follow the Windows display language (the technical detail stays English).
            SetLanguage((GetUserDefaultUILanguage() & 0x3FF) == 0x0D);
            MessageBoxW(nullptr, (std::wstring(Tr(Str::NotBundle)) + L"\n\n" + error).c_str(), Tr(Str::SetupSuffix), MB_OK | MB_ICONERROR | MessageBoxDirection());
        }

        return static_cast<int>(kExitFailure);
    }

    Manifest& m = engine.manifest;
    SetLanguage(m.hebrew);
    const std::wstring base = SanitizeFileName(m.productName);
    wchar_t temp[MAX_PATH + 2];
    const DWORD tn = GetTempPathW(_countof(temp), temp);
    const std::wstring defaultLog = std::wstring(temp, tn < _countof(temp) ? tn : 0) + base + L"-setup-" + Timestamp() + L".log";
    LogOpen(options.logFile.empty() ? defaultLog : options.logFile);
    if (options.logFile.empty())
    {
        options.logFile = LogPath();
    }

    Log(L"Installo setup for %s %s (%s), elevated=%d", m.productName.c_str(), m.productVersion.c_str(), m.platform.c_str(), IsElevated() ? 1 : 0);
    Log(L"command line: %s", GetCommandLineW());
    if (!options.error.empty())
    {
        Log(L"invalid command line: %s", options.error.c_str());
        if (!options.quiet)
        {
            const std::wstring what = Trf(options.errorIncomplete ? Str::UnknownOption : Str::UnknownArgument, {options.errorArg});
            MessageBoxW(nullptr, (what + L"\n\n" + Tr(Str::Usage)).c_str(), (Isolate(m.productName) + L" " + Tr(Str::SetupSuffix)).c_str(),
                        MB_OK | MB_ICONERROR | MessageBoxDirection());
        }

        return static_cast<int>(kExitBadCommandLine);
    }

    if (options.help)
    {
        MessageBoxW(nullptr, Tr(Str::Usage), (Isolate(m.productName) + L" " + Tr(Str::SetupSuffix)).c_str(), MB_OK | MB_ICONINFORMATION | MessageBoxDirection());
        return 0;
    }

    engine.options = options;
    engine.DetectAll();
    for (auto& p : m.prereqs)
    {
        for (const auto& id : options.skip)
        {
            if (EqualsNoCase(id, p.id)) p.selected = false;
        }
    }

    if (!options.layoutDir.empty())
    {
        const uint32_t code = engine.Layout();
        Log(L"exit %lu", code);
        return static_cast<int>(code);
    }

    if (options.quiet)
    {
        uint32_t code;
        if (engine.NeedsElevation())
        {
            bool denied = false;
            code = RelaunchElevated(engine, denied);
        }
        else
        {
            code = engine.Run();
        }

        Log(L"exit %lu", code);
        return static_cast<int>(code);
    }

    const int code = RunUi(engine, options.autostart || options.passive);
    Log(L"exit %d", code);
    return code;
}
