// Installo bootstrapper: the install sequence (payload extraction or download, verification, prerequisites, MSI) and /layout.
#include "Common.h"

#include <msi.h>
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

// Whole small file as text ("" when missing or larger than 1 MB).
std::string ReadSmallFile(const std::wstring& path)
{
    HANDLE f = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL | FILE_FLAG_OPEN_REPARSE_POINT, nullptr);
    if (f == INVALID_HANDLE_VALUE)
    {
        return {};
    }

    std::string data;
    LARGE_INTEGER size{};
    if (GetFileSizeEx(f, &size) && size.QuadPart > 0 && size.QuadPart <= 1024 * 1024)
    {
        data.resize(static_cast<size_t>(size.QuadPart));
        DWORD read = 0;
        if (!ReadFile(f, data.data(), static_cast<DWORD>(data.size()), &read, nullptr))
        {
            read = 0;
        }

        data.resize(read);
    }

    CloseHandle(f);
    return data;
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
    Log(L"FAILED (%lu)", code); // the (English) text was logged where it was created, see Err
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

    // A per machine chained bundle writes its Apps & Features entry and its cache: that needs an administrator.
    if (!manifest.chain.empty() && !manifest.perUser)
    {
        return true;
    }

    if (options.uninstall)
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
    const bool elevated = IsElevated();
    // Elevated: below %windir%\Temp. Standard users can create folders there but cannot list, rename or delete what others made, and nothing
    // of the unelevated user's profile (TEMP, Downloads) is involved: that is user writable, so a medium integrity process of the same user
    // could swap what the elevated process runs. (A folder below %ProgramData% would be worse: the user may pre-create its parent.)
    std::wstring base;
    if (elevated)
    {
        wchar_t windows[MAX_PATH];
        const UINT wn = GetWindowsDirectoryW(windows, _countof(windows));
        if (wn == 0 || wn >= _countof(windows))
        {
            return false;
        }

        base = std::wstring(windows, wn) + L"\\Temp\\";
    }
    else
    {
        wchar_t temp[MAX_PATH + 2];
        const DWORD n = GetTempPathW(_countof(temp), temp);
        if (n == 0 || n >= _countof(temp))
        {
            return false;
        }

        base = std::wstring(temp, n);
    }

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

    if (userSid.empty() && !elevated)
    {
        Log(L"cannot determine the current user SID");
        return false;
    }

    // Elevated: no ACE for the user at all (the unelevated user has the same SID as this process), high integrity label.
    std::wstring sddl = WorkDirSddl(elevated, userSid);
    bool labelled = elevated;
    bool ok = false;
    for (int attempt = 0; attempt < 5 && !ok; attempt++)
    {
        const std::wstring random = RandomHex(6);
        if (random.empty())
        {
            Log(L"the random number generator failed");
            return false;
        }

        SECURITY_ATTRIBUTES sa{sizeof(sa), nullptr, FALSE};
        if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(sddl.c_str(), SDDL_REVISION_1, &sa.lpSecurityDescriptor, nullptr))
        {
            Log(L"cannot build the folder ACL (error %lu)", GetLastError());
            return false;
        }

        const std::wstring dir = base + SanitizeFileName(manifest.productName) + L"-setup-" + random;
        // CreateDirectory fails when the name exists: a planted folder is never used.
        if (CreateDirectoryW(dir.c_str(), &sa))
        {
            workDir = dir;
            ok = true;
        }
        else if (labelled && GetLastError() == ERROR_PRIVILEGE_NOT_HELD)
        {
            // The integrity label could not be set at creation: keep the protected DACL, which already excludes the user, and go on without it.
            Log(L"the folder integrity label could not be set (error %lu); the protected ACL is used alone", GetLastError());
            sddl = sddl.substr(0, sddl.find(L"S:"));
            labelled = false;
        }

        LocalFree(sa.lpSecurityDescriptor);
    }

    if (ok)
    {
        // Hold the folder itself open (no delete or write sharing) so it cannot be renamed or replaced while the install runs.
        workDirHandle_ = CreateFileW(workDir.c_str(), FILE_LIST_DIRECTORY | FILE_READ_ATTRIBUTES, FILE_SHARE_READ, nullptr, OPEN_EXISTING,
                                     FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT, nullptr);
        Log(L"work folder %s (%s)", workDir.c_str(),
            elevated ? L"ACL: SYSTEM and Administrators only, high integrity label" : L"ACL: current user, SYSTEM, Administrators");
    }

    return ok;
}

void Engine::Cleanup()
{
    for (auto& l : locks_)
    {
        if (l.handle != INVALID_HANDLE_VALUE) CloseHandle(l.handle);
    }

    locks_.clear();
    if (workDirHandle_ != INVALID_HANDLE_VALUE)
    {
        CloseHandle(workDirHandle_);
        workDirHandle_ = INVALID_HANDLE_VALUE;
    }

    if (workDir.empty())
    {
        return;
    }

    DeleteTree(workDir);
    workDir.clear();
}

bool Engine::LockFile(const std::wstring& group, const std::wstring& path, std::wstring& error, std::vector<unsigned char>* hashOut)
{
    // Read sharing only: while this handle is open nobody can open the file for writing, delete it or rename it.
    HANDLE h = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL | FILE_FLAG_OPEN_REPARSE_POINT, nullptr);
    BY_HANDLE_FILE_INFORMATION info{};
    if (h == INVALID_HANDLE_VALUE || !GetFileInformationByHandle(h, &info) || (info.dwFileAttributes & (FILE_ATTRIBUTE_REPARSE_POINT | FILE_ATTRIBUTE_DIRECTORY)))
    {
        if (h != INVALID_HANDLE_VALUE) CloseHandle(h);
        error = Err(Str::PayloadChanged, {path});
        return false;
    }

    Lock l;
    l.group = group;
    l.path = path;
    l.handle = h;
    if (!Sha256Handle(h, l.hash, &progress.cancel))
    {
        CloseHandle(h);
        error = progress.cancel.load() ? Err(Str::CancelledText) : Err(Str::PayloadChanged, {path});
        return false;
    }

    if (hashOut) *hashOut = l.hash;
    locks_.push_back(std::move(l));
    return true;
}

bool Engine::RecheckGroup(const std::wstring& group, std::wstring& error)
{
    for (const auto& l : locks_)
    {
        if (l.group != group) continue;
        std::vector<unsigned char> now;
        if (!Sha256Handle(l.handle, now, nullptr) || now != l.hash)
        {
            error = Err(Str::PayloadChanged, {l.path});
            return false;
        }
    }

    return true;
}

void Engine::ReleaseGroup(const std::wstring& group)
{
    for (auto it = locks_.begin(); it != locks_.end();)
    {
        if (it->group == group)
        {
            if (it->handle != INVALID_HANDLE_VALUE) CloseHandle(it->handle);
            it = locks_.erase(it);
        }
        else
        {
            ++it;
        }
    }
}

bool Engine::ObtainPayload(const Prereq& p, const std::wstring& dir, std::wstring& path, std::wstring& error)
{
    const std::wstring group = p.id;
    ReleaseGroup(group); // a /layout re-run: start from open handles of nothing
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
                error = Err(Str::DriverPayloadInvalid, {name});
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

            // Held open (read sharing only) from now until pnputil runs, and hashed again right before.
            if (!LockFile(group, target, error))
            {
                return false;
            }
        }

        std::wstring infRel;
        if (p.payload.compare(0, prefix.size(), prefix) != 0 || !SafeRelative(p.payload.substr(prefix.size()), infRel))
        {
            error = Err(Str::DriverInfInvalid);
            return false;
        }

        path = root + L"\\" + infRel;
        Log(L"driver package for %s extracted to %s", p.id.c_str(), root.c_str());
        return true;
    }

    path = dir + L"\\" + p.fileName;
    const bool pinned = !p.sha256.empty();
    bool have = false;
    bool offline = false;     // not fetched from the network by this run (embedded or a local copy)
    std::wstring markerHash;  // an unpinned local copy must match the hash its /layout marker recorded
    if (!p.payload.empty())
    {
        const Entry* e = container ? container->Find(p.payload) : nullptr;
        if (!e)
        {
            error = Err(Str::PayloadMissing, {p.payload});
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
        offline = true;
    }
    else
    {
        // A copy next to setup.exe (Downloads, or a /layout folder) is used only when it can be trusted by something other than its location:
        // a pinned SHA-256, or a /layout marker (written next to the payloads by /layout, bound to this bundle's manifest) that lists its hash.
        // Everything is verified on the copy inside the work folder, never on the original.
        const std::wstring selfDir = DirOf(SelfPath());
        const std::wstring local = selfDir + L"\\" + p.fileName;
        if (!FileExists(path) && FileExists(local) && !EqualsNoCase(selfDir, dir))
        {
            const Entry* manifestEntry = container ? container->ManifestEntry() : nullptr;
            const std::wstring manifestHash = manifestEntry ? HexOf(manifestEntry->sha256, sizeof(manifestEntry->sha256)) : std::wstring();
            const bool allowed = pinned || (LookupLayoutMarker(ReadSmallFile(selfDir + L"\\" + LayoutMarkerName()), manifestHash, p.fileName, markerHash));
            if (!allowed)
            {
                Log(L"ignoring the file %s next to setup: it has no pinned hash and no matching layout marker; downloading instead", local.c_str());
            }
            else if (CopyFileW(local.c_str(), path.c_str(), TRUE))
            {
                Log(L"using local copy %s", local.c_str());
                have = true;
                offline = true;
            }
        }

        if (have && !pinned)
        {
            std::vector<unsigned char> copyHash, wanted;
            if (!LockFile(group, path, error, &copyHash) || !HexToBytes(markerHash, wanted) || copyHash != wanted)
            {
                Log(L"the local copy %s does not match its layout marker; downloading instead", local.c_str());
                ReleaseGroup(group);
                DeleteFileW(path.c_str());
                have = false;
                offline = false;
                error.clear();
            }
            else
            {
                ReleaseGroup(group); // locked and verified again below, uniformly
            }
        }

        if (!have && !FileExists(path))
        {
            {
                std::lock_guard<std::mutex> g(progress.lock);
                progress.phase = Phase::Downloading;
            }

            Log(L"downloading %s", p.url.c_str());
            if (!Download(p.url, path, progress.download, progress.cancel, error, p.size))
            {
                return false;
            }
        }
    }

    {
        std::lock_guard<std::mutex> g(progress.lock);
        progress.phase = Phase::Preparing;
        progress.title = Trf(Str::StepVerify, {p.name});
    }

    if (notify) notify();
    // From here the file stays open with read sharing only: what is hashed and signature checked is what runs.
    auto reject = [&]()
    {
        ReleaseGroup(group);
        DeleteFileW(path.c_str());
        return false;
    };
    std::vector<unsigned char> actual;
    if (!LockFile(group, path, error, &actual))
    {
        return reject();
    }

    if (pinned)
    {
        std::vector<unsigned char> wanted;
        if (!HexToBytes(p.sha256, wanted) || actual != wanted)
        {
            error = Err(Str::HashMismatch, {p.name});
            return reject();
        }
    }

    if (!p.signers.empty())
    {
        HANDLE held = INVALID_HANDLE_VALUE;
        for (const auto& l : locks_)
        {
            if (l.group == group && l.path == path) held = l.handle;
        }

        SignerPolicy policy;
        policy.strict = !pinned;
        policy.expectedProduct = p.expectedProduct;
        policy.offline = offline;
        if (!VerifySigner(path, held, p.signers, policy, error))
        {
            error = Trf(Str::NamedError, {p.name, error});
            return reject();
        }
    }

    if (!EqualsNoCase(dir, workDir))
    {
        layoutHashes_.emplace_back(p.fileName, HexOf(actual.data(), actual.size())); // /layout: recorded in the marker
    }

    Log(L"payload for %s verified (%s)", p.id.c_str(), path.c_str());
    return true;
}

uint32_t Engine::RunProcess(const std::wstring& exe, const std::wstring& commandLine, const std::wstring& cwd, bool, const std::wstring& lockGroup)
{
    std::wstring cmd = commandLine; // CreateProcess may modify the buffer
    STARTUPINFOW si{sizeof(si)};
    PROCESS_INFORMATION pi{};
    std::wstring changed;
    if (!lockGroup.empty() && !RecheckGroup(lockGroup, changed))
    {
        return kExitFailure; // hashed again through the open handle right before the launch: the file is not what was verified
    }

    Log(L"run: %s", MaskCommandLine(cmd).c_str()); // PROPERTY=value arguments may carry secrets
    const BOOL created = CreateProcessW(exe.c_str(), cmd.data(), nullptr, nullptr, FALSE, 0, nullptr, cwd.empty() ? nullptr : cwd.c_str(), &si, &pi);
    const DWORD createError = GetLastError();
    if (!created)
    {
        ReleaseGroup(lockGroup);
        Log(L"CreateProcess failed (%lu)", createError);
        return createError ? createError : kExitFailure;
    }

    CloseHandle(pi.hThread);
    while (WaitForSingleObject(pi.hProcess, 250) == WAIT_TIMEOUT)
    {
        if (notify) notify();
    }

    DWORD code = 0;
    GetExitCodeProcess(pi.hProcess, &code);
    CloseHandle(pi.hProcess);
    // Released only now: msiexec, wusa and pnputil open the payload by path after they started (msiexec even after the UAC prompt).
    ReleaseGroup(lockGroup);
    Log(L"exit code %lu (0x%08lX)", code, code);
    return code;
}

uint32_t Engine::InstallPrereq(const Prereq& p, const std::wstring& path)
{
    if (p.kind == L"msi")
    {
        const std::wstring exe = SystemFile(L"msiexec.exe");
        return RunProcess(exe, L"\"" + exe + L"\" /i \"" + path + L"\" " + p.args, workDir, false, p.id);
    }

    if (p.kind == L"msu")
    {
        const std::wstring exe = NativeSystemFile(L"wusa.exe");
        return RunProcess(exe, L"\"" + exe + L"\" \"" + path + L"\" " + p.args, workDir, false, p.id);
    }

    if (p.kind == L"driver")
    {
        // pnputil exit codes: 0 added, 3010 added and a restart is needed, 259 nothing to do (no device matched or already up to date).
        const std::wstring exe = NativeSystemFile(L"pnputil.exe");
        return RunProcess(exe, L"\"" + exe + L"\" /add-driver \"" + path + L"\" /install", DirOf(path), false, p.id);
    }

    return RunProcess(path, L"\"" + path + L"\" " + p.args, workDir, false, p.id);
}

uint32_t Engine::RunMsi(const std::wstring& msiPath, const std::wstring& extra)
{
    const std::wstring exe = SystemFile(L"msiexec.exe");
    std::wstring cmd = L"\"" + exe + L"\" /i \"" + msiPath + L"\"" + extra;
    if (options.quiet) cmd += L" /qn";
    else if (options.passive) cmd += L" /passive";
    cmd += L" /norestart";
    // Elevated: never a path chosen by the unelevated side. The elevated instance writes into its protected log folder (read back by the
    // parent) or, when there is none, into the work folder, and copies the log out at the end without following links.
    std::wstring msiLog;
    bool copyBack = false;
    if (!msiLogPath.empty())
    {
        msiLog = msiLogPath;
    }
    else if (IsElevated() && !workDir.empty())
    {
        msiLog = workDir + L"\\msi.log";
        copyBack = !options.elevated;
    }
    else
    {
        msiLog = DerivedMsiLogPath(options.logFile.empty() ? LogPath() : options.logFile);
    }

    // Verbose on purpose (it is the log that explains a failed install). The MSI itself hides secret properties (MsiHiddenProperties).
    cmd += L" /l*v \"" + msiLog + L"\"";
    for (const auto& kv : options.properties)
    {
        std::wstring value = Replace(kv.second, L"\"", L"\"\"");
        cmd += L" " + kv.first + L"=\"" + value + L"\"";
        Log(L"msi property %s (value not logged)", kv.first.c_str()); // names only: values may be passwords
    }

    // Do not log the command line itself: it carries the property values.
    Log(L"msiexec log: %s", msiLog.c_str());
    {
        std::lock_guard<std::mutex> g(progress.lock);
        progress.phase = Phase::RunningMsi;
    }

    std::wstring changed;
    if (!RecheckGroup(L"msi", changed))
    {
        return kExitFailure;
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
    const BOOL created = CreateProcessW(exe.c_str(), shown.data(), nullptr, nullptr, FALSE, 0, nullptr, workDir.c_str(), &si, &pi);
    const DWORD createError = GetLastError();
    SecureZeroMemory(shown.data(), shown.size() * sizeof(wchar_t));
    SecureZeroMemory(cmd.data(), cmd.size() * sizeof(wchar_t));
    if (!created)
    {
        ReleaseGroup(L"msi");
        Log(L"CreateProcess failed (%lu)", createError);
        if (showUi) showUi(true);
        return createError ? createError : kExitFailure;
    }

    CloseHandle(pi.hThread);
    WaitForSingleObject(pi.hProcess, INFINITE);
    DWORD code = 0;
    GetExitCodeProcess(pi.hProcess, &code);
    CloseHandle(pi.hProcess);
    // Held for the whole run: the Windows Installer service opens the package by path only after the user answered its UAC prompt, and an
    // unelevated setup keeps the package in the user's own %TEMP%.
    ReleaseGroup(L"msi");
    Log(L"msiexec exit code %lu", code);
    if (copyBack)
    {
        const std::wstring target = DerivedMsiLogPath(LogPath());
        // Never overwrite and never follow a link at the destination (it is in a user writable place).
        if (!CopyFileExW(msiLog.c_str(), target.c_str(), nullptr, nullptr, nullptr, COPY_FILE_FAIL_IF_EXISTS | COPY_FILE_COPY_SYMLINK))
        {
            Log(L"the msiexec log was not copied to %s (error %lu)", target.c_str(), GetLastError());
        }
    }

    if (showUi) showUi(true);
    progress.hideUi = false;
    return code;
}

uint32_t Engine::InstallPrereqs(int& step)
{
    std::wstring error;
    for (auto& p : manifest.prereqs)
    {
        if (p.installed || !p.selected)
        {
            Log(L"prerequisite %s skipped (%s)", p.id.c_str(), p.installed ? L"already installed" : L"not selected");
            continue;
        }

        if (progress.cancel.load())
        {
            Fail(kExitUserCancel, Err(Str::CancelledText));
            Cleanup();
            return progress.exitCode;
        }

        Step(++step, Trf(p.payload.empty() ? Str::StepDownload : Str::StepVerify, {p.name}));
        std::wstring path;
        if (!ObtainPayload(p, workDir, path, error))
        {
            Fail(progress.cancel.load() ? kExitUserCancel : kExitFailure, error);
            Cleanup();
            return progress.exitCode;
        }

        Step(step, Trf(Str::StepInstall, {p.name}));
        {
            std::lock_guard<std::mutex> g(progress.lock);
            progress.phase = Phase::Installing;
        }

        progress.noCancel = true;
        const uint32_t code = InstallPrereq(p, path);
        progress.noCancel = false;
        if (!Contains(p.success, code))
        {
            Fail(code ? code : kExitFailure, Err(Str::PrereqFailed, {p.name, std::to_wstring(code)}));
            Cleanup();
            return code ? code : kExitFailure;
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
                const std::wstring text = Err(Str::VerifyFailed, {p.name, std::to_wstring(code), missing});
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

    return 0;
}

uint32_t Engine::Run()
{
    if (!manifest.chain.empty())
    {
        return RunChain();
    }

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
        Fail(kExitFailure, Err(Str::WorkDirFailed));
        Cleanup();
        return progress.exitCode;
    }

    std::wstring error;
    const std::wstring msiPath = workDir + L"\\" + manifest.msiFileName;
    const Entry* msiEntry = container ? container->Find(manifest.msiPayload) : nullptr;
    // Extracted (hash checked against the container), then held open with read sharing only until msiexec has ended.
    if (!msiEntry || !container->ExtractTo(*msiEntry, msiPath, error, &progress.cancel) || !LockFile(L"msi", msiPath, error))
    {
        Fail(progress.cancel.load() ? kExitUserCancel : kExitFailure, error.empty() ? Err(Str::MsiMissing) : error);
        Cleanup();
        return progress.exitCode;
    }

    if (const uint32_t failed = InstallPrereqs(step))
    {
        return failed;
    }

    if (progress.cancel.load())
    {
        Fail(kExitUserCancel, Err(Str::CancelledText));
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

    Fail(code, Err(Str::MsiFailed, {std::to_wstring(code)}));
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

    layoutHashes_.clear();
    std::vector<const Prereq*> payloads;
    for (const auto& p : manifest.prereqs) payloads.push_back(&p);
    for (const auto& p : manifest.chain)
    {
        if (p.kind != L"product") payloads.push_back(&p); // the product is the MSI above
    }

    for (const Prereq* p : payloads)
    {
        std::wstring path;
        const bool ok = ObtainPayload(*p, dir, path, error);
        ReleaseGroup(p->id);
        if (!ok)
        {
            Log(L"layout: %s", error.c_str());
            return kExitFailure;
        }
    }

    // The marker tells a later setup run that these files were verified by /layout for this very bundle (see ObtainPayload).
    {
        const Entry* manifestEntry = container ? container->ManifestEntry() : nullptr;
        if (manifestEntry)
        {
            const std::string marker = BuildLayoutMarker(HexOf(manifestEntry->sha256, sizeof(manifestEntry->sha256)), layoutHashes_);
            HANDLE m = CreateFileW((dir + L"\\" + LayoutMarkerName()).c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL | FILE_FLAG_OPEN_REPARSE_POINT, nullptr);
            DWORD written = 0;
            if (m == INVALID_HANDLE_VALUE || !WriteFile(m, marker.data(), static_cast<DWORD>(marker.size()), &written, nullptr))
            {
                Log(L"layout: cannot write the layout marker (%lu); a later run downloads unpinned files again", GetLastError());
            }

            if (m != INVALID_HANDLE_VALUE) CloseHandle(m);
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

// ---------------------------------------------------------------- the package chain (bundle.chain)

namespace
{

const wchar_t kUninstallKey[] = L"Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall";

std::wstring OsArch()
{
    using Fn = BOOL(WINAPI*)(HANDLE, USHORT*, USHORT*);
    const auto fn = reinterpret_cast<Fn>(reinterpret_cast<void*>(GetProcAddress(GetModuleHandleW(L"kernel32.dll"), "IsWow64Process2")));
    USHORT process = 0, native = 0;
    if (fn && fn(GetCurrentProcess(), &process, &native))
    {
        return native == IMAGE_FILE_MACHINE_ARM64 ? L"arm64" : native == IMAGE_FILE_MACHINE_AMD64 ? L"x64" : L"x86";
    }

    SYSTEM_INFO si{};
    GetNativeSystemInfo(&si);
    return si.wProcessorArchitecture == PROCESSOR_ARCHITECTURE_AMD64 ? L"x64" : si.wProcessorArchitecture == PROCESSOR_ARCHITECTURE_ARM64 ? L"arm64" : L"x86";
}

std::wstring RegText(HKEY parent, const std::wstring& sub, const wchar_t* value)
{
    wchar_t buf[1024];
    DWORD size = sizeof(buf);
    if (RegGetValueW(parent, sub.c_str(), value, RRF_RT_REG_SZ, nullptr, buf, &size) != ERROR_SUCCESS) return {};
    return buf;
}

uint32_t OsBuild()
{
    return static_cast<uint32_t>(_wtoi(RegText(HKEY_LOCAL_MACHINE, L"SOFTWARE\\Microsoft\\Windows NT\\CurrentVersion", L"CurrentBuildNumber").c_str()));
}

bool PatchAppliedTo(const std::wstring& patch, const std::wstring& product)
{
    for (const MSIINSTALLCONTEXT c : {MSIINSTALLCONTEXT_MACHINE, MSIINSTALLCONTEXT_USERUNMANAGED, MSIINSTALLCONTEXT_USERMANAGED})
    {
        wchar_t state[16];
        DWORD n = _countof(state);
        if (MsiGetPatchInfoExW(patch.c_str(), product.c_str(), nullptr, c, INSTALLPROPERTY_PATCHSTATE, state, &n) == ERROR_SUCCESS && state[0] == L'1')
        {
            return true;
        }
    }

    return false;
}

} // namespace

bool Engine::Detected(const Prereq& p) const
{
    if (p.kind == L"msp" && p.rules.empty())
    {
        for (const auto& t : p.targets)
        {
            if (PatchAppliedTo(p.patchCode, t)) return true;
        }

        return false;
    }

    return !p.rules.empty() && IsInstalled(p);
}

std::wstring Engine::ChainLog(const std::wstring& id) const
{
    // Next to the msiexec log of the main product: <log>-msi-<id>.log (the elevated instance: msi-<id>.log in its hand-back folder).
    std::wstring base = msiLogPath;
    if (base.empty() && !IsElevated() && !LogPath().empty()) base = DerivedMsiLogPath(LogPath());
    if (base.empty()) return {};
    return base.substr(0, base.find_last_of(L'.')) + L"-" + SanitizeFileName(id) + L".log";
}

uint32_t Engine::RunPackage(const Prereq& p, ChainAction action, const std::wstring& path)
{
    if (p.kind == L"exe")
    {
        return RunProcess(path, L"\"" + path + L"\" " + ExeArgs(p, action), workDir, false, action == ChainAction::Uninstall ? L"" : p.id);
    }

    const std::wstring exe = SystemFile(L"msiexec.exe");
    if (p.kind == L"msp" && action == ChainAction::Uninstall)
    {
        uint32_t code = 0;
        for (const auto& target : p.targets)
        {
            if (!PatchAppliedTo(p.patchCode, target)) continue;
            code = RunProcess(exe, L"\"" + exe + L"\" " + MsiexecArgs(p, action, path, target, ChainLog(p.id)), workDir, false);
            if (!Contains(p.success, code)) return code;
        }

        return code;
    }

    const std::wstring args = MsiexecArgs(p, action, path, L"", ChainLog(p.id));
    if (args.empty()) return kExitFailure;
    const std::wstring group = action == ChainAction::Uninstall ? L"" : p.kind == L"product" ? L"msi" : p.id;
    return RunProcess(exe, L"\"" + exe + L"\" " + args, workDir, false, group);
}

std::vector<Engine::Related> Engine::FindRelatedBundles() const
{
    std::vector<Related> out;
    HKEY key = nullptr;
    if (RegOpenKeyExW(manifest.perUser ? HKEY_CURRENT_USER : HKEY_LOCAL_MACHINE, kUninstallKey, 0, KEY_READ | KEY_WOW64_64KEY, &key) != ERROR_SUCCESS)
    {
        return out;
    }

    wchar_t name[256];
    for (DWORD i = 0;; i++)
    {
        DWORD n = _countof(name);
        if (RegEnumKeyExW(key, i, name, &n, nullptr, nullptr, nullptr, nullptr) != ERROR_SUCCESS) break;
        if (!EqualsNoCase(RegText(key, name, L"InstalloBundleUpgradeCode"), manifest.bundleUpgradeCode)) continue;
        Related r{name, RegText(key, name, L"DisplayVersion"), RegText(key, name, L"InstalloBundleCache"), {}};
        if (!IsBundleEntry(r.key, r.version))
        {
            Log(L"the Apps & Features entry %s is not one that setup writes; ignored", r.key.c_str());
            continue;
        }

        const std::wstring owns = RegText(key, name, L"InstalloBundlePackages") + L",";
        for (size_t at = 0, comma; (comma = owns.find(L',', at)) != std::wstring::npos; at = comma + 1)
        {
            if (comma > at) r.owns.push_back(owns.substr(at, comma - at));
        }

        Log(L"related bundle %s, version %s", r.key.c_str(), r.version.c_str());
        out.push_back(std::move(r));
    }

    RegCloseKey(key);
    return out;
}

std::wstring Engine::CacheDir() const
{
    // Per machine below Program Files: only administrators can write there, so the cached setup.exe that a later (elevated) upgrade or
    // uninstall runs cannot be replaced by a standard user (a folder below ProgramData could be pre-created by one).
    PWSTR base = nullptr;
    if (FAILED(SHGetKnownFolderPath(manifest.perUser ? FOLDERID_LocalAppData : FOLDERID_ProgramFiles, 0, nullptr, &base)))
    {
        return {};
    }

    std::wstring dir = base;
    CoTaskMemFree(base);
    return dir + L"\\Installo\\Bundles\\" + manifest.bundleId;
}

namespace
{

// Copies an open file, so that the source is read with the rights it was opened with (see AsPlainUser).
bool CopyOpenFile(HANDLE source, const std::wstring& target)
{
    HANDLE out = CreateFileW(target.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (out == INVALID_HANDLE_VALUE) return false;
    std::vector<unsigned char> buffer(1024 * 1024);
    DWORD read = 0, written = 0, error = ERROR_SUCCESS;
    do
    {
        if (!ReadFile(source, buffer.data(), static_cast<DWORD>(buffer.size()), &read, nullptr) || (read && !WriteFile(out, buffer.data(), read, &written, nullptr)))
        {
            error = GetLastError();
            break;
        }
    } while (read);
    CloseHandle(out);
    if (error != ERROR_SUCCESS) DeleteFileW(target.c_str());
    SetLastError(error);
    return error == ERROR_SUCCESS;
}

} // namespace

bool Engine::Register(const std::vector<std::wstring>& owns, std::wstring& error)
{
    const std::wstring dir = CacheDir();
    if (dir.empty())
    {
        error = L"no cache folder";
        return false;
    }

    // Opened before the rights are dropped: setup.exe may be in a folder only administrators can read.
    const std::unique_ptr<void, decltype(&CloseHandle)> self(
        CreateFileW(SelfPath().c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr), &CloseHandle);
    if (self.get() == INVALID_HANDLE_VALUE)
    {
        error = Format(L"cannot read setup, error %lu", GetLastError());
        return false;
    }

    const AsPlainUser plain(WritesToUserProfile());
    if (!plain.Ok())
    {
        error = L"cannot drop the administrator rights";
        return false;
    }

    for (size_t at = dir.find(L'\\', 3); at != std::wstring::npos; at = dir.find(L'\\', at + 1))
    {
        CreateDirectoryW(dir.substr(0, at).c_str(), nullptr);
    }

    CreateDirectoryW(dir.c_str(), nullptr);
    const std::wstring exe = dir + L"\\setup.exe";
    if (!SameFile(SelfPath(), exe) && !CopyOpenFile(self.get(), exe))
    {
        error = Format(L"cannot copy setup to %s, error %lu", exe.c_str(), GetLastError());
        return false;
    }

    HKEY key = nullptr;
    const std::wstring path = std::wstring(kUninstallKey) + L"\\" + manifest.bundleId;
    LSTATUS rc = RegCreateKeyExW(manifest.perUser ? HKEY_CURRENT_USER : HKEY_LOCAL_MACHINE, path.c_str(), 0, nullptr, 0, KEY_SET_VALUE | KEY_WOW64_64KEY,
                                 nullptr, &key, nullptr);
    if (rc != ERROR_SUCCESS)
    {
        error = Format(L"registry error %ld", rc);
        return false;
    }

    auto text = [&](const wchar_t* name, const std::wstring& v)
    {
        if (rc == ERROR_SUCCESS)
            rc = RegSetValueExW(key, name, 0, REG_SZ, reinterpret_cast<const BYTE*>(v.c_str()), static_cast<DWORD>((v.size() + 1) * sizeof(wchar_t)));
    };
    const DWORD one = 1;
    const std::wstring quoted = L"\"" + exe + L"\"";
    text(L"DisplayName", manifest.displayName);
    text(L"DisplayVersion", manifest.bundleVersion);
    text(L"Publisher", manifest.publisher);
    text(L"DisplayIcon", exe + L",0");
    text(L"UninstallString", quoted + L" /uninstall");
    text(L"QuietUninstallString", quoted + L" /uninstall /quiet");
    text(L"ModifyPath", quoted + L" /repair");
    text(L"InstallDate", Timestamp().substr(0, 8));
    text(L"InstalloBundleUpgradeCode", manifest.bundleUpgradeCode);
    text(L"InstalloBundleCache", dir);
    std::wstring packages;
    for (const auto& id : owns) packages += (packages.empty() ? L"" : L",") + id;
    text(L"InstalloBundlePackages", packages);
    if (rc == ERROR_SUCCESS) rc = RegSetValueExW(key, L"NoRepair", 0, REG_DWORD, reinterpret_cast<const BYTE*>(&one), sizeof(one));
    RegCloseKey(key);
    if (rc != ERROR_SUCCESS)
    {
        error = Format(L"registry error %ld", rc);
        return false;
    }

    Log(L"registered %s in Apps & Features, cache %s", manifest.bundleId.c_str(), dir.c_str());
    return true;
}

void Engine::Unregister()
{
    const std::wstring path = std::wstring(kUninstallKey) + L"\\" + manifest.bundleId;
    const std::wstring dir = CacheDir();
    const AsPlainUser plain(WritesToUserProfile());
    if (!plain.Ok())
    {
        Log(L"the Apps & Features entry %s and its cache stay", manifest.bundleId.c_str());
        return;
    }

    const LSTATUS rc = RegDeleteKeyExW(manifest.perUser ? HKEY_CURRENT_USER : HKEY_LOCAL_MACHINE, path.c_str(), KEY_WOW64_64KEY, 0);
    Log(L"Apps & Features entry %s removed (%ld)", manifest.bundleId.c_str(), rc);
    if (dir.empty()) return;
    DeleteTree(dir);
    if (GetFileAttributesW(dir.c_str()) == INVALID_FILE_ATTRIBUTES) return;
    // The cached setup.exe is this running process (Apps & Features started it): it goes at the next restart, or for a per user bundle at
    // the next sign-in (as the user: the restart list runs as SYSTEM, which must not follow a path in the user's profile).
    if (!manifest.perUser)
    {
        MoveFileExW((dir + L"\\setup.exe").c_str(), nullptr, MOVEFILE_DELAY_UNTIL_REBOOT);
        MoveFileExW(dir.c_str(), nullptr, MOVEFILE_DELAY_UNTIL_REBOOT);
    }
    else
    {
        const std::wstring cmd = L"\"" + SystemFile(L"cmd.exe") + L"\" /d /c rd /s /q \"" + dir + L"\"";
        HKEY key = nullptr;
        if (RegCreateKeyExW(HKEY_CURRENT_USER, L"Software\\Microsoft\\Windows\\CurrentVersion\\RunOnce", 0, nullptr, 0, KEY_SET_VALUE, nullptr, &key, nullptr) == ERROR_SUCCESS)
        {
            const std::wstring name = L"Installo-" + manifest.bundleId;
            RegSetValueExW(key, name.c_str(), 0, REG_SZ, reinterpret_cast<const BYTE*>(cmd.c_str()), static_cast<DWORD>((cmd.size() + 1) * sizeof(wchar_t)));
            RegCloseKey(key);
        }
    }

    Log(L"the cache %s is removed later (setup.exe is running from it)", dir.c_str());
}

void Engine::RemoveOlderBundles(const std::vector<Related>& related)
{
    // An upgrade: the older versions remove what the new chain no longer has, and their own Apps & Features entry.
    const bool allowed = MayRunCachedSetup(manifest.perUser, TokenElevationKind());
    std::wstring keep;
    for (const auto& p : manifest.chain) keep += (keep.empty() ? L"" : L",") + p.id;
    for (const auto& r : related)
    {
        if (EqualsNoCase(r.key, manifest.bundleId)) continue;
        const std::wstring exe = r.cache + L"\\setup.exe";
        if (r.cache.empty() || !FileExists(exe))
        {
            Log(L"older bundle %s has no cached setup.exe; its entry stays", r.key.c_str());
            continue;
        }

        if (!allowed)
        {
            Log(L"older bundle %s is not removed by this elevated process: its setup.exe is in a folder the user can write to. The unelevated setup that "
                L"started this one removes it, or the next run of setup without administrator rights", r.key.c_str());
            continue;
        }

        const uint32_t code = RunProcess(exe, L"\"" + exe + L"\" /uninstall /quiet /norestart /keep=" + keep, workDir, false);
        Log(L"older bundle %s (%s) removed with exit code %lu", r.key.c_str(), r.version.c_str(), code);
        if (code == kExitRebootRequired || code == ERROR_SUCCESS_RESTART_REQUIRED) pendingReboot_ = true;
    }
}

uint32_t Engine::FinishElevatedRun(uint32_t code)
{
    if (manifest.chain.empty() || !manifest.perUser || options.uninstall || (code != 0 && code != kExitRebootRequired))
    {
        return code;
    }

    // Registered for this user? When another account approved the elevation, the new version was installed for that account: leave this user's alone.
    const std::vector<Related> related = FindRelatedBundles();
    for (const auto& r : related)
    {
        if (EqualsNoCase(r.key, manifest.bundleId))
        {
            RemoveOlderBundles(related);
            return pendingReboot_ ? kExitRebootRequired : code;
        }
    }

    return code;
}

uint32_t Engine::RunChain()
{
    const bool uninstall = options.uninstall;
    const bool repair = options.repair && !uninstall;
    const std::vector<Related> related = FindRelatedBundles();
    if (!uninstall)
    {
        for (const auto& r : related)
        {
            if (CompareVersions(r.version, manifest.bundleVersion) > 0)
            {
                Fail(kExitNewerInstalled, Err(Str::NewerInstalled, {r.version, manifest.productName}));
                return kExitNewerInstalled;
            }
        }
    }

    // What this run does with each package, decided up front so the step count is right.
    // The chain packages this bundle installed (in this version, an earlier run of it, or an older version it upgrades). Only those are
    // removed by /uninstall: a package that was on the machine before the bundle came may be used by something else.
    std::vector<std::wstring> owns;
    for (const auto& r : related)
    {
        if (uninstall && !EqualsNoCase(r.key, manifest.bundleId)) continue;
        for (const auto& id : r.owns)
        {
            for (const auto& p : manifest.chain)
            {
                if (EqualsNoCase(p.id, id) && !IdListed(owns, p.id)) owns.push_back(p.id);
            }
        }
    }

    std::vector<std::pair<const Prereq*, ChainAction>> plan;
    if (uninstall)
    {
        for (auto it = manifest.chain.rbegin(); it != manifest.chain.rend(); ++it)
        {
            const Prereq& p = *it;
            const wchar_t* why = IdListed(options.keep, p.id) ? L"kept, a newer version of the bundle owns it"
                : !IdListed(owns, p.id) ? L"left installed, it was there before the bundle"
                : !Detected(p) ? L"not installed"
                : p.kind == L"exe" && p.uninstallArgs.empty() ? L"left installed, it has no uninstall arguments"
                : nullptr;
            if (why) Log(L"package %s: %s", p.id.c_str(), why);
            else plan.emplace_back(&p, ChainAction::Uninstall);
        }
    }
    else
    {
        const std::wstring arch = OsArch();
        const uint32_t build = OsBuild();
        for (const auto& p : manifest.chain)
        {
            if (!WhenHolds(p, arch, build, options.properties))
            {
                Log(L"package %s: skipped, its condition does not hold (%s, build %lu)", p.id.c_str(), arch.c_str(), build);
            }
            else if (!Detected(p))
            {
                plan.emplace_back(&p, ChainAction::Install);
            }
            else if (repair && p.kind != L"msp" && (p.kind != L"exe" || !p.repairArgs.empty()))
            {
                plan.emplace_back(&p, ChainAction::Repair);
            }
            else
            {
                Log(L"package %s: already installed", p.id.c_str());
            }
        }
    }

    int prereqs = 0;
    for (const auto& p : manifest.prereqs)
    {
        if (!uninstall && !p.installed && p.selected) prereqs++;
    }

    progress.steps = 1 + prereqs + static_cast<int>(plan.size()) + (uninstall ? 0 : 1);
    int step = 0;
    {
        std::lock_guard<std::mutex> g(progress.lock);
        progress.phase = Phase::Preparing;
    }

    Step(++step, Tr(Str::StepPrepare));
    if (!PrepareWorkDir())
    {
        Fail(kExitFailure, Err(Str::WorkDirFailed));
        Cleanup();
        return progress.exitCode;
    }

    if (!uninstall)
    {
        if (const uint32_t failed = InstallPrereqs(step)) return failed;
    }

    // Installed by this run, with the payload path (an exe is removed by running it again): rolled back in reverse order when a vital package fails.
    std::vector<std::pair<const Prereq*, std::wstring>> done;
    auto rollback = [&]()
    {
        for (auto it = done.rbegin(); it != done.rend(); ++it)
        {
            const Prereq& p = *it->first;
            if (p.kind == L"exe" && p.uninstallArgs.empty())
            {
                Log(L"rollback: %s has no uninstall arguments and stays installed", p.id.c_str());
                continue;
            }

            Step(step, Trf(Str::StepRollback, {p.name}));
            std::wstring error;
            std::vector<unsigned char> now, wanted;
            if (p.kind == L"exe" && (!LockFile(p.id, it->second, error, &now) || !HexToBytes(p.sha256, wanted) || now != wanted))
            {
                Log(L"rollback: the payload of %s changed; not run", p.id.c_str());
                ReleaseGroup(p.id);
                continue;
            }

            progress.noCancel = true;
            const uint32_t code = RunPackage(p, ChainAction::Uninstall, it->second);
            progress.noCancel = false;
            ReleaseGroup(p.id);
            Log(L"rollback: %s removed with exit code %lu", p.id.c_str(), code);
        }
    };

    for (const auto& [pp, action] : plan)
    {
        const Prereq& p = *pp;
        if (progress.cancel.load() && !uninstall)
        {
            rollback();
            Fail(kExitUserCancel, Err(Str::CancelledText));
            Cleanup();
            return progress.exitCode;
        }

        Step(++step, Trf(action == ChainAction::Install ? Str::StepInstall : action == ChainAction::Repair ? Str::StepRepair : Str::StepRemove, {p.name}));
        std::wstring error, path;
        bool ok = true;
        if (action != ChainAction::Uninstall || p.kind == L"exe")
        {
            if (p.kind == L"product")
            {
                // Extracted (hash checked against the container), then held open with read sharing only until msiexec has ended.
                path = workDir + L"\\" + manifest.msiFileName;
                const Entry* e = container ? container->Find(manifest.msiPayload) : nullptr;
                ok = e && container->ExtractTo(*e, path, error, &progress.cancel) && LockFile(L"msi", path, error);
                if (!ok && error.empty()) error = Err(Str::MsiMissing);
            }
            else
            {
                const std::wstring dir = workDir + L"\\" + SanitizeFileName(p.id); // own folder: two packages may share a file name
                CreateDirectoryW(dir.c_str(), nullptr);
                ok = ObtainPayload(p, dir, path, error);
            }
        }

        uint32_t code = progress.cancel.load() ? kExitUserCancel : kExitFailure;
        if (ok)
        {
            {
                std::lock_guard<std::mutex> g(progress.lock);
                progress.phase = Phase::Installing;
            }

            progress.noCancel = true;
            // The main MSI shows its own interface on an interactive install; everything else runs silently.
            code = p.kind == L"product" && action == ChainAction::Install ? RunMsi(path, MsiProperty(L"ARPSYSTEMCOMPONENT", L"1")) : RunPackage(p, action, path);
            progress.noCancel = false;
            ok = Contains(p.success, code) || (action == ChainAction::Uninstall && code == ERROR_UNKNOWN_PRODUCT);
        }

        ReleaseGroup(p.id);
        std::wstring missing;
        if (ok && action == ChainAction::Install && !p.rules.empty() && !Contains(p.reboot, code) && !IsInstalled(p, &missing))
        {
            error = Err(Str::VerifyFailed, {p.name, std::to_wstring(code), missing});
            code = kExitVerifyFailed;
            ok = false;
        }

        if (!ok)
        {
            Log(L"package %s failed (%lu)%s", p.id.c_str(), code, p.vital ? L"" : L"; it is not vital, setup goes on");
            if (!p.vital) continue;
            const bool rolledBack = !done.empty();
            rollback();
            Fail(code ? code : kExitFailure,
                 !error.empty() ? error : Err(rolledBack ? Str::PackageRolledBack : Str::PrereqFailed, {p.name, std::to_wstring(code)}));
            Cleanup();
            return code ? code : kExitFailure;
        }

        if (Contains(p.reboot, code)) pendingReboot_ = true;
        if (action == ChainAction::Install) done.emplace_back(&p, path);
    }

    if (uninstall)
    {
        Unregister();
    }
    else
    {
        Step(++step, Tr(Str::StepRegister));
        std::wstring error;
        for (const auto& d : done)
        {
            if (!IdListed(owns, d.first->id)) owns.push_back(d.first->id);
        }

        if (!Register(owns, error))
        {
            rollback();
            Fail(kExitFailure, Err(Str::RegisterFailed, {error}));
            Cleanup();
            return kExitFailure;
        }

        RemoveOlderBundles(related);
    }

    Cleanup();
    uint32_t code = 0;
    std::lock_guard<std::mutex> g(progress.lock);
    if (pendingReboot_)
    {
        code = kExitRebootRequired;
        progress.rebootPending = true;
    }

    progress.exitCode = code;
    progress.phase = Phase::Done;
    return code;
}

} // namespace bs
