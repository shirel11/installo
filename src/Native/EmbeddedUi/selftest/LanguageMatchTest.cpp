// Build and run:
//   cl /nologo /EHsc /std:c++17 /W4 /WX /I.. selftest\LanguageMatchTest.cpp && LanguageMatchTest.exe
#include "LanguageMatch.h"

#include <cstdio>

static int failures = 0;

static void Check(const wchar_t* name, const std::wstring& got, const std::wstring& want)
{
    if (got != want)
    {
        std::wprintf(L"FAIL %ls: got '%ls', want '%ls'\n", name, got.c_str(), want.c_str());
        failures++;
    }
}

int main()
{
    using V = std::vector<std::wstring>;
    const V avail = {L"en", L"de", L"he", L"pt-BR", L"zh-CN", L"ar"};
    Check(L"exact", eui::MatchLanguage({L"de"}, avail), L"de");
    Check(L"case", eui::MatchLanguage({L"PT-br"}, avail), L"pt-BR");
    Check(L"region falls back to language", eui::MatchLanguage({L"de-AT"}, avail), L"de");
    Check(L"pt-PT fits pt-BR", eui::MatchLanguage({L"pt-PT"}, avail), L"pt-BR");
    Check(L"first preferred with a match wins", eui::MatchLanguage({L"fr-FR", L"he-IL", L"en-US"}, avail), L"he");
    Check(L"no match", eui::MatchLanguage({L"fr-FR", L"ja-JP"}, avail), L"");
    Check(L"zh-Hans", eui::MatchLanguage({L"zh-Hans-CN"}, avail), L"zh-CN");
    Check(L"zh-TW is not simplified", eui::MatchLanguage({L"zh-TW"}, avail), L"");
    Check(L"zh-Hant is not simplified", eui::MatchLanguage({L"zh-Hant-HK", L"en-US"}, avail), L"en");
    Check(L"empty", eui::MatchLanguage({}, avail), L"");
    std::wprintf(failures == 0 ? L"LanguageMatch: all passed\n" : L"LanguageMatch: %d failed\n", failures);
    return failures == 0 ? 0 : 1;
}
