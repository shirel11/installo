// Steps (the "steps" section of the YAML): copy a file or folder, create a folder, delete, write a file, run a program or script, close a
// program. Three stages (before the files, after the files, end), each with an immediate scheduler, a rollback action and a deferred action
// (LocalSystem). The deferred actions get everything through CustomActionData only; nothing is read from the database or the session there.
//
// Safety rules (the steps run elevated on end user machines):
//  - a link (junction, symbolic link, mount point) is never followed: a source entry that is one is skipped, a destination whose path
//    contains one stops the step;
//  - delete, copy destination, create and write refuse a drive root, the Windows folder, a Program Files root, the user profile folders
//    (installo_checks::IsRefusedRoot), also when the path only becomes known at run time from a property;
//  - a copy whose source is, or contains, the destination stops with an error;
//  - a command line is built from separate arguments and every argument is quoted (CommandLineToArgvW rules); a value is never pasted
//    into a command line as it is. A .cmd or .bat file gets no argument with a character cmd.exe would interpret;
//  - an installed program or script is not started as LocalSystem when it, its folder or a folder above it can be changed by ordinary users;
//  - what a step created is written to a manifest in a folder only administrators and SYSTEM can write (%CommonProgramFiles%\Installo\Steps),
//    keyed by the upgrade code and the step id. Uninstall removes only what the manifest lists; a file the user added is never touched.
#include "common.h"

#include "../Shared/CheckEngine.h"

#include <shlobj.h>
#include <tlhelp32.h>
#include <userenv.h>
#include <wtsapi32.h>

#pragma comment(lib, "wtsapi32.lib")
#pragma comment(lib, "userenv.lib")

#include <algorithm>
#include <cwctype>
#include <functional>
#include <memory>
#include <set>
#include <string>
#include <vector>

namespace installo {
namespace internal {

std::wstring SystemFolder() {
    wchar_t buffer[MAX_PATH]{};
    const UINT n = GetSystemDirectoryW(buffer, MAX_PATH);
    if (n == 0 || n >= MAX_PATH) {
        Fail(L"The system folder was not found.");
    }

    return buffer;
}

DWORD RunCommand(MSIHANDLE h, const std::wstring& file, const std::wstring& command, const std::wstring& directory, DWORD timeoutMs, HANDLE user) {
    STARTUPINFOW startup{};
    startup.cb = sizeof(startup);
    startup.dwFlags = STARTF_USESHOWWINDOW;
    startup.wShowWindow = SW_HIDE;
    PROCESS_INFORMATION info{};
    std::wstring writable = command;
    if (user != nullptr) {
        LPVOID environment = nullptr;
        CreateEnvironmentBlock(&environment, user, FALSE);
        const BOOL started = CreateProcessAsUserW(user, nullptr, writable.data(), nullptr, nullptr, FALSE, CREATE_NO_WINDOW | CREATE_UNICODE_ENVIRONMENT, environment,
                                                  directory.c_str(), &startup, &info);
        const DWORD error = GetLastError();
        if (environment != nullptr) {
            DestroyEnvironmentBlock(environment);
        }

        if (started == FALSE) {
            FailWin32(L"Could not start '" + file + L"' as the signed in user", error);
        }
    } else if (CreateProcessW(nullptr, writable.data(), nullptr, nullptr, FALSE, CREATE_NO_WINDOW, nullptr, directory.c_str(), &startup, &info) == FALSE) {
        FailWin32(L"Could not start '" + file + L"'", GetLastError());
    }

    CloseHandle(info.hThread);
    DWORD code = 1;
    if (WaitForSingleObject(info.hProcess, timeoutMs) == WAIT_TIMEOUT) {
        TerminateProcess(info.hProcess, 1);
        CloseHandle(info.hProcess);
        Fail(L"'" + file + L"' did not finish within " + std::to_wstring(timeoutMs / 60000) + L" minutes and was stopped.");
    }

    GetExitCodeProcess(info.hProcess, &code);
    CloseHandle(info.hProcess);
    LogInfo(h, L"'" + file + L"' finished with exit code " + std::to_wstring(code) + L".");
    return code;
}

}  // namespace internal

namespace steps {
namespace {

constexpr size_t kMaxScriptText = 64 * 1024;
constexpr size_t kMaxItems = 200000;
constexpr int kMaxDepth = 64;
constexpr DWORD kRunTimeoutMs = 30 * 60 * 1000;
constexpr DWORD kCloseWaitMs = 10 * 1000;

// ---------------------------------------------------------------- path helpers

std::wstring Lower(std::wstring text) {
    for (wchar_t& c : text) {
        c = static_cast<wchar_t>(towlower(c));
    }

    return text;
}

// Absolute path with no ".." or "." left, forward slashes turned around, no trailing backslash (a root keeps it). Fails for a relative path.
std::wstring FullPath(const std::wstring& raw) {
    const std::wstring cleaned = installo_checks::CleanPath(raw);
    if (!installo_checks::IsAbsolutePath(cleaned)) {
        Fail(L"The path '" + raw + L"' is not an absolute path (a drive path or a UNC path).");
    }

    wchar_t full[2 * MAX_PATH]{};
    const DWORD n = GetFullPathNameW(cleaned.c_str(), static_cast<DWORD>(sizeof(full) / sizeof(full[0])), full, nullptr);
    if (n == 0 || n >= sizeof(full) / sizeof(full[0])) {
        Fail(L"The path '" + raw + L"' is not valid or is too long.");
    }

    std::wstring path = full;
    if (path.compare(0, 4, L"\\\\?\\") == 0) {
        path = path.substr(4);
    }

    while (path.size() > 3 && path.back() == L'\\') {
        path.pop_back();
    }

    return path;
}

size_t RootLength(const std::wstring& path) {
    if (path.size() >= 3 && path[1] == L':') {
        return 3;
    }

    size_t slashes = 0;
    for (size_t i = 2; i < path.size(); ++i) {
        if (path[i] == L'\\' && ++slashes == 2) {
            return i + 1;
        }
    }

    return path.size();
}

bool IsLink(DWORD attributes) {
    return attributes != INVALID_FILE_ATTRIBUTES && (attributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0;
}

// Fails when the path, or any folder above it, is a link. A part that does not exist yet is fine.
void RequireNoLink(const std::wstring& path) {
    const size_t root = RootLength(path);
    size_t pos = root;
    while (pos <= path.size()) {
        size_t end = path.find(L'\\', pos);
        if (end == std::wstring::npos) {
            end = path.size();
        }

        if (end > pos) {
            const DWORD attributes = GetFileAttributesW(path.substr(0, end).c_str());
            if (IsLink(attributes)) {
                Fail(L"'" + path.substr(0, end) + L"' is a link (junction or symbolic link). Steps never follow links.");
            }
        }

        pos = end + 1;
    }
}

void RequireAllowedTarget(const std::wstring& path) {
    if (installo_checks::IsRefusedRoot(path)) {
        Fail(L"The path '" + path + L"' is a drive root or a system or profile folder. A step does not work on it.");
    }
}

bool IsDirectoryAttr(DWORD attributes) {
    return attributes != INVALID_FILE_ATTRIBUTES && (attributes & FILE_ATTRIBUTE_DIRECTORY) != 0;
}

std::wstring Parent(const std::wstring& path) {
    const size_t slash = path.find_last_of(L'\\');
    return slash == std::wstring::npos || slash < RootLength(path) ? path.substr(0, RootLength(path)) : path.substr(0, slash);
}

bool Contains(const std::wstring& outer, const std::wstring& inner) {
    // true when inner is outer or below it
    const std::wstring a = Lower(outer.back() == L'\\' ? outer : outer + L"\\");
    const std::wstring b = Lower(inner.back() == L'\\' ? inner : inner + L"\\");
    return b.compare(0, a.size(), a) == 0;
}

std::vector<std::wstring> Lines(const std::wstring& text) {
    std::vector<std::wstring> out;
    for (const std::wstring& line : Split(text, L'\n')) {
        const std::wstring t = Trim(line);
        if (!t.empty()) {
            out.push_back(t);
        }
    }

    return out;
}

bool MatchAny(const std::vector<std::wstring>& patterns, const std::wstring& relative, const std::wstring& name) {
    for (const std::wstring& p : patterns) {
        if (installo_checks::WildcardMatch(p.c_str(), p.find(L'\\') != std::wstring::npos || p.find(L'/') != std::wstring::npos ? relative.c_str() : name.c_str())) {
            return true;
        }
    }

    return false;
}

// ---------------------------------------------------------------- the installing user

// The user whose session started the setup (the active console session). Reading a source folder as that user keeps a source the
// administrator account cannot reach, or should not reach, out of the copy. When no such user exists the read happens as SYSTEM.
class UserToken {
public:
    UserToken() {
        const DWORD session = WTSGetActiveConsoleSessionId();
        HANDLE primary = nullptr;
        if (session != 0xFFFFFFFF && WTSQueryUserToken(session, &primary) != FALSE) {
            primary_ = primary;
        }
    }

    ~UserToken() {
        if (primary_ != nullptr) {
            CloseHandle(primary_);
        }
    }

    UserToken(const UserToken&) = delete;
    UserToken& operator=(const UserToken&) = delete;
    bool Available() const { return primary_ != nullptr; }
    HANDLE Primary() const { return primary_; }

private:
    HANDLE primary_ = nullptr;
};

class Impersonation {
public:
    explicit Impersonation(const UserToken& token) {
        if (token.Available()) {
            HANDLE duplicate = nullptr;
            if (DuplicateTokenEx(token.Primary(), TOKEN_QUERY | TOKEN_IMPERSONATE | TOKEN_DUPLICATE, nullptr, SecurityImpersonation, TokenImpersonation, &duplicate) != FALSE) {
                active_ = ImpersonateLoggedOnUser(duplicate) != FALSE;
                CloseHandle(duplicate);
            }
        }
    }

    ~Impersonation() {
        if (active_) {
            RevertToSelf();
        }
    }

    Impersonation(const Impersonation&) = delete;
    Impersonation& operator=(const Impersonation&) = delete;

private:
    bool active_ = false;
};

// ---------------------------------------------------------------- journal and manifest

std::wstring StepsDirectory() {
    PWSTR common = nullptr;
    if (FAILED(SHGetKnownFolderPath(FOLDERID_ProgramFilesCommon, 0, nullptr, &common))) {
        Fail(L"Could not find the Common Files folder for the step manifest.");
    }

    const std::wstring base = std::wstring(common) + L"\\Installo";
    CoTaskMemFree(common);
    const std::wstring dir = base + L"\\Steps";
    internal::ProtectedDirectory(base);
    internal::ProtectedDirectory(dir);
    return dir;
}

std::wstring ManifestPath(const std::wstring& upgradeCode) {
    if (!IsProductCode(upgradeCode)) {
        Fail(L"The upgrade code is not valid.");
    }

    return StepsDirectory() + L"\\" + upgradeCode + L".manifest";
}

struct Entry {
    std::wstring step;
    wchar_t type = L'F';  // F file, D folder
    std::wstring path;
};

std::vector<Entry> LoadManifest(const std::wstring& file) {
    std::vector<Entry> entries;
    if (GetFileAttributesW(file.c_str()) == INVALID_FILE_ATTRIBUTES) {
        return entries;
    }

    for (const std::wstring& line : Split(FromUtf8(ReadAllBytes(file)), L'\n')) {
        const std::wstring t = line.size() && line.back() == L'\r' ? line.substr(0, line.size() - 1) : line;
        const std::vector<std::wstring> parts = Split(t, L'\t');
        if (parts.size() == 3 && (parts[1] == L"F" || parts[1] == L"D") && installo_checks::IsAbsolutePath(parts[2])) {
            entries.push_back({parts[0], parts[1][0], parts[2]});
        }
    }

    return entries;
}

void SaveManifest(const std::wstring& file, const std::vector<Entry>& entries) {
    if (entries.empty()) {
        DeleteFileW(file.c_str());
        return;
    }

    std::wstring text;
    for (const Entry& e : entries) {
        text += e.step + L"\t" + std::wstring(1, e.type) + L"\t" + e.path + L"\n";
    }

    const std::wstring temp = file + L".new";
    WriteAllBytes(temp, ToUtf8(text));
    if (MoveFileExW(temp.c_str(), file.c_str(), MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH) == FALSE) {
        const DWORD error = GetLastError();
        DeleteFileW(temp.c_str());
        FailWin32(L"Could not write the step manifest", error);
    }
}

bool Owned(const std::vector<Entry>& entries, const std::wstring& step, const std::wstring& path) {
    const std::wstring key = Lower(path);
    return std::any_of(entries.begin(), entries.end(), [&](const Entry& e) { return e.step == step && Lower(e.path) == key; });
}

void ManifestAdd(const std::wstring& upgradeCode, const std::wstring& step, const std::vector<Entry>& created) {
    if (created.empty()) {
        return;
    }

    const std::wstring file = ManifestPath(upgradeCode);
    std::vector<Entry> entries = LoadManifest(file);
    for (const Entry& e : created) {
        if (!Owned(entries, step, e.path)) {
            entries.push_back({step, e.type, e.path});
        }
    }

    SaveManifest(file, entries);
}

// The journal of a record: the paths the step created, so that a rollback can remove them. One line "F|D<TAB>path"; "R" marks a run step that started.
std::wstring LogPath(const Record& record) {
    const std::wstring token = record.Get(L"Token");
    const std::wstring idx = record.Get(L"Idx");
    if (!IsValidToken(token) || !IsValidIdx(idx)) {
        Fail(L"The step has an invalid journal name.");
    }

    return internal::JournalDirectory() + L"\\" + token + L"." + idx + L".log";
}

void AppendLog(const std::wstring& file, const std::wstring& line) {
    HANDLE h = CreateFileW(file.c_str(), FILE_APPEND_DATA, 0, nullptr, OPEN_ALWAYS, FILE_ATTRIBUTE_NORMAL | FILE_FLAG_OPEN_REPARSE_POINT, nullptr);
    if (h == INVALID_HANDLE_VALUE) {
        FailWin32(L"Could not write the rollback journal", GetLastError());
    }

    const std::string bytes = ToUtf8(line + L"\n");
    DWORD written = 0;
    const BOOL ok = WriteFile(h, bytes.data(), static_cast<DWORD>(bytes.size()), &written, nullptr);
    CloseHandle(h);
    if (ok == FALSE) {
        FailWin32(L"Could not write the rollback journal", GetLastError());
    }
}

// What one step created, written to the journal as it happens and to the manifest when the step is done.
struct Created {
    std::wstring log;
    std::vector<Entry> entries;

    void Add(wchar_t type, const std::wstring& path) {
        AppendLog(log, std::wstring(1, type) + L"\t" + path);
        entries.push_back({L"", type, path});
    }
};

// ---------------------------------------------------------------- folders and files

// Creates the folder and its missing parents; every folder that did not exist is recorded.
void EnsureFolder(const std::wstring& folder, Created& created) {
    RequireNoLink(folder);
    const DWORD attributes = GetFileAttributesW(folder.c_str());
    if (attributes != INVALID_FILE_ATTRIBUTES) {
        if (!IsDirectoryAttr(attributes)) {
            Fail(L"'" + folder + L"' exists and is not a folder.");
        }

        return;
    }

    const std::wstring parent = Parent(folder);
    if (parent.size() < folder.size()) {
        EnsureFolder(parent, created);
    }

    if (CreateDirectoryW(folder.c_str(), nullptr) == FALSE) {
        const DWORD error = GetLastError();
        if (error != ERROR_ALREADY_EXISTS) {
            FailWin32(L"Could not create the folder '" + folder + L"'", error);
        }

        return;
    }

    created.Add(L'D', folder);
}

struct SourceItem {
    std::wstring relative;
    bool directory = false;
    FILETIME written{};
};

// Lists the source below root (as the installing user), without links. Include applies to files; exclude to files and folders.
void Enumerate(const std::wstring& root, const std::wstring& relative, const std::vector<std::wstring>& include, const std::vector<std::wstring>& exclude,
               std::vector<SourceItem>& items, int depth, size_t& skippedLinks) {
    if (depth > kMaxDepth) {
        Fail(L"The folder '" + root + L"' is nested too deeply.");
    }

    const std::wstring folder = relative.empty() ? root : root + L"\\" + relative;
    WIN32_FIND_DATAW data{};
    HANDLE find = FindFirstFileExW((folder + L"\\*").c_str(), FindExInfoBasic, &data, FindExSearchNameMatch, nullptr, 0);
    if (find == INVALID_HANDLE_VALUE) {
        const DWORD error = GetLastError();
        if (error == ERROR_FILE_NOT_FOUND) {
            return;
        }

        FailWin32(L"Could not read the folder '" + folder + L"'", error);
    }

    std::vector<WIN32_FIND_DATAW> found;
    do {
        const std::wstring name = data.cFileName;
        if (name != L"." && name != L"..") {
            found.push_back(data);
        }
    } while (FindNextFileW(find, &data) != FALSE);

    FindClose(find);
    for (const WIN32_FIND_DATAW& d : found) {
        const std::wstring name = d.cFileName;
        const std::wstring rel = relative.empty() ? name : relative + L"\\" + name;
        if (IsLink(d.dwFileAttributes)) {
            ++skippedLinks;
            continue;
        }

        if (!exclude.empty() && MatchAny(exclude, rel, name)) {
            continue;
        }

        const bool directory = (d.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0;
        if (items.size() >= kMaxItems) {
            Fail(L"The folder '" + root + L"' holds too many entries for a copy step.");
        }

        if (directory) {
            if (include.empty()) {
                items.push_back({rel, true, d.ftLastWriteTime});
            }

            Enumerate(root, rel, include, exclude, items, depth + 1, skippedLinks);
        } else if (include.empty() || MatchAny(include, rel, name)) {
            items.push_back({rel, false, d.ftLastWriteTime});
        }
    }
}

// Copies one file. The source is opened as the installing user; the destination is written as SYSTEM and never through a link.
void CopyFileStep(const UserToken& user, const std::wstring& source, const std::wstring& destination, const FILETIME& written, const std::wstring& overwrite,
                  Created& created, size_t& copied, size_t& skipped) {
    const DWORD existing = GetFileAttributesW(destination.c_str());
    const bool exists = existing != INVALID_FILE_ATTRIBUTES;
    if (exists) {
        if (IsLink(existing) || IsDirectoryAttr(existing)) {
            Fail(L"'" + destination + L"' is a link or a folder where a file is expected.");
        }

        if (overwrite == L"Never") {
            ++skipped;
            return;
        }

        if (overwrite == L"Newer") {
            WIN32_FILE_ATTRIBUTE_DATA info{};
            if (GetFileAttributesExW(destination.c_str(), GetFileExInfoStandard, &info) != FALSE && CompareFileTime(&written, &info.ftLastWriteTime) <= 0) {
                ++skipped;
                return;
            }
        }
    }

    HANDLE in = INVALID_HANDLE_VALUE;
    {
        Impersonation as(user);
        in = CreateFileW(source.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_DELETE, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL | FILE_FLAG_OPEN_REPARSE_POINT | FILE_FLAG_SEQUENTIAL_SCAN, nullptr);
    }

    if (in == INVALID_HANDLE_VALUE) {
        FailWin32(L"Could not read '" + source + L"'", GetLastError());
    }

    BY_HANDLE_FILE_INFORMATION info{};
    if (GetFileInformationByHandle(in, &info) == FALSE || IsLink(info.dwFileAttributes) || (info.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0) {
        CloseHandle(in);
        ++skipped;
        return;
    }

    RequireNoLink(Parent(destination));
    if (exists && (existing & FILE_ATTRIBUTE_READONLY) != 0) {
        SetFileAttributesW(destination.c_str(), FILE_ATTRIBUTE_NORMAL);
    }

    HANDLE out = CreateFileW(destination.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL | FILE_FLAG_OPEN_REPARSE_POINT, nullptr);
    if (out == INVALID_HANDLE_VALUE) {
        const DWORD error = GetLastError();
        CloseHandle(in);
        FailWin32(L"Could not write '" + destination + L"'", error);
    }

    if (!exists) {
        created.Add(L'F', destination);
    }

    std::vector<char> buffer(256 * 1024);
    DWORD error = ERROR_SUCCESS;
    while (true) {
        DWORD read = 0;
        if (ReadFile(in, buffer.data(), static_cast<DWORD>(buffer.size()), &read, nullptr) == FALSE) {
            error = GetLastError();
            break;
        }

        if (read == 0) {
            break;
        }

        DWORD done = 0;
        if (WriteFile(out, buffer.data(), read, &done, nullptr) == FALSE || done != read) {
            error = GetLastError() == ERROR_SUCCESS ? ERROR_WRITE_FAULT : GetLastError();
            break;
        }
    }

    if (error == ERROR_SUCCESS) {
        SetFileTime(out, nullptr, nullptr, &written);
    }

    CloseHandle(out);
    CloseHandle(in);
    if (error != ERROR_SUCCESS) {
        FailWin32(L"Could not copy '" + source + L"' to '" + destination + L"'", error);
    }

    ++copied;
}

// The line under the status text of the installer window: what the step is working on right now ("12 / 340   bin\\tool.dll").
// With `total` above zero the record also carries "index of total" (fields 2 and 3, marked by field 4), which the Installo window
// shows as the percentage of the bar while the step runs. Other installer windows show only the text.
// It is throttled unless `force`, since every message crosses to the installer process.
void Detail(MSIHANDLE h, const std::wstring& text, bool force = false, size_t index = 0, size_t total = 0) {
    static DWORD last = 0;
    const DWORD now = GetTickCount();
    if (!force && now - last < 100) {
        return;
    }

    last = now;
    PMSIHANDLE record = MsiCreateRecord(total > 0 ? 4 : 1);
    MsiRecordSetStringW(record, 0, L"[1]");
    MsiRecordSetStringW(record, 1, text.c_str());
    if (total > 0) {
        MsiRecordSetInteger(record, 2, static_cast<int>(std::min<size_t>(index, 0x7FFFFFFF)));
        MsiRecordSetInteger(record, 3, static_cast<int>(std::min<size_t>(total, 0x7FFFFFFF)));
        MsiRecordSetStringW(record, 4, L"InstalloStepProgress");
    }

    MsiProcessMessage(h, INSTALLMESSAGE_ACTIONDATA, record);
}

void DoCopy(MSIHANDLE h, const Record& r, const UserToken& user, Created& created) {
    const std::wstring source = FullPath(r.Require(L"Source"));
    const std::wstring destination = FullPath(r.Require(L"Target"));
    RequireAllowedTarget(destination);
    if (Contains(source, destination)) {
        Fail(L"The source '" + source + L"' is, or contains, the destination '" + destination + L"'. A copy step would copy into itself.");
    }

    DWORD attributes = INVALID_FILE_ATTRIBUTES;
    {
        Impersonation as(user);
        attributes = GetFileAttributesW(source.c_str());
    }

    if (attributes == INVALID_FILE_ATTRIBUTES) {
        Fail(L"The source '" + source + L"' does not exist or cannot be read by the installing user.");
    }

    if (IsLink(attributes)) {
        Fail(L"The source '" + source + L"' is a link. Steps never follow links.");
    }

    const std::wstring overwrite = r.Get(L"Overwrite");
    size_t copied = 0;
    size_t skipped = 0;
    if (!IsDirectoryAttr(attributes)) {
        EnsureFolder(destination, created);
        const std::wstring name = source.substr(source.find_last_of(L'\\') + 1);
        Detail(h, name, true);
        WIN32_FILE_ATTRIBUTE_DATA info{};
        {
            Impersonation as(user);
            GetFileAttributesExW(source.c_str(), GetFileExInfoStandard, &info);
        }

        CopyFileStep(user, source, destination + L"\\" + name, info.ftLastWriteTime, overwrite, created, copied, skipped);
    } else {
        std::vector<SourceItem> items;
        size_t links = 0;
        {
            Impersonation as(user);
            Enumerate(source, L"", Lines(r.Get(L"Include")), Lines(r.Get(L"Exclude")), items, 0, links);
        }

        EnsureFolder(destination, created);
        // folders first (a parent is listed before its content), then the files
        for (const SourceItem& item : items) {
            if (item.directory) {
                EnsureFolder(destination + L"\\" + item.relative, created);
            }
        }

        const size_t total = static_cast<size_t>(std::count_if(items.begin(), items.end(), [](const SourceItem& item) { return !item.directory; }));
        size_t index = 0;
        for (const SourceItem& item : items) {
            if (!item.directory) {
                Detail(h, std::to_wstring(index + 1) + L" / " + std::to_wstring(total) + L"   " + item.relative, index == 0, index, total);
                ++index;
                const std::wstring target = destination + L"\\" + item.relative;
                EnsureFolder(Parent(target), created);
                CopyFileStep(user, source + L"\\" + item.relative, target, item.written, overwrite, created, copied, skipped);
            }
        }

        if (total > 0) {
            Detail(h, std::to_wstring(total) + L" / " + std::to_wstring(total), true, total, total);
        }

        if (links > 0) {
            LogInfo(h, L"Steps: " + std::to_wstring(links) + L" link(s) in '" + source + L"' were skipped (links are never followed).");
        }
    }

    LogInfo(h, L"Steps: copy '" + source + L"' to '" + destination + L"': " + std::to_wstring(copied) + L" copied, " + std::to_wstring(skipped) + L" left as they were.");
}

void DeleteTree(MSIHANDLE h, const std::wstring& folder, const std::vector<std::wstring>& include, const std::vector<std::wstring>& exclude, const std::wstring& relative,
                int depth, size_t& deleted) {
    if (depth > kMaxDepth) {
        Fail(L"The folder '" + folder + L"' is nested too deeply.");
    }

    const std::wstring here = relative.empty() ? folder : folder + L"\\" + relative;
    WIN32_FIND_DATAW data{};
    HANDLE find = FindFirstFileExW((here + L"\\*").c_str(), FindExInfoBasic, &data, FindExSearchNameMatch, nullptr, 0);
    if (find == INVALID_HANDLE_VALUE) {
        return;
    }

    std::vector<WIN32_FIND_DATAW> found;
    do {
        const std::wstring name = data.cFileName;
        if (name != L"." && name != L"..") {
            found.push_back(data);
        }
    } while (FindNextFileW(find, &data) != FALSE);

    FindClose(find);
    for (const WIN32_FIND_DATAW& d : found) {
        const std::wstring name = d.cFileName;
        const std::wstring rel = relative.empty() ? name : relative + L"\\" + name;
        const std::wstring path = folder + L"\\" + rel;
        if (IsLink(d.dwFileAttributes)) {
            continue;  // a link is neither followed nor removed
        }

        if (!exclude.empty() && MatchAny(exclude, rel, name)) {
            continue;
        }

        if ((d.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0) {
            DeleteTree(h, folder, include, exclude, rel, depth + 1, deleted);
            if (include.empty()) {
                RemoveDirectoryW(path.c_str());  // only when empty (excluded files may remain)
            }
        } else if (include.empty() || MatchAny(include, rel, name)) {
            Detail(h, rel);
            SetFileAttributesW(path.c_str(), FILE_ATTRIBUTE_NORMAL);
            if (DeleteFileW(path.c_str()) == FALSE) {
                FailWin32(L"Could not delete '" + path + L"'", GetLastError());
            }

            ++deleted;
        }
    }
}

void DoDelete(MSIHANDLE h, const Record& r) {
    const std::wstring path = FullPath(r.Require(L"Source"));
    RequireAllowedTarget(path);
    const DWORD attributes = GetFileAttributesW(path.c_str());
    if (attributes == INVALID_FILE_ATTRIBUTES) {
        LogInfo(h, L"Steps: delete '" + path + L"': nothing there.");
        return;
    }

    RequireNoLink(path);
    size_t deleted = 0;
    if (IsDirectoryAttr(attributes)) {
        DeleteTree(h, path, Lines(r.Get(L"Include")), Lines(r.Get(L"Exclude")), L"", 0, deleted);
    } else {
        SetFileAttributesW(path.c_str(), FILE_ATTRIBUTE_NORMAL);
        if (DeleteFileW(path.c_str()) == FALSE) {
            FailWin32(L"Could not delete '" + path + L"'", GetLastError());
        }

        deleted = 1;
    }

    LogInfo(h, L"Steps: delete '" + path + L"': " + std::to_wstring(deleted) + L" file(s) deleted.");
}

void DoCreateFolder(MSIHANDLE h, const Record& r, Created& created) {
    const std::wstring path = FullPath(r.Require(L"Source"));
    RequireAllowedTarget(path);
    EnsureFolder(path, created);
    LogInfo(h, L"Steps: create folder '" + path + L"'.");
}

std::string EncodeText(const std::wstring& text, const std::wstring& encoding) {
    if (encoding == L"Utf16") {
        std::string bytes = "\xFF\xFE";
        bytes.append(reinterpret_cast<const char*>(text.data()), text.size() * sizeof(wchar_t));
        return bytes;
    }

    if (encoding == L"Ansi") {
        if (text.empty()) {
            return std::string();
        }

        BOOL lossy = FALSE;
        const int n = WideCharToMultiByte(CP_ACP, WC_NO_BEST_FIT_CHARS, text.data(), static_cast<int>(text.size()), nullptr, 0, nullptr, &lossy);
        std::string bytes(static_cast<size_t>(n), '\0');
        WideCharToMultiByte(CP_ACP, WC_NO_BEST_FIT_CHARS, text.data(), static_cast<int>(text.size()), bytes.data(), n, nullptr, &lossy);
        if (lossy != FALSE) {
            Fail(L"The text cannot be written as ANSI: it has characters the code page of this computer does not have. Use utf8.");
        }

        return bytes;
    }

    return (encoding == L"Utf8Bom" ? std::string("\xEF\xBB\xBF") : std::string()) + ToUtf8(text);
}

void DoWriteFile(MSIHANDLE h, const Record& r, Created& created) {
    const std::wstring path = FullPath(r.Require(L"Source"));
    RequireAllowedTarget(path);
    const DWORD existing = GetFileAttributesW(path.c_str());
    if (existing != INVALID_FILE_ATTRIBUTES) {
        if (IsLink(existing) || IsDirectoryAttr(existing)) {
            Fail(L"'" + path + L"' is a link or a folder where a file is expected.");
        }

        if (r.Get(L"Overwrite") == L"Never") {
            LogInfo(h, L"Steps: write file '" + path + L"': it exists, left as it is.");
            return;
        }
    }

    EnsureFolder(Parent(path), created);
    RequireNoLink(Parent(path));
    if (existing != INVALID_FILE_ATTRIBUTES && (existing & FILE_ATTRIBUTE_READONLY) != 0) {
        SetFileAttributesW(path.c_str(), FILE_ATTRIBUTE_NORMAL);
    }

    const std::string bytes = EncodeText(r.Get(L"Content"), r.Get(L"Encoding"));
    HANDLE file = CreateFileW(path.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL | FILE_FLAG_OPEN_REPARSE_POINT, nullptr);
    if (file == INVALID_HANDLE_VALUE) {
        FailWin32(L"Could not write '" + path + L"'", GetLastError());
    }

    if (existing == INVALID_FILE_ATTRIBUTES) {
        created.Add(L'F', path);
    }

    DWORD written = 0;
    const BOOL ok = bytes.empty() || WriteFile(file, bytes.data(), static_cast<DWORD>(bytes.size()), &written, nullptr);
    const DWORD error = GetLastError();
    CloseHandle(file);
    if (ok == FALSE) {
        FailWin32(L"Could not write '" + path + L"'", error);
    }

    LogInfo(h, L"Steps: wrote file '" + path + L"'.");
}

// ---------------------------------------------------------------- programs

std::vector<std::wstring> SplitArguments(const std::wstring& text) {
    std::vector<std::wstring> out;
    size_t pos = 0;
    while (pos < text.size()) {
        while (pos < text.size() && iswspace(text[pos])) {
            ++pos;
        }

        size_t end = pos;
        while (end < text.size() && !iswspace(text[end])) {
            ++end;
        }

        if (end > pos) {
            out.push_back(text.substr(pos, end - pos));
        }

        pos = end;
    }

    return out;
}

std::wstring DecodeScript(const std::string& bytes) {
    if (bytes.size() >= 2 && static_cast<unsigned char>(bytes[0]) == 0xFF && static_cast<unsigned char>(bytes[1]) == 0xFE) {
        return std::wstring(reinterpret_cast<const wchar_t*>(bytes.data() + 2), (bytes.size() - 2) / sizeof(wchar_t));
    }

    const size_t skip = bytes.size() >= 3 && static_cast<unsigned char>(bytes[0]) == 0xEF && static_cast<unsigned char>(bytes[1]) == 0xBB && static_cast<unsigned char>(bytes[2]) == 0xBF ? 3 : 0;
    const std::string body = bytes.substr(skip);
    if (body.empty()) {
        return L"";
    }

    int n = MultiByteToWideChar(CP_UTF8, MB_ERR_INVALID_CHARS, body.data(), static_cast<int>(body.size()), nullptr, 0);
    UINT cp = CP_UTF8;
    if (n <= 0) {
        cp = CP_ACP;
        n = MultiByteToWideChar(cp, 0, body.data(), static_cast<int>(body.size()), nullptr, 0);
    }

    std::wstring text(static_cast<size_t>(n), L'\0');
    MultiByteToWideChar(cp, 0, body.data(), static_cast<int>(body.size()), text.data(), n);
    return text;
}

std::string ReadBinary(MSIHANDLE database, const std::wstring& name) {
    if (!IsPropertyName(name)) {
        Fail(L"The script name '" + name + L"' is not valid.");
    }

    PMSIHANDLE view;
    UINT rc = MsiDatabaseOpenViewW(database, (L"SELECT `Data` FROM `Binary` WHERE `Name`='" + name + L"'").c_str(), &view);
    if (rc == ERROR_SUCCESS) {
        rc = MsiViewExecute(view, 0);
    }

    PMSIHANDLE row;
    if (rc == ERROR_SUCCESS) {
        rc = MsiViewFetch(view, &row);
    }

    if (rc != ERROR_SUCCESS) {
        FailWin32(L"The script '" + name + L"' is missing from the package", rc);
    }

    std::string bytes;
    std::vector<char> buffer(16 * 1024);
    while (true) {
        DWORD size = static_cast<DWORD>(buffer.size());
        rc = MsiRecordReadStream(row, 1, buffer.data(), &size);
        if (rc != ERROR_SUCCESS) {
            FailWin32(L"Could not read the script '" + name + L"'", rc);
        }

        if (size == 0) {
            break;
        }

        bytes.append(buffer.data(), size);
        if (bytes.size() > kMaxScriptText * 2) {
            Fail(L"The script '" + name + L"' is too large.");
        }
    }

    return bytes;
}

std::wstring EndsWith(const std::wstring& path) {
    const size_t dot = path.find_last_of(L'.');
    return dot == std::wstring::npos ? L"" : Lower(path.substr(dot));
}

bool HasCmdMeta(const std::wstring& text) {
    return text.find_first_of(L"&|<>^%!\"\r\n") != std::wstring::npos;
}

// Runs a file with the given arguments and waits. Returns the exit code. file is an absolute path of an installed file or of a script the
// action wrote itself.
DWORD RunProgram(MSIHANDLE h, const std::wstring& file, const std::vector<std::wstring>& arguments, bool asUser, const UserToken& user) {
    const std::wstring extension = EndsWith(file);
    std::wstring command;
    if (extension == L".ps1") {
        command = installo_checks::QuoteArgument(internal::SystemFolder() + L"\\WindowsPowerShell\\v1.0\\powershell.exe") + L" -NoProfile -NonInteractive -ExecutionPolicy Bypass -File " + installo_checks::QuoteArgument(file);
    } else if (extension == L".exe") {
        command = installo_checks::QuoteArgument(file);
    } else if (extension == L".cmd" || extension == L".bat") {
        for (const std::wstring& a : arguments) {
            if (HasCmdMeta(a)) {
                Fail(L"An argument for a .cmd or .bat file contains a character cmd.exe would interpret (& | < > ^ % ! or a quote). Use a .ps1 file or an .exe instead.");
            }
        }

        if (HasCmdMeta(file)) {
            Fail(L"The path of the .cmd or .bat file contains a character cmd.exe would interpret.");
        }

        command = installo_checks::QuoteArgument(internal::SystemFolder() + L"\\cmd.exe") + L" /d /c \"\"" + file + L"\"";
    } else {
        Fail(L"The file '" + file + L"' is not a .ps1, .exe, .cmd or .bat file.");
    }

    for (const std::wstring& a : arguments) {
        command += L" " + (extension == L".cmd" || extension == L".bat" ? L"\"" + a + L"\"" : installo_checks::QuoteArgument(a));
    }

    if (extension == L".cmd" || extension == L".bat") {
        command += L"\"";
    }

    if (asUser && !user.Available()) {
        Fail(L"A step with asUser needs a user who is signed in at this computer, and none was found.");
    }

    return internal::RunCommand(h, file, command, Parent(file), kRunTimeoutMs, asUser ? user.Primary() : nullptr);
}

// A bundled script is written to the journal folder (administrators only), run from there and deleted again.
class ScriptFile {
public:
    ScriptFile(const Record& record, const std::wstring& text) {
        if (text.size() > kMaxScriptText) {
            Fail(L"The script is larger than 64 KB.");
        }

        path_ = internal::JournalDirectory() + L"\\" + record.Get(L"Token") + L"." + record.Get(L"Idx") + L".run.ps1";
        WriteAllBytes(path_, "\xEF\xBB\xBF" + ToUtf8(text));
    }

    ~ScriptFile() { DeleteFileW(path_.c_str()); }
    ScriptFile(const ScriptFile&) = delete;
    ScriptFile& operator=(const ScriptFile&) = delete;
    const std::wstring& Path() const { return path_; }

private:
    std::wstring path_;
};

void DoRun(MSIHANDLE h, const Record& r, const UserToken& user, bool rollback) {
    const bool asUser = r.Get(L"AsUser") == L"Yes";
    const std::wstring text = r.Get(rollback ? L"RollbackScript" : L"Script");
    const std::vector<std::wstring> arguments = SplitArguments(r.Get(rollback ? L"RollbackArguments" : L"Arguments"));
    DWORD code = 0;
    if (!text.empty()) {
        ScriptFile script(r, text);
        code = RunProgram(h, script.Path(), arguments, false, user);
    } else {
        const std::wstring file = FullPath(r.Require(rollback ? L"Rollback" : L"Source"));
        const DWORD attributes = GetFileAttributesW(file.c_str());
        if (attributes == INVALID_FILE_ATTRIBUTES || IsDirectoryAttr(attributes) || IsLink(attributes)) {
            Fail(L"The file '" + file + L"' to run was not found.");
        }

        RequireNoLink(file);
        if (!asUser && pinned::RunsAsSystem()) {
            const std::wstring reason = UnprotectedProgramReason(file);
            if (!reason.empty()) {
                const std::wstring message = L"'" + file + L"' is not run as LocalSystem: " + reason + L". Install below Program Files or restrict the folder permissions.";
                if (r.Get(L"Phase") != L"uninstall") {
                    Fail(message);
                }

                LogInfo(h, L"Steps: " + message + L" The removal continues without it.");  // the product must stay removable
                return;
            }
        }

        code = RunProgram(h, file, arguments, asUser, user);
    }

    if (code != 0) {
        Fail(std::wstring(rollback ? L"The rollback program" : L"The program") + L" ended with exit code " + std::to_wstring(code) + L".");
    }
}

struct WindowSearch {
    DWORD pid;
};

BOOL CALLBACK CloseWindows(HWND window, LPARAM lp) {
    DWORD pid = 0;
    GetWindowThreadProcessId(window, &pid);
    if (pid == reinterpret_cast<WindowSearch*>(lp)->pid) {
        PostMessageW(window, WM_CLOSE, 0, 0);
    }

    return TRUE;
}

void DoCloseApp(MSIHANDLE h, const Record& r) {
    const std::wstring name = r.Require(L"Source");
    if (name.find_first_of(L"\\/:*?\"<>|") != std::wstring::npos) {
        Fail(L"closeApp needs a program file name such as Mill.exe, not a path.");
    }

    HANDLE snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
    if (snapshot == INVALID_HANDLE_VALUE) {
        return;
    }

    std::vector<DWORD> pids;
    PROCESSENTRY32W entry{};
    entry.dwSize = sizeof(entry);
    if (Process32FirstW(snapshot, &entry) != FALSE) {
        do {
            if (EqualsIgnoreCase(entry.szExeFile, name) && entry.th32ProcessID != GetCurrentProcessId()) {
                pids.push_back(entry.th32ProcessID);
            }
        } while (Process32NextW(snapshot, &entry) != FALSE);
    }

    CloseHandle(snapshot);
    for (const DWORD pid : pids) {
        HANDLE process = OpenProcess(SYNCHRONIZE | PROCESS_TERMINATE, FALSE, pid);
        if (process == nullptr) {
            continue;
        }

        WindowSearch search{pid};
        EnumWindows(CloseWindows, reinterpret_cast<LPARAM>(&search));
        if (WaitForSingleObject(process, kCloseWaitMs) == WAIT_TIMEOUT) {
            TerminateProcess(process, 1);
            WaitForSingleObject(process, 5000);
            LogInfo(h, L"Steps: " + name + L" (" + std::to_wstring(pid) + L") did not close within 10 seconds and was ended.");
        } else {
            LogInfo(h, L"Steps: " + name + L" (" + std::to_wstring(pid) + L") closed.");
        }

        CloseHandle(process);
    }
}

// ---------------------------------------------------------------- what the setup created

// Removes the files of the manifest entries (then their folders, deepest first, only when empty). A failure is logged and the next entry still runs.
void RemoveOwned(MSIHANDLE h, std::vector<Entry>& entries, const std::function<bool(const Entry&)>& selected, std::vector<Entry>& kept) {
    std::vector<Entry> files, folders;
    for (const Entry& e : entries) {
        if (!selected(e)) {
            kept.push_back(e);
        } else if (e.type == L'D') {
            folders.push_back(e);
        } else {
            files.push_back(e);
        }
    }

    for (const Entry& e : files) {
        try {
            const std::wstring path = FullPath(e.path);
            RequireAllowedTarget(path);
            const DWORD attributes = GetFileAttributesW(path.c_str());
            if (attributes == INVALID_FILE_ATTRIBUTES) {
                continue;
            }

            if (IsLink(attributes) || IsDirectoryAttr(attributes)) {
                LogInfo(h, L"Steps: '" + path + L"' is now a link or a folder, left alone.");
                continue;
            }

            RequireNoLink(Parent(path));
            SetFileAttributesW(path.c_str(), FILE_ATTRIBUTE_NORMAL);
            if (DeleteFileW(path.c_str()) == FALSE) {
                LogInfo(h, L"Steps: could not delete '" + path + L"' (" + Win32Message(GetLastError()) + L"), left in place.");
            }
        } catch (const Error& ex) {
            LogInfo(h, L"Steps: " + ex.message);
        }
    }

    std::sort(folders.begin(), folders.end(), [](const Entry& a, const Entry& b) { return a.path.size() > b.path.size(); });
    for (const Entry& e : folders) {
        try {
            const std::wstring path = FullPath(e.path);
            RequireAllowedTarget(path);
            const DWORD attributes = GetFileAttributesW(path.c_str());
            if (attributes != INVALID_FILE_ATTRIBUTES && IsDirectoryAttr(attributes) && !IsLink(attributes)) {
                RemoveDirectoryW(path.c_str());  // fails when the folder still holds something that is not ours
            }
        } catch (const Error& ex) {
            LogInfo(h, L"Steps: " + ex.message);
        }
    }
}

void DoUninstallOwned(MSIHANDLE h, const Record& r) {
    const std::wstring file = ManifestPath(r.Require(L"UpgradeCode"));
    std::vector<Entry> entries = LoadManifest(file);
    if (entries.empty()) {
        LogInfo(h, L"Steps: nothing recorded to remove.");
        return;
    }

    std::set<std::wstring> keep;
    for (const std::wstring& id : Lines(r.Get(L"Keep"))) {
        keep.insert(id);
    }

    std::vector<Entry> kept;
    RemoveOwned(h, entries, [&](const Entry& e) { return keep.find(e.step) == keep.end(); }, kept);
    DeleteFileW(file.c_str());  // the product is gone: what 'onUninstall: keep' left is no longer tracked
    LogInfo(h, L"Steps: removed what the setup created (" + std::to_wstring(entries.size() - kept.size()) + L" entries); " + std::to_wstring(kept.size()) + L" kept.");
}

void DoReconcile(MSIHANDLE h, const Record& r) {
    const std::wstring file = ManifestPath(r.Require(L"UpgradeCode"));
    std::vector<Entry> entries = LoadManifest(file);
    std::set<std::wstring> live;
    for (const std::wstring& id : Lines(r.Get(L"Live"))) {
        live.insert(id);
    }

    std::vector<Entry> kept;
    size_t before = entries.size();
    RemoveOwned(h, entries, [&](const Entry& e) { return live.find(e.step) == live.end(); }, kept);
    if (kept.size() != before) {
        SaveManifest(file, kept);
        LogInfo(h, L"Steps: removed " + std::to_wstring(before - kept.size()) + L" entries of steps that this version no longer has.");
    }
}

void Status(MSIHANDLE h, const Record& r) {
    const std::wstring text = r.Get(L"Status");
    if (text.empty()) {
        return;
    }

    PMSIHANDLE record = MsiCreateRecord(3);
    MsiRecordSetStringW(record, 1, (L"InstalloStep_" + r.Get(L"Name")).c_str());
    MsiRecordSetStringW(record, 2, text.c_str());
    MsiRecordSetStringW(record, 3, L"");
    MsiProcessMessage(h, INSTALLMESSAGE_ACTIONSTART, record);
}

void Apply(MSIHANDLE h, const Record& r) {
    const std::wstring kind = r.Get(L"Kind");
    try {
        if (kind == L"__uninstall") {
            DoUninstallOwned(h, r);
            return;
        }

        if (kind == L"__reconcile") {
            DoReconcile(h, r);
            return;
        }

        Status(h, r);
        UserToken user;
        if (r.Get(L"Op") == L"remove") {
            if (kind == L"run") {
                DoRun(h, r, user, true);
            }

            return;
        }

        Created created;
        created.log = LogPath(r);
        if (kind != L"copy" && kind != L"run") {
            Detail(h, r.Get(L"Source"), true);  // the folder, file or program the step works on
        }

        if (kind == L"copy") {
            DoCopy(h, r, user, created);
        } else if (kind == L"createFolder") {
            DoCreateFolder(h, r, created);
        } else if (kind == L"delete") {
            DoDelete(h, r);
        } else if (kind == L"writeFile") {
            DoWriteFile(h, r, created);
        } else if (kind == L"run") {
            AppendLog(created.log, L"R\tstarted");
            DoRun(h, r, user, false);
        } else if (kind == L"closeApp") {
            DoCloseApp(h, r);
        } else {
            Fail(L"Unknown step kind '" + kind + L"'.");
        }

        ManifestAdd(r.Require(L"UpgradeCode"), r.Get(L"Name"), created.entries);
    } catch (const Error& e) {
        if (r.Get(L"FailOnError") == L"No") {
            LogInfo(h, L"Steps: step '" + r.Get(L"Name") + L"' failed and is ignored (onError: continue): " + e.message);
            return;
        }

        Fail(L"The step '" + r.Get(L"Name") + L"' failed: " + e.message);
    }
}

void Undo(MSIHANDLE h, const Record& r) {
    const std::wstring kind = r.Get(L"Kind");
    if (kind == L"__uninstall" || kind == L"__reconcile" || r.Get(L"Op") == L"remove") {
        return;  // what an uninstall removed is not brought back
    }

    const std::wstring log = LogPath(r);
    std::string content;
    if (GetFileAttributesW(log.c_str()) == INVALID_FILE_ATTRIBUTES) {
        return;  // the step never started
    }

    content = ReadAllBytes(log);
    std::vector<std::wstring> created;
    bool ran = false;
    for (const std::wstring& line : Split(FromUtf8(content), L'\n')) {
        const std::vector<std::wstring> parts = Split(line.size() && line.back() == L'\r' ? line.substr(0, line.size() - 1) : line, L'\t');
        if (parts.size() == 2 && parts[0] == L"R") {
            ran = true;
        } else if (parts.size() == 2 && (parts[0] == L"F" || parts[0] == L"D")) {
            created.push_back(parts[0] + parts[1]);
        }
    }

    if (ran && kind == L"run" && (!r.Get(L"Rollback").empty() || !r.Get(L"RollbackScript").empty())) {
        try {
            UserToken user;
            DoRun(h, r, user, true);
        } catch (const Error& e) {
            LogInfo(h, L"Steps: the rollback program of step '" + r.Get(L"Name") + L"' failed: " + e.message);
        }
    }

    // newest first: files, then the folders that were created for them
    std::vector<Entry> removed;
    for (auto it = created.rbegin(); it != created.rend(); ++it) {
        const wchar_t type = (*it)[0];
        const std::wstring path = it->substr(1);
        try {
            const DWORD attributes = GetFileAttributesW(path.c_str());
            if (attributes == INVALID_FILE_ATTRIBUTES || IsLink(attributes)) {
                continue;
            }

            if (type == L'F' && !IsDirectoryAttr(attributes)) {
                SetFileAttributesW(path.c_str(), FILE_ATTRIBUTE_NORMAL);
                DeleteFileW(path.c_str());
            } else if (type == L'D' && IsDirectoryAttr(attributes)) {
                RemoveDirectoryW(path.c_str());
            }

            removed.push_back({r.Get(L"Name"), type, path});
        } catch (...) {
            LogInfo(h, L"Steps: rollback could not remove '" + path + L"'.");
        }
    }

    try {
        const std::wstring file = ManifestPath(r.Require(L"UpgradeCode"));
        std::vector<Entry> entries = LoadManifest(file);
        const size_t before = entries.size();
        entries.erase(std::remove_if(entries.begin(), entries.end(), [&](const Entry& e) { return e.step == r.Get(L"Name") && Owned(removed, e.step, e.path); }), entries.end());
        if (entries.size() != before) {
            SaveManifest(file, entries);
        }
    } catch (const Error& e) {
        LogInfo(h, L"Steps: rollback could not update the manifest: " + e.message);
    }
}

// ---------------------------------------------------------------- scheduler

struct Row {
    std::wstring name, on, kind, condition, status, failOnError, source, target, include, exclude, overwrite, content, encoding, arguments, rollback, rollbackArguments,
        asUser, remove, binary, rollbackBinary;
    int stage = 0;
    int position = 0;
};

bool ListHas(const std::wstring& list, const std::wstring& item) {
    for (const std::wstring& p : Split(list, L',')) {
        if (Trim(p) == item) {
            return true;
        }
    }

    return false;
}

UINT Schedule(MSIHANDLE h, int stage) {
    try {
        PMSIHANDLE database = MsiGetActiveDatabase(h);
        if (database == 0 || MsiDatabaseIsTablePersistentW(database, L"InstalloStep") == MSICONDITION_NONE) {
            return ERROR_SUCCESS;
        }

        std::wstring productCode = GetProperty(h, L"ProductCode");
        std::wstring upgradeCode = GetProperty(h, L"UpgradeCode");
        if (!IsProductCode(productCode) || !IsProductCode(upgradeCode)) {
            Fail(L"The ProductCode or UpgradeCode property is not valid.");
        }

        for (wchar_t& c : productCode) c = static_cast<wchar_t>(towupper(c));
        for (wchar_t& c : upgradeCode) c = static_cast<wchar_t>(towupper(c));
        const bool maintenance = !GetProperty(h, L"Installed").empty();
        const bool removing = EqualsIgnoreCase(GetProperty(h, L"REMOVE"), L"ALL");
        if (removing && !GetProperty(h, L"UPGRADINGPRODUCTCODE").empty()) {
            LogInfo(h, L"Steps: this old version is removed by an upgrade; what the setup created stays for the new version.");
            return ERROR_SUCCESS;
        }

        const wchar_t* phase = removing ? L"uninstall" : maintenance ? L"repair" : !GetProperty(h, L"INSTALLO_OLDER_FOUND").empty() ? L"upgrade" : L"install";
        PMSIHANDLE view;
        UINT rc = MsiDatabaseOpenViewW(database,
            L"SELECT `Step`, `Name`, `Stage`, `Position`, `On`, `Kind`, `Condition`, `Status`, `FailOnError`, `Source`, `Target`, `Include`, `Exclude`, `Overwrite`, `Content`, `Encoding`, `Arguments`, `Rollback`, `RollbackArguments`, `AsUser`, `Remove`, `Binary`, `RollbackBinary` FROM `InstalloStep`",
            &view);
        if (rc == ERROR_SUCCESS) {
            rc = MsiViewExecute(view, 0);
        }

        if (rc != ERROR_SUCCESS) {
            FailWin32(L"Could not read the table InstalloStep", rc);
        }

        std::vector<Row> rows;
        while (true) {
            PMSIHANDLE record;
            rc = MsiViewFetch(view, &record);
            if (rc == ERROR_NO_MORE_ITEMS) {
                break;
            }

            if (rc != ERROR_SUCCESS) {
                FailWin32(L"Could not read the table InstalloStep", rc);
            }

            auto f = [&](unsigned i) { return internal::FetchString(record, i); };
            Row r;
            r.name = f(2);
            r.stage = _wtoi(f(3).c_str());
            r.position = _wtoi(f(4).c_str());
            r.on = f(5);
            r.kind = f(6);
            r.condition = f(7);
            r.status = f(8);
            r.failOnError = f(9);
            r.source = f(10);
            r.target = f(11);
            r.include = f(12);
            r.exclude = f(13);
            r.overwrite = f(14);
            r.content = f(15);
            r.encoding = f(16);
            r.arguments = f(17);
            r.rollback = f(18);
            r.rollbackArguments = f(19);
            r.asUser = f(20);
            r.remove = f(21);
            r.binary = f(22);
            r.rollbackBinary = f(23);
            rows.push_back(std::move(r));
        }

        std::sort(rows.begin(), rows.end(), [](const Row& a, const Row& b) { return a.position < b.position; });
        const std::wstring token = internal::NewToken();
        const wchar_t* mode = maintenance ? L"maintenance" : L"install";
        std::vector<Record> records;
        std::set<std::wstring> refsAll;
        std::map<std::wstring, std::wstring> referenced;
        std::map<std::wstring, std::wstring> propertyValues;

        auto base = [&](Record& rec, const wchar_t* op) {
            rec.Set(L"Op", op);
            rec.Set(L"Token", token);
            rec.Set(L"Idx", std::to_wstring(records.size()));
            rec.Set(L"ProductCode", productCode);
            rec.Set(L"Mode", mode);
            rec.Set(L"UpgradeCode", upgradeCode);
            rec.Set(L"Phase", phase);
        };

        // The special records of the first stage: what an uninstall removes, and what an upgrade drops for steps this version no longer has.
        if (stage == 0) {
            if (removing) {
                Record rec;
                base(rec, L"install");
                rec.Set(L"Kind", L"__uninstall");
                std::wstring keep;
                for (const Row& r : rows) {
                    if (r.remove == L"No") {
                        keep += r.name + L"\n";
                    }
                }

                rec.Set(L"Keep", keep);
                records.push_back(std::move(rec));
            } else if (!maintenance && std::wstring(phase) == L"upgrade") {
                Record rec;
                base(rec, L"install");
                rec.Set(L"Kind", L"__reconcile");
                std::wstring live;
                for (const Row& r : rows) {
                    live += r.name + L"\n";
                }

                rec.Set(L"Live", live);
                records.push_back(std::move(rec));
            }
        }

        for (const Row& r : rows) {
            if (r.stage != stage) {
                continue;
            }

            const bool runsHere = ListHas(r.on, phase) && (r.condition.empty() || MsiEvaluateConditionW(h, r.condition.c_str()) == MSICONDITION_TRUE);
            // A run step with a rollback file is undone when the product is removed (unless it runs in the uninstall itself).
            const bool undoOnRemove = removing && r.kind == L"run" && !r.rollback.empty() && !ListHas(r.on, L"uninstall") &&
                                      (r.condition.empty() || MsiEvaluateConditionW(h, r.condition.c_str()) == MSICONDITION_TRUE);
            if (!runsHere && !undoOnRemove) {
                continue;
            }

            Record rec;
            std::set<std::wstring> refs;
            auto put = [&](const wchar_t* key, const std::wstring& raw, bool tpl) {
                const std::wstring value = tpl ? internal::BuildTemplate(h, raw, refs) : raw;
                if (!IsSafeText(value)) {
                    Fail(L"A value of the step '" + r.name + L"' contains a control character, which is not allowed. A property value probably holds special characters.");
                }

                rec.Set(key, value);
            };

            put(L"Name", r.name, false);
            put(L"Kind", r.kind, false);
            put(L"Status", r.status, true);
            put(L"FailOnError", r.failOnError, false);
            put(L"Source", r.source, true);
            put(L"Target", r.target, true);
            put(L"Include", r.include, false);
            put(L"Exclude", r.exclude, false);
            put(L"Overwrite", r.overwrite, false);
            put(L"Content", r.content, true);
            put(L"Encoding", r.encoding, false);
            put(L"Arguments", r.arguments, true);
            put(L"Rollback", r.rollback, true);
            put(L"RollbackArguments", r.rollbackArguments, true);
            put(L"AsUser", r.asUser, false);
            if (!r.binary.empty()) {
                const std::wstring text = DecodeScript(ReadBinary(database, r.binary));
                if (text.size() > kMaxScriptText || !IsSafeText(text)) {
                    Fail(L"The script of the step '" + r.name + L"' is too large or has a control character.");
                }

                rec.Set(L"Script", text);
            }

            if (!r.rollbackBinary.empty()) {
                const std::wstring text = DecodeScript(ReadBinary(database, r.rollbackBinary));
                if (text.size() > kMaxScriptText || !IsSafeText(text)) {
                    Fail(L"The rollback script of the step '" + r.name + L"' is too large or has a control character.");
                }

                rec.Set(L"RollbackScript", text);
            }

            for (const std::wstring& name : refs) {
                if (propertyValues.find(name) == propertyValues.end()) {
                    propertyValues[name] = GetProperty(h, name.c_str());
                }

                if (!maintenance) {
                    if (!IsSafeText(propertyValues[name])) {
                        Fail(L"The property " + name + L" (used in the step '" + r.name + L"') contains a control character, which is not allowed.");
                    }

                    rec.Set(L"P." + name, propertyValues[name]);
                    referenced[name] = propertyValues[name];
                } else {
                    rec.Set(L"D." + name, internal::AuthoredDefault(database, name));
                }
            }

            base(rec, runsHere ? L"install" : L"remove");
            records.push_back(std::move(rec));
        }

        if (records.empty()) {
            return ERROR_SUCCESS;
        }

        if (!maintenance && !referenced.empty()) {
            Record save;
            base(save, L"save");
            for (const auto& pair : referenced) {
                save.Set(L"P." + pair.first, pair.second);
            }

            records.push_back(std::move(save));
        }

        Record commit;
        commit.Set(L"ProductCode", productCode);
        commit.Set(L"Token", token);
        if (removing) {
            commit.Set(L"Purge", L"1");
        }

        internal::AppendCommitRecord(h, commit);
        static const wchar_t* const names[] = {L"InstalloStepBeforeExec", L"InstalloStepAfterExec", L"InstalloStepEndExec"};
        static const wchar_t* const rollbackNames[] = {L"InstalloStepBeforeRollback", L"InstalloStepAfterRollback", L"InstalloStepEndRollback"};
        const std::wstring data = EncodeData(records);
        MsiSetPropertyW(h, names[stage], data.c_str());
        MsiSetPropertyW(h, rollbackNames[stage], data.c_str());
        LogInfo(h, L"Steps: stage " + std::to_wstring(stage) + L" (" + phase + L"): scheduled " + std::to_wstring(records.size()) + L" item(s).");
        return ERROR_SUCCESS;
    } catch (const Error& e) {
        ReportError(h, L"Steps: " + e.message);
    } catch (const std::exception&) {
        ReportError(h, L"Steps: unexpected internal error.");
    }

    return ERROR_INSTALL_FAILURE;
}

}  // namespace

UINT ScheduleBefore(MSIHANDLE h) { return Schedule(h, 0); }
UINT ScheduleAfter(MSIHANDLE h) { return Schedule(h, 1); }
UINT ScheduleEnd(MSIHANDLE h) { return Schedule(h, 2); }
UINT Execute(MSIHANDLE h) { return RunExecute(h, L"Steps", Apply); }
UINT Rollback(MSIHANDLE h) { return RunRollback(h, L"Steps", Undo); }

}  // namespace steps
}  // namespace installo
