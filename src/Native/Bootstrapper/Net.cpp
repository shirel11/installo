// Installo bootstrapper: https download with WinHTTP, byte counts and speed for the progress page.
#include "Common.h"

#include <winhttp.h>

#ifndef WINHTTP_FLAG_SECURE_PROTOCOL_TLS1_3
#define WINHTTP_FLAG_SECURE_PROTOCOL_TLS1_3 0x00002000
#endif
#ifndef WINHTTP_ACCESS_TYPE_AUTOMATIC_PROXY
#define WINHTTP_ACCESS_TYPE_AUTOMATIC_PROXY 4
#endif

namespace bs
{
namespace
{

struct Handle
{
    HINTERNET h = nullptr;
    ~Handle()
    {
        if (h) WinHttpCloseHandle(h);
    }
};

bool DownloadOnce(const std::wstring& url, const std::wstring& path, DownloadProgress& progress, const std::atomic<bool>& cancel, std::wstring& error,
                  uint64_t expectedSize)
{
    URL_COMPONENTS uc{};
    uc.dwStructSize = sizeof(uc);
    wchar_t host[256] = {}, rel[2048] = {};
    uc.lpszHostName = host;
    uc.dwHostNameLength = _countof(host);
    uc.lpszUrlPath = rel;
    uc.dwUrlPathLength = _countof(rel);
    uc.dwExtraInfoLength = static_cast<DWORD>(-1);
    uc.lpszExtraInfo = nullptr;
    if (!WinHttpCrackUrl(url.c_str(), 0, 0, &uc) || uc.nScheme != INTERNET_SCHEME_HTTPS)
    {
        error = Err(Str::HttpsOnly, {url});
        return false;
    }

    std::wstring target = rel;
    if (uc.lpszExtraInfo && uc.dwExtraInfoLength > 0)
    {
        target.append(uc.lpszExtraInfo, uc.dwExtraInfoLength);
    }

    Handle session;
    session.h = WinHttpOpen(L"InstalloSetup/1.0", WINHTTP_ACCESS_TYPE_AUTOMATIC_PROXY, WINHTTP_NO_PROXY_NAME, WINHTTP_NO_PROXY_BYPASS, 0);
    if (!session.h)
    {
        error = Err(Str::WinHttpUnavailable, {std::to_wstring(GetLastError())});
        return false;
    }

    DWORD protocols = WINHTTP_FLAG_SECURE_PROTOCOL_TLS1_2 | WINHTTP_FLAG_SECURE_PROTOCOL_TLS1_3;
    WinHttpSetOption(session.h, WINHTTP_OPTION_SECURE_PROTOCOLS, &protocols, sizeof(protocols));
    WinHttpSetTimeouts(session.h, 15000, 15000, 30000, 30000);

    Handle connection;
    connection.h = WinHttpConnect(session.h, host, uc.nPort, 0);
    if (!connection.h)
    {
        error = Err(Str::CannotConnect, {host, std::to_wstring(GetLastError())});
        return false;
    }

    Handle request;
    request.h = WinHttpOpenRequest(connection.h, L"GET", target.c_str(), nullptr, WINHTTP_NO_REFERER, WINHTTP_DEFAULT_ACCEPT_TYPES, WINHTTP_FLAG_SECURE);
    if (!request.h)
    {
        error = Err(Str::RequestCreateFailed, {std::to_wstring(GetLastError())});
        return false;
    }

    // Follow redirects (aka.ms links), but never from https to http.
    DWORD policy = WINHTTP_OPTION_REDIRECT_POLICY_DISALLOW_HTTPS_TO_HTTP;
    WinHttpSetOption(request.h, WINHTTP_OPTION_REDIRECT_POLICY, &policy, sizeof(policy));

    if (!WinHttpSendRequest(request.h, WINHTTP_NO_ADDITIONAL_HEADERS, 0, WINHTTP_NO_REQUEST_DATA, 0, 0, 0) || !WinHttpReceiveResponse(request.h, nullptr))
    {
        error = Err(Str::RequestFailed, {std::to_wstring(GetLastError())});
        return false;
    }

    DWORD status = 0, size = sizeof(status);
    WinHttpQueryHeaders(request.h, WINHTTP_QUERY_STATUS_CODE | WINHTTP_QUERY_FLAG_NUMBER, WINHTTP_HEADER_NAME_BY_INDEX, &status, &size, WINHTTP_NO_HEADER_INDEX);
    if (status != 200)
    {
        error = Err(Str::HttpStatus, {std::to_wstring(status)});
        return false;
    }

    wchar_t lengthText[32] = {};
    size = sizeof(lengthText);
    uint64_t announced = 0;
    if (WinHttpQueryHeaders(request.h, WINHTTP_QUERY_CONTENT_LENGTH, WINHTTP_HEADER_NAME_BY_INDEX, lengthText, &size, WINHTTP_NO_HEADER_INDEX))
    {
        announced = _wcstoui64(lengthText, nullptr, 10);
        progress.total = announced;
    }

    // The manifest size when known, else Content-Length, never more than the hard cap: a server cannot fill the disk.
    uint64_t limit = 0;
    if (!DownloadLimit(expectedSize, announced, limit))
    {
        error = Err(Str::DownloadTooLarge, {FormatBytes(announced)});
        return false;
    }

    HANDLE out = CreateFileW(path.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_NEW, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (out == INVALID_HANDLE_VALUE)
    {
        error = Err(Str::CannotCreateFile, {path, std::to_wstring(GetLastError())});
        return false;
    }

    bool ok = true;
    std::vector<char> buffer(64 * 1024);
    ULONGLONG windowStart = GetTickCount64();
    uint64_t windowBytes = 0;
    for (;;)
    {
        if (cancel.load())
        {
            error = Err(Str::CancelledText);
            ok = false;
            break;
        }

        DWORD got = 0;
        if (!WinHttpReadData(request.h, buffer.data(), static_cast<DWORD>(buffer.size()), &got))
        {
            error = Err(Str::DownloadInterrupted, {std::to_wstring(GetLastError())});
            ok = false;
            break;
        }

        if (got == 0)
        {
            break;
        }

        if (progress.done.load() + got > limit)
        {
            error = Err(Str::DownloadTooLarge, {FormatBytes(progress.done.load() + got)});
            ok = false;
            break;
        }

        DWORD written = 0;
        if (!WriteFile(out, buffer.data(), got, &written, nullptr) || written != got)
        {
            error = Err(Str::CannotWriteDownload, {std::to_wstring(GetLastError())});
            ok = false;
            break;
        }

        progress.done += got;
        windowBytes += got;
        const ULONGLONG now = GetTickCount64();
        if (now - windowStart >= 750)
        {
            progress.bytesPerSecond = windowBytes * 1000 / (now - windowStart);
            windowStart = now;
            windowBytes = 0;
        }
    }

    CloseHandle(out);
    if (!ok)
    {
        DeleteFileW(path.c_str());
    }

    return ok;
}

} // namespace

bool Download(const std::wstring& url, const std::wstring& path, DownloadProgress& progress, const std::atomic<bool>& cancel, std::wstring& error,
              uint64_t expectedSize)
{
    for (int attempt = 1; attempt <= 2; attempt++)
    {
        progress.done = 0;
        progress.total = 0;
        progress.bytesPerSecond = 0;
        error.clear();
        if (DownloadOnce(url, path, progress, cancel, error, expectedSize))
        {
            return true;
        }

        Log(L"download attempt %d failed: %s", attempt, error.c_str());
        if (cancel.load())
        {
            return false;
        }

        Sleep(1500);
    }

    return false;
}

} // namespace bs
