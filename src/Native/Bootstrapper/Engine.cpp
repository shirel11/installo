// Installo bootstrapper: the install sequence (payload extraction or download, verification, prerequisites, MSI) and /layout.
#include "Common.h"

#include <sddl.h>
#include <shlobj.h>

namespace bs
{
namespace
{

bool FileExists(const std::wstring& path)
{
    const DWORD a = GetFileAttributesW(path.c_str());
    return a != INVALID_FILE_ATTRIBUTES && !(a & FILE_ATTRIBUTE_DIRECTORY);
}

bool Contains(const std::vector<uint32_t>& list, uint32_t v)
{
    for (uint32_t x : list)
    {
        if (x == v) return true;
    }

    return false;
}

std::wstring SystemFile(const wchar_t* name)
{
    wchar_t dir[MAX_PATH];
    const UINT n = GetSystemDirectoryW(dir, _countof(dir));
    return std::wstring(dir, n) + L"\\" + name;
}

// pnputil and wusa must run as native (64 bit) tools; a 32 bit process on 64 bit Windows reaches them through Sysnative.
std::wstring NativeSystemFile(const wchar_t* name)
{
    BOOL wow = FALSE;
    IsWow64Process(GetCurrentProcess(), &wow);
    if (!wow) return SystemFile(name);
    wchar_t dir[MAX_PATH];
    const UINT n = GetWindowsDirectoryW(dir, _countof(dir));
    return std::wstring(dir, n) + L"\\Sysnative\\" + name;
}

void DeleteTree(const std::wstring& dir)
{
    WIN32_FIND_DATAW fd;
    HANDLE h = FindFirstFileW((dir + L"\\*").c_str(), &fd);
    if (h != INVALID_HANDLE_VALUE)
    {
        do
        {
            const std::wstring name = fd.cFileName;
            if (name == L"." || name == L"..") continue;
            const std::wstring full = dir + L"\\" + name;
            if ((fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) && !(fd.dwFileAttributes & FILE_ATTRIBUTE_REPARSE_POINT))
            {
                DeleteTree(full);
            }
            else if (fd.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY)
            {
                RemoveDirectoryW(full.c_str()); // junction or symlink: remove the link, never follow it
            }
            else
            {
                SetFileAttributesW(full.c_str(), FILE_ATTRIBUTE_NORMAL);
                DeleteFileW(full.c_str());
            }
        } while (FindNextFileW(h, &fd));

        FindClose(h);
    }

    RemoveDirectoryW(dir.c_str());
}

// A relative path inside a payload folder: no drive, no "..", no empty parts. Returns the path with backslashes.
bool SafeRelative(const std::wstring& rel, std::wstring& out)
{
    if (rel.empty() || rel.find(L':') != std::wstring::npos || rel.find(L'\\') != std::wstring::npos) return false;
    std::wstring part;
    out.clear();
    for (size_t i = 0; i <= rel.size(); i++)
    {
        if (i == rel.size() || rel[i] == L'/')
        {
            if (part.empty() || part == L"." || part == L"..") return false;
            out += (out.empty() ? L"" : L"\\") + part;
            part.clear();
        }
        else
        {
            part.push_back(rel[i]);
        }
    }

    return true;
}

bool SensitiveName(const std::wstring& name)
{
    const std::wstring u = Lower(name);
    for (const wchar_t* word : {L"pass", L"pwd", L"secret", L"token", L"key", L"cred"})
    {
        if (u.find(word) != std::wstring::npos) return true;
    }

    return false;
}

std::wstring Replace(std::wstring s, const std::wstring& token, const std::wstring& value)
{
    for (size_t at = s.find(token); at != std::wstring::npos; at = s.find(token, at + value.size()))
    {
        s.replace(at, token.size(), value);
    }

    return s;
}

} // namespace

void Engine::Step(int n, const std::wstring& title)
{
    {
        std::lock_guard<std::mutex> g(progress.lock);
        progress.step = n;
        progress.title = title;
        progress.detail.clear();
    }

    Log(L"step %d/%d: %s", n, progress.steps, title.c_str());
    if (notify) notify();
}

void Engine::Fail(uint32_t code, const std::wstring& text)
{
    Log(L"FAILED (%lu): %s", code, text.c_str());
    std::lock_guard<std::mutex> g(progress.lock);
    progress.failed = true;
    progress.exitCode = code;
    progress.failText = text;
}

void Engine::DetectAll()
{
    for (auto& p : manifest.prereqs)
    {
        p.installed = IsInstalled(p);
        Log(L"prerequisite %s: %s", p.id.c_str(), p.installed ? L"installed" : L"missing");
    }
}

bool Engine::NeedsElevation() const
{
    if (IsElevated())
    {
        return false;
    }

    for (const auto& p : manifest.prereqs)
    {
        if (!p.installed && p.selected && p.requiresAdmin)
        {
            return true;
        }
    }

    return false;
}

bool Engine::PrepareWorkDir()
{
    wchar_t temp[MAX_PATH + 2];
    const DWORD n = GetTempPathW(_countof(temp), temp);
    if (n == 0 || n >= _countof(temp))
    {
        return false;
    }

    // Owner (current user), SYSTEM and Administrators only, no inherited rights: nobody else can plant files in it.
    std::wstring userSid;
    HANDLE token = nullptr;
    if (OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &token))
    {
        DWORD size = 0;
        GetTokenInformation(token, TokenUser, nullptr, 0, &size);
        std::vector<unsigned char> buf(size);
        if (size && GetTokenInformation(token, TokenUser, buf.data(), size, &size))
        {
            LPWSTR text = nullptr;
            if (ConvertSidToStringSidW(reinterpret_cast<TOKEN_USER*>(buf.data())->User.Sid, &text))
            {
                userSid = text;
                LocalFree(text);
            }
        }

        CloseHandle(token);
    }

    if (userSid.empty())
    {
        Log(L"cannot determine the current user SID");
        return false;
    }

    const std::wstring sddl = L"D:PAI(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;FA;;;" + userSid + L")";
    SECURITY_ATTRIBUTES sa{sizeof(sa), nullptr, FALSE};
    if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(sddl.c_str(), SDDL_REVISION_1, &sa.lpSecurityDescriptor, nullptr))
    {
        Log(L"cannot build the folder ACL (error %lu)", GetLastError());
        return false;
    }

    bool ok = false;
    for (int attempt = 0; attempt < 5 && !ok; attempt++)
    {
        const std::wstring dir = std::wstring(temp, n) + SanitizeFileName(manifest.productName) + L"-setup-" + RandomHex(6);
        if (CreateDirectoryW(dir.c_str(), &sa))
        {
            workDir = dir;
            ok = true;
        }
    }

    LocalFree(sa.lpSecurityDescriptor);
    if (ok)
    {
        Log(L"work folder %s (ACL: current user, SYSTEM, Administrators)", workDir.c_str());
    }

    return ok;
}

void Engine::Cleanup()
{
    if (workDir.empty())
    {
        return;
    }

    DeleteTree(workDir);
    workDir.clear();
}

bool Engine::ObtainPayload(const Prereq& p, const std::wstring& dir, std::wstring& path, std::wstring& error)
{
    if (p.kind == L"driver")
    {
        // The whole driver folder (inf, sys, cat, ...) is extracted below <dir>\<id>; every file is hash checked by the container.
        const std::wstring prefix = L"prereq/" + p.id + L"/";
        const std::wstring root = dir + L"\\" + SanitizeFileName(p.id);
        CreateDirectoryW(root.c_str(), nullptr);
        for (const auto& name : p.files)
        {
            std::wstring rel;
            const Entry* e = container ? container->Find(name) : nullptr;
            if (name.compare(0, prefix.size(), prefix) != 0 || !SafeRelative(name.substr(prefix.size()), rel) || !e)
            {
                error = L"The driver payload '" + name + L"' is invalid or missing from the setup file.";
                return false;
            }

            for (size_t at = rel.find(L'\\'); at != std::wstring::npos; at = rel.find(L'\\', at + 1))
            {
                CreateDirectoryW((root + L"\\" + rel.substr(0, at)).c_str(), nullptr);
            }

            const std::wstring target = root + L"\\" + rel;
            DeleteFileW(target.c_str()); // /layout re-run: extract again so the hash is always checked
            if (!container->ExtractTo(*e, target, error, &progress.cancel))
            {
                return false;
            }
        }

        std::wstring infRel;
        if (p.payload.compare(0, prefix.size(), prefix) != 0 || !SafeRelative(p.payload.substr(prefix.size()), infRel))
        {
            error = L"The driver .inf entry is invalid.";
            return false;
        }

        path = root + L"\\" + infRel;
        Log(L"driver package for %s extracted to %s", p.id.c_str(), root.c_str());
        return true;
    }

    path = dir + L"\\" + p.fileName;
    bool have = false;
    if (!p.payload.empty())
    {
        const Entry* e = container ? container->Find(p.payload) : nullptr;
        if (!e)
        {
            error = L"The payload '" + p.payload + L"' is missing from the setup file.";
            return false;
        }

        if (FileExists(path))
        {
            have = true; // /layout re-run: verified below
        }
        else if (!container->ExtractTo(*e, path, error, &progress.cancel))
        {
            return false;
        }

        have = true;
    }
    else
    {
        // A copy next to setup.exe (from /layout) is used when it verifies; otherwise download.
        const std::wstring local = DirOf(SelfPath()) + L"\\" + p.fileName;
        if (!FileExists(path) && FileExists(local) && !EqualsNoCase(DirOf(SelfPath()), dir))
        {
            Log(L"using local copy %s", local.c_str());
            if (CopyFileW(local.c_str(), path.c_str(), TRUE))
            {
                have = true;
            }
        }

        if (!have && !FileExists(path))
        {
            {
                std::lock_guard<std::mutex> g(progress.lock);
                progress.phase = Phase::Downloading;
            }

            Log(L"downloading %s", p.url.c_str());
            if (!Download(p.url, path, progress.download, progress.cancel, error))
            {
                return false;
            }
        }
    }

    {
        std::lock_guard<std::mutex> g(progress.lock);
        progress.phase = Phase::Preparing;
        progress.title = Expand(Tr(Str::StepVerify), manifest.productName, manifest.productVersion);
        progress.title = Replace(progress.title, L"%NAME%", p.name);
    }

    if (notify) notify();
    if (!p.sha256.empty())
    {
        std::vector<unsigned char> actual, wanted;
        if (!Sha256File(path, actual, &progress.cancel) || !HexToBytes(p.sha256, wanted) || actual != wanted)
        {
            error = L"The SHA-256 of '" + p.name + L"' does not match the expected value.";
            DeleteFileW(path.c_str());
            return false;
        }
    }

    if (!p.signers.empty() && !VerifySigner(path, p.signers, error))
    {
        error = p.name + L": " + error;
        DeleteFileW(path.c_str());
        return false;
    }

    Log(L"payload for %s verified (%s)", p.id.c_str(), path.c_str());
    return true;
}

uint32_t Engine::RunProcess(const std::wstring& exe, const std::wstring& commandLine, const std::wstring& cwd, bool)
{
    std::wstring cmd = commandLine; // CreateProcess may modify the buffer
    STARTUPINFOW si{sizeof(si)};
    PROCESS_INFORMATION pi{};
    Log(L"run: %s", cmd.c_str());
    if (!CreateProcessW(exe.c_str(), cmd.data(), nullptr, nullptr, FALSE, 0, nullptr, cwd.empty() ? nullptr : cwd.c_str(), &si, &pi))
    {
        const DWORD err = GetLastError();
        Log(L"CreateProcess failed (%lu)", err);
        return err ? err : kExitFailure;
    }

    CloseHandle(pi.hThread);
    while (WaitForSingleObject(pi.hProcess, 250) == WAIT_TIMEOUT)
    {
        if (notify) notify();
    }

    DWORD code = 0;
    GetExitCodeProcess(pi.hProcess, &code);
    CloseHandle(pi.hProcess);
    Log(L"exit code %lu (0x%08lX)", code, code);
    return code;
}

uint32_t Engine::InstallPrereq(const Prereq& p, const std::wstring& path)
{
    if (p.kind == L"msi")
    {
        const std::wstring exe = SystemFile(L"msiexec.exe");
        return RunProcess(exe, L"\"" + exe + L"\" /i \"" + path + L"\" " + p.args, workDir, false);
    }

    if (p.kind == L"msu")
    {
        const std::wstring exe = NativeSystemFile(L"wusa.exe");
        return RunProcess(exe, L"\"" + exe + L"\" \"" + path + L"\" " + p.args, workDir, false);
    }

    if (p.kind == L"driver")
    {
        // pnputil exit codes: 0 added, 3010 added and a restart is needed, 259 nothing to do (no device matched or already up to date).
        const std::wstring exe = NativeSystemFile(L"pnputil.exe");
        return RunProcess(exe, L"\"" + exe + L"\" /add-driver \"" + path + L"\" /install", DirOf(path), false);
    }

    return RunProcess(path, L"\"" + path + L"\" " + p.args, workDir, false);
}

uint32_t Engine::RunMsi(const std::wstring& msiPath)
{
    const std::wstring exe = SystemFile(L"msiexec.exe");
    std::wstring cmd = L"\"" + exe + L"\" /i \"" + msiPath + L"\"";
    if (options.quiet) cmd += L" /qn";
    else if (options.passive) cmd += L" /passive";
    cmd += L" /norestart";
    std::wstring msiLog = options.logFile.empty() ? LogPath() : options.logFile;
    const size_t dot = msiLog.find_last_of(L'.');
    msiLog = (dot == std::wstring::npos ? msiLog : msiLog.substr(0, dot)) + L"-msi.log";
    cmd += L" /l*v \"" + msiLog + L"\"";
    for (const auto& kv : options.properties)
    {
        std::wstring value = Replace(kv.second, L"\"", L"\"\"");
        cmd += L" " + kv.first + L"=\"" + value + L"\"";
        Log(L"msi property %s=%s", kv.first.c_str(), SensitiveName(kv.first) ? L"***" : kv.second.c_str());
    }

    // Do not log property values on the command line itself.
    Log(L"msiexec log: %s", msiLog.c_str());
    {
        std::lock_guard<std::mutex> g(progress.lock);
        progress.phase = Phase::RunningMsi;
    }

    if (!options.quiet && !options.passive)
    {
        progress.hideUi = true;
        if (showUi) showUi(false);
    }

    std::wstring shown = cmd;
    STARTUPINFOW si{sizeof(si)};
    PROCESS_INFORMATION pi{};
    Log(L"run msiexec for %s", msiPath.c_str());
    if (!CreateProcessW(exe.c_str(), shown.data(), nullptr, nullptr, FALSE, 0, nullptr, workDir.c_str(), &si, &pi))
    {
        const DWORD err = GetLastError();
        Log(L"CreateProcess failed (%lu)", err);
        if (showUi) showUi(true);
        return err ? err : kExitFailure;
    }

    CloseHandle(pi.hThread);
    WaitForSingleObject(pi.hProcess, INFINITE);
    DWORD code = 0;
    GetExitCodeProcess(pi.hProcess, &code);
    CloseHandle(pi.hProcess);
    Log(L"msiexec exit code %lu", code);
    if (showUi) showUi(true);
    progress.hideUi = false;
    return code;
}

uint32_t Engine::Run()
{
    int toInstall = 0;
    for (const auto& p : manifest.prereqs)
    {
        if (!p.installed && p.selected) toInstall++;
    }

    progress.steps = toInstall + 2; // prepare, each prerequisite, the MSI
    int step = 0;
    {
        std::lock_guard<std::mutex> g(progress.lock);
        progress.phase = Phase::Preparing;
    }

    Step(++step, Tr(Str::StepPrepare));
    if (!PrepareWorkDir())
    {
        Fail(kExitFailure, L"Cannot create a protected work folder in %TEMP%.");
        Cleanup();
        return progress.exitCode;
    }

    std::wstring error;
    const std::wstring msiPath = workDir + L"\\" + manifest.msiFileName;
    const Entry* msiEntry = container ? container->Find(manifest.msiPayload) : nullptr;
    if (!msiEntry || !container->ExtractTo(*msiEntry, msiPath, error, &progress.cancel))
    {
        Fail(progress.cancel.load() ? kExitUserCancel : kExitFailure, error.empty() ? L"The MSI is missing from the setup file." : error);
        Cleanup();
        return progress.exitCode;
    }

    for (auto& p : manifest.prereqs)
    {
        if (p.installed || !p.selected)
        {
            Log(L"prerequisite %s skipped (%s)", p.id.c_str(), p.installed ? L"already installed" : L"not selected");
            continue;
        }

        if (progress.cancel.load())
        {
            Fail(kExitUserCancel, L"Cancelled.");
            Cleanup();
            return progress.exitCode;
        }

        Step(++step, Replace(Tr(p.payload.empty() ? Str::StepDownload : Str::StepVerify), L"%NAME%", p.name));
        std::wstring path;
        if (!ObtainPayload(p, workDir, path, error))
        {
            Fail(progress.cancel.load() ? kExitUserCancel : kExitFailure, error);
            Cleanup();
            return progress.exitCode;
        }

        Step(step, Replace(Tr(Str::StepInstall), L"%NAME%", p.name));
        {
            std::lock_guard<std::mutex> g(progress.lock);
            progress.phase = Phase::Installing;
        }

        progress.noCancel = true;
        const uint32_t code = InstallPrereq(p, path);
        progress.noCancel = false;
        if (!Contains(p.success, code))
        {
            Fail(code, Format(L"%s failed with exit code %lu.", p.name.c_str(), code));
            Cleanup();
            return code;
        }

        const bool rebootCode = Contains(p.reboot, code);
        // Post install verification: an installer that says "success" must leave the product detectable.
        // 3010 and 1641 may need a restart before detection works; verifyAfterReboot turns that case into a warning.
        std::wstring missing;
        if (!p.rules.empty() && !IsInstalled(p, &missing))
        {
            if (rebootCode && p.verifyAfterReboot)
            {
                Log(L"WARNING: %s is not detected yet (%s); a restart is required, verifyAfterReboot is set", p.id.c_str(), missing.c_str());
                pendingReboot_ = true;
                std::lock_guard<std::mutex> g(progress.lock);
                progress.rebootPending = true;
            }
            else
            {
                const std::wstring text = Format(L"%s reported success (exit code %lu) but was not found: %s", p.name.c_str(), code, missing.c_str());
                Log(L"verification failed: %s", text.c_str());
                Fail(kExitVerifyFailed, text);
                Cleanup();
                return kExitVerifyFailed;
            }
        }
        else if (!p.rules.empty())
        {
            Log(L"%s verified after install", p.id.c_str());
        }

        if (rebootCode)
        {
            Log(L"%s needs a restart; deferred to the end", p.id.c_str());
            pendingReboot_ = true;
        }
    }

    if (progress.cancel.load())
    {
        Fail(kExitUserCancel, L"Cancelled.");
        Cleanup();
        return progress.exitCode;
    }

    Step(++step, Expand(Tr(Str::StepMsi), manifest.productName, manifest.productVersion));
    progress.noCancel = true;
    uint32_t code = RunMsi(msiPath);
    progress.noCancel = false;
    Cleanup();
    const bool msiReboot = code == ERROR_SUCCESS_REBOOT_REQUIRED || code == ERROR_SUCCESS_RESTART_REQUIRED;
    if (code == 0 || msiReboot)
    {
        if (pendingReboot_ || msiReboot)
        {
            code = kExitRebootRequired;
            std::lock_guard<std::mutex> g(progress.lock);
            progress.rebootPending = true;
        }

        std::lock_guard<std::mutex> g(progress.lock);
        progress.exitCode = code;
        progress.phase = Phase::Done;
        return code;
    }

    Fail(code, Format(L"The installer returned exit code %lu.", code));
    return code;
}

uint32_t Engine::Layout()
{
    const std::wstring dir = options.layoutDir;
    if (!CreateDirectoryW(dir.c_str(), nullptr) && GetLastError() != ERROR_ALREADY_EXISTS)
    {
        Log(L"cannot create the layout folder %s (%lu)", dir.c_str(), GetLastError());
        return kExitFailure;
    }

    Log(L"layout into %s", dir.c_str());
    std::wstring error;
    const Entry* msi = container ? container->Find(manifest.msiPayload) : nullptr;
    const std::wstring msiPath = dir + L"\\" + manifest.msiFileName;
    if (msi && !FileExists(msiPath) && !container->ExtractTo(*msi, msiPath, error, &progress.cancel))
    {
        Log(L"layout: %s", error.c_str());
        return kExitFailure;
    }

    for (const auto& p : manifest.prereqs)
    {
        std::wstring path;
        if (!ObtainPayload(p, dir, path, error))
        {
            Log(L"layout: %s", error.c_str());
            return kExitFailure;
        }
    }

    const std::wstring self = SelfPath();
    const std::wstring name = self.substr(self.find_last_of(L'\\') + 1);
    if (!EqualsNoCase(DirOf(self), dir) && !FileExists(dir + L"\\" + name))
    {
        CopyFileW(self.c_str(), (dir + L"\\" + name).c_str(), TRUE);
    }

    Log(L"layout complete");
    return 0;
}

} // namespace bs
