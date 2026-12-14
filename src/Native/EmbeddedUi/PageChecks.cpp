// Installo Embedded UI: the checks behind the test buttons of custom pages (test-port, test-http, test-path, test-sql).
// Every check blocks for at most a few seconds and runs on a worker thread. None of them writes a log, and the SQL
// password is never included in a result.
#include "PagesModel.h"

#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <winsock2.h>
#include <ws2tcpip.h>
#include <windows.h>
#include <winhttp.h>
#include <sql.h>
#include <sqlext.h>

#include <cwchar>
#include <cwctype>

#pragma comment(lib, "ws2_32.lib")
#pragma comment(lib, "winhttp.lib")
#pragma comment(lib, "odbc32.lib")

namespace eui
{
namespace pages
{
namespace
{

constexpr ULONGLONG kPortTimeoutMs = 3000;
constexpr int kHttpTimeoutMs = 5000;
constexpr int kSqlTimeoutSeconds = 5;

bool EqualsNoCase(const std::wstring& a, const wchar_t* b)
{
    return _wcsicmp(a.c_str(), b) == 0;
}

/// Value of the first named argument whose name matches one of the candidates (case insensitive).
std::wstring Arg(const std::vector<NamedValue>& args, std::initializer_list<const wchar_t*> names)
{
    for (const auto& a : args)
    {
        for (const wchar_t* n : names)
        {
            if (EqualsNoCase(a.name, n))
            {
                return a.value;
            }
        }
    }

    return L"";
}

/// The first argument without a name (a plain "host:port", URL or path).
std::wstring Plain(const std::vector<NamedValue>& args)
{
    for (const auto& a : args)
    {
        if (a.name.empty())
        {
            return a.value;
        }
    }

    return L"";
}

std::wstring SystemMessage(DWORD code)
{
    wchar_t* buffer = nullptr;
    const DWORD n = FormatMessageW(FORMAT_MESSAGE_ALLOCATE_BUFFER | FORMAT_MESSAGE_FROM_SYSTEM | FORMAT_MESSAGE_IGNORE_INSERTS, nullptr, code, 0,
                                   reinterpret_cast<LPWSTR>(&buffer), 0, nullptr);
    std::wstring text;
    if (n > 0 && buffer)
    {
        text.assign(buffer, n);
        while (!text.empty() && (text.back() == L'\r' || text.back() == L'\n' || text.back() == L' ' || text.back() == L'.'))
        {
            text.pop_back();
        }
    }

    if (buffer)
    {
        LocalFree(buffer);
    }

    return text.empty() ? L"error " + std::to_wstring(code) : text;
}

CheckResult Fail(CheckCode code, std::wstring detail)
{
    CheckResult r;
    r.ok = false;
    r.code = code;
    r.detail = std::move(detail);
    return r;
}

CheckResult Success()
{
    CheckResult r;
    r.ok = true;
    r.code = CheckCode::Ok;
    return r;
}

// ---------------------------------------------------------------- test-port

CheckResult TestPort(const std::vector<NamedValue>& args)
{
    std::wstring host = Arg(args, {L"host", L"server", L"address"});
    std::wstring port = Arg(args, {L"port"});
    const std::wstring plain = Plain(args);
    if (host.empty() && !plain.empty())
    {
        host = plain;
    }

    // "host,port" (SQL Server style) and "host:port"
    const size_t comma = host.rfind(L',');
    if (comma != std::wstring::npos)
    {
        if (port.empty())
        {
            port = host.substr(comma + 1);
        }

        host.resize(comma);
    }
    else if (port.empty())
    {
        const size_t colon = host.rfind(L':');
        if (colon != std::wstring::npos && host.find(L':') == colon)
        {
            port = host.substr(colon + 1);
            host.resize(colon);
        }
    }

    // a SQL Server instance name ("host\INSTANCE") has no fixed port: connect to the host part only when a port is given
    const size_t slash = host.find(L'\\');
    if (slash != std::wstring::npos)
    {
        host.resize(slash);
    }

    long long number = 0;
    if (host.empty() || !ParseInteger(port, number) || number < 1 || number > 65535)
    {
        return Fail(CheckCode::BadArguments, L"host or port");
    }

    WSADATA wsa{};
    if (WSAStartup(MAKEWORD(2, 2), &wsa) != 0)
    {
        return Fail(CheckCode::Failed, L"Winsock could not start");
    }

    struct Cleanup
    {
        ~Cleanup() { WSACleanup(); }
    } cleanup;

    ADDRINFOW hints{};
    hints.ai_family = AF_UNSPEC;
    hints.ai_socktype = SOCK_STREAM;
    hints.ai_protocol = IPPROTO_TCP;
    ADDRINFOW* list = nullptr;
    const int gai = GetAddrInfoW(host.c_str(), std::to_wstring(number).c_str(), &hints, &list);
    if (gai != 0 || !list)
    {
        return Fail(CheckCode::NotFound, SystemMessage(static_cast<DWORD>(gai)));
    }

    const ULONGLONG deadline = GetTickCount64() + kPortTimeoutMs;
    CheckResult result = Fail(CheckCode::Refused, L"");
    bool timedOut = false;
    for (ADDRINFOW* ai = list; ai; ai = ai->ai_next)
    {
        const ULONGLONG now = GetTickCount64();
        if (now >= deadline)
        {
            timedOut = true;
            break;
        }

        SOCKET s = socket(ai->ai_family, ai->ai_socktype, ai->ai_protocol);
        if (s == INVALID_SOCKET)
        {
            continue;
        }

        u_long nonBlocking = 1;
        ioctlsocket(s, FIONBIO, &nonBlocking);
        const int rc = connect(s, ai->ai_addr, static_cast<int>(ai->ai_addrlen));
        bool connected = rc == 0;
        int error = 0;
        if (!connected)
        {
            error = WSAGetLastError();
            if (error == WSAEWOULDBLOCK)
            {
                const ULONGLONG left = deadline - now;
                fd_set writeSet, errorSet;
                FD_ZERO(&writeSet);
                FD_ZERO(&errorSet);
                FD_SET(s, &writeSet);
                FD_SET(s, &errorSet);
                timeval tv{};
                tv.tv_sec = static_cast<long>(left / 1000);
                tv.tv_usec = static_cast<long>((left % 1000) * 1000);
                const int ready = select(0, nullptr, &writeSet, &errorSet, &tv);
                if (ready == 0)
                {
                    timedOut = true;
                    error = WSAETIMEDOUT;
                }
                else if (ready > 0)
                {
                    int soError = 0;
                    int len = sizeof(soError);
                    getsockopt(s, SOL_SOCKET, SO_ERROR, reinterpret_cast<char*>(&soError), &len);
                    connected = soError == 0 && FD_ISSET(s, &writeSet);
                    error = soError;
                }
                else
                {
                    error = WSAGetLastError();
                }
            }
        }

        closesocket(s);
        if (connected)
        {
            FreeAddrInfoW(list);
            return Success();
        }

        result = Fail(timedOut ? CheckCode::Timeout : CheckCode::Refused, SystemMessage(static_cast<DWORD>(error)));
        if (timedOut)
        {
            break;
        }
    }

    FreeAddrInfoW(list);
    if (timedOut && result.detail.empty())
    {
        result = Fail(CheckCode::Timeout, L"");
    }

    return result;
}

// ---------------------------------------------------------------- test-http

CheckResult TestHttp(const std::vector<NamedValue>& args)
{
    std::wstring url = Arg(args, {L"url", L"uri", L"address"});
    if (url.empty())
    {
        url = Plain(args);
    }

    if (url.empty())
    {
        return Fail(CheckCode::BadArguments, L"url");
    }

    URL_COMPONENTS uc{};
    uc.dwStructSize = sizeof(uc);
    uc.dwSchemeLength = static_cast<DWORD>(-1);
    uc.dwHostNameLength = static_cast<DWORD>(-1);
    uc.dwUrlPathLength = static_cast<DWORD>(-1);
    uc.dwExtraInfoLength = static_cast<DWORD>(-1);
    if (!WinHttpCrackUrl(url.c_str(), 0, 0, &uc) || !uc.lpszHostName || (uc.nScheme != INTERNET_SCHEME_HTTP && uc.nScheme != INTERNET_SCHEME_HTTPS))
    {
        return Fail(CheckCode::BadArguments, L"url");
    }

    const std::wstring host(uc.lpszHostName, uc.dwHostNameLength);
    std::wstring path(uc.lpszUrlPath ? uc.lpszUrlPath : L"", uc.dwUrlPathLength);
    if (uc.lpszExtraInfo && uc.dwExtraInfoLength > 0)
    {
        path.append(uc.lpszExtraInfo, uc.dwExtraInfoLength);
    }

    if (path.empty())
    {
        path = L"/";
    }

    HINTERNET session = WinHttpOpen(L"InstalloSetup/1.0", WINHTTP_ACCESS_TYPE_AUTOMATIC_PROXY, WINHTTP_NO_PROXY_NAME, WINHTTP_NO_PROXY_BYPASS, 0);
    if (!session)
    {
        session = WinHttpOpen(L"InstalloSetup/1.0", WINHTTP_ACCESS_TYPE_DEFAULT_PROXY, WINHTTP_NO_PROXY_NAME, WINHTTP_NO_PROXY_BYPASS, 0);
    }

    if (!session)
    {
        return Fail(CheckCode::Failed, SystemMessage(GetLastError()));
    }

    WinHttpSetTimeouts(session, kHttpTimeoutMs, kHttpTimeoutMs, kHttpTimeoutMs, kHttpTimeoutMs);
    CheckResult result = Fail(CheckCode::Failed, L"");
    HINTERNET connection = WinHttpConnect(session, host.c_str(), uc.nPort, 0);
    HINTERNET request = connection
        ? WinHttpOpenRequest(connection, L"GET", path.c_str(), nullptr, WINHTTP_NO_REFERER, WINHTTP_DEFAULT_ACCEPT_TYPES,
                             uc.nScheme == INTERNET_SCHEME_HTTPS ? WINHTTP_FLAG_SECURE : 0)
        : nullptr;
    if (request)
    {
        DWORD disable = WINHTTP_DISABLE_REDIRECTS; // a redirect (3xx) already proves that the server answers
        WinHttpSetOption(request, WINHTTP_OPTION_DISABLE_FEATURE, &disable, sizeof(disable));
        if (WinHttpSendRequest(request, WINHTTP_NO_ADDITIONAL_HEADERS, 0, WINHTTP_NO_REQUEST_DATA, 0, 0, 0) && WinHttpReceiveResponse(request, nullptr))
        {
            DWORD status = 0;
            DWORD size = sizeof(status);
            if (WinHttpQueryHeaders(request, WINHTTP_QUERY_STATUS_CODE | WINHTTP_QUERY_FLAG_NUMBER, WINHTTP_HEADER_NAME_BY_INDEX, &status, &size,
                                    WINHTTP_NO_HEADER_INDEX))
            {
                result = status >= 200 && status < 400 ? Success() : Fail(CheckCode::HttpStatus, L"");
                result.status = static_cast<int>(status);
            }
        }
        else
        {
            const DWORD error = GetLastError();
            result = Fail(error == ERROR_WINHTTP_TIMEOUT ? CheckCode::Timeout : CheckCode::Refused, SystemMessage(error));
        }
    }
    else
    {
        result = Fail(CheckCode::Failed, SystemMessage(GetLastError()));
    }

    if (request)
    {
        WinHttpCloseHandle(request);
    }

    if (connection)
    {
        WinHttpCloseHandle(connection);
    }

    WinHttpCloseHandle(session);
    return result;
}

// ---------------------------------------------------------------- test-path

CheckResult TestPath(const std::vector<NamedValue>& args)
{
    std::wstring path = Arg(args, {L"path", L"folder", L"directory"});
    if (path.empty())
    {
        path = Plain(args);
    }

    if (path.empty())
    {
        return Fail(CheckCode::BadArguments, L"path");
    }

    const DWORD attributes = GetFileAttributesW(path.c_str());
    if (attributes == INVALID_FILE_ATTRIBUTES)
    {
        return Fail(CheckCode::NotFound, SystemMessage(GetLastError()));
    }

    HANDLE h = INVALID_HANDLE_VALUE;
    if (attributes & FILE_ATTRIBUTE_DIRECTORY)
    {
        std::wstring probe = path;
        if (probe.back() != L'\\' && probe.back() != L'/')
        {
            probe.push_back(L'\\');
        }

        probe += L".installo-write-test-" + std::to_wstring(GetCurrentProcessId()) + L"-" + std::to_wstring(GetTickCount64()) + L".tmp";
        h = CreateFileW(probe.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_NEW, FILE_ATTRIBUTE_TEMPORARY | FILE_FLAG_DELETE_ON_CLOSE, nullptr);
    }
    else
    {
        h = CreateFileW(path.c_str(), FILE_APPEND_DATA, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
    }

    if (h == INVALID_HANDLE_VALUE)
    {
        return Fail(CheckCode::NotWritable, SystemMessage(GetLastError()));
    }

    CloseHandle(h);
    return Success();
}

// ---------------------------------------------------------------- test-sql

/// ODBC connection string value: braces protect ';' and '=' and '}' is doubled.
std::wstring Brace(const std::wstring& value)
{
    std::wstring out = L"{";
    for (const wchar_t c : value)
    {
        out.push_back(c);
        if (c == L'}')
        {
            out.push_back(L'}');
        }
    }

    out.push_back(L'}');
    return out;
}

std::wstring Redact(std::wstring text, const std::wstring& secret)
{
    if (secret.empty())
    {
        return text;
    }

    size_t at = 0;
    while ((at = text.find(secret, at)) != std::wstring::npos)
    {
        text.replace(at, secret.size(), L"***");
        at += 3;
    }

    return text;
}

/// The old "SQL Server" driver (sqlsrv32) cannot encrypt the login; the others can (Encrypt and TrustServerCertificate keywords).
bool DriverCanEncrypt(const std::wstring& driver)
{
    return driver.rfind(L"ODBC Driver", 0) == 0 || driver.rfind(L"SQL Server Native Client", 0) == 0;
}

std::wstring PickSqlDriver(SQLHENV env)
{
    static const wchar_t* const kPreferred[] = {L"ODBC Driver 18 for SQL Server", L"ODBC Driver 17 for SQL Server", L"ODBC Driver 13 for SQL Server",
                                                  L"SQL Server Native Client 11.0", L"SQL Server"};
    std::vector<std::wstring> installed;
    SQLWCHAR desc[256];
    SQLSMALLINT descLen = 0, attrLen = 0;
    SQLWCHAR attr[16];
    SQLRETURN rc = SQLDriversW(env, SQL_FETCH_FIRST, desc, 256, &descLen, attr, 16, &attrLen);
    while (SQL_SUCCEEDED(rc))
    {
        installed.emplace_back(reinterpret_cast<const wchar_t*>(desc));
        rc = SQLDriversW(env, SQL_FETCH_NEXT, desc, 256, &descLen, attr, 16, &attrLen);
    }

    for (const wchar_t* wanted : kPreferred)
    {
        for (const auto& name : installed)
        {
            if (EqualsNoCase(name, wanted))
            {
                return name;
            }
        }
    }

    return L"";
}

CheckResult TestSql(const std::vector<NamedValue>& args, bool trustServerCertificate)
{
    const std::wstring server = Arg(args, {L"server", L"host", L"data source"});
    const std::wstring database = Arg(args, {L"database", L"initial catalog"});
    const std::wstring user = Arg(args, {L"user", L"uid", L"user id"});
    std::wstring password = Arg(args, {L"password", L"pwd"});
    std::wstring auth = Arg(args, {L"auth", L"authentication"});
    if (server.empty())
    {
        return Fail(CheckCode::BadArguments, L"server");
    }

    const bool windowsAuth = auth.empty() ? user.empty() : (EqualsNoCase(auth, L"windows") || EqualsNoCase(auth, L"integrated"));
    if (!windowsAuth && user.empty())
    {
        return Fail(CheckCode::BadArguments, L"user");
    }

    SQLHENV env = SQL_NULL_HENV;
    if (!SQL_SUCCEEDED(SQLAllocHandle(SQL_HANDLE_ENV, SQL_NULL_HANDLE, &env)))
    {
        return Fail(CheckCode::NoDriver, L"");
    }

    SQLSetEnvAttr(env, SQL_ATTR_ODBC_VERSION, reinterpret_cast<SQLPOINTER>(static_cast<ULONG_PTR>(SQL_OV_ODBC3)), 0);
    const std::wstring driver = PickSqlDriver(env);
    if (driver.empty())
    {
        SQLFreeHandle(SQL_HANDLE_ENV, env);
        return Fail(CheckCode::NoDriver, L"");
    }

    // A password must never travel unencrypted: with SQL authentication the legacy driver (no encryption) is refused, with a clear message.
    if (!windowsAuth && !DriverCanEncrypt(driver))
    {
        SQLFreeHandle(SQL_HANDLE_ENV, env);
        SecureZeroMemory(password.data(), password.size() * sizeof(wchar_t));
        return Fail(CheckCode::InsecureDriver, driver);
    }

    SQLHDBC dbc = SQL_NULL_HDBC;
    if (!SQL_SUCCEEDED(SQLAllocHandle(SQL_HANDLE_DBC, env, &dbc)))
    {
        SQLFreeHandle(SQL_HANDLE_ENV, env);
        return Fail(CheckCode::Failed, L"");
    }

    SQLSetConnectAttrW(dbc, SQL_ATTR_LOGIN_TIMEOUT, reinterpret_cast<SQLPOINTER>(static_cast<ULONG_PTR>(kSqlTimeoutSeconds)), 0);
    SQLSetConnectAttrW(dbc, SQL_ATTR_CONNECTION_TIMEOUT, reinterpret_cast<SQLPOINTER>(static_cast<ULONG_PTR>(kSqlTimeoutSeconds)), 0);

    std::wstring conn = L"Driver=" + Brace(driver) + L";Server=" + Brace(server) + L";";
    if (!database.empty())
    {
        conn += L"Database=" + Brace(database) + L";";
    }

    if (windowsAuth)
    {
        conn += L"Trusted_Connection=yes;";
    }
    else
    {
        conn += L"UID=" + Brace(user) + L";PWD=" + Brace(password) + L";";
    }

    if (DriverCanEncrypt(driver))
    {
        // Encryption is on and the server certificate is validated, so a man in the middle cannot read the login. A self-signed certificate
        // (a test server) is accepted only when the page author opted in with "trustServerCertificate": true on the action.
        conn += trustServerCertificate ? L"Encrypt=yes;TrustServerCertificate=yes;" : L"Encrypt=yes;TrustServerCertificate=no;";
    }

    SQLWCHAR out[512];
    SQLSMALLINT outLen = 0;
    const SQLRETURN rc = SQLDriverConnectW(dbc, nullptr, reinterpret_cast<SQLWCHAR*>(conn.data()), SQL_NTS, out, 512, &outLen, SQL_DRIVER_NOPROMPT);
    SecureZeroMemory(conn.data(), conn.size() * sizeof(wchar_t));
    CheckResult result;
    if (SQL_SUCCEEDED(rc))
    {
        SQLDisconnect(dbc);
        result = Success();
    }
    else
    {
        SQLWCHAR state[8] = {};
        SQLWCHAR message[1024] = {};
        SQLINTEGER native = 0;
        SQLSMALLINT messageLen = 0;
        SQLGetDiagRecW(SQL_HANDLE_DBC, dbc, 1, state, &native, message, 1024, &messageLen);
        const std::wstring sqlState = reinterpret_cast<const wchar_t*>(state);
        CheckCode code = CheckCode::Failed;
        if (sqlState == L"28000" || sqlState == L"28P01")
        {
            code = CheckCode::LoginFailed;
        }
        else if (sqlState == L"HYT00" || sqlState == L"HYT01" || sqlState == L"08001")
        {
            code = CheckCode::Timeout;
        }

        result = Fail(code, Redact(reinterpret_cast<const wchar_t*>(message), password));
    }

    SecureZeroMemory(password.data(), password.size() * sizeof(wchar_t));
    SQLFreeHandle(SQL_HANDLE_DBC, dbc);
    SQLFreeHandle(SQL_HANDLE_ENV, env);
    return result;
}

} // namespace

CheckResult RunCheck(const std::wstring& run, const std::vector<NamedValue>& args, bool trustServerCertificate)
{
    try
    {
        if (run == L"test-port") return TestPort(args);
        if (run == L"test-http") return TestHttp(args);
        if (run == L"test-path") return TestPath(args);
        if (run == L"test-sql") return TestSql(args, trustServerCertificate);
    }
    catch (...)
    {
        return Fail(CheckCode::Failed, L"");
    }

    return Fail(CheckCode::BadArguments, run);
}

} // namespace pages
} // namespace eui
