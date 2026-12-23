#include "CheckEngine.h"

#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <winsock2.h>
#include <ws2tcpip.h>
#include <windows.h>
#include <shlobj.h>
#include <winhttp.h>

#include <cwctype>
#include <regex>

#pragma comment(lib, "ws2_32.lib")
#pragma comment(lib, "winhttp.lib")
#pragma comment(lib, "shell32.lib")

namespace installo_checks
{
namespace
{

struct KindName
{
    const wchar_t* name;
    Kind kind;
};

const KindName kKinds[] = {
    {L"folderExists", Kind::FolderExists}, {L"fileExists", Kind::FileExists}, {L"contains", Kind::Contains}, {L"notContains", Kind::NotContains},
    {L"empty", Kind::Empty}, {L"writable", Kind::Writable}, {L"freeSpaceMb", Kind::FreeSpaceMb}, {L"matches", Kind::Matches},
    {L"equals", Kind::EqualTo}, {L"notEquals", Kind::NotEqualTo}, {L"portFree", Kind::PortFree}, {L"reachable", Kind::Reachable}, {L"script", Kind::Script},
};

Outcome Pass()
{
    Outcome o;
    o.passed = true;
    return o;
}

Outcome Fail(std::wstring detail = L"")
{
    Outcome o;
    o.passed = false;
    o.detail = std::move(detail);
    return o;
}

Outcome Result(bool passed, std::wstring detail = L"")
{
    return passed ? Pass() : Fail(std::move(detail));
}

std::wstring Trim(const std::wstring& text)
{
    size_t a = 0, b = text.size();
    while (a < b && iswspace(text[a])) a++;
    while (b > a && iswspace(text[b - 1])) b--;
    return text.substr(a, b - a);
}

bool IsDirectory(const std::wstring& path)
{
    const DWORD a = GetFileAttributesW(path.c_str());
    return a != INVALID_FILE_ATTRIBUTES && (a & FILE_ATTRIBUTE_DIRECTORY) != 0;
}

bool IsFile(const std::wstring& path)
{
    const DWORD a = GetFileAttributesW(path.c_str());
    return a != INVALID_FILE_ATTRIBUTES && (a & FILE_ATTRIBUTE_DIRECTORY) == 0;
}

bool ExistsAt(const std::wstring& path)
{
    return GetFileAttributesW(path.c_str()) != INVALID_FILE_ATTRIBUTES;
}

bool HasWildcard(const std::wstring& s)
{
    return s.find_first_of(L"*?") != std::wstring::npos;
}

bool ExistsBelow(const std::wstring& base, const std::vector<std::wstring>& segments, size_t index, int depth)
{
    if (depth > 16)
    {
        return false;
    }

    const std::wstring& segment = segments[index];
    const bool last = index + 1 == segments.size();
    if (!HasWildcard(segment))
    {
        const std::wstring next = base + L"\\" + segment;
        return last ? ExistsAt(next) : (IsDirectory(next) && ExistsBelow(next, segments, index + 1, depth + 1));
    }

    WIN32_FIND_DATAW data{};
    HANDLE find = FindFirstFileExW((base + L"\\*").c_str(), FindExInfoBasic, &data, FindExSearchNameMatch, nullptr, 0);
    if (find == INVALID_HANDLE_VALUE)
    {
        return false;
    }

    bool found = false;
    do
    {
        const std::wstring name = data.cFileName;
        if (name == L"." || name == L".." || !WildcardMatch(segment.c_str(), name.c_str()))
        {
            continue;
        }

        if (last)
        {
            found = true;
        }
        else if ((data.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0 && (data.dwFileAttributes & FILE_ATTRIBUTE_REPARSE_POINT) == 0)
        {
            found = ExistsBelow(base + L"\\" + name, segments, index + 1, depth + 1);
        }
    } while (!found && FindNextFileW(find, &data) != FALSE);

    FindClose(find);
    return found;
}

bool FolderIsEmpty(const std::wstring& folder)
{
    WIN32_FIND_DATAW data{};
    HANDLE find = FindFirstFileExW((folder + L"\\*").c_str(), FindExInfoBasic, &data, FindExSearchNameMatch, nullptr, 0);
    if (find == INVALID_HANDLE_VALUE)
    {
        return true;
    }

    bool empty = true;
    do
    {
        const std::wstring name = data.cFileName;
        if (name != L"." && name != L"..")
        {
            empty = false;
        }
    } while (empty && FindNextFileW(find, &data) != FALSE);

    FindClose(find);
    return empty;
}

bool CanCreateFileIn(const std::wstring& folder)
{
    if (!IsDirectory(folder))
    {
        return false;
    }

    for (int attempt = 0; attempt < 4; attempt++)
    {
        const std::wstring name = folder + L"\\.installo-write-test-" + std::to_wstring(GetCurrentProcessId()) + L"-" + std::to_wstring(GetTickCount64() + attempt) + L".tmp";
        HANDLE h = CreateFileW(name.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_NEW, FILE_ATTRIBUTE_TEMPORARY | FILE_FLAG_DELETE_ON_CLOSE, nullptr);
        if (h != INVALID_HANDLE_VALUE)
        {
            CloseHandle(h);
            return true;
        }

        if (GetLastError() != ERROR_FILE_EXISTS)
        {
            return false;
        }
    }

    return false;
}

// The drive of a path that may not exist yet: the nearest existing parent decides.
bool FreeBytes(const std::wstring& path, unsigned long long& free)
{
    std::wstring probe = path;
    while (!probe.empty() && !IsDirectory(probe))
    {
        const size_t slash = probe.find_last_of(L'\\');
        if (slash == std::wstring::npos || slash < 3)
        {
            probe = probe.substr(0, slash == std::wstring::npos ? 0 : slash + 1);
            break;
        }

        probe.resize(slash);
    }

    if (probe.empty())
    {
        return false;
    }

    if (probe.back() != L'\\')
    {
        probe.push_back(L'\\');
    }

    ULARGE_INTEGER available{};
    if (GetDiskFreeSpaceExW(probe.c_str(), &available, nullptr, nullptr) == FALSE)
    {
        return false;
    }

    free = available.QuadPart;
    return true;
}

Outcome CheckPortFree(const std::wstring& value)
{
    const std::wstring text = Trim(value);
    if (text.empty() || text.size() > 5 || text.find_first_not_of(L"0123456789") != std::wstring::npos)
    {
        return Fail(L"not a port number");
    }

    const int port = _wtoi(text.c_str());
    if (port < 1 || port > 65535)
    {
        return Fail(L"not a port number");
    }

    WSADATA wsa{};
    if (WSAStartup(MAKEWORD(2, 2), &wsa) != 0)
    {
        return Fail(L"sockets are not available");
    }

    bool free = false;
    SOCKET s = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
    if (s != INVALID_SOCKET)
    {
        const BOOL exclusive = TRUE;
        setsockopt(s, SOL_SOCKET, SO_EXCLUSIVEADDRUSE, reinterpret_cast<const char*>(&exclusive), sizeof(exclusive));
        sockaddr_in addr{};
        addr.sin_family = AF_INET;
        addr.sin_addr.s_addr = htonl(INADDR_ANY);
        addr.sin_port = htons(static_cast<u_short>(port));
        free = bind(s, reinterpret_cast<sockaddr*>(&addr), sizeof(addr)) == 0;
        closesocket(s);
    }

    WSACleanup();
    return free ? Pass() : Fail(L"the port is in use");
}

Outcome CheckReachable(const std::wstring& value)
{
    const std::wstring url = Trim(value);
    if (_wcsnicmp(url.c_str(), L"http://", 7) != 0 && _wcsnicmp(url.c_str(), L"https://", 8) != 0)
    {
        return Fail(L"not an http or https address");
    }

    URL_COMPONENTS parts{};
    parts.dwStructSize = sizeof(parts);
    wchar_t host[256]{};
    wchar_t path[2048]{};
    parts.lpszHostName = host;
    parts.dwHostNameLength = 256;
    parts.lpszUrlPath = path;
    parts.dwUrlPathLength = 2048;
    if (WinHttpCrackUrl(url.c_str(), static_cast<DWORD>(url.size()), 0, &parts) == FALSE)
    {
        return Fail(L"not a valid address");
    }

    HINTERNET session = WinHttpOpen(L"Installo-Check/1.0", WINHTTP_ACCESS_TYPE_AUTOMATIC_PROXY, WINHTTP_NO_PROXY_NAME, WINHTTP_NO_PROXY_BYPASS, 0);
    if (!session)
    {
        return Fail(L"no network stack");
    }

    WinHttpSetTimeouts(session, kHttpTimeoutMs, kHttpTimeoutMs, kHttpTimeoutMs, kHttpTimeoutMs);
    bool ok = false;
    std::wstring detail = L"no answer";
    if (HINTERNET connect = WinHttpConnect(session, host, parts.nPort, 0))
    {
        const DWORD flags = parts.nScheme == INTERNET_SCHEME_HTTPS ? WINHTTP_FLAG_SECURE : 0;
        if (HINTERNET request = WinHttpOpenRequest(connect, L"GET", path, nullptr, WINHTTP_NO_REFERER, WINHTTP_DEFAULT_ACCEPT_TYPES, flags))
        {
            if (WinHttpSendRequest(request, WINHTTP_NO_ADDITIONAL_HEADERS, 0, WINHTTP_NO_REQUEST_DATA, 0, 0, 0) != FALSE && WinHttpReceiveResponse(request, nullptr) != FALSE)
            {
                DWORD status = 0, size = sizeof(status);
                if (WinHttpQueryHeaders(request, WINHTTP_QUERY_STATUS_CODE | WINHTTP_QUERY_FLAG_NUMBER, WINHTTP_HEADER_NAME_BY_INDEX, &status, &size, WINHTTP_NO_HEADER_INDEX) != FALSE)
                {
                    ok = status < 400;
                    detail = L"HTTP " + std::to_wstring(status);
                }
            }

            WinHttpCloseHandle(request);
        }

        WinHttpCloseHandle(connect);
    }

    WinHttpCloseHandle(session);
    return ok ? Pass() : Fail(detail);
}

std::wstring SystemFolder()
{
    wchar_t buffer[MAX_PATH]{};
    const UINT n = GetSystemDirectoryW(buffer, MAX_PATH);
    return n > 0 && n < MAX_PATH ? std::wstring(buffer, n) : L"C:\\Windows\\System32";
}

std::wstring Decode(const std::string& bytes)
{
    if (bytes.empty())
    {
        return L"";
    }

    UINT cp = CP_UTF8;
    int n = MultiByteToWideChar(cp, MB_ERR_INVALID_CHARS, bytes.data(), static_cast<int>(bytes.size()), nullptr, 0);
    if (n <= 0)
    {
        cp = CP_OEMCP;
        n = MultiByteToWideChar(cp, 0, bytes.data(), static_cast<int>(bytes.size()), nullptr, 0);
    }

    std::wstring w(static_cast<size_t>(n), L'\0');
    MultiByteToWideChar(cp, 0, bytes.data(), static_cast<int>(bytes.size()), w.data(), n);
    return w;
}

Outcome RunScript(const Check& check)
{
    const std::wstring script = CleanPath(check.script);
    if (!IsAbsolutePath(script) || !IsFile(script))
    {
        return Fail(L"the script was not found");
    }

    std::wstring command = L"\"" + SystemFolder() + L"\\WindowsPowerShell\\v1.0\\powershell.exe\" -NoProfile -NonInteractive -ExecutionPolicy Bypass -File " + QuoteArgument(script);
    if (check.arguments.empty())
    {
        command += L" " + QuoteArgument(check.value);
    }
    else
    {
        for (const std::wstring& a : check.arguments)
        {
            command += L" " + QuoteArgument(a);
        }
    }

    SECURITY_ATTRIBUTES inheritable{sizeof(inheritable), nullptr, TRUE};
    HANDLE readPipe = nullptr, writePipe = nullptr;
    if (CreatePipe(&readPipe, &writePipe, &inheritable, 0) == FALSE)
    {
        return Fail(L"no pipe");
    }

    SetHandleInformation(readPipe, HANDLE_FLAG_INHERIT, 0);
    HANDLE input = CreateFileW(L"NUL", GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE, &inheritable, OPEN_EXISTING, 0, nullptr);

    STARTUPINFOW startup{};
    startup.cb = sizeof(startup);
    startup.dwFlags = STARTF_USESTDHANDLES | STARTF_USESHOWWINDOW;
    startup.wShowWindow = SW_HIDE;
    startup.hStdInput = input;
    startup.hStdOutput = writePipe;
    startup.hStdError = writePipe;
    PROCESS_INFORMATION info{};
    std::wstring writable = command;
    std::wstring directory = script.substr(0, script.find_last_of(L'\\'));
    const BOOL created = CreateProcessW(nullptr, writable.data(), nullptr, nullptr, TRUE, CREATE_NO_WINDOW | CREATE_SUSPENDED, nullptr, directory.c_str(), &startup, &info);
    CloseHandle(writePipe);
    if (input != INVALID_HANDLE_VALUE)
    {
        CloseHandle(input);
    }

    if (created == FALSE)
    {
        CloseHandle(readPipe);
        return Fail(L"PowerShell could not be started");
    }

    // A job object ends the script and everything it started when it runs too long.
    HANDLE job = CreateJobObjectW(nullptr, nullptr);
    if (job)
    {
        JOBOBJECT_EXTENDED_LIMIT_INFORMATION limits{};
        limits.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
        SetInformationJobObject(job, JobObjectExtendedLimitInformation, &limits, sizeof(limits));
        AssignProcessToJobObject(job, info.hProcess);
    }

    ResumeThread(info.hThread);
    std::string output;
    const ULONGLONG deadline = GetTickCount64() + kScriptTimeoutMs;
    bool timedOut = false;
    for (;;)
    {
        DWORD available = 0;
        if (PeekNamedPipe(readPipe, nullptr, 0, nullptr, &available, nullptr) != FALSE && available > 0)
        {
            char buffer[4096];
            DWORD read = 0;
            if (ReadFile(readPipe, buffer, sizeof(buffer), &read, nullptr) != FALSE && read > 0 && output.size() < 65536)
            {
                output.append(buffer, read);
            }

            continue;
        }

        if (WaitForSingleObject(info.hProcess, 25) == WAIT_OBJECT_0)
        {
            DWORD rest = 0;
            while (PeekNamedPipe(readPipe, nullptr, 0, nullptr, &rest, nullptr) != FALSE && rest > 0)
            {
                char buffer[4096];
                DWORD read = 0;
                if (ReadFile(readPipe, buffer, sizeof(buffer), &read, nullptr) == FALSE || read == 0)
                {
                    break;
                }

                if (output.size() < 65536)
                {
                    output.append(buffer, read);
                }
            }

            break;
        }

        if (GetTickCount64() > deadline)
        {
            timedOut = true;
            if (job)
            {
                TerminateJobObject(job, 1);
            }
            else
            {
                TerminateProcess(info.hProcess, 1);
            }

            WaitForSingleObject(info.hProcess, 2000);
            break;
        }
    }

    DWORD code = 1;
    GetExitCodeProcess(info.hProcess, &code);
    CloseHandle(info.hThread);
    CloseHandle(info.hProcess);
    if (job)
    {
        CloseHandle(job);
    }

    CloseHandle(readPipe);

    // The last non-empty output line may replace the message of the check.
    const std::wstring text = Decode(output);
    std::wstring last;
    size_t end = text.size();
    while (end > 0)
    {
        const size_t start = text.find_last_of(L"\r\n", end - 1);
        const std::wstring line = Trim(text.substr(start == std::wstring::npos ? 0 : start + 1, end - (start == std::wstring::npos ? 0 : start + 1)));
        if (!line.empty())
        {
            last = line;
            break;
        }

        if (start == std::wstring::npos)
        {
            break;
        }

        end = start;
    }

    if (last.size() > 300)
    {
        last.resize(300);
    }

    if (timedOut)
    {
        return Fail(L"the script did not finish within 30 seconds");
    }

    return code == 0 ? Pass() : Fail(last);
}

} // namespace

bool KindFromName(const std::wstring& name, Kind& kind)
{
    for (const KindName& k : kKinds)
    {
        if (name == k.name)
        {
            kind = k.kind;
            return true;
        }
    }

    return false;
}

bool WildcardMatch(const wchar_t* pattern, const wchar_t* name)
{
    const wchar_t* star = nullptr;
    const wchar_t* restart = nullptr;
    while (*name)
    {
        if (*pattern == L'*')
        {
            star = pattern++;
            restart = name;
        }
        else if (*pattern == L'?' || towlower(*pattern) == towlower(*name))
        {
            pattern++;
            name++;
        }
        else if (star)
        {
            pattern = star + 1;
            name = ++restart;
        }
        else
        {
            return false;
        }
    }

    while (*pattern == L'*')
    {
        pattern++;
    }

    return *pattern == 0;
}

bool IsAbsolutePath(const std::wstring& path)
{
    const bool drive = path.size() >= 3 && iswalpha(path[0]) && path[1] == L':' && (path[2] == L'\\' || path[2] == L'/');
    const bool unc = path.size() >= 3 && path[0] == L'\\' && path[1] == L'\\' && path[2] != L'\\';
    if (!drive && !unc)
    {
        return false;
    }

    for (const wchar_t c : path)
    {
        if (c < L' ' || c == L'<' || c == L'>' || c == L'"' || c == L'|' || c == L'*' || c == L'?')
        {
            return false;
        }
    }

    return true;
}

std::wstring CleanPath(const std::wstring& path)
{
    std::wstring p = Trim(path);
    if (p.size() >= 2 && p.front() == L'"' && p.back() == L'"')
    {
        p = Trim(p.substr(1, p.size() - 2));
    }

    for (wchar_t& c : p)
    {
        if (c == L'/')
        {
            c = L'\\';
        }
    }

    while (p.size() > 3 && p.back() == L'\\')
    {
        p.pop_back();
    }

    return p;
}

bool ExistsInside(const std::wstring& folder, const std::wstring& relative)
{
    std::vector<std::wstring> segments;
    size_t pos = 0;
    while (pos <= relative.size())
    {
        size_t slash = relative.find_first_of(L"\\/", pos);
        if (slash == std::wstring::npos)
        {
            slash = relative.size();
        }

        const std::wstring segment = relative.substr(pos, slash - pos);
        if (segment.empty() || segment == L".." || segment == L".")
        {
            return false;
        }

        segments.push_back(segment);
        pos = slash + 1;
    }

    return !segments.empty() && ExistsBelow(folder.back() == L'\\' ? folder.substr(0, folder.size() - 1) : folder, segments, 0, 0);
}

std::wstring QuoteArgument(const std::wstring& argument)
{
    if (!argument.empty() && argument.find_first_of(L" \t\n\v\"") == std::wstring::npos)
    {
        return argument;
    }

    std::wstring out = L"\"";
    for (size_t i = 0; i < argument.size(); i++)
    {
        size_t slashes = 0;
        while (i < argument.size() && argument[i] == L'\\')
        {
            slashes++;
            i++;
        }

        if (i == argument.size())
        {
            out.append(slashes * 2, L'\\');
            break;
        }

        if (argument[i] == L'"')
        {
            out.append(slashes * 2 + 1, L'\\');
            out.push_back(L'"');
        }
        else
        {
            out.append(slashes, L'\\');
            out.push_back(argument[i]);
        }
    }

    out.push_back(L'"');
    return out;
}

namespace
{
// Where a path really is: the final path of the deepest folder of it that exists (opened, so short 8.3 names, subst drives and links are resolved),
// plus the part that does not exist yet. False when a short name could not be resolved, so the path cannot be judged. A path whose drive or share
// cannot be reached stays as it is.
bool ResolvePath(const std::wstring& path, std::wstring& resolved)
{
    resolved = path;
    const size_t root = path.size() > 1 && path[1] == L':' ? 3 : 2;
    size_t end = path.size();
    while (end >= root && end != std::wstring::npos)
    {
        const std::wstring part = path.substr(0, end);
        HANDLE handle = CreateFileW(part.c_str(), FILE_READ_ATTRIBUTES, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr, OPEN_EXISTING,
                                    FILE_FLAG_BACKUP_SEMANTICS, nullptr);
        if (handle != INVALID_HANDLE_VALUE)
        {
            std::wstring buffer(32768, L'\0');
            const DWORD n = GetFinalPathNameByHandleW(handle, buffer.data(), static_cast<DWORD>(buffer.size()), FILE_NAME_NORMALIZED | VOLUME_NAME_DOS);
            CloseHandle(handle);
            if (n == 0 || n >= buffer.size())
            {
                return part.find(L'~') == std::wstring::npos;
            }

            std::wstring real = buffer.substr(0, n);
            if (real.compare(0, 8, L"\\\\?\\UNC\\") == 0)
            {
                real = L"\\\\" + real.substr(8);
            }
            else if (real.compare(0, 4, L"\\\\?\\") == 0)
            {
                real = real.substr(4);
            }

            std::wstring rest = path.substr(end);
            while (!real.empty() && real.back() == L'\\')
            {
                real.pop_back();
            }

            if (!rest.empty() && rest.front() != L'\\')
            {
                rest.insert(0, 1, L'\\');
            }

            resolved = real + rest;
            if (resolved.size() == 2)
            {
                resolved += L'\\';
            }

            return true;
        }

        const DWORD error = GetLastError();
        const size_t slash = part.find_last_of(L'\\');
        if ((error == ERROR_ACCESS_DENIED || error == ERROR_SHARING_VIOLATION) && part.find(L'~', slash == std::wstring::npos ? 0 : slash) != std::wstring::npos)
        {
            return false;
        }

        if (slash == std::wstring::npos || end == root)
        {
            break;
        }

        end = slash < root ? root : slash;
    }

    return true;
}
} // namespace

bool IsRefusedRoot(const std::wstring& rawPath)
{
    std::wstring path = CleanPath(rawPath);
    if (path.empty())
    {
        return true;
    }

    // "C:" and "C:folder" are relative to the current folder of that drive, so they could point anywhere.
    if (path.size() >= 2 && path[1] == L':' && (path.size() == 2 || path[2] != L'\\'))
    {
        return true;
    }

    // Normalise to a canonical full path (collapses "." and ".." and "\\?\").
    wchar_t full[2 * MAX_PATH]{};
    const DWORD n = GetFullPathNameW(path.c_str(), static_cast<DWORD>(sizeof(full) / sizeof(full[0])), full, nullptr);
    if (n == 0 || n >= sizeof(full) / sizeof(full[0]))
    {
        return true;
    }

    path = full;
    if (path.compare(0, 4, L"\\\\?\\") == 0)
    {
        path = path.substr(4);
    }

    // Only "C:\..." and "\\server\share\..." can be judged: no device path ("\\.\", "\\?\Volume{...}", "\\?\GLOBALROOT") and no NTFS stream
    // ("C:\Windows::$INDEX_ALLOCATION" is the folder C:\Windows).
    const bool drive = path.size() >= 3 && iswalpha(path[0]) && path[1] == L':' && path[2] == L'\\';
    const bool share = path.size() > 2 && path[0] == L'\\' && path[1] == L'\\' && path[2] != L'.' && path[2] != L'?';
    if ((!drive && !share) || path.find(L':', drive ? 2 : 0) != std::wstring::npos)
    {
        return true;
    }

    std::wstring resolved;
    if (!ResolvePath(path, resolved))
    {
        return true;
    }

    path = resolved;
    while (path.size() > 3 && path.back() == L'\\')
    {
        path.pop_back();
    }

    // a drive root ("C:\") or a bare share ("\\server\share")
    if (path.size() <= 3 && path.size() >= 2 && path[1] == L':')
    {
        return true;
    }

    if (path.size() > 2 && path[0] == L'\\' && path[1] == L'\\')
    {
        size_t slashes = 0;
        for (size_t i = 2; i < path.size(); i++)
        {
            if (path[i] == L'\\')
            {
                slashes++;
            }
        }

        if (slashes <= 1)
        {
            return true;
        }
    }

    auto same = [&path](const std::wstring& other)
    {
        const std::wstring o = CleanPath(other);
        std::wstring real;
        return !o.empty() && (_wcsicmp(path.c_str(), o.c_str()) == 0 || (ResolvePath(o, real) && _wcsicmp(path.c_str(), real.c_str()) == 0));
    };

    const KNOWNFOLDERID ids[] = {FOLDERID_Windows, FOLDERID_System, FOLDERID_SystemX86, FOLDERID_ProgramFiles, FOLDERID_ProgramFilesX86, FOLDERID_ProgramFilesX64,
                                 FOLDERID_ProgramFilesCommon, FOLDERID_ProgramFilesCommonX86, FOLDERID_UserProfiles, FOLDERID_Profile, FOLDERID_ProgramData,
                                 FOLDERID_PublicDocuments, FOLDERID_Public, FOLDERID_Desktop, FOLDERID_Documents};
    for (const KNOWNFOLDERID& id : ids)
    {
        PWSTR folder = nullptr;
        if (SUCCEEDED(SHGetKnownFolderPath(id, 0, nullptr, &folder)) && folder)
        {
            const bool hit = same(folder);
            CoTaskMemFree(folder);
            if (hit)
            {
                return true;
            }
        }
    }

    // A 32-bit process is told that "Program Files" is "Program Files (x86)" and gets no answer for the 64-bit folder ids,
    // so the 64-bit folders are also read from the 64-bit view of the registry, which every process can open.
    HKEY key = nullptr;
    if (RegOpenKeyExW(HKEY_LOCAL_MACHINE, L"SOFTWARE\\Microsoft\\Windows\\CurrentVersion", 0, KEY_QUERY_VALUE | KEY_WOW64_64KEY, &key) == ERROR_SUCCESS)
    {
        bool hit = false;
        for (const wchar_t* name : {L"ProgramFilesDir", L"CommonFilesDir", L"ProgramFilesDir (x86)", L"CommonFilesDir (x86)", L"ProgramW6432Dir", L"CommonW6432Dir"})
        {
            wchar_t value[MAX_PATH]{};
            DWORD size = sizeof(value) - sizeof(wchar_t), type = 0;
            if (!hit && RegQueryValueExW(key, name, nullptr, &type, reinterpret_cast<BYTE*>(value), &size) == ERROR_SUCCESS && (type == REG_SZ || type == REG_EXPAND_SZ))
            {
                wchar_t expanded[MAX_PATH]{};
                const DWORD e = ExpandEnvironmentStringsW(value, expanded, MAX_PATH);
                hit = same(e > 0 && e <= MAX_PATH ? expanded : value);
            }
        }

        RegCloseKey(key);
        if (hit)
        {
            return true;
        }
    }

    // any "<drive>:\Users\<name>" profile root, and the Windows folder tree itself
    const size_t afterDrive = path.size() > 3 ? 3 : 0;
    if (afterDrive > 0 && path[1] == L':' && _wcsnicmp(path.c_str() + 3, L"Users\\", 6) == 0)
    {
        const std::wstring rest = path.substr(9);
        if (rest.find(L'\\') == std::wstring::npos)
        {
            return true;
        }
    }

    wchar_t windows[MAX_PATH]{};
    const UINT w = GetWindowsDirectoryW(windows, MAX_PATH);
    if (w > 0 && w < MAX_PATH)
    {
        std::wstring real;
        ResolvePath(std::wstring(windows, w), real);
        for (const std::wstring& prefix : {std::wstring(windows, w) + L"\\", real + L"\\"})
        {
            if (_wcsnicmp(path.c_str(), prefix.c_str(), prefix.size()) == 0)
            {
                return true; // nothing below the Windows folder is ever a target
            }
        }
    }

    return false;
}

Outcome Evaluate(const Check& check)
{
    try
    {
        switch (check.kind)
        {
        case Kind::FolderExists:
        {
            const std::wstring p = CleanPath(check.value);
            return Result(IsAbsolutePath(p) && IsDirectory(p) == check.expect, check.expect ? L"the folder does not exist" : L"the folder exists");
        }
        case Kind::FileExists:
        {
            const std::wstring p = CleanPath(check.value);
            return Result(IsAbsolutePath(p) && IsFile(p) == check.expect, check.expect ? L"the file does not exist" : L"the file exists");
        }
        case Kind::Contains:
        case Kind::NotContains:
        {
            const std::wstring p = CleanPath(check.value);
            if (!IsAbsolutePath(p) || !IsDirectory(p) || check.paths.empty())
            {
                return Fail(L"not a folder");
            }

            for (const std::wstring& relative : check.paths)
            {
                const bool exists = ExistsInside(p, relative);
                if (check.kind == Kind::Contains && !exists)
                {
                    return Fail(L"missing: " + relative);
                }

                if (check.kind == Kind::NotContains && exists)
                {
                    return Fail(L"found: " + relative);
                }
            }

            return Pass();
        }
        case Kind::Empty:
        {
            const std::wstring p = CleanPath(check.value);
            if (!IsAbsolutePath(p))
            {
                return Fail(L"not a folder");
            }

            // a folder that does not exist yet holds nothing; a file is not a folder
            const bool empty = !ExistsAt(p) || (IsDirectory(p) && FolderIsEmpty(p));
            return Result(empty == check.expect, empty ? L"the folder is empty" : L"the folder is not empty");
        }
        case Kind::Writable:
        {
            const std::wstring p = CleanPath(check.value);
            return Result(IsAbsolutePath(p) && CanCreateFileIn(p), L"a file cannot be created there");
        }
        case Kind::FreeSpaceMb:
        {
            unsigned long long free = 0;
            const std::wstring p = CleanPath(check.value);
            if (!IsAbsolutePath(p) || !FreeBytes(p, free))
            {
                return Fail(L"the drive is not available");
            }

            return Result(free / (1024ull * 1024ull) >= static_cast<unsigned long long>(check.number),
                          std::to_wstring(free / (1024ull * 1024ull)) + L" MB free");
        }
        case Kind::Matches:
        {
            if (check.value.size() > kMaxPatternInput || check.text.size() > kMaxPatternLength)
            {
                return Fail(L"too long");
            }

            try
            {
                const std::wregex re(check.text, std::regex::ECMAScript);
                return Result(std::regex_search(check.value, re), L"does not match");
            }
            catch (const std::regex_error&)
            {
                return Pass(); // .NET syntax the engine does not know: do not block the user because of it (the same as a field pattern)
            }
        }
        case Kind::EqualTo:
            return Result(_wcsicmp(check.value.c_str(), check.text.c_str()) == 0, L"differs");
        case Kind::NotEqualTo:
            return Result(_wcsicmp(check.value.c_str(), check.text.c_str()) != 0, L"equal");
        case Kind::PortFree:
        {
            const Outcome o = CheckPortFree(check.value);
            return o;
        }
        case Kind::Reachable:
            return CheckReachable(check.value);
        case Kind::Script:
            return RunScript(check);
        }
    }
    catch (...)
    {
        return Fail(L"internal error");
    }

    return Fail(L"unknown kind");
}

} // namespace installo_checks
