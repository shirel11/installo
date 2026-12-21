// Build and run (from src\Native\EmbeddedUi, in a VS developer prompt):
//   cl /nologo /EHsc /std:c++17 /W4 /WX /utf-8 /I. selftest\FolderTemplateTest.cpp && FolderTemplateTest.exe
// Tests the expansion of folder templates such as "[ProgramFiles64Folder]Acme\Agent\" into full paths.
#include "../FolderTemplate.h"

#include <cstdio>
#include <map>

static int failures = 0;
#define CHECK(c) do { if (!(c)) { std::printf("FAIL line %d: %s\n", __LINE__, #c); failures++; } } while (0)

int main()
{
    using namespace eui;
    // the values as the known folder API returns them: no trailing backslash
    const std::map<std::wstring, std::wstring> folders = {
        {L"ProgramFilesFolder", L"C:\\Program Files (x86)"}, {L"ProgramFiles64Folder", L"C:\\Program Files"},
        {L"ProgramFiles6432Folder", L"C:\\Program Files"}, {L"CommonFilesFolder", L"C:\\Program Files (x86)\\Common Files"},
        {L"CommonFiles64Folder", L"C:\\Program Files\\Common Files"}, {L"LocalAppDataFolder", L"C:\\Users\\u\\AppData\\Local"},
        {L"AppDataFolder", L"C:\\Users\\u\\AppData\\Roaming"}, {L"CommonAppDataFolder", L"C:\\ProgramData"},
        {L"PersonalFolder", L"C:\\Users\\u\\Documents"}, {L"DesktopFolder", L"C:\\Users\\u\\Desktop"}, {L"WindowsVolume", L"C:"},
    };
    const FolderLookup lookup = [&](const std::wstring& name, std::wstring& value)
    {
        const auto it = folders.find(name);
        if (it == folders.end())
        {
            return false;
        }

        value = it->second;
        return true;
    };

    // with and without the backslash after the bracket: the same path
    CHECK(ExpandFolderTemplate(L"[ProgramFiles64Folder]Contoso\\3-Axis Mill Controller\\", lookup) == L"C:\\Program Files\\Contoso\\3-Axis Mill Controller\\");
    CHECK(ExpandFolderTemplate(L"[ProgramFiles64Folder]\\Contoso\\3-Axis Mill Controller\\", lookup) == L"C:\\Program Files\\Contoso\\3-Axis Mill Controller\\");
    CHECK(ExpandFolderTemplate(L"[ProgramFilesFolder]App", lookup) == L"C:\\Program Files (x86)\\App");
    // every standard folder resolves
    for (const auto& folder : folders)
    {
        const std::wstring result = ExpandFolderTemplate(L"[" + folder.first + L"]X\\", lookup);
        CHECK(result.find(L'[') == std::wstring::npos);
        CHECK(result.size() > 3 && result[1] == L':' && result[2] == L'\\');
        CHECK(result.compare(result.size() - 3, 3, L"\\X\\") == 0 || result == L"C:\\X\\");
    }
    // a value that already ends with a backslash (a session property) gets no second one
    CHECK(ExpandFolderTemplate(L"[X]Y", [](const std::wstring&, std::wstring& v) { v = L"D:\\Apps\\"; return true; }) == L"D:\\Apps\\Y");
    // an unknown reference, text without brackets and a network path stay as written
    CHECK(ExpandFolderTemplate(L"[Nope]Y", lookup) == L"[Nope]Y");
    CHECK(ExpandFolderTemplate(L"C:\\Plain\\Path\\", lookup) == L"C:\\Plain\\Path\\");
    CHECK(ExpandFolderTemplate(L"\\\\server\\share\\x", lookup) == L"\\\\server\\share\\x");
    CHECK(ExpandFolderTemplate(L"[Bad Name]x", lookup) == L"[Bad Name]x");
    CHECK(ExpandFolderTemplate(L"[unclosed", lookup) == L"[unclosed");

    std::printf(failures == 0 ? "OK\n" : "%d failure(s)\n", failures);
    return failures == 0 ? 0 : 1;
}
