// Installo bootstrapper (setup.exe): entry point, command line, elevation contract.
//
// Command line:  /quiet (/q)  /passive  /norestart  /log <file>  /layout <dir>  PROPERTY=value (passed to msiexec)
//                /uninstall  /repair  (a bundle with a chain: what Apps & Features runs)
// Internal:      /elevated /autostart /skip=<id,id> /logtoken <hex> /keep=<id,id> (an upgrade: chain ids the newer bundle still owns)  (second, elevated instance started by the first one)
//                The elevated instance ignores /log: it writes its logs into a protected folder named by the token, and the unelevated first
//                instance (which waits for it) copies them to the requested /log location as the user.
// Developer:     /preview page=... (only in a build made with build-native.ps1 -Preview, see Preview.cpp)
// Exit code:     the MSI exit code, or the first failing prerequisite's code; 3010 when only a restart is pending.
#include "Common.h"

#include <sddl.h>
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

// The folder where the elevated instance leaves its logs for the unelevated parent: created here (CreateDirectory never reuses an existing
// name), readable and deletable but not writable by the interactive user. Empty when it cannot be created: then there is no log hand-back.
std::wstring CreateLogHandback(const std::wstring& token)
{
    const std::wstring dir = ElevatedLogDir(token);
    if (dir.empty())
    {
        return {};
    }

    std::wstring sddl = LogDirSddl();
    for (int pass = 0; pass < 2; pass++)
    {
        SECURITY_ATTRIBUTES sa{sizeof(sa), nullptr, FALSE};
        if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(sddl.c_str(), SDDL_REVISION_1, &sa.lpSecurityDescriptor, nullptr))
        {
            return {};
        }

        const bool created = CreateDirectoryW(dir.c_str(), &sa) != 0;
        const DWORD error = GetLastError();
        LocalFree(sa.lpSecurityDescriptor);
        if (created)
        {
            return dir;
        }

        if (error != ERROR_PRIVILEGE_NOT_HELD || sddl.find(L"S:") == std::wstring::npos)
        {
            return {};
        }

        sddl = sddl.substr(0, sddl.find(L"S:")); // no integrity label: the DACL alone (no write for the user) stays
    }

    return {};
}

// Runs in the unelevated parent after the elevated instance ended: moves the logs it left into the log the user asked for.
void CollectElevatedLogs(const std::wstring& token)
{
    const std::wstring dir = ElevatedLogDir(token);
    if (dir.empty())
    {
        return;
    }

    LogAppendFrom(dir + L"\\setup.log", L"log of the elevated instance");
    const std::wstring msi = dir + L"\\msi.log";
    if (GetFileAttributesW(msi.c_str()) != INVALID_FILE_ATTRIBUTES && !LogPath().empty())
    {
        const std::wstring target = DerivedMsiLogPath(LogPath());
        if (CopyFileW(msi.c_str(), target.c_str(), FALSE))
        {
            Log(L"msiexec log: %s", target.c_str());
        }
        else
        {
            Log(L"cannot copy the msiexec log to %s (error %lu)", target.c_str(), GetLastError());
        }
    }

    // The logs of chained msi packages: msi-<id>.log -> <log>-msi-<id>.log
    WIN32_FIND_DATAW fd;
    HANDLE find = LogPath().empty() ? INVALID_HANDLE_VALUE : FindFirstFileW((dir + L"\\msi-*.log").c_str(), &fd);
    if (find != INVALID_HANDLE_VALUE)
    {
        const std::wstring derived = DerivedMsiLogPath(LogPath());
        do
        {
            const std::wstring name = fd.cFileName;
            CopyFileW((dir + L"\\" + name).c_str(), (derived.substr(0, derived.size() - 4) + name.substr(3)).c_str(), FALSE);
        } while (FindNextFileW(find, &fd));
        FindClose(find);
    }

    DeleteTree(dir);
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
        else if (flag && name == L"uninstall") o.uninstall = true;
        else if (flag && name == L"repair") o.repair = true;
        else if (flag && name.compare(0, 5, L"keep=") == 0)
        {
            for (const auto& id : Split(arg.substr(arg.find(L'=') + 1), L','))
            {
                if (!id.empty()) o.keep.push_back(id);
            }
        }
        else if (flag && (name == L"?" || name == L"help" || name == L"h")) o.help = true;
        else if (flag && name == L"log" && i + 1 < argc) o.logFile = argv[++i];
        else if (flag && name == L"layout" && i + 1 < argc) o.layoutDir = argv[++i];
        else if (flag && name == L"logtoken" && i + 1 < argc) o.logToken = argv[++i];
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

uint32_t RelaunchElevated(Engine& engine, bool& denied, const std::function<void()>& started)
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

    // Only the command line the user approves in the UAC prompt goes to the elevated instance. The one extra value is a random name for the
    // folder where it leaves its logs; the elevated side creates that folder itself and ignores any /log path.
    const std::wstring token = RandomHex(16);
    if (token.empty())
    {
        Log(L"cannot start the elevated instance: no random number");
        return kExitFailure;
    }

    std::wstring params = tail + L" /elevated /autostart";
    if (!skip.empty()) params += L" /skip=" + skip;
    params += L" /logtoken " + token;
    Log(L"starting an elevated instance: %s", MaskCommandLine(params).c_str());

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
    CollectElevatedLogs(token);
    return engine.FinishElevatedRun(code);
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
        if (options.quiet && !options.elevated)
        {
            // A silent run has no dialog: record why it stopped in the requested log (or one in %TEMP%) so the 1603 can be explained.
            wchar_t temp[MAX_PATH + 2];
            const DWORD tn = GetTempPathW(_countof(temp), temp);
            LogOpen(options.logFile.empty() ? std::wstring(temp, tn < _countof(temp) ? tn : 0) + L"Installo-setup-" + Timestamp() + L".log" : options.logFile);
            Log(L"setup cannot start: %s", error.c_str());
        }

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
    const bool elevatedChild = options.elevated && IsElevated();
    if (elevatedChild)
    {
        // The unelevated side (same user, so it could point /log anywhere) does not choose where this process writes: the log goes into a folder
        // this process creates, and the parent copies it to the requested /log location afterwards.
        const std::wstring logDir = IsHexToken(options.logToken, 16, 64) ? CreateLogHandback(options.logToken) : std::wstring();
        if (!logDir.empty())
        {
            LogOpen(logDir + L"\\setup.log");
            engine.msiLogPath = logDir + L"\\msi.log";
        }
        else
        {
            LogOpen(L"");
        }

        options.logFile = LogPath();
    }
    else
    {
        wchar_t temp[MAX_PATH + 2];
        const DWORD tn = GetTempPathW(_countof(temp), temp);
        const std::wstring defaultLog = std::wstring(temp, tn < _countof(temp) ? tn : 0) + base + L"-setup-" + Timestamp() + L".log";
        LogOpen(options.logFile.empty() ? defaultLog : options.logFile);
        if (options.logFile.empty() || options.logFile != LogPath())
        {
            options.logFile = LogPath();
        }
    }

    Log(L"Installo setup for %s %s (%s), elevated=%d", m.productName.c_str(), m.productVersion.c_str(), m.platform.c_str(), IsElevated() ? 1 : 0);
    Log(L"command line: %s", MaskCommandLine(GetCommandLineW()).c_str()); // property values (passwords) are never logged
    if (elevatedChild && engine.msiLogPath.empty())
    {
        Log(L"no log hand-back folder: the log of this instance is not kept");
    }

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

    if ((options.uninstall || options.repair) && m.chain.empty())
    {
        Log(L"invalid command line: /uninstall and /repair need a bundle with a chain");
        if (!options.quiet)
        {
            MessageBoxW(nullptr, Tr(Str::Usage), (Isolate(m.productName) + L" " + Tr(Str::SetupSuffix)).c_str(), MB_OK | MB_ICONERROR | MessageBoxDirection());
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

    const int code = RunUi(engine, options.autostart || options.passive || options.uninstall || options.repair);
    Log(L"exit %d", code);
    return code;
}
