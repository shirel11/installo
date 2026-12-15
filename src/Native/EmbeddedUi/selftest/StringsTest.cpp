// Build and run (from src\Native\EmbeddedUi, in a VS developer prompt):
//   cl /nologo /EHsc /std:c++17 /W4 /WX /I. selftest\StringsTest.cpp Strings.cpp user32.lib && StringsTest.exe
// Tests the strings resource: language data (_Rtl, _Base), overrides of built-in text and of the page messages, and the choice of a language.
#include "Common.h"

#include <cstdio>

static int failures = 0;

static void Check(bool ok, const char* what)
{
    if (!ok)
    {
        std::printf("FAIL %s\n", what);
        failures++;
    }
}

int main()
{
    using namespace eui;
    Check(std::wstring(Tr(Str::Next)) == L"&Next", "built in English");
    Check(PageTextOverride(0) == nullptr, "no page override before loading");
    Check(!OverrideMeta().hasRtl && !OverrideMeta().hasBase, "no language data before loading");

    LoadOverrides(std::string("# comment\n_Culture=ar\n_Lcid=1025\n_Rtl=1\n_Base=en\nNext=\xD8\xA7\xD9\x84\xD8\xAA\xD8\xA7\xD9\x84\xD9\x8A\nWelcomeText=Line1\\nLine2 %PRODUCT%\nPage.Required=\xD9\x85\xD8\xB7\xD9\x84\xD9\x88\xD8\xA8\nPage.FeatureSpace=Free: %1\nBack\n"));
    Check(OverrideMeta().hasRtl && OverrideMeta().rtl, "rtl from data");
    Check(OverrideMeta().hasBase && !OverrideMeta().baseHebrew, "base is English");
    Check(std::wstring(Tr(Str::Next)) == L"\x0627\x0644\x062A\x0627\x0644\x064A", "Next overridden");
    Check(std::wstring(Tr(Str::WelcomeText)) == L"Line1\nLine2 %PRODUCT%", "newline escape");
    Check(std::wstring(Tr(Str::Back)) == L"&Back", "a key the resource lacks falls back to English");
    Check(PageTextOverride(0) != nullptr && std::wstring(PageTextOverride(0)) == L"\x0645\x0637\x0644\x0648\x0628", "page text overridden");
    Check(PageTextOverride(28) != nullptr && std::wstring(PageTextOverride(28)) == L"Free: %1", "last page text overridden");
    Check(PageTextOverride(1) == nullptr, "other page text not overridden");

    LoadOverrides(std::string("Text.greeting=Hallo\\nWelt\nText.team.name=Team\n"));
    std::wstring text;
    Check(ProjectText(L"greeting", text) && text == L"Hallo\nWelt", "project text with newline escape");
    Check(ProjectText(L"team.name", text) && text == L"Team", "project text key with a dot");
    Check(!ProjectText(L"missing", text), "unknown project text");
    Check(std::wstring(Tr(Str::Next)) == L"\x0627\x0644\x062A\x0627\x0644\x064A", "project texts do not touch built in strings");

    const std::string list = "en\nde\nhe\npt-BR\n";
    Check(ChooseCulture(list, L"de") == L"de", "INSTALLO_LANG wins");
    Check(ChooseCulture(list, L"pt-PT") == L"pt-BR", "INSTALLO_LANG by language");
    Check(!ChooseCulture(list, L"").empty(), "a language is always chosen");
    Check(ChooseCulture("", L"de").empty(), "empty list");
    Check(ParseAccent(L"#0067C0") == 0x0067C0, "accent parsed");
    Check(ParseAccent(L"#ffaa00") == 0xFFAA00, "accent lower case");
    Check(ParseAccent(L"") == -1 && ParseAccent(L"0067C0") == -1 && ParseAccent(L"#0067C") == -1 && ParseAccent(L"#00G7C0") == -1, "bad accent ignored");
    std::printf(failures == 0 ? "Strings: all passed\n" : "Strings: %d failed\n", failures);
    return failures == 0 ? 0 : 1;
}
