// Installo Embedded UI: picks one of the languages of a package for the user's Windows display languages.
// Header only and free of Windows calls so that it can be tested on its own (selftest\LanguageMatchTest.cpp).
#pragma once

#include <cwctype>
#include <string>
#include <vector>

namespace eui
{

inline std::wstring LangLower(std::wstring s)
{
    for (auto& c : s)
    {
        c = static_cast<wchar_t>(towlower(c));
    }

    return s;
}

inline std::wstring LangNeutral(const std::wstring& tag)
{
    const size_t dash = tag.find_first_of(L"-_");
    return LangLower(dash == std::wstring::npos ? tag : tag.substr(0, dash));
}

// zh has two written forms that cannot stand in for each other: Traditional (zh-TW, zh-HK, zh-MO, zh-Hant...) and Simplified.
inline bool LangIsTraditional(const std::wstring& tag)
{
    const std::wstring t = LangLower(tag);
    return t.find(L"hant") != std::wstring::npos || t.size() >= 2 && (t.compare(t.size() - 2, 2, L"tw") == 0 || t.compare(t.size() - 2, 2, L"hk") == 0 || t.compare(t.size() - 2, 2, L"mo") == 0);
}

inline bool LangSameLanguage(const std::wstring& a, const std::wstring& b)
{
    if (LangNeutral(a) != LangNeutral(b))
    {
        return false;
    }

    return LangNeutral(a) != L"zh" || LangIsTraditional(a) == LangIsTraditional(b);
}

/// Returns the entry of `available` that fits the first of the `preferred` languages that has a match: an equal tag (case does
/// not matter) first, then a tag with the same language (de-AT fits de, pt-PT fits pt-BR). Empty when nothing fits.
inline std::wstring MatchLanguage(const std::vector<std::wstring>& preferred, const std::vector<std::wstring>& available)
{
    for (const auto& p : preferred)
    {
        for (const auto& a : available)
        {
            if (LangLower(p) == LangLower(a))
            {
                return a;
            }
        }

        for (const auto& a : available)
        {
            if (LangSameLanguage(p, a))
            {
                return a;
            }
        }
    }

    return L"";
}

} // namespace eui
