// Installo bootstrapper: small helpers and the log file.
#include "Common.h"

#include <cstdarg>
#include <cstdio>
#include <cwctype>

namespace bs
{

std::wstring Utf8ToWide(const std::string& s)
{
    if (s.empty())
    {
        return {};
    }

    const int n = MultiByteToWideChar(CP_UTF8, 0, s.data(), static_cast<int>(s.size()), nullptr, 0);
    if (n <= 0)
    {
        return {};
    }

    std::wstring w(static_cast<size_t>(n), L'\0');
    MultiByteToWideChar(CP_UTF8, 0, s.data(), static_cast<int>(s.size()), w.data(), n);
    return w;
}

std::string WideToUtf8(const std::wstring& s)
{
    if (s.empty())
    {
        return {};
    }

    const int n = WideCharToMultiByte(CP_UTF8, 0, s.data(), static_cast<int>(s.size()), nullptr, 0, nullptr, nullptr);
    if (n <= 0)
    {
        return {};
    }

    std::string out(static_cast<size_t>(n), '\0');
    WideCharToMultiByte(CP_UTF8, 0, s.data(), static_cast<int>(s.size()), out.data(), n, nullptr, nullptr);
    return out;
}

std::wstring Format(const wchar_t* fmt, ...)
{
    va_list args;
    va_start(args, fmt);
    wchar_t buf[2048];
    _vsnwprintf_s(buf, _countof(buf), _TRUNCATE, fmt, args);
    va_end(args);
    return buf;
}

std::wstring Lower(std::wstring s)
{
    for (auto& c : s)
    {
        c = static_cast<wchar_t>(towlower(c));
    }

    return s;
}

bool EqualsNoCase(const std::wstring& a, const std::wstring& b)
{
    return CompareStringOrdinal(a.c_str(), static_cast<int>(a.size()), b.c_str(), static_cast<int>(b.size()), TRUE) == CSTR_EQUAL;
}

std::wstring SanitizeFileName(const std::wstring& s)
{
    std::wstring out;
    for (wchar_t c : s)
    {
        out.push_back(c < 32 || wcschr(L"<>:\"/\\|?* ", c) ? L'_' : c);
    }

    return out.empty() ? L"setup" : out;
}

std::wstring HexOf(const unsigned char* data, size_t size)
{
    static const wchar_t digits[] = L"0123456789abcdef";
    std::wstring s;
    for (size_t i = 0; i < size; i++)
    {
        s.push_back(digits[data[i] >> 4]);
        s.push_back(digits[data[i] & 15]);
    }

    return s;
}

bool HexToBytes(const std::wstring& hex, std::vector<unsigned char>& out)
{
    out.clear();
    if (hex.size() % 2 != 0)
    {
        return false;
    }

    auto nibble = [](wchar_t c) -> int
    {
        if (c >= L'0' && c <= L'9') return c - L'0';
        if (c >= L'a' && c <= L'f') return c - L'a' + 10;
        if (c >= L'A' && c <= L'F') return c - L'A' + 10;
        return -1;
    };
    for (size_t i = 0; i < hex.size(); i += 2)
    {
        const int hi = nibble(hex[i]), lo = nibble(hex[i + 1]);
        if (hi < 0 || lo < 0)
        {
            return false;
        }

        out.push_back(static_cast<unsigned char>(hi * 16 + lo));
    }

    return true;
}

std::wstring SelfPath()
{
    std::wstring path(512, L'\0');
    for (;;)
    {
        const DWORD n = GetModuleFileNameW(nullptr, path.data(), static_cast<DWORD>(path.size()));
        if (n == 0)
        {
            return {};
        }

        if (n < path.size())
        {
            path.resize(n);
            return path;
        }

        path.resize(path.size() * 2);
    }
}

std::wstring DirOf(const std::wstring& path)
{
    const size_t at = path.find_last_of(L"\\/");
    return at == std::wstring::npos ? std::wstring() : path.substr(0, at);
}

std::wstring Timestamp()
{
    SYSTEMTIME t;
    GetLocalTime(&t);
    return Format(L"%04u%02u%02u-%02u%02u%02u", t.wYear, t.wMonth, t.wDay, t.wHour, t.wMinute, t.wSecond);
}

bool IsElevated()
{
    HANDLE token = nullptr;
    if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &token))
    {
        return false;
    }

    TOKEN_ELEVATION e{};
    DWORD size = 0;
    const bool ok = GetTokenInformation(token, TokenElevation, &e, sizeof(e), &size) && e.TokenIsElevated;
    CloseHandle(token);
    return ok;
}

TOKEN_ELEVATION_TYPE TokenElevationKind()
{
    TOKEN_ELEVATION_TYPE type = TokenElevationTypeFull; // the cautious answer when it cannot be read
    HANDLE token = nullptr;
    if (OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &token))
    {
        DWORD size = 0;
        if (!GetTokenInformation(token, TokenElevationType, &type, sizeof(type), &size)) type = TokenElevationTypeFull;
        CloseHandle(token);
    }

    return type;
}

std::wstring FormatBytes(uint64_t bytes)
{
    if (bytes >= 1024ull * 1024 * 1024)
    {
        return Format(L"%.1f GB", static_cast<double>(bytes) / (1024.0 * 1024 * 1024));
    }

    if (bytes >= 1024ull * 1024)
    {
        return Format(L"%.1f MB", static_cast<double>(bytes) / (1024.0 * 1024));
    }

    return Format(L"%.0f KB", static_cast<double>(bytes) / 1024.0);
}

namespace
{

bool DropToPlainUser()
{
    HANDLE process = nullptr;
    if (!OpenProcessToken(GetCurrentProcess(), TOKEN_DUPLICATE | TOKEN_QUERY, &process)) return false;
    HANDLE filtered = nullptr, plain = nullptr;
    bool ok = CreateRestrictedToken(process, LUA_TOKEN, 0, nullptr, 0, nullptr, 0, nullptr, &filtered) != FALSE;
    CloseHandle(process);
    ok = ok && DuplicateTokenEx(filtered, TOKEN_QUERY | TOKEN_IMPERSONATE | TOKEN_ADJUST_DEFAULT, nullptr, SecurityImpersonation, TokenImpersonation, &plain);
    if (filtered) CloseHandle(filtered);
    if (!ok) return false;

    // New files belong to the user, not to the administrators group (which this token may no longer name as an owner).
    BYTE user[sizeof(TOKEN_USER) + SECURITY_MAX_SID_SIZE];
    BYTE level[SECURITY_MAX_SID_SIZE];
    DWORD size = 0, levelSize = sizeof(level);
    TOKEN_OWNER owner{};
    TOKEN_MANDATORY_LABEL label{};
    ok = GetTokenInformation(plain, TokenUser, user, sizeof(user), &size) && CreateWellKnownSid(WinMediumLabelSid, nullptr, level, &levelSize);
    if (ok)
    {
        owner.Owner = reinterpret_cast<TOKEN_USER*>(user)->User.Sid;
        label.Label.Sid = level;
        label.Label.Attributes = SE_GROUP_INTEGRITY;
        ok = SetTokenInformation(plain, TokenOwner, &owner, sizeof(owner)) && SetTokenInformation(plain, TokenIntegrityLevel, &label, sizeof(label) + levelSize)
            && SetThreadToken(nullptr, plain);
    }

    CloseHandle(plain);
    if (!ok) return false;

    // Windows may quietly hand out a weaker token than asked for, so look at what the thread really has.
    BYTE admins[SECURITY_MAX_SID_SIZE];
    DWORD adminsSize = sizeof(admins);
    BOOL isAdmin = TRUE;
    HANDLE now = nullptr;
    SECURITY_IMPERSONATION_LEVEL kind = SecurityAnonymous;
    ok = CreateWellKnownSid(WinBuiltinAdministratorsSid, nullptr, admins, &adminsSize) && CheckTokenMembership(nullptr, admins, &isAdmin) && !isAdmin
        && OpenThreadToken(GetCurrentThread(), TOKEN_QUERY, TRUE, &now) && GetTokenInformation(now, TokenImpersonationLevel, &kind, sizeof(kind), &size)
        && kind == SecurityImpersonation;
    if (now) CloseHandle(now);
    return ok;
}

} // namespace

AsPlainUser::AsPlainUser(bool needed)
{
    if (!needed) return;
    active_ = true;
    ok_ = DropToPlainUser();
    if (!ok_) Log(L"cannot drop the administrator rights (error %lu)", GetLastError());
}

AsPlainUser::~AsPlainUser()
{
    if (active_ && !SetThreadToken(nullptr, nullptr))
    {
        TerminateProcess(GetCurrentProcess(), kExitFailure); // never go on with rights nobody expects
    }
}

void DeleteTree(const std::wstring& dir)
{
    const DWORD attributes = GetFileAttributesW(dir.c_str());
    if (attributes != INVALID_FILE_ATTRIBUTES && (attributes & FILE_ATTRIBUTE_REPARSE_POINT))
    {
        RemoveDirectoryW(dir.c_str()); // the folder itself is a link: only the link goes
        return;
    }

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

// ---------------------------------------------------------------- log

namespace
{
HANDLE g_log = INVALID_HANDLE_VALUE;
std::mutex g_logLock;
std::wstring g_logPath;
} // namespace

void LogOpen(const std::wstring& path)
{
    if (g_log != INVALID_HANDLE_VALUE)
    {
        CloseHandle(g_log);
    }

    g_logPath = path;
    g_log = INVALID_HANDLE_VALUE;
    if (path.empty())
    {
        return;
    }

    // CREATE_NEW and FILE_FLAG_OPEN_REPARSE_POINT: an existing file or link (planted by someone else) is never opened and followed.
    const DWORD flags = FILE_ATTRIBUTE_NORMAL | FILE_FLAG_OPEN_REPARSE_POINT;
    g_log = CreateFileW(path.c_str(), FILE_APPEND_DATA, FILE_SHARE_READ, nullptr, CREATE_NEW, flags, nullptr);
    if (g_log == INVALID_HANDLE_VALUE && (GetLastError() == ERROR_FILE_EXISTS || GetLastError() == ERROR_ALREADY_EXISTS))
    {
        if (!IsElevated())
        {
            // No privilege boundary: appending to the user's own earlier log (never through a link) keeps "/log x.log" working run after run.
            g_log = CreateFileW(path.c_str(), FILE_APPEND_DATA, FILE_SHARE_READ, nullptr, OPEN_EXISTING, flags, nullptr);
        }
        else
        {
            // Elevated: never reuse an existing file, write to a new name next to it.
            const size_t slash = path.find_last_of(L"\\/");
            const size_t dot = path.find_last_of(L'.');
            const bool hasExtension = dot != std::wstring::npos && (slash == std::wstring::npos || dot > slash);
            const std::wstring stem = hasExtension ? path.substr(0, dot) : path, extension = hasExtension ? path.substr(dot) : L"";
            for (int attempt = 0; attempt < 8 && g_log == INVALID_HANDLE_VALUE; attempt++)
            {
                const std::wstring alternative = stem + Format(L"-%lu-%llu-%d", GetCurrentProcessId(), GetTickCount64(), attempt) + extension;
                g_log = CreateFileW(alternative.c_str(), FILE_APPEND_DATA, FILE_SHARE_READ, nullptr, CREATE_NEW, flags, nullptr);
                if (g_log != INVALID_HANDLE_VALUE)
                {
                    g_logPath = alternative;
                }
            }
        }
    }

    if (g_log != INVALID_HANDLE_VALUE && GetFileSize(g_log, nullptr) == 0)
    {
        const unsigned char bom[] = {0xEF, 0xBB, 0xBF};
        DWORD written = 0;
        WriteFile(g_log, bom, sizeof(bom), &written, nullptr);
    }
}

void LogAppendFrom(const std::wstring& path, const wchar_t* title)
{
    HANDLE f = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL | FILE_FLAG_OPEN_REPARSE_POINT, nullptr);
    if (f == INVALID_HANDLE_VALUE)
    {
        Log(L"%s: cannot read %s (%lu)", title, path.c_str(), GetLastError());
        return;
    }

    LARGE_INTEGER size{};
    std::string data;
    if (GetFileSizeEx(f, &size) && size.QuadPart > 0 && size.QuadPart <= 32ll * 1024 * 1024)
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
    if (data.size() >= 3 && static_cast<unsigned char>(data[0]) == 0xEF && static_cast<unsigned char>(data[1]) == 0xBB && static_cast<unsigned char>(data[2]) == 0xBF)
    {
        data.erase(0, 3);
    }

    std::lock_guard<std::mutex> g(g_logLock);
    if (g_log != INVALID_HANDLE_VALUE)
    {
        const std::string header = WideToUtf8(std::wstring(L"---- ") + title + L" ----\r\n");
        DWORD written = 0;
        WriteFile(g_log, header.data(), static_cast<DWORD>(header.size()), &written, nullptr);
        WriteFile(g_log, data.data(), static_cast<DWORD>(data.size()), &written, nullptr);
        const std::string footer = WideToUtf8(L"---- end ----\r\n");
        WriteFile(g_log, footer.data(), static_cast<DWORD>(footer.size()), &written, nullptr);
    }
}

const std::wstring& LogPath() { return g_logPath; }

void Log(const wchar_t* fmt, ...)
{
    va_list args;
    va_start(args, fmt);
    wchar_t buf[4096];
    _vsnwprintf_s(buf, _countof(buf), _TRUNCATE, fmt, args);
    va_end(args);

    SYSTEMTIME t;
    GetLocalTime(&t);
    const std::wstring line = Format(L"[%02u:%02u:%02u.%03u] ", t.wHour, t.wMinute, t.wSecond, t.wMilliseconds) + buf + L"\r\n";
    std::lock_guard<std::mutex> g(g_logLock);
    if (g_log != INVALID_HANDLE_VALUE)
    {
        const std::string utf8 = WideToUtf8(line);
        DWORD written = 0;
        WriteFile(g_log, utf8.data(), static_cast<DWORD>(utf8.size()), &written, nullptr);
    }
}

} // namespace bs
