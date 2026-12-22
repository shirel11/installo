// Installo bootstrapper: the small, side effect free security helpers (log masking, ACL text, local copy marker, download limit, signer and
// product matching, file identity). Kept apart from Engine.cpp and Crypto.cpp so the self test (SelfTest.cpp) can check them without
// elevation, a network or a signed file. Nothing here needs Strings.cpp.
#include "Common.h"

#ifndef PSAPI_VERSION
#define PSAPI_VERSION 2
#endif
#include <psapi.h>

#include <cwctype>

namespace bs
{

namespace
{

bool StartsWithChar(const std::wstring& s, wchar_t c1, wchar_t c2)
{
    return !s.empty() && (s[0] == c1 || s[0] == c2);
}

std::vector<std::wstring> SplitOn(const std::wstring& s, wchar_t sep)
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

// Splits like the Windows command line parser (quotes group, spaces separate) but keeps the raw text of each token.
std::wstring MaskCommandLine(const std::wstring& commandLine)
{
    std::wstring out, token;
    bool quoted = false;
    bool maskNext = false; // "PROP= value": the value is the next token
    auto flush = [&]()
    {
        if (token.empty()) return;
        if (maskNext)
        {
            maskNext = false;
            if (token.front() != L'/' && token.find(L'=') == std::wstring::npos)
            {
                out += L"***";
                token.clear();
                return;
            }
        }

        std::wstring bare = token;
        // "PROP=value" as one quoted token
        if (bare.size() >= 2 && bare.front() == L'"') bare.erase(0, 1);
        const size_t eq = bare.find(L'=');
        bool isName = eq != std::wstring::npos && eq > 0;
        for (size_t i = 0; isName && i < eq; i++)
        {
            isName = iswalnum(bare[i]) || bare[i] == L'_' || bare[i] == L'.';
        }

        if (!StartsWithChar(bare, L'/', L'-') && isName)
        {
            out += bare.substr(0, eq) + L"=***";
            maskNext = eq + 1 == bare.size() && token.back() != L'"';
        }
        else
        {
            out += token;
        }

        token.clear();
    };

    for (const wchar_t c : commandLine)
    {
        if (c == L'"')
        {
            quoted = !quoted;
            token.push_back(c);
        }
        else if ((c == L' ' || c == L'\t') && !quoted)
        {
            flush();
            out.push_back(c);
        }
        else
        {
            token.push_back(c);
        }
    }

    flush();
    return out;
}

std::wstring WorkDirSddl(bool elevated, const std::wstring& userSid)
{
    // P = protected (nothing inherited from the parent folder). OICI = applies to the folder, its files and sub folders.
    if (elevated)
    {
        // The label (mandatory integrity, high) says: nothing below high integrity may write, read or execute, whatever the DACL says.
        return L"D:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)S:(ML;OICI;NWNRNX;;;HI)";
    }

    return L"D:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;FA;;;" + userSid + L")";
}

std::wstring LogDirSddl()
{
    // 0x1300E9 = read, traverse, read attributes and extended attributes, delete child, delete, read control, synchronize (no write).
    // IU = the interactive user: the unelevated parent (also when another administrator account approved the elevation) collects and deletes the logs.
    return L"D:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1300E9;;;IU)S:(ML;OICI;NW;;;HI)";
}

bool MayRunCachedSetup(bool perUser, TOKEN_ELEVATION_TYPE elevation)
{
    return !perUser || elevation != TokenElevationTypeFull;
}

bool IsBundleEntry(const std::wstring& key, const std::wstring& version)
{
    if (key.size() != 38 || key.front() != L'{' || key.back() != L'}') return false;
    for (size_t i = 1; i < 37; i++)
    {
        const bool dash = i == 9 || i == 14 || i == 19 || i == 24;
        if (dash ? key[i] != L'-' : !IsHexToken(key.substr(i, 1), 1, 1)) return false;
    }

    const std::vector<std::wstring> parts = SplitOn(version, L'.');
    if (parts.size() > 4) return false;
    for (const auto& part : parts)
    {
        if (part.empty() || part.size() > 9 || part.find_first_not_of(L"0123456789") != std::wstring::npos) return false;
    }

    return true;
}

bool IsHexToken(const std::wstring& s, size_t minLength, size_t maxLength)
{
    if (s.size() < minLength || s.size() > maxLength)
    {
        return false;
    }

    for (const wchar_t c : s)
    {
        if (!((c >= L'0' && c <= L'9') || (c >= L'a' && c <= L'f') || (c >= L'A' && c <= L'F')))
        {
            return false;
        }
    }

    return true;
}

std::wstring ElevatedLogDir(const std::wstring& token)
{
    wchar_t dir[MAX_PATH];
    const UINT n = GetWindowsDirectoryW(dir, _countof(dir));
    if (n == 0 || n >= _countof(dir))
    {
        return {};
    }

    return std::wstring(dir, n) + L"\\Temp\\Installo-log-" + token;
}

std::wstring DerivedMsiLogPath(const std::wstring& logPath)
{
    const size_t slash = logPath.find_last_of(L"\\/");
    const size_t dot = logPath.find_last_of(L'.');
    const bool hasExtension = dot != std::wstring::npos && (slash == std::wstring::npos || dot > slash);
    return (hasExtension ? logPath.substr(0, dot) : logPath) + L"-msi.log";
}

const wchar_t* LayoutMarkerName() { return L"installo-layout.txt"; }

std::string BuildLayoutMarker(const std::wstring& manifestHash, const std::vector<std::pair<std::wstring, std::wstring>>& files)
{
    std::wstring text = L"installo-layout 1\nmanifest=" + manifestHash + L"\n";
    for (const auto& f : files)
    {
        text += f.first + L"=" + f.second + L"\n";
    }

    return WideToUtf8(text);
}

bool LookupLayoutMarker(const std::string& marker, const std::wstring& manifestHash, const std::wstring& fileName, std::wstring& hash)
{
    const std::vector<std::wstring> lines = SplitOn(Utf8ToWide(marker), L'\n');
    std::wstring header = lines.empty() ? std::wstring() : lines[0];
    while (!header.empty() && header.back() == L'\r') header.pop_back();
    if (header != L"installo-layout 1")
    {
        return false;
    }

    bool forThisBundle = false;
    std::wstring found;
    for (size_t i = 1; i < lines.size(); i++)
    {
        std::wstring line = lines[i];
        while (!line.empty() && line.back() == L'\r') line.pop_back();
        const size_t eq = line.find(L'=');
        if (eq == std::wstring::npos) continue;
        const std::wstring name = line.substr(0, eq), value = line.substr(eq + 1);
        if (name == L"manifest")
        {
            forThisBundle = !manifestHash.empty() && EqualsNoCase(value, manifestHash);
        }
        else if (name == fileName && found.empty())
        {
            found = value;
        }
    }

    if (!forThisBundle || found.empty())
    {
        return false;
    }

    hash = found;
    return true;
}

bool DownloadLimit(uint64_t manifestSize, uint64_t contentLength, uint64_t& limit)
{
    limit = kMaxDownloadBytes;
    if (manifestSize > 0 && manifestSize < limit)
    {
        limit = manifestSize;
    }

    if (contentLength > limit)
    {
        return false; // announced more than we accept
    }

    if (contentLength > 0)
    {
        limit = contentLength; // a server may not send more than it announced
    }

    return true;
}

bool ProductMatches(const std::wstring& expected, const std::vector<std::wstring>& candidates)
{
    for (const std::wstring& alt : SplitOn(expected, L'|'))
    {
        if (alt.empty())
        {
            continue;
        }

        const std::wstring wanted = Lower(alt);
        for (const std::wstring& c : candidates)
        {
            if (Lower(c).find(wanted) != std::wstring::npos)
            {
                return true;
            }
        }
    }

    return false;
}

bool SignerNameAccepted(const std::wstring& signer, const std::vector<std::wstring>& accepted)
{
    if (signer.empty())
    {
        return false;
    }

    for (const auto& s : accepted)
    {
        if (EqualsNoCase(signer, s))
        {
            return true;
        }
    }

    return false;
}

bool RevocationUnreachable(long status)
{
    const unsigned long u = static_cast<unsigned long>(status);
    return u == 0x800B010Eul    // CERT_E_REVOCATION_FAILURE
        || u == 0x80092013ul    // CRYPT_E_REVOCATION_OFFLINE
        || u == 0x80092012ul;   // CRYPT_E_NO_REVOCATION_CHECK
}

std::wstring FileIdText(HANDLE file)
{
    if (file == INVALID_HANDLE_VALUE)
    {
        return {};
    }

    FILE_ID_INFO info{};
    if (GetFileInformationByHandleEx(file, FileIdInfo, &info, sizeof(info)))
    {
        return Format(L"%016llx:", static_cast<unsigned long long>(info.VolumeSerialNumber)) + HexOf(info.FileId.Identifier, sizeof(info.FileId.Identifier));
    }

    // Some file systems (network shares, the Windows Sandbox mapped folder) do not support FileIdInfo (error 50): use the 64-bit file index.
    BY_HANDLE_FILE_INFORMATION legacy{};
    if (!GetFileInformationByHandle(file, &legacy))
    {
        return {};
    }

    return Format(L"%08lx:%08lx%08lx", legacy.dwVolumeSerialNumber, legacy.nFileIndexHigh, legacy.nFileIndexLow);
}

bool SameFile(const std::wstring& a, const std::wstring& b)
{
    auto idOf = [](const std::wstring& path)
    {
        HANDLE h = CreateFileW(path.c_str(), FILE_READ_ATTRIBUTES, FILE_SHARE_READ, nullptr, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, nullptr);
        if (h == INVALID_HANDLE_VALUE)
        {
            return std::wstring();
        }

        const std::wstring id = FileIdText(h);
        CloseHandle(h);
        return id;
    };
    const std::wstring x = idOf(a), y = idOf(b);
    return !x.empty() && x == y;
}

// The file the container is read from must be the file this process runs. The path from GetModuleFileName can be stale (the exe may have been
// renamed after it started and another file put at the old path), so the identity (volume and file id) of the handle we hold is compared with
// the identity of the file the loader mapped (GetMappedFileName follows renames). The handle stays open without write or delete sharing, so
// from here on the image cannot be replaced or renamed under us.
bool IsRunningImage(HANDLE held, std::wstring& error, bool failClosed, const wchar_t* mappedName)
{
    const std::wstring heldId = FileIdText(held);
    if (heldId.empty())
    {
        error = Format(L"Cannot read the identity of the setup file (%lu).", GetLastError());
        return false;
    }

    wchar_t mapped[1024] = {};
    DWORD n = K32GetMappedFileNameW(GetCurrentProcess(), GetModuleHandleW(nullptr), mapped, _countof(mapped));
    if (mappedName != nullptr) // test hook: pretend the loader reported this name
    {
        wcsncpy_s(mapped, mappedName, _TRUNCATE);
        n = static_cast<DWORD>(wcslen(mapped));
    }

    if (n == 0 || n >= _countof(mapped))
    {
        const DWORD le = GetLastError();
        Log(L"image identity: the mapped file name is not available (%lu)%s", le, failClosed ? L"; refused" : L"; only the path was checked");
        if (failClosed)
        {
            error = Format(L"Cannot confirm that the setup file is the running image (%lu).", le);
        }

        return !failClosed;
    }

    // \Device\HarddiskVolume3\... opens through the global root of the object namespace.
    const std::wstring name = std::wstring(L"\\\\?\\GLOBALROOT") + mapped;
    HANDLE image = CreateFileW(name.c_str(), FILE_READ_ATTRIBUTES, FILE_SHARE_READ, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (image == INVALID_HANDLE_VALUE)
    {
        const DWORD le = GetLastError();
        Log(L"image identity: cannot open the mapped file (%lu)%s", le, failClosed ? L"; refused" : L"; only the path was checked");
        if (failClosed)
        {
            error = Format(L"Cannot confirm that the setup file is the running image (%lu).", le);
        }

        return !failClosed;
    }

    const std::wstring imageId = FileIdText(image);
    CloseHandle(image);
    if (imageId.empty() || imageId != heldId)
    {
        error = L"The setup file was replaced after it was started (" + heldId + L" / " + (imageId.empty() ? std::wstring(L"no id") : imageId) + L").";
        return false;
    }

    return true;
}

} // namespace bs
