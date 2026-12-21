// Installo Embedded UI: the values of the standard folder properties of Windows Installer, for the places that show a path.
#include "Common.h"
#include "FolderTemplate.h"

#include <shlobj.h>

#include <cstdlib>
#include <iterator>

#pragma comment(lib, "msi.lib")
#pragma comment(lib, "shell32.lib")
#pragma comment(lib, "ole32.lib")

namespace eui
{
namespace
{

std::wstring Known(REFKNOWNFOLDERID id)
{
    PWSTR p = nullptr;
    std::wstring s;
    if (SUCCEEDED(SHGetKnownFolderPath(id, KF_FLAG_DONT_VERIFY, nullptr, &p)) && p)
    {
        s = p;
    }

    CoTaskMemFree(p);
    return s;
}

std::wstring Env(const wchar_t* name)
{
    wchar_t buffer[MAX_PATH * 2] = {};
    const DWORD n = GetEnvironmentVariableW(name, buffer, static_cast<DWORD>(std::size(buffer)));
    return n > 0 && n < std::size(buffer) ? std::wstring(buffer, n) : std::wstring();
}

std::wstring FromSession(MSIHANDLE session, const std::wstring& name)
{
    if (session == 0)
    {
        return L"";
    }

    DWORD len = 0;
    wchar_t empty[1] = {L'\0'};
    if (MsiGetPropertyW(session, name.c_str(), empty, &len) != ERROR_MORE_DATA)
    {
        return L"";
    }

    std::wstring s(static_cast<size_t>(len) + 1, L'\0');
    DWORD cap = len + 1;
    if (MsiGetPropertyW(session, name.c_str(), s.data(), &cap) != ERROR_SUCCESS)
    {
        return L"";
    }

    s.resize(cap);
    return s;
}

} // namespace

bool FolderPropertyValue(const std::wstring& name, std::wstring& value)
{
    const std::wstring w6432 = Env(L"ProgramW6432"); // set on a 64-bit Windows, for 32-bit and 64-bit processes
    const bool os64 = !w6432.empty();
    const auto sameAs = [&](const wchar_t* other) { return _wcsicmp(name.c_str(), other) == 0; };

    if (sameAs(L"ProgramFilesFolder")) value = Known(FOLDERID_ProgramFilesX86);
    else if (sameAs(L"ProgramFiles64Folder")) value = os64 ? w6432 : Known(FOLDERID_ProgramFilesX86);
    else if (sameAs(L"ProgramFiles6432Folder")) value = os64 ? w6432 : Known(FOLDERID_ProgramFilesX86);
    else if (sameAs(L"CommonFilesFolder")) value = Known(FOLDERID_ProgramFilesCommonX86);
    else if (sameAs(L"CommonFiles64Folder") || sameAs(L"CommonFiles6432Folder"))
    {
        const std::wstring common64 = Env(L"CommonProgramW6432");
        value = os64 && !common64.empty() ? common64 : Known(FOLDERID_ProgramFilesCommonX86);
    }
    else if (sameAs(L"LocalAppDataFolder")) value = Known(FOLDERID_LocalAppData);
    else if (sameAs(L"AppDataFolder")) value = Known(FOLDERID_RoamingAppData);
    else if (sameAs(L"CommonAppDataFolder")) value = Known(FOLDERID_ProgramData);
    else if (sameAs(L"PersonalFolder")) value = Known(FOLDERID_Documents);
    else if (sameAs(L"MyPicturesFolder")) value = Known(FOLDERID_Pictures);
    else if (sameAs(L"DesktopFolder")) value = Known(FOLDERID_Desktop);
    else if (sameAs(L"FavoritesFolder")) value = Known(FOLDERID_Favorites);
    else if (sameAs(L"FontsFolder")) value = Known(FOLDERID_Fonts);
    else if (sameAs(L"SendToFolder")) value = Known(FOLDERID_SendTo);
    else if (sameAs(L"StartMenuFolder")) value = Known(FOLDERID_StartMenu);
    else if (sameAs(L"ProgramMenuFolder")) value = Known(FOLDERID_Programs);
    else if (sameAs(L"StartupFolder")) value = Known(FOLDERID_Startup);
    else if (sameAs(L"TemplateFolder")) value = Known(FOLDERID_Templates);
    else if (sameAs(L"AdminToolsFolder")) value = Known(FOLDERID_AdminTools);
    else if (sameAs(L"WindowsFolder")) value = Known(FOLDERID_Windows);
    else if (sameAs(L"SystemFolder")) value = Known(FOLDERID_SystemX86); // SysWOW64 on a 64-bit Windows, like the property of a 32-bit package
    else if (sameAs(L"System64Folder")) value = os64 ? Known(FOLDERID_Windows) + L"\\System32" : Known(FOLDERID_SystemX86);
    else if (sameAs(L"WindowsVolume"))
    {
        const std::wstring drive = Env(L"SystemDrive");
        value = drive.empty() ? L"C:" : drive;
    }
    else if (sameAs(L"TempFolder"))
    {
        wchar_t buffer[MAX_PATH + 2] = {};
        const DWORD n = GetTempPathW(static_cast<DWORD>(std::size(buffer)), buffer);
        value = n > 0 && n < std::size(buffer) ? std::wstring(buffer, n) : std::wstring();
    }
    else
    {
        return false;
    }

    while (!value.empty() && (value.back() == L'\\' || value.back() == L'/'))
    {
        value.pop_back(); // the template expansion puts exactly one backslash back
    }

    return !value.empty();
}

std::wstring ResolveFolderTemplate(const std::wstring& text, MSIHANDLE session)
{
    return ExpandFolderTemplate(text, [session](const std::wstring& name, std::wstring& value)
    {
        value = FromSession(session, name); // what Windows Installer resolved in this session wins
        return !value.empty() || FolderPropertyValue(name, value);
    });
}

} // namespace eui
