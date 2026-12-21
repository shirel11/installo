// Installo Embedded UI: turns a folder template such as "[ProgramFiles64Folder]Acme\Agent\" into a full path.
// Pure text code (no Windows calls), so the selftest can run it; the callers supply the lookup.
#pragma once

#include <functional>
#include <string>

namespace eui
{

/// Looks up the value of a [NAME] reference; false when the name is not known.
using FolderLookup = std::function<bool(const std::wstring& name, std::wstring& value)>;

/// Replaces every [NAME] that the lookup knows with its value and returns the result. A value is a folder, so it ends with one backslash
/// ("C:\Program Files\"); doubled backslashes that come from "[Folder]\Name" are collapsed (a leading "\\" of a network path stays). A
/// reference the lookup does not know stays as written. Text without a bracket is returned unchanged.
inline std::wstring ExpandFolderTemplate(const std::wstring& text, const FolderLookup& lookup)
{
    if (text.find(L'[') == std::wstring::npos)
    {
        return text;
    }

    std::wstring out;
    for (size_t i = 0; i < text.size(); i++)
    {
        if (text[i] == L'[')
        {
            const size_t close = text.find(L']', i + 1);
            if (close != std::wstring::npos && close > i + 1)
            {
                const std::wstring name = text.substr(i + 1, close - i - 1);
                std::wstring value;
                const bool plain = name.find_first_not_of(L"ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_.") == std::wstring::npos;
                if (plain && lookup && lookup(name, value))
                {
                    if (!value.empty() && value.back() != L'\\' && value.back() != L'/')
                    {
                        value.push_back(L'\\');
                    }

                    out += value;
                    i = close;
                    continue;
                }
            }
        }

        out.push_back(text[i]);
    }

    std::wstring collapsed;
    for (size_t i = 0; i < out.size(); i++)
    {
        if (out[i] == L'\\' && i >= 2 && !collapsed.empty() && collapsed.back() == L'\\')
        {
            continue;
        }

        collapsed.push_back(out[i]);
    }

    return collapsed;
}

} // namespace eui
