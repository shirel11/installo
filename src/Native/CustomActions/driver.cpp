// Device driver packages through the Driver Store (newdev.dll DiInstallDriver / DiUninstallDriver, SetupAPI for staging).
// Table InstalloDriver: Driver, Component_, File ([#FileKey] of the installed .inf), Inf (its path relative to the install folder, the name of
// the state value), Options (comma separated: force, stageOnly), UpgradeCode.
// State: the published name Windows gives the package (oem12.inf) is kept in HKLM\SOFTWARE\Installo\Drivers\{UpgradeCode}, one value per Inf,
// because only that name can be removed again. The key is per upgrade code, so a major upgrade (the old product skips the removal, Phase
// "upgrade") finds the name of the previous package and removes it when the new package got another name.
// Journal: line 1 is the state (added, same), line 2 the new published name, line 3 the previous remembered name (may be empty).
// A 32-bit installer process on 64-bit Windows cannot install drivers through newdev.dll (ERROR_IN_WOW64): it runs the 64-bit pnputil instead.
#include "common.h"

#include <newdev.h>
#include <setupapi.h>

#pragma comment(lib, "newdev.lib")
#pragma comment(lib, "setupapi.lib")

namespace installo {
namespace driver {

Options ParseOptions(const std::wstring& text) {
    Options options;
    for (const std::wstring& raw : Split(text, L',')) {
        const std::wstring item = Trim(raw);
        if (item.empty()) {
            continue;
        }

        if (EqualsIgnoreCase(item, L"force")) {
            options.force = true;
        } else if (EqualsIgnoreCase(item, L"stageOnly")) {
            options.stageOnly = true;
        } else {
            Fail(L"Unknown driver option '" + item + L"' (use force or stageOnly).");
        }
    }

    return options;
}

std::wstring PublishedName(const std::wstring& text) {
    // Finds "oem<digits>.inf" (any case) in a path or in pnputil output, and returns it in lower case.
    std::wstring lower = text;
    for (wchar_t& c : lower) {
        c = static_cast<wchar_t>(towlower(c));
    }

    for (size_t at = lower.find(L"oem"); at != std::wstring::npos; at = lower.find(L"oem", at + 1)) {
        if (at > 0 && (iswalnum(lower[at - 1]) || lower[at - 1] == L'_')) {
            continue;
        }

        size_t end = at + 3;
        while (end < lower.size() && iswdigit(lower[end])) {
            ++end;
        }

        if (end > at + 3 && lower.compare(end, 4, L".inf") == 0 && (end + 4 == lower.size() || !iswalnum(lower[end + 4]))) {
            return lower.substr(at, end + 4 - at);
        }
    }

    return L"";
}

namespace {

std::wstring StateKey(const Record& r) {
    const std::wstring code = r.Require(L"UpgradeCode");
    if (!IsProductCode(code)) {
        Fail(L"The upgrade code of the driver '" + r.Get(L"Inf") + L"' is not valid.");
    }

    return L"SOFTWARE\\Installo\\Drivers\\" + code;
}

std::wstring ReadState(const Record& r) {
    HKEY key = nullptr;
    if (RegOpenKeyExW(HKEY_LOCAL_MACHINE, StateKey(r).c_str(), 0, KEY_READ | KEY_WOW64_64KEY, &key) != ERROR_SUCCESS) {
        return L"";
    }

    wchar_t value[MAX_PATH] = {};
    DWORD size = sizeof(value) - sizeof(wchar_t);
    DWORD type = 0;
    const LONG rc = RegQueryValueExW(key, r.Require(L"Inf").c_str(), nullptr, &type, reinterpret_cast<BYTE*>(value), &size);
    RegCloseKey(key);
    // Only a well formed published name is used, so a planted value can never name another file.
    return rc == ERROR_SUCCESS && type == REG_SZ && EqualsIgnoreCase(PublishedName(value), Trim(value)) ? PublishedName(value) : L"";
}

void WriteState(const Record& r, const std::wstring& published) {
    HKEY key = nullptr;
    LONG rc = RegCreateKeyExW(HKEY_LOCAL_MACHINE, StateKey(r).c_str(), 0, nullptr, 0, KEY_WRITE | KEY_WOW64_64KEY, nullptr, &key, nullptr);
    if (rc != ERROR_SUCCESS) {
        FailWin32(L"Could not open the driver state key", static_cast<DWORD>(rc));
    }

    if (published.empty()) {
        rc = RegDeleteValueW(key, r.Require(L"Inf").c_str());
        rc = rc == ERROR_FILE_NOT_FOUND ? ERROR_SUCCESS : rc;
    } else {
        rc = RegSetValueExW(key, r.Require(L"Inf").c_str(), 0, REG_SZ, reinterpret_cast<const BYTE*>(published.c_str()),
                            static_cast<DWORD>((published.size() + 1) * sizeof(wchar_t)));
    }

    RegCloseKey(key);
    if (rc != ERROR_SUCCESS) {
        FailWin32(L"Could not write the driver state", static_cast<DWORD>(rc));
    }

    if (published.empty()) {
        // Remove the key when it has no value left (best effort).
        RegDeleteKeyExW(HKEY_LOCAL_MACHINE, StateKey(r).c_str(), KEY_WOW64_64KEY, 0);
    }
}

bool InWow64() {
    BOOL wow = FALSE;
    return IsWow64Process(GetCurrentProcess(), &wow) && wow;
}

std::wstring WindowsDirectory() {
    wchar_t dir[MAX_PATH] = {};
    const UINT n = GetSystemWindowsDirectoryW(dir, MAX_PATH);
    if (n == 0 || n >= MAX_PATH) {
        FailWin32(L"Could not find the Windows folder", GetLastError());
    }

    return dir;
}

// Runs the 64-bit pnputil (from a 32-bit process, through Sysnative). Returns the exit code; output receives stdout and stderr.
DWORD RunPnpUtil(const std::wstring& arguments, std::wstring& output) {
    SECURITY_ATTRIBUTES inherit{sizeof(inherit), nullptr, TRUE};
    HANDLE read = nullptr;
    HANDLE write = nullptr;
    if (!CreatePipe(&read, &write, &inherit, 0)) {
        FailWin32(L"Could not start pnputil", GetLastError());
    }

    SetHandleInformation(read, HANDLE_FLAG_INHERIT, 0);
    STARTUPINFOW startup{};
    startup.cb = sizeof(startup);
    startup.dwFlags = STARTF_USESTDHANDLES;
    startup.hStdOutput = write;
    startup.hStdError = write;
    PROCESS_INFORMATION info{};
    const std::wstring exe = WindowsDirectory() + L"\\Sysnative\\pnputil.exe";
    std::wstring command = L"\"" + exe + L"\" " + arguments;
    const BOOL started = CreateProcessW(exe.c_str(), command.data(), nullptr, nullptr, TRUE, CREATE_NO_WINDOW, nullptr, nullptr, &startup, &info);
    const DWORD startError = GetLastError();
    CloseHandle(write);
    if (!started) {
        CloseHandle(read);
        FailWin32(L"Could not start " + exe, startError);
    }

    std::string bytes;
    char buffer[4096];
    DWORD n = 0;
    while (ReadFile(read, buffer, sizeof(buffer), &n, nullptr) && n > 0) {
        bytes.append(buffer, n);
    }

    CloseHandle(read);
    WaitForSingleObject(info.hProcess, INFINITE);
    DWORD code = 1;
    GetExitCodeProcess(info.hProcess, &code);
    CloseHandle(info.hProcess);
    CloseHandle(info.hThread);
    // pnputil writes in the OEM code page; only the ASCII published name is needed.
    output.assign(bytes.begin(), bytes.end());
    return code;
}

void RequestReboot(MSIHANDLE h, const std::wstring& what) {
    MsiSetMode(h, MSIRUNMODE_REBOOTATEND, TRUE);
    LogInfo(h, L"driver: " + what + L" needs a restart; a restart is requested at the end of the install.");
}

// Adds the package to the Driver Store (and, unless stageOnly, installs it on matching devices). Returns the published name.
std::wstring AddPackage(MSIHANDLE h, const std::wstring& inf, const Options& options) {
    if (GetFileAttributesW(inf.c_str()) == INVALID_FILE_ATTRIBUTES) {
        FailWin32(L"The driver file '" + inf + L"' is not there", GetLastError());
    }

    if (InWow64()) {
        if (options.force) {
            LogInfo(h, L"driver: 'force' is not available from a 32-bit package on 64-bit Windows and is ignored.");
        }

        std::wstring output;
        const DWORD code = RunPnpUtil(L"/add-driver \"" + inf + L"\"" + (options.stageOnly ? L"" : L" /install"), output);
        if (code != 0 && code != ERROR_SUCCESS_REBOOT_REQUIRED) {
            Fail(L"pnputil could not add the driver '" + inf + L"' (exit code " + std::to_wstring(code) + L"): " + Trim(output));
        }

        if (code == ERROR_SUCCESS_REBOOT_REQUIRED) {
            RequestReboot(h, inf);
        }

        const std::wstring published = PublishedName(output);
        if (published.empty()) {
            Fail(L"The published name of the driver '" + inf + L"' was not found in the pnputil output: " + Trim(output));
        }

        return published;
    }

    if (!options.stageOnly) {
        BOOL reboot = FALSE;
        if (!DiInstallDriverW(nullptr, inf.c_str(), options.force ? DIIRFLAG_FORCE_INF : 0, &reboot)) {
            FailWin32(L"Could not install the driver '" + inf + L"'", GetLastError());
        }

        if (reboot) {
            RequestReboot(h, inf);
        }
    }

    // Stages the package, or (already staged above) fails with ERROR_FILE_EXISTS and still returns the name of the existing oemNN.inf.
    wchar_t destination[MAX_PATH] = {};
    if (!SetupCopyOEMInfW(inf.c_str(), nullptr, SPOST_PATH, options.stageOnly ? 0 : SP_COPY_NOOVERWRITE, destination, MAX_PATH, nullptr, nullptr)) {
        const DWORD error = GetLastError();
        if (error != ERROR_FILE_EXISTS) {
            FailWin32(L"Could not add the driver '" + inf + L"' to the Driver Store", error);
        }
    }

    const std::wstring published = PublishedName(destination);
    if (published.empty()) {
        Fail(L"Windows did not report the published name of the driver '" + inf + L"'.");
    }

    return published;
}

// Removes a published package (uninstalls it from devices first). A failure is logged, never fatal: the product must still uninstall.
void RemovePackage(MSIHANDLE h, const std::wstring& published) {
    if (InWow64()) {
        std::wstring output;
        const DWORD code = RunPnpUtil(L"/delete-driver " + published + L" /uninstall", output);
        LogInfo(h, L"driver: pnputil /delete-driver " + published + L" exit code " + std::to_wstring(code));
        if (code == ERROR_SUCCESS_REBOOT_REQUIRED) {
            RequestReboot(h, published);
        }

        return;
    }

    const std::wstring path = WindowsDirectory() + L"\\INF\\" + published;
    BOOL reboot = FALSE;
    if (DiUninstallDriverW(nullptr, path.c_str(), 0, &reboot)) {
        LogInfo(h, L"driver: removed " + published);
        if (reboot) {
            RequestReboot(h, published);
        }

        return;
    }

    const DWORD error = GetLastError();
    // DiUninstallDriver refuses a package that is only staged on some systems; SetupUninstallOEMInf removes it from the store.
    if (SetupUninstallOEMInfW(published.c_str(), 0, nullptr)) {
        LogInfo(h, L"driver: removed " + published + L" from the Driver Store");
        return;
    }

    LogInfo(h, L"driver: " + published + L" was not removed (" + Win32Message(error) + L"). A driver still used by a device stays on the computer.");
}

void Apply(MSIHANDLE h, const Record& r) {
    const std::wstring inf = r.Require(L"File");
    const std::wstring previous = ReadState(r);
    if (r.Get(L"Op") == L"remove") {
        if (r.Get(L"Phase") == L"upgrade") {
            LogInfo(h, L"driver: kept for the new version: " + r.Get(L"Inf"));
            return;
        }

        if (previous.empty()) {
            LogInfo(h, L"driver: no published name is remembered for " + r.Get(L"Inf") + L"; nothing to remove.");
            return;
        }

        // ponytail: a removal is not undone by a rollback (the package is gone from the store); a failed uninstall leaves the driver removed.
        RemovePackage(h, previous);
        WriteState(r, L"");
        return;
    }

    const Options options = ParseOptions(r.Get(L"Options"));
    const std::wstring published = AddPackage(h, inf, options);
    journal::Write(journal::PathFor(r, L"state"), ToUtf8((previous == published ? L"same\n" : L"added\n") + published + L"\n" + previous));
    WriteState(r, published);
    LogInfo(h, L"driver: " + r.Get(L"Inf") + L" published as " + published);
    if (!previous.empty() && previous != published) {
        // The package of the previous version (major upgrade or a changed driver). Not undone by a rollback.
        RemovePackage(h, previous);
    }
}

void Undo(MSIHANDLE h, const Record& r) {
    std::string state;
    if (!journal::Read(journal::PathFor(r, L"state"), state)) {
        return;
    }

    const std::vector<std::wstring> lines = Split(FromUtf8(state), L'\n');
    if (lines.size() < 2 || lines[0] != L"added") {
        return;
    }

    // ponytail: a fresh install removes its package again even when another product had staged the same package before.
    const std::wstring published = PublishedName(lines[1]);
    if (!published.empty()) {
        RemovePackage(h, published);
    }

    WriteState(r, lines.size() > 2 ? PublishedName(lines[2]) : L"");
    LogInfo(h, L"rollback: driver " + r.Get(L"Inf") + L" removed");
}

}  // namespace

UINT Schedule(MSIHANDLE h) {
    ScheduleSpec spec{
        L"Driver", L"InstalloDriver", {L"Driver", L"Component_", L"File", L"Inf", L"Options", L"UpgradeCode"},
        L"InstalloDriverExec", L"InstalloDriverRollback", false};
    spec.phases = true;
    return RunSchedule(h, spec);
}

UINT Execute(MSIHANDLE h) { return RunExecute(h, L"Driver", Apply); }
UINT Rollback(MSIHANDLE h) { return RunRollback(h, L"Driver", Undo); }

}  // namespace driver
}  // namespace installo
