// Device driver packages through the Driver Store (newdev.dll DiInstallDriver / DiUninstallDriver, SetupAPI for staging).
// Table InstalloDriver: Driver, Component_, File ([#FileKey] of the installed .inf), Inf (its path relative to the install folder, the name of
// the state value), Options (comma separated: force, stageOnly), UpgradeCode.
// State: the published name Windows gives the package (oem12.inf) is kept in HKLM\SOFTWARE\Installo\Drivers\{UpgradeCode}, one value per Inf,
// because only that name can be removed again. A package that was in the Driver Store before this product added it is remembered as
// "kept:oem12.inf" and never removed: Windows gives the same package the same name, so a name that was in the INF folder before is not ours.
// The SHA-256 of the published .inf is kept too ("oem12.inf|<hash>") and compared before a removal: when somebody else deleted our package, Windows
// can give its name to another one. The key is per upgrade code, so a major upgrade (the old product skips the removal, Phase
// "upgrade") finds the name of the previous package and removes it when the new package got another name.
// Journal: line 1 is the state (added, kept, same), line 2 the new state, line 3 the previous remembered state (may be empty).
// A 32-bit installer process on 64-bit Windows cannot install drivers through newdev.dll (ERROR_IN_WOW64): it runs the 64-bit pnputil instead.
#include "common.h"

#include <bcrypt.h>
#include <newdev.h>
#include <setupapi.h>

#pragma comment(lib, "bcrypt.lib")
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

State ParseState(const std::wstring& text) {
    constexpr const wchar_t* kKept = L"kept:";
    const std::wstring value = Trim(text);
    State state;
    state.kept = value.compare(0, 5, kKept) == 0;
    // Only a well formed published name is used, so a planted value can never name another file.
    std::wstring name = state.kept ? value.substr(5) : value;
    const size_t bar = name.find(L'|');
    if (bar != std::wstring::npos) {
        state.hash = name.substr(bar + 1);
        name = name.substr(0, bar);
        if (state.hash.size() != 64 || state.hash.find_first_not_of(L"0123456789abcdef") != std::wstring::npos) {
            return {};
        }
    }

    state.published = EqualsIgnoreCase(PublishedName(name), name) ? PublishedName(name) : L"";
    state.kept = state.kept && !state.published.empty();
    return state;
}

std::wstring StateText(const State& state) {
    return (state.kept ? L"kept:" : L"") + state.published + (state.hash.empty() ? L"" : L"|" + state.hash);
}

std::wstring FileHash(const std::wstring& path) {
    std::string bytes;
    try {
        bytes = ReadAllBytes(path);
    } catch (const Error&) {
        return L"";
    }

    BCRYPT_ALG_HANDLE algorithm = nullptr;
    BCRYPT_HASH_HANDLE hash = nullptr;
    UCHAR digest[32] = {};
    const bool ok = BCRYPT_SUCCESS(BCryptOpenAlgorithmProvider(&algorithm, BCRYPT_SHA256_ALGORITHM, nullptr, 0)) &&
                    BCRYPT_SUCCESS(BCryptCreateHash(algorithm, &hash, nullptr, 0, nullptr, 0, 0)) &&
                    BCRYPT_SUCCESS(BCryptHashData(hash, reinterpret_cast<PUCHAR>(bytes.data()), static_cast<ULONG>(bytes.size()), 0)) &&
                    BCRYPT_SUCCESS(BCryptFinishHash(hash, digest, sizeof(digest), 0));
    if (hash != nullptr) {
        BCryptDestroyHash(hash);
    }

    if (algorithm != nullptr) {
        BCryptCloseAlgorithmProvider(algorithm, 0);
    }

    std::wstring text;
    for (const UCHAR b : digest) {
        text += L"0123456789abcdef"[b >> 4];
        text += L"0123456789abcdef"[b & 15];
    }

    return ok ? text : L"";
}

bool IsStillOurs(const State& state, const std::wstring& publishedFile, const std::wstring& productInf) {
    const std::wstring actual = FileHash(publishedFile);
    return !actual.empty() && actual == (state.hash.empty() ? FileHash(productInf) : state.hash);
}

std::set<std::wstring> PublishedNames(const std::wstring& folder) {
    std::set<std::wstring> names;
    WIN32_FIND_DATAW data{};
    HANDLE find = FindFirstFileW((folder + L"\\oem*.inf").c_str(), &data);
    if (find == INVALID_HANDLE_VALUE) {
        const DWORD error = GetLastError();
        if (error == ERROR_FILE_NOT_FOUND) {
            return names;
        }

        FailWin32(L"Could not read the driver files in '" + folder + L"'", error);
    }

    DWORD error = ERROR_SUCCESS;
    do {
        const std::wstring name = PublishedName(data.cFileName);
        if (!name.empty()) {
            names.insert(name);
        }
    } while (FindNextFileW(find, &data) != FALSE || (error = GetLastError(), false));

    FindClose(find);
    if (error != ERROR_NO_MORE_FILES) {
        FailWin32(L"Could not read the driver files in '" + folder + L"'", error);
    }

    return names;
}

State NextState(const std::wstring& published, const std::wstring& hash, const std::set<std::wstring>& before, const State& previous) {
    // added by an earlier run of this product, and not another package that got the name since
    const bool ours = previous.published == published && !previous.kept && (previous.hash.empty() || previous.hash == hash);
    return {published, !ours && before.find(published) != before.end(), hash};
}

namespace {

std::wstring StateKey(const Record& r) {
    const std::wstring code = r.Require(L"UpgradeCode");
    if (!IsProductCode(code)) {
        Fail(L"The upgrade code of the driver '" + r.Get(L"Inf") + L"' is not valid.");
    }

    return L"SOFTWARE\\Installo\\Drivers\\" + code;
}

State ReadState(const Record& r) {
    HKEY key = nullptr;
    if (RegOpenKeyExW(HKEY_LOCAL_MACHINE, StateKey(r).c_str(), 0, KEY_READ | KEY_WOW64_64KEY, &key) != ERROR_SUCCESS) {
        return {};
    }

    wchar_t value[MAX_PATH] = {};
    DWORD size = sizeof(value) - sizeof(wchar_t);
    DWORD type = 0;
    const LONG rc = RegQueryValueExW(key, r.Require(L"Inf").c_str(), nullptr, &type, reinterpret_cast<BYTE*>(value), &size);
    RegCloseKey(key);
    return rc == ERROR_SUCCESS && type == REG_SZ ? ParseState(value) : State{};
}

void WriteState(const Record& r, const State& state) {
    const std::wstring text = StateText(state);
    HKEY key = nullptr;
    LONG rc = RegCreateKeyExW(HKEY_LOCAL_MACHINE, StateKey(r).c_str(), 0, nullptr, 0, KEY_WRITE | KEY_WOW64_64KEY, nullptr, &key, nullptr);
    if (rc != ERROR_SUCCESS) {
        FailWin32(L"Could not open the driver state key", static_cast<DWORD>(rc));
    }

    if (text.empty()) {
        rc = RegDeleteValueW(key, r.Require(L"Inf").c_str());
        rc = rc == ERROR_FILE_NOT_FOUND ? ERROR_SUCCESS : rc;
    } else {
        rc = RegSetValueExW(key, r.Require(L"Inf").c_str(), 0, REG_SZ, reinterpret_cast<const BYTE*>(text.c_str()),
                            static_cast<DWORD>((text.size() + 1) * sizeof(wchar_t)));
    }

    RegCloseKey(key);
    if (rc != ERROR_SUCCESS) {
        FailWin32(L"Could not write the driver state", static_cast<DWORD>(rc));
    }

    if (text.empty()) {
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

// Removes the package this product added (uninstalls it from devices first). A failure is logged, never fatal: the product must still uninstall.
void RemovePackage(MSIHANDLE h, const State& state, const std::wstring& productInf) {
    const std::wstring& published = state.published;
    if (!IsStillOurs(state, WindowsDirectory() + L"\\INF\\" + published, productInf)) {
        LogInfo(h, L"driver: " + published + L" is gone, or is not the package this product added any more, so it is left alone.");
        return;
    }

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
    const State previous = ReadState(r);
    if (r.Get(L"Op") == L"remove") {
        if (r.Get(L"Phase") == L"upgrade") {
            LogInfo(h, L"driver: kept for the new version: " + r.Get(L"Inf"));
            return;
        }

        if (previous.published.empty()) {
            LogInfo(h, L"driver: no published name is remembered for " + r.Get(L"Inf") + L"; nothing to remove.");
            return;
        }

        if (previous.kept) {
            LogInfo(h, L"driver: " + previous.published + L" was on this computer before the product, so it stays.");
        } else {
            // ponytail: a removal is not undone by a rollback (the package is gone from the store); a failed uninstall leaves the driver removed.
            RemovePackage(h, previous, inf);
        }

        WriteState(r, {});
        return;
    }

    const Options options = ParseOptions(r.Get(L"Options"));
    const std::set<std::wstring> before = PublishedNames(WindowsDirectory() + L"\\INF");
    const std::wstring published = AddPackage(h, inf, options);
    const State state = NextState(published, FileHash(WindowsDirectory() + L"\\INF\\" + published), before, previous);
    const wchar_t* change = previous.published == published && previous.kept == state.kept ? L"same\n" : state.kept ? L"kept\n" : L"added\n";
    journal::Write(journal::PathFor(r, L"state"), ToUtf8(change + StateText(state) + L"\n" + StateText(previous)));
    WriteState(r, state);
    LogInfo(h, L"driver: " + r.Get(L"Inf") + L" published as " + published + (state.kept ? L" (it was already on this computer and stays when the product is removed)" : L""));
    if (!previous.published.empty() && previous.published != published && !previous.kept) {
        // The package of the previous version (major upgrade or a changed driver). Not undone by a rollback.
        RemovePackage(h, previous, inf);
    }
}

void Undo(MSIHANDLE h, const Record& r) {
    std::string state;
    if (!journal::Read(journal::PathFor(r, L"state"), state)) {
        return;
    }

    const std::vector<std::wstring> lines = Split(FromUtf8(state), L'\n');
    if (lines.size() < 2 || (lines[0] != L"added" && lines[0] != L"kept")) {
        return;
    }

    const State current = ParseState(lines[1]);
    const bool added = lines[0] == L"added";
    if (added && !current.published.empty()) {
        RemovePackage(h, current, r.Get(L"File"));
    }

    WriteState(r, lines.size() > 2 ? ParseState(lines[2]) : State{});
    LogInfo(h, L"rollback: driver " + r.Get(L"Inf") + (added ? L" removed" : L" stays, it was there before the install"));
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
