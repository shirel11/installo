// Installo Embedded UI: custom wizard pages. pages.json reader, condition evaluator, validators. See PagesModel.h.
#include "PagesModel.h"

#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>

#include <algorithm>
#include <cmath>
#include <cstdio>
#include <cwchar>
#include <cwctype>
#include <regex>

namespace eui
{
namespace pages
{
namespace
{

// ---------------------------------------------------------------- JSON

struct Json
{
    enum Kind { Null, Bool, Num, Str, Arr, Obj };
    Kind kind = Null;
    bool b = false;
    double n = 0.0;
    std::wstring s;
    std::vector<Json> items;           // Arr
    std::vector<std::wstring> keys;    // Obj (parallel to items)

    const Json* Get(const wchar_t* key) const
    {
        for (size_t i = 0; i < keys.size(); i++)
        {
            if (keys[i] == key)
            {
                return &items[i];
            }
        }

        return nullptr;
    }
};

class JsonReader
{
public:
    explicit JsonReader(const std::wstring& text) : t_(text) {}

    bool Parse(Json& out)
    {
        Skip();
        if (!Value(out, 0))
        {
            return false;
        }

        Skip();
        return pos_ == t_.size();
    }

private:
    bool Value(Json& out, int depth)
    {
        if (depth > 24 || pos_ >= t_.size())
        {
            return false;
        }

        const wchar_t c = t_[pos_];
        if (c == L'{')
        {
            return Object(out, depth);
        }

        if (c == L'[')
        {
            return Array(out, depth);
        }

        if (c == L'"')
        {
            out.kind = Json::Str;
            return String(out.s);
        }

        if (Literal(L"true"))
        {
            out.kind = Json::Bool;
            out.b = true;
            return true;
        }

        if (Literal(L"false"))
        {
            out.kind = Json::Bool;
            out.b = false;
            return true;
        }

        if (Literal(L"null"))
        {
            out.kind = Json::Null;
            return true;
        }

        return Number(out);
    }

    bool Literal(const wchar_t* word)
    {
        const size_t len = wcslen(word);
        if (t_.compare(pos_, len, word) == 0)
        {
            pos_ += len;
            return true;
        }

        return false;
    }

    bool Number(Json& out)
    {
        const size_t start = pos_;
        if (pos_ < t_.size() && (t_[pos_] == L'-' || t_[pos_] == L'+'))
        {
            pos_++;
        }

        while (pos_ < t_.size() && (iswdigit(t_[pos_]) || t_[pos_] == L'.' || t_[pos_] == L'e' || t_[pos_] == L'E' || t_[pos_] == L'-' || t_[pos_] == L'+'))
        {
            pos_++;
        }

        if (pos_ == start)
        {
            return false;
        }

        out.kind = Json::Num;
        out.n = wcstod(t_.substr(start, pos_ - start).c_str(), nullptr);
        return true;
    }

    static int Hex(wchar_t c)
    {
        if (c >= L'0' && c <= L'9') return c - L'0';
        if (c >= L'a' && c <= L'f') return c - L'a' + 10;
        if (c >= L'A' && c <= L'F') return c - L'A' + 10;
        return -1;
    }

    bool String(std::wstring& out)
    {
        pos_++; // opening quote
        out.clear();
        while (pos_ < t_.size())
        {
            const wchar_t c = t_[pos_++];
            if (c == L'"')
            {
                return true;
            }

            if (c != L'\\')
            {
                out.push_back(c);
                continue;
            }

            if (pos_ >= t_.size())
            {
                return false;
            }

            const wchar_t e = t_[pos_++];
            switch (e)
            {
            case L'"': out.push_back(L'"'); break;
            case L'\\': out.push_back(L'\\'); break;
            case L'/': out.push_back(L'/'); break;
            case L'b': out.push_back(L'\b'); break;
            case L'f': out.push_back(L'\f'); break;
            case L'n': out.push_back(L'\n'); break;
            case L'r': out.push_back(L'\r'); break;
            case L't': out.push_back(L'\t'); break;
            case L'u':
            {
                if (pos_ + 4 > t_.size())
                {
                    return false;
                }

                int code = 0;
                for (int i = 0; i < 4; i++)
                {
                    const int h = Hex(t_[pos_ + static_cast<size_t>(i)]);
                    if (h < 0)
                    {
                        return false;
                    }

                    code = code * 16 + h;
                }

                pos_ += 4;
                if (code >= 0xD800 && code <= 0xDBFF)
                {
                    // a high surrogate must be followed by an escaped low surrogate (DC00 to DFFF)
                    if (pos_ + 6 > t_.size() || t_[pos_] != L'\\' || t_[pos_ + 1] != L'u')
                    {
                        return false;
                    }

                    int low = 0;
                    for (int i = 0; i < 4; i++)
                    {
                        const int h = Hex(t_[pos_ + 2 + static_cast<size_t>(i)]);
                        if (h < 0)
                        {
                            return false;
                        }

                        low = low * 16 + h;
                    }

                    if (low < 0xDC00 || low > 0xDFFF)
                    {
                        return false;
                    }

                    pos_ += 6;
                    out.push_back(static_cast<wchar_t>(code));
                    out.push_back(static_cast<wchar_t>(low));
                    break;
                }

                if (code >= 0xDC00 && code <= 0xDFFF)
                {
                    return false; // a low surrogate without its high half
                }

                out.push_back(static_cast<wchar_t>(code));
                break;
            }
            default:
                return false;
            }
        }

        return false;
    }

    bool Array(Json& out, int depth)
    {
        out.kind = Json::Arr;
        pos_++;
        Skip();
        if (pos_ < t_.size() && t_[pos_] == L']')
        {
            pos_++;
            return true;
        }

        while (true)
        {
            Json item;
            Skip();
            if (!Value(item, depth + 1))
            {
                return false;
            }

            out.items.push_back(std::move(item));
            Skip();
            if (pos_ >= t_.size())
            {
                return false;
            }

            if (t_[pos_] == L',')
            {
                pos_++;
                continue;
            }

            if (t_[pos_] == L']')
            {
                pos_++;
                return true;
            }

            return false;
        }
    }

    bool Object(Json& out, int depth)
    {
        out.kind = Json::Obj;
        pos_++;
        Skip();
        if (pos_ < t_.size() && t_[pos_] == L'}')
        {
            pos_++;
            return true;
        }

        while (true)
        {
            Skip();
            if (pos_ >= t_.size() || t_[pos_] != L'"')
            {
                return false;
            }

            std::wstring key;
            if (!String(key))
            {
                return false;
            }

            Skip();
            if (pos_ >= t_.size() || t_[pos_] != L':')
            {
                return false;
            }

            pos_++;
            Skip();
            Json value;
            if (!Value(value, depth + 1))
            {
                return false;
            }

            out.keys.push_back(std::move(key));
            out.items.push_back(std::move(value));
            Skip();
            if (pos_ >= t_.size())
            {
                return false;
            }

            if (t_[pos_] == L',')
            {
                pos_++;
                continue;
            }

            if (t_[pos_] == L'}')
            {
                pos_++;
                return true;
            }

            return false;
        }
    }

    void Skip()
    {
        while (pos_ < t_.size() && (t_[pos_] == L' ' || t_[pos_] == L'\t' || t_[pos_] == L'\r' || t_[pos_] == L'\n'))
        {
            pos_++;
        }
    }

    const std::wstring& t_;
    size_t pos_ = 0;
};

std::wstring StrOf(const Json& obj, const wchar_t* key)
{
    const Json* v = obj.Get(key);
    return v && v->kind == Json::Str ? v->s : std::wstring();
}

bool BoolOf(const Json& obj, const wchar_t* key)
{
    const Json* v = obj.Get(key);
    return v && v->kind == Json::Bool && v->b;
}

bool TypeFromName(const std::wstring& name, FieldType& type)
{
    static const struct { const wchar_t* name; FieldType type; } kTypes[] = {
        {L"text", FieldType::Text}, {L"password", FieldType::Password}, {L"number", FieldType::Number}, {L"port", FieldType::Port},
        {L"path", FieldType::Path}, {L"choice", FieldType::Choice}, {L"checkbox", FieldType::Checkbox}, {L"url", FieldType::Url},
        {L"email", FieldType::Email}, {L"multiline", FieldType::Multiline},
    };

    for (const auto& t : kTypes)
    {
        if (name == t.name)
        {
            type = t.type;
            return true;
        }
    }

    return false;
}

// A text value written into JSON string: quotes, backslashes and control characters escaped.
std::wstring JsonEscape(const std::wstring& value)
{
    std::wstring out;
    for (const wchar_t c : value)
    {
        switch (c)
        {
        case L'"': out += L"\\\""; break;
        case L'\\': out += L"\\\\"; break;
        case L'\n': out += L"\\n"; break;
        case L'\r': break;
        case L'\t': out += L"\\t"; break;
        default:
            if (c < 0x20)
            {
                wchar_t code[8];
                swprintf(code, 8, L"\\u%04x", static_cast<unsigned>(c));
                out += code;
            }
            else
            {
                out += c;
            }
        }
    }

    return out;
}

// Replaces every ${text:key} in the JSON text by the escaped text of the key (the key name when it is unknown).
std::wstring ExpandTextReferences(const std::wstring& json, TextLookup lookup)
{
    static const std::wstring kOpen = L"${text:";
    std::wstring out;
    size_t pos = 0;
    for (size_t at = json.find(kOpen); at != std::wstring::npos; at = json.find(kOpen, pos))
    {
        const size_t end = json.find(L'}', at + kOpen.size());
        if (end == std::wstring::npos)
        {
            break;
        }

        out.append(json, pos, at - pos);
        std::wstring key = json.substr(at + kOpen.size(), end - at - kOpen.size());
        while (!key.empty() && key.front() == L' ') key.erase(key.begin());
        while (!key.empty() && key.back() == L' ') key.pop_back();
        std::wstring value;
        out += lookup(key, value) ? JsonEscape(value) : JsonEscape(key);
        pos = end + 1;
    }

    out.append(json, pos, std::wstring::npos);
    return out;
}

std::wstring ToWide(const std::string& utf8)
{
    size_t start = 0;
    if (utf8.size() >= 3 && static_cast<unsigned char>(utf8[0]) == 0xEF && static_cast<unsigned char>(utf8[1]) == 0xBB && static_cast<unsigned char>(utf8[2]) == 0xBF)
    {
        start = 3;
    }

    const int n = MultiByteToWideChar(CP_UTF8, 0, utf8.data() + start, static_cast<int>(utf8.size() - start), nullptr, 0);
    if (n <= 0)
    {
        return L"";
    }

    std::wstring w(static_cast<size_t>(n), L'\0');
    MultiByteToWideChar(CP_UTF8, 0, utf8.data() + start, static_cast<int>(utf8.size() - start), w.data(), n);
    return w;
}

} // namespace

namespace
{

bool ParseChecks(const Json& list, std::vector<CheckDef>& out, bool topLevel)
{
    if (list.kind != Json::Arr || list.items.size() > 200)
    {
        return false;
    }

    for (const Json& j : list.items)
    {
        if (j.kind != Json::Obj)
        {
            return false;
        }

        CheckDef c;
        if (!installo_checks::KindFromName(StrOf(j, L"kind"), c.kind))
        {
            return false;
        }

        c.id = StrOf(j, L"id");
        c.message = StrOf(j, L"message");
        c.when = StrOf(j, L"when");
        c.warning = StrOf(j, L"severity") == L"warning";
        if (topLevel)
        {
            c.value = StrOf(j, L"value");
            c.on = StrOf(j, L"on");
        }

        if (const Json* v = j.Get(L"expect"); v && v->kind == Json::Bool)
        {
            c.expect = v->b;
        }

        if (const Json* v = j.Get(L"paths"); v && v->kind == Json::Arr)
        {
            for (const Json& p : v->items)
            {
                if (p.kind == Json::Str && !p.s.empty())
                {
                    c.paths.push_back(p.s);
                }
            }
        }

        if (const Json* v = j.Get(L"number"); v && v->kind == Json::Num)
        {
            c.number = static_cast<long long>(v->n);
        }

        c.text = StrOf(j, L"text");
        c.script = StrOf(j, L"script");
        c.arguments = StrOf(j, L"arguments");
        out.push_back(std::move(c));
    }

    return true;
}

bool ParseField(const Json& f, Field& field)
{
    if (f.kind != Json::Obj)
    {
        return false;
    }

    field.id = StrOf(f, L"id");
    field.label = StrOf(f, L"label");
    if (field.id.empty() || !TypeFromName(StrOf(f, L"type"), field.type))
    {
        return false;
    }

    if (field.label.empty())
    {
        field.label = field.id;
    }

    field.def = StrOf(f, L"default");
    field.required = BoolOf(f, L"required");
    field.when = StrOf(f, L"when");
    field.pattern = StrOf(f, L"pattern");
    field.hint = StrOf(f, L"hint");
    if (const Json* checks = f.Get(L"checks"); checks && !ParseChecks(*checks, field.checks, false))
    {
        return false;
    }

    if (const Json* options = f.Get(L"options"); options && options->kind == Json::Arr)
    {
        for (const Json& o : options->items)
        {
            if (o.kind == Json::Str)
            {
                field.options.push_back(o.s);
            }
        }
    }

    if (const Json* v = f.Get(L"min"); v && v->kind == Json::Num)
    {
        field.hasMin = true;
        field.min = static_cast<long long>(v->n);
    }

    if (const Json* v = f.Get(L"max"); v && v->kind == Json::Num)
    {
        field.hasMax = true;
        field.max = static_cast<long long>(v->n);
    }

    if (const Json* v = f.Get(L"rows"); v)
    {
        if (v->kind != Json::Num || v->n < kMinRows || v->n > kMaxRows)
        {
            return false;
        }

        field.rows = static_cast<int>(v->n);
    }

    return true;
}

// ---- appearance (version 4) ----

bool ParseColorSpec(const Json& j, const wchar_t* key, ColorSpec& out)
{
    const Json* v = j.Get(key);
    if (!v)
    {
        return true;
    }

    if (v->kind != Json::Str)
    {
        return false;
    }

    static const struct { const wchar_t* name; ThemeColor color; } kThemes[] = {
        {L"accent", ThemeColor::Accent}, {L"text", ThemeColor::Text}, {L"dim", ThemeColor::Dim},
        {L"success", ThemeColor::Success}, {L"warning", ThemeColor::Warning}, {L"danger", ThemeColor::Danger},
    };
    for (const auto& t : kThemes)
    {
        if (v->s == t.name)
        {
            out.kind = ColorSpec::Kind::Theme;
            out.theme = t.color;
            return true;
        }
    }

    if (v->s.size() != 7 || v->s[0] != L'#')
    {
        return false;
    }

    unsigned rgb = 0;
    for (size_t i = 1; i < 7; i++)
    {
        const wchar_t c = v->s[i];
        const int digit = c >= L'0' && c <= L'9' ? c - L'0' : c >= L'a' && c <= L'f' ? c - L'a' + 10 : c >= L'A' && c <= L'F' ? c - L'A' + 10 : -1;
        if (digit < 0)
        {
            return false;
        }

        rgb = rgb * 16 + static_cast<unsigned>(digit);
    }

    out.kind = ColorSpec::Kind::Rgb;
    out.rgb = rgb;
    return true;
}

// A whole number key of the appearance map: absent leaves the value, anything else outside lo..hi makes the file unusable.
bool ParseAppearanceInt(const Json& m, const wchar_t* key, int lo, int hi, int& out)
{
    const Json* v = m.Get(key);
    if (!v)
    {
        return true;
    }

    if (v->kind != Json::Num || v->n < lo || v->n > hi || v->n != std::floor(v->n))
    {
        return false;
    }

    out = static_cast<int>(v->n);
    return true;
}

bool ParseAppearance(const Json& block, Appearance& a)
{
    const Json* m = block.Get(L"appearance");
    if (!m)
    {
        return true;
    }

    if (m->kind != Json::Obj)
    {
        return false;
    }

    a.present = true;
    if (const Json* v = m->Get(L"size"))
    {
        if (v->kind != Json::Num || v->n < kMinSizePt || v->n > kMaxSizePt)
        {
            return false;
        }

        a.size = static_cast<float>(v->n);
    }

    if (const Json* v = m->Get(L"weight"))
    {
        if (v->kind != Json::Str || (v->s != L"normal" && v->s != L"semibold" && v->s != L"bold"))
        {
            return false;
        }

        a.weight = v->s == L"normal" ? 0 : v->s == L"semibold" ? 1 : 2;
    }

    if (const Json* v = m->Get(L"align"))
    {
        if (v->kind != Json::Str || (v->s != L"start" && v->s != L"center" && v->s != L"end"))
        {
            return false;
        }

        a.align = v->s == L"start" ? 0 : v->s == L"center" ? 1 : 2;
    }

    for (const auto& flag : {std::make_pair(L"italic", &a.italic), std::make_pair(L"underline", &a.underline)})
    {
        if (const Json* v = m->Get(flag.first))
        {
            if (v->kind != Json::Bool)
            {
                return false;
            }

            *flag.second = v->b ? 1 : 0;
        }
    }

    return ParseColorSpec(*m, L"color", a.color) && ParseColorSpec(*m, L"background", a.background) && ParseColorSpec(*m, L"border", a.border)
        && ParseAppearanceInt(*m, L"borderWidth", 0, 4, a.borderWidth) && ParseAppearanceInt(*m, L"radius", 0, 24, a.radius)
        && ParseAppearanceInt(*m, L"padding", 0, 32, a.padding) && ParseAppearanceInt(*m, L"width", 10, 100, a.width)
        && ParseAppearanceInt(*m, L"spaceBefore", 0, 64, a.spaceBefore) && ParseAppearanceInt(*m, L"spaceAfter", 0, 64, a.spaceAfter);
}

bool ParseAction(const Json& a, Action& action)
{
    if (a.kind != Json::Obj)
    {
        return false;
    }

    action.label = StrOf(a, L"label");
    action.run = StrOf(a, L"run");
    action.arguments = StrOf(a, L"arguments");
    if (const Json* trust = a.Get(L"trustServerCertificate"); trust && trust->kind == Json::Bool)
    {
        action.trustServerCertificate = trust->b; // explicit opt in of the page author, never taken from a field
    }

    return !action.run.empty();
}

struct NamedPart
{
    const wchar_t* name;
    PartKind part;
    ScreenId screen;
};

const NamedPart kParts[] = {
    {L"upgradeNotice", PartKind::UpgradeNotice, ScreenId::Welcome},
    {L"licenseText", PartKind::LicenseText, ScreenId::License},
    {L"licenseAccept", PartKind::LicenseAccept, ScreenId::License},
    {L"folderPicker", PartKind::FolderPicker, ScreenId::Folder},
    {L"diskSpace", PartKind::DiskSpace, ScreenId::Folder},
    {L"featureList", PartKind::FeatureList, ScreenId::Features},
    {L"summary", PartKind::Summary, ScreenId::Ready},
    {L"progressBar", PartKind::ProgressBar, ScreenId::Progress},
    {L"progressStatus", PartKind::ProgressStatus, ScreenId::Progress},
    {L"resultMessage", PartKind::ResultMessage, ScreenId::Finish},
    {L"launchApp", PartKind::LaunchApp, ScreenId::Finish},
    {L"maintenanceOptions", PartKind::MaintenanceOptions, ScreenId::Maint},
    {L"errorDetails", PartKind::ErrorDetails, ScreenId::Fail},
    {L"logLink", PartKind::LogLink, ScreenId::Fail},
    {L"logo", PartKind::Logo, ScreenId::Welcome},
    {L"title", PartKind::Title, ScreenId::Welcome},
    {L"subtitle", PartKind::Subtitle, ScreenId::Welcome},
    {L"hint", PartKind::Hint, ScreenId::Welcome},
};

const wchar_t* const kScreenNames[kScreenCount] = {L"welcome", L"license", L"folder", L"ready", L"progress", L"finish", L"maint", L"fail", L"cancel", L"features"};

bool ParseBlocks(const Json& list, std::vector<Block>& out, int depth, bool inColumns);

bool ParseBlock(const Json& j, Block& b, int depth, bool inColumns)
{
    if (j.kind != Json::Obj || depth > kMaxBlockDepth)
    {
        return false;
    }

    const std::wstring kind = StrOf(j, L"kind");
    b.when = StrOf(j, L"when");
    b.id = StrOf(j, L"id");
    if (!ParseAppearance(j, b.appearance))
    {
        return false;
    }

    if (kind == L"text")
    {
        b.kind = BlockKind::Text;
        b.text = StrOf(j, L"text");
        const std::wstring style = StrOf(j, L"style");
        if (style.empty() || style == L"body")
        {
            b.style = TextStyle::Body;
        }
        else if (style == L"heading")
        {
            b.style = TextStyle::Heading;
        }
        else if (style == L"note")
        {
            b.style = TextStyle::Note;
        }
        else
        {
            return false;
        }

        return true;
    }

    if (kind == L"button")
    {
        b.kind = BlockKind::Button;
        b.text = StrOf(j, L"text");
        const std::wstring style = StrOf(j, L"style");
        if (style.empty() || style == L"default")
        {
            b.buttonStyle = ButtonStyle::Default;
        }
        else if (style == L"primary")
        {
            b.buttonStyle = ButtonStyle::Primary;
        }
        else if (style == L"link")
        {
            b.buttonStyle = ButtonStyle::Link;
        }
        else
        {
            return false;
        }

        return !b.text.empty() && !b.id.empty(); // a button without an id could never be named by a click rule
    }

    if (kind == L"divider")
    {
        b.kind = BlockKind::Divider;
        return true;
    }

    if (kind == L"callout")
    {
        b.kind = BlockKind::Callout;
        b.text = StrOf(j, L"text");
        b.title = StrOf(j, L"title");
        const std::wstring tone = StrOf(j, L"tone");
        if (tone.empty() || tone == L"info")
        {
            b.tone = CalloutTone::Info;
        }
        else if (tone == L"success")
        {
            b.tone = CalloutTone::Success;
        }
        else if (tone == L"warning")
        {
            b.tone = CalloutTone::Warning;
        }
        else if (tone == L"error")
        {
            b.tone = CalloutTone::Error;
        }
        else
        {
            return false;
        }

        return !b.text.empty();
    }

    if (kind == L"list")
    {
        b.kind = BlockKind::List;
        const Json* items = j.Get(L"items");
        if (!items || items->kind != Json::Arr || items->items.empty() || items->items.size() > kMaxListItems)
        {
            return false;
        }

        for (const Json& item : items->items)
        {
            if (item.kind != Json::Str || item.s.empty())
            {
                return false;
            }

            b.items.push_back(item.s);
        }

        const std::wstring marker = StrOf(j, L"marker");
        if (marker.empty() || marker == L"bullet")
        {
            b.marker = ListMarker::Bullet;
        }
        else if (marker == L"number")
        {
            b.marker = ListMarker::Number;
        }
        else if (marker == L"check")
        {
            b.marker = ListMarker::Check;
        }
        else
        {
            return false;
        }

        return true;
    }

    if (kind == L"field")
    {
        const Json* f = j.Get(L"field");
        b.kind = BlockKind::Field;
        return f && ParseField(*f, b.field);
    }

    if (kind == L"action")
    {
        const Json* a = j.Get(L"action");
        b.kind = BlockKind::Action;
        return a && ParseAction(*a, b.action);
    }

    if (kind == L"image")
    {
        b.kind = BlockKind::Image;
        b.image = StrOf(j, L"image");
        if (b.image.empty())
        {
            return false;
        }

        if (const Json* h = j.Get(L"height"); h && h->kind == Json::Num)
        {
            if (h->n < 0.0 || h->n > 4000.0)
            {
                return false;
            }

            b.height = static_cast<int>(h->n);
        }

        const std::wstring align = StrOf(j, L"align");
        if (align.empty() || align == L"start")
        {
            b.align = Align::Start;
        }
        else if (align == L"center")
        {
            b.align = Align::Center;
        }
        else if (align == L"end")
        {
            b.align = Align::End;
        }
        else
        {
            return false;
        }

        return true;
    }

    if (kind == L"link")
    {
        b.kind = BlockKind::Link;
        b.text = StrOf(j, L"text");
        b.url = StrOf(j, L"url");
        return !b.text.empty() && b.url.rfind(L"https://", 0) == 0 && b.url.size() > 8; // only https addresses are ever opened
    }

    if (kind == L"spacer")
    {
        b.kind = BlockKind::Spacer;
        const std::wstring size = StrOf(j, L"size");
        if (size.empty() || size == L"small")
        {
            b.size = SpacerSize::Small;
        }
        else if (size == L"medium")
        {
            b.size = SpacerSize::Medium;
        }
        else if (size == L"large")
        {
            b.size = SpacerSize::Large;
        }
        else
        {
            return false;
        }

        return true;
    }

    if (kind == L"part")
    {
        b.kind = BlockKind::Part;
        const std::wstring name = StrOf(j, L"part");
        for (const NamedPart& p : kParts)
        {
            if (name == p.name)
            {
                b.part = p.part;
                return true;
            }
        }

        return false;
    }

    if (kind == L"group")
    {
        b.kind = BlockKind::Group;
        b.text = StrOf(j, L"text");
        const Json* inner = j.Get(L"blocks");
        return inner && inner->kind == Json::Arr && !inner->items.empty() && ParseBlocks(*inner, b.blocks, depth + 1, inColumns);
    }

    if (kind == L"columns")
    {
        b.kind = BlockKind::Columns;
        const Json* cols = j.Get(L"columns");
        if (inColumns || !cols || cols->kind != Json::Arr || cols->items.size() < 2 || cols->items.size() > 3)
        {
            return false; // columns inside columns are not allowed
        }

        for (const Json& c : cols->items)
        {
            std::vector<Block> column;
            if (c.kind != Json::Arr || !ParseBlocks(c, column, depth + 1, true))
            {
                return false;
            }

            b.columns.push_back(std::move(column));
        }

        return true;
    }

    return false; // unknown kind
}

bool ParseBlocks(const Json& list, std::vector<Block>& out, int depth, bool inColumns)
{
    if (list.kind != Json::Arr)
    {
        return false;
    }

    for (const Json& j : list.items)
    {
        Block b;
        if (!ParseBlock(j, b, depth, inColumns))
        {
            return false;
        }

        out.push_back(std::move(b));
    }

    return true;
}

bool ParseFeatures(const Json& list, std::vector<Feature>& out)
{
    if (list.kind != Json::Arr)
    {
        return false;
    }

    for (const Json& j : list.items)
    {
        if (j.kind != Json::Obj)
        {
            return false;
        }

        Feature f;
        f.id = StrOf(j, L"id");
        f.parent = StrOf(j, L"parent");
        f.title = StrOf(j, L"title");
        f.description = StrOf(j, L"description");
        if (f.id.empty())
        {
            return false;
        }

        if (f.title.empty())
        {
            f.title = f.id;
        }

        const Json* def = j.Get(L"default");
        f.isDefault = def && def->kind == Json::Bool ? def->b : true;
        f.required = BoolOf(j, L"required");
        f.hidden = BoolOf(j, L"hidden");
        if (const Json* size = j.Get(L"size"); size && size->kind == Json::Num && size->n > 0)
        {
            f.size = static_cast<long long>(size->n);
        }

        out.push_back(std::move(f));
    }

    return true;
}

// "buttons" of a page or a screen (version 3). Anything the reader cannot understand makes the whole file unusable, like blocks.
bool ParseButtons(const Json& list, std::vector<FooterButton>& out)
{
    if (list.kind != Json::Arr || list.items.size() > 3 + kMaxFooterButtons)
    {
        return false;
    }

    for (const Json& j : list.items)
    {
        if (j.kind != Json::Obj)
        {
            return false;
        }

        FooterButton b;
        b.text = StrOf(j, L"text");
        const std::wstring role = StrOf(j, L"button");
        if (!role.empty())
        {
            b.standard = true;
            if (role == L"back") b.role = ButtonRole::Back;
            else if (role == L"next") b.role = ButtonRole::Next;
            else if (role == L"cancel") b.role = ButtonRole::Cancel;
            else return false;
            b.hidden = BoolOf(j, L"hidden") && b.role != ButtonRole::Next; // next can never be hidden
            out.push_back(std::move(b));
            continue;
        }

        b.id = StrOf(j, L"id");
        const Json* action = j.Get(L"action");
        if (b.id.empty() || b.text.empty() || !action || action->kind != Json::Obj)
        {
            return false;
        }

        if (const std::wstring v = StrOf(*action, L"open"); !v.empty())
        {
            if (const std::wstring bundle = StrOf(*action, L"bundle"); !bundle.empty())
            {
                if (!IsBundleResourceName(bundle) || v.find_first_of(L"\\/:*?\"<>|") != std::wstring::npos)
                {
                    return false;
                }

                b.bundle = bundle;
            }
            else if (v.rfind(L"https://", 0) != 0 || v.size() <= 8)
            {
                return false; // only https addresses are ever opened
            }

            b.action = ButtonAction::Open;
            b.value = v;
        }
        else if (const std::wstring v2 = StrOf(*action, L"run"); !v2.empty())
        {
            b.action = ButtonAction::Run;
            b.value = v2;
            b.args = StrOf(*action, L"args");
            b.wait = BoolOf(*action, L"wait");
        }
        else if (const std::wstring v3 = StrOf(*action, L"goto"); !v3.empty())
        {
            b.action = ButtonAction::Goto;
            b.value = v3;
        }
        else if (const std::wstring v4 = StrOf(*action, L"copy"); !v4.empty())
        {
            b.action = ButtonAction::Copy;
            b.value = v4;
        }
        else
        {
            return false;
        }

        const std::wstring side = StrOf(j, L"side");
        if (!side.empty() && side != L"start" && side != L"end")
        {
            return false;
        }

        b.startSide = side == L"start";
        const std::wstring style = StrOf(j, L"style");
        if (style == L"primary") b.style = ButtonStyle::Primary;
        else if (style == L"link") b.style = ButtonStyle::Link;
        else if (!style.empty() && style != L"default") return false;
        b.when = StrOf(j, L"when");
        out.push_back(std::move(b));
    }

    return true;
}

// "rules" of a page or a screen (version 4): on, target, when and exactly one action. Anything unreadable makes the file unusable, like buttons.
bool ParseRules(const Json& list, std::vector<Rule>& out)
{
    if (list.kind != Json::Arr || list.items.size() > kMaxRules)
    {
        return false;
    }

    for (const Json& j : list.items)
    {
        if (j.kind != Json::Obj)
        {
            return false;
        }

        Rule r;
        const std::wstring on = StrOf(j, L"on");
        if (on == L"enter") r.on = Trigger::Enter;
        else if (on == L"next") r.on = Trigger::Next;
        else if (on == L"change") r.on = Trigger::Change;
        else if (on == L"click") r.on = Trigger::Click;
        else return false;
        r.target = StrOf(j, L"target");
        const bool needsTarget = r.on == Trigger::Change || r.on == Trigger::Click;
        if (needsTarget == r.target.empty())
        {
            return false; // change and click name a target; enter and next never do
        }

        r.when = StrOf(j, L"when");
        const wchar_t* const kinds[] = {L"open", L"run", L"goto", L"copy", L"set", L"message"};
        int found = 0;
        for (const wchar_t* key : kinds)
        {
            found += j.Get(key) != nullptr ? 1 : 0;
        }

        if (found != 1)
        {
            return false; // exactly one action per rule
        }

        ActionDef& a = r.action;
        if (const std::wstring v = StrOf(j, L"open"); !v.empty())
        {
            const bool https = v.rfind(L"https://", 0) == 0 && v.size() > 8 && v.find_first_of(L" \r\n\"") == std::wstring::npos;
            const std::wstring bundle = StrOf(j, L"bundle");
            if (!bundle.empty())
            {
                // a file carried in the installer: the resource must be a plain, openable document name; the value is only the name shown
                if (!IsBundleResourceName(bundle) || v.find_first_of(L"\\/:*?\"<>|") != std::wstring::npos)
                {
                    return false;
                }

                a.bundle = bundle;
            }
            else if (!https && !IsRelativeInstalledPath(v))
            {
                return false; // an https address or an installed file, nothing else is ever opened
            }

            a.kind = ActionKind::Open;
            a.value = v;
        }
        else if (const std::wstring v2 = StrOf(j, L"run"); !v2.empty())
        {
            a.kind = ActionKind::Run;
            a.value = v2;
            a.args = StrOf(j, L"args");
            a.wait = BoolOf(j, L"wait");
        }
        else if (const std::wstring v3 = StrOf(j, L"goto"); !v3.empty())
        {
            a.kind = ActionKind::Goto;
            a.value = v3;
        }
        else if (const std::wstring v4 = StrOf(j, L"copy"); !v4.empty())
        {
            a.kind = ActionKind::Copy;
            a.value = v4;
        }
        else if (const std::wstring v5 = StrOf(j, L"set"); !v5.empty())
        {
            a.kind = ActionKind::Set;
            a.value = v5;
            a.setValue = StrOf(j, L"value");
        }
        else if (const std::wstring v6 = StrOf(j, L"message"); !v6.empty())
        {
            a.kind = ActionKind::Message;
            a.value = v6;
            a.title = StrOf(j, L"title");
            const std::wstring kind = StrOf(j, L"kind");
            if (kind == L"warning") a.messageKind = MessageKind::Warning;
            else if (kind == L"error") a.messageKind = MessageKind::Error;
            else if (!kind.empty() && kind != L"info") return false;
        }
        else
        {
            return false;
        }

        out.push_back(std::move(r));
    }

    return true;
}

// "flow" of a page or a screen: install, upgrade or both (absent). Anything else makes the file unusable, like the other keys.
bool ParseFlow(const Json& obj, ScreenFlow& flow)
{
    const std::wstring text = StrOf(obj, L"flow");
    if (text.empty() || text == L"both") flow = ScreenFlow::Both;
    else if (text == L"install") flow = ScreenFlow::Install;
    else if (text == L"upgrade") flow = ScreenFlow::Upgrade;
    else return false;
    return true;
}

bool ParseScreens(const Json& screens, Model& model)
{
    if (screens.kind != Json::Obj)
    {
        return false;
    }

    for (size_t i = 0; i < screens.keys.size(); i++)
    {
        size_t index = kScreenCount;
        for (size_t k = 0; k < kScreenCount; k++)
        {
            if (screens.keys[i] == kScreenNames[k])
            {
                index = k;
            }
        }

        const Json& s = screens.items[i];
        if (index == kScreenCount || s.kind != Json::Obj)
        {
            return false; // unknown screen name
        }

        ScreenDef def;
        def.present = true;
        def.title = StrOf(s, L"title");
        def.description = StrOf(s, L"description");
        def.hasTitle = !def.title.empty();
        def.hasDescription = s.Get(L"description") != nullptr; // an empty description is explicit: it removes the subtitle
        def.hidden = BoolOf(s, L"hidden");
        if (!ParseFlow(s, def.flow))
        {
            return false;
        }

        if (const Json* card = s.Get(L"card"); card && card->kind == Json::Bool)
        {
            def.card = card->b ? 1 : 0;
        }

        if (const Json* buttons = s.Get(L"buttons"); buttons && !ParseButtons(*buttons, def.buttons))
        {
            return false;
        }

        if (const Json* rules = s.Get(L"rules"); rules && !ParseRules(*rules, def.rules))
        {
            return false;
        }

        if (const Json* blocks = s.Get(L"blocks"))
        {
            if (!ParseBlocks(*blocks, def.blocks, 1, false))
            {
                return false;
            }
        }

        model.screens[index] = std::move(def);
    }

    return true;
}

} // namespace

bool ParseModel(const std::string& utf8, Model& out, TextLookup lookup)
{
    out = Model{};
    const std::wstring text = lookup ? ExpandTextReferences(ToWide(utf8), lookup) : ToWide(utf8);
    Json root;
    if (text.empty() || !JsonReader(text).Parse(root) || root.kind != Json::Obj)
    {
        return false;
    }

    const Json* version = root.Get(L"version");
    if (!version || version->kind != Json::Num || (version->n != 1.0 && version->n != 2.0 && version->n != 3.0 && version->n != 4.0))
    {
        return false;
    }

    const bool v2 = version->n >= 2.0;
    const Json* pageList = root.Get(L"pages");
    if (!pageList || pageList->kind != Json::Arr)
    {
        return false;
    }

    Model model;
    for (const Json& p : pageList->items)
    {
        if (p.kind != Json::Obj)
        {
            return false;
        }

        PageDef page;
        page.id = StrOf(p, L"id");
        page.title = StrOf(p, L"title");
        page.description = StrOf(p, L"description");
        page.when = StrOf(p, L"when");
        if (page.id.empty() || !ParseFlow(p, page.flow))
        {
            return false;
        }

        if (const Json* card = p.Get(L"card"); card && card->kind == Json::Bool && version->n >= 3.0)
        {
            page.card = card->b ? 1 : 0;
        }

        if (const Json* buttons = p.Get(L"buttons"); buttons && version->n >= 3.0 && !ParseButtons(*buttons, page.buttons))
        {
            return false;
        }

        if (const Json* rules = p.Get(L"rules"); rules && version->n >= 4.0 && !ParseRules(*rules, page.rules))
        {
            return false;
        }

        const Json* blocks = v2 ? p.Get(L"blocks") : nullptr;
        if (blocks && (p.Get(L"fields") || p.Get(L"actions")))
        {
            return false; // a page has fields or blocks, not both
        }

        if (blocks)
        {
            if (!ParseBlocks(*blocks, page.blocks, 1, false) || page.blocks.empty())
            {
                return false;
            }
        }
        else
        {
            if (const Json* fields = p.Get(L"fields"); fields && fields->kind == Json::Arr)
            {
                for (const Json& f : fields->items)
                {
                    Field field;
                    if (!ParseField(f, field))
                    {
                        return false;
                    }

                    page.fields.push_back(std::move(field));
                }
            }

            if (const Json* actions = p.Get(L"actions"); actions && actions->kind == Json::Arr)
            {
                for (const Json& a : actions->items)
                {
                    Action action;
                    if (!ParseAction(a, action))
                    {
                        return false;
                    }

                    page.actions.push_back(std::move(action));
                }
            }

            if (page.fields.empty())
            {
                return false;
            }
        }

        model.pages.push_back(std::move(page));
    }

    if (v2)
    {
        if (const Json* screens = root.Get(L"screens"); screens && !ParseScreens(*screens, model))
        {
            return false;
        }

        if (const Json* features = root.Get(L"features"); features && !ParseFeatures(*features, model.features))
        {
            return false;
        }

        if (const Json* checks = root.Get(L"checks"); checks && version->n >= 4.0 && !ParseChecks(*checks, model.checks, true))
        {
            return false;
        }

        if (const Json* remember = root.Get(L"remember"); remember && remember->kind == Json::Obj && version->n >= 4.0)
        {
            model.remember.key = StrOf(*remember, L"key");
            if (const Json* fields = remember->Get(L"fields"); fields && fields->kind == Json::Arr)
            {
                for (const Json& f : fields->items)
                {
                    if (f.kind == Json::Str && !f.s.empty() && model.remember.fields.size() < 256)
                    {
                        model.remember.fields.push_back(f.s);
                    }
                }
            }
        }

        if (const Json* launch = root.Get(L"launch"); launch && launch->kind == Json::Obj)
        {
            model.launch.present = true;
            model.launch.text = StrOf(*launch, L"text");
            model.launch.when = StrOf(*launch, L"when");
            if (const Json* checked = launch->Get(L"checked"); checked && checked->kind == Json::Bool)
            {
                model.launch.checked = checked->b;
            }
        }
    }

    out = std::move(model);
    return true;
}

// ---------------------------------------------------------------- blocks

const wchar_t* ScreenName(ScreenId id)
{
    return kScreenNames[static_cast<size_t>(id)];
}

bool PartBelongsTo(PartKind part, ScreenId screen)
{
    if (part == PartKind::DiskSpace && screen == ScreenId::Features)
    {
        return true; // the disk space text is also on the features screen
    }

    for (const NamedPart& p : kParts)
    {
        if (p.part == part)
        {
            return p.screen == screen;
        }
    }

    return false;
}

namespace
{

void CollectParts(const std::vector<Block>& blocks, std::vector<const Block*>& parts)
{
    for (const Block& b : blocks)
    {
        if (b.kind == BlockKind::Part)
        {
            parts.push_back(&b);
        }

        CollectParts(b.blocks, parts);
        for (const auto& column : b.columns)
        {
            CollectParts(column, parts);
        }
    }
}

void CollectFieldsOf(const std::vector<Block>& blocks, std::vector<const Field*>& out)
{
    for (const Block& b : blocks)
    {
        if (b.kind == BlockKind::Field)
        {
            out.push_back(&b.field);
        }

        CollectFieldsOf(b.blocks, out);
        for (const auto& column : b.columns)
        {
            CollectFieldsOf(column, out);
        }
    }
}

void CollectBlockReferences(const std::vector<Block>& blocks, std::set<std::wstring>& identifiers, std::set<std::wstring>& atoms);

void CollectTextReferences(const std::wstring& text, std::set<std::wstring>& identifiers)
{
    ExpandReferences(text, [&](const std::wstring& name)
    {
        identifiers.insert(name);
        return std::wstring();
    });
}

void CollectBlockReferences(const std::vector<Block>& blocks, std::set<std::wstring>& identifiers, std::set<std::wstring>& atoms)
{
    for (const Block& b : blocks)
    {
        CollectCondition(b.when, identifiers, atoms);
        CollectTextReferences(b.title, identifiers);
        for (const std::wstring& item : b.items)
        {
            CollectTextReferences(item, identifiers);
        }

        CollectTextReferences(b.text, identifiers);
        if (b.kind == BlockKind::Field)
        {
            CollectCondition(b.field.when, identifiers, atoms);
        }
        else if (b.kind == BlockKind::Action)
        {
            CollectTextReferences(b.action.arguments, identifiers);
        }

        CollectBlockReferences(b.blocks, identifiers, atoms);
        for (const auto& column : b.columns)
        {
            CollectBlockReferences(column, identifiers, atoms);
        }
    }
}

} // namespace

bool HasHeroPart(const std::vector<Block>& blocks)
{
    std::vector<const Block*> parts;
    CollectParts(blocks, parts);
    for (const Block* p : parts)
    {
        if (p->part == PartKind::Logo || p->part == PartKind::Title || p->part == PartKind::Subtitle || p->part == PartKind::Hint)
        {
            return true;
        }
    }

    return false;
}

bool ScreenLayoutUsable(ScreenId id, const ScreenDef& screen)
{
    if (screen.blocks.empty())
    {
        return false;
    }

    std::vector<const Block*> parts;
    CollectParts(screen.blocks, parts);
    for (const Block* p : parts)
    {
        if (!PartBelongsTo(p->part, id))
        {
            return false;
        }
    }

    const auto has = [&](PartKind kind)
    {
        for (const Block* p : parts)
        {
            if (p->part == kind)
            {
                return p->when.empty();
            }
        }

        return false;
    };

    switch (id)
    {
    case ScreenId::License:
        return has(PartKind::LicenseText) && has(PartKind::LicenseAccept);
    case ScreenId::Folder:
        return has(PartKind::FolderPicker);
    case ScreenId::Features:
        return has(PartKind::FeatureList);
    case ScreenId::Progress:
        return has(PartKind::ProgressBar);
    case ScreenId::Maint:
        return has(PartKind::MaintenanceOptions);
    default:
        return true;
    }
}

std::vector<const Field*> AllFields(const Model& model)
{
    std::vector<const Field*> out;
    for (const PageDef& page : model.pages)
    {
        for (const Field& f : page.fields)
        {
            out.push_back(&f);
        }

        CollectFieldsOf(page.blocks, out);
    }

    for (const ScreenDef& screen : model.screens)
    {
        CollectFieldsOf(screen.blocks, out);
    }

    return out;
}

namespace
{

void CollectButtonReferences(const std::vector<FooterButton>& buttons, std::set<std::wstring>& identifiers, std::set<std::wstring>& atoms)
{
    for (const FooterButton& b : buttons)
    {
        CollectCondition(b.when, identifiers, atoms);
        CollectTextReferences(b.text, identifiers);
        if (b.action == ButtonAction::Run || b.action == ButtonAction::Copy)
        {
            CollectTextReferences(b.value, identifiers);
            CollectTextReferences(b.args, identifiers);
        }
    }
}

// A rule reads its condition and the [PROPERTY] references of its texts; a "set" names a property that conditions can read.
void CollectRuleReferences(const std::vector<Rule>& rules, std::set<std::wstring>& identifiers, std::set<std::wstring>& atoms)
{
    for (const Rule& r : rules)
    {
        CollectCondition(r.when, identifiers, atoms);
        const ActionDef& a = r.action;
        switch (a.kind)
        {
        case ActionKind::Set:
            identifiers.insert(a.value);
            CollectTextReferences(a.setValue, identifiers);
            break;
        case ActionKind::Goto:
        case ActionKind::None:
            break;
        default:
            CollectTextReferences(a.value, identifiers);
            CollectTextReferences(a.args, identifiers);
            CollectTextReferences(a.title, identifiers);
            break;
        }
    }
}

} // namespace

void CollectModelReferences(const Model& model, std::set<std::wstring>& identifiers, std::set<std::wstring>& atoms)
{
    for (const PageDef& page : model.pages)
    {
        CollectCondition(page.when, identifiers, atoms);
        CollectTextReferences(page.title, identifiers);
        CollectTextReferences(page.description, identifiers);
        for (const Field& f : page.fields)
        {
            CollectCondition(f.when, identifiers, atoms);
        }

        CollectBlockReferences(page.blocks, identifiers, atoms);
        CollectButtonReferences(page.buttons, identifiers, atoms);
        CollectRuleReferences(page.rules, identifiers, atoms);
    }

    CollectCondition(model.launch.when, identifiers, atoms);
    CollectTextReferences(model.launch.text, identifiers);
    for (const ScreenDef& screen : model.screens)
    {
        CollectTextReferences(screen.title, identifiers);
        CollectTextReferences(screen.description, identifiers);
        CollectBlockReferences(screen.blocks, identifiers, atoms);
        CollectButtonReferences(screen.buttons, identifiers, atoms);
        CollectRuleReferences(screen.rules, identifiers, atoms);
    }
}

std::vector<const Block*> VisibleBlocks(const std::vector<Block>& blocks, const std::function<bool(const Block&)>& visible)
{
    std::vector<const Block*> out;
    std::function<void(const std::vector<Block>&)> walk = [&](const std::vector<Block>& list)
    {
        for (const Block& b : list)
        {
            if (!visible(b))
            {
                continue;
            }

            out.push_back(&b);
            walk(b.blocks);
            for (const auto& column : b.columns)
            {
                walk(column);
            }
        }
    };
    walk(blocks);
    return out;
}

std::vector<FooterButton> EffectiveButtons(const std::vector<FooterButton>& list, const std::vector<ButtonRole>& available)
{
    const auto isAvailable = [&](ButtonRole r) { return std::find(available.begin(), available.end(), r) != available.end(); };
    std::vector<FooterButton> out;
    for (const FooterButton& b : list)
    {
        if (!b.standard || isAvailable(b.role))
        {
            out.push_back(b);
        }
    }

    const ButtonRole order[] = {ButtonRole::Back, ButtonRole::Next, ButtonRole::Cancel};
    for (size_t i = 0; i < 3; i++)
    {
        const ButtonRole role = order[i];
        if (!isAvailable(role) || std::any_of(out.begin(), out.end(), [&](const FooterButton& b) { return b.standard && b.role == role; }))
        {
            continue;
        }

        FooterButton added;
        added.standard = true;
        added.role = role;
        // before the first listed standard button that comes later in the default order, else after the last standard button
        size_t at = out.size();
        bool found = false;
        size_t lastStandard = 0;
        bool any = false;
        for (size_t k = 0; k < out.size(); k++)
        {
            if (!out[k].standard)
            {
                continue;
            }

            any = true;
            lastStandard = k;
            if (!found && static_cast<int>(out[k].role) > static_cast<int>(role))
            {
                at = k;
                found = true;
            }
        }

        if (!found)
        {
            at = any ? lastStandard + 1 : out.size();
        }

        out.insert(out.begin() + static_cast<std::ptrdiff_t>(at), added);
    }

    return out;
}

void LayoutFooterRow(std::vector<FooterItem>& items, float totalWidth)
{
    const float avail = totalWidth - 2.0f * kFooterMargin;
    for (FooterItem& it : items)
    {
        it.shown = true;
        it.w = std::min(it.want, kFooterMaxBtnW);
        if (it.w < it.minWidth)
        {
            it.w = it.minWidth;
        }
    }

    const auto used = [&]
    {
        float start = 0, end = 0;
        int ns = 0, ne = 0;
        for (const FooterItem& it : items)
        {
            if (!it.shown)
            {
                continue;
            }

            (it.end ? end : start) += it.w;
            (it.end ? ne : ns)++;
        }

        return start + end + kFooterGap * static_cast<float>(std::max(0, ns - 1) + std::max(0, ne - 1)) + ((ns > 0 && ne > 0) ? kFooterGap * 2.0f : 0.0f);
    };

    if (used() > avail)
    {
        for (FooterItem& it : items)
        {
            if (it.custom)
            {
                it.w = std::max(std::min(it.w, kFooterMinBtnW), it.minWidth > kFooterMinBtnW ? kFooterMinBtnW : it.minWidth);
            }
        }
    }

    for (size_t k = items.size(); k > 0 && used() > avail; k--)
    {
        if (items[k - 1].custom)
        {
            items[k - 1].shown = false;
        }
    }

    float x = kFooterMargin;
    for (FooterItem& it : items)
    {
        if (it.shown && !it.end)
        {
            it.x = x;
            x += it.w + kFooterGap;
        }
    }

    float right = totalWidth - kFooterMargin;
    for (size_t k = items.size(); k > 0; k--)
    {
        FooterItem& it = items[k - 1];
        if (it.shown && it.end)
        {
            right -= it.w;
            it.x = right;
            right -= kFooterGap;
        }
    }
}

float SpacerHeight(SpacerSize size)
{
    return size == SpacerSize::Large ? 32.0f : size == SpacerSize::Medium ? 16.0f : 8.0f;
}

float BoxPadding(const Block& b)
{
    return b.appearance.padding >= 0 ? static_cast<float>(b.appearance.padding) : b.kind == BlockKind::Callout ? kCalloutPad : 0.0f;
}

float BoxBorderWidth(const Block& b)
{
    if (b.appearance.borderWidth >= 0)
    {
        return static_cast<float>(b.appearance.borderWidth);
    }

    return b.kind == BlockKind::Callout || b.appearance.border.Set() ? kCalloutBorder : 0.0f;
}

float BoxRadius(const Block& b)
{
    return b.appearance.radius >= 0 ? static_cast<float>(b.appearance.radius) : b.kind == BlockKind::Callout ? kCalloutRadius : 0.0f;
}

float BoxInset(const Block& b)
{
    switch (b.kind)
    {
    case BlockKind::Text:
    case BlockKind::Link:
    case BlockKind::List:
    case BlockKind::Callout:
        return BoxPadding(b) + BoxBorderWidth(b);
    default:
        return 0.0f;
    }
}

float GroupInset(const Block& b)
{
    const float pad = b.appearance.padding >= 0 ? static_cast<float>(b.appearance.padding) : kGroupPad;
    return pad + (b.appearance.borderWidth > 0 ? static_cast<float>(b.appearance.borderWidth) : 0.0f);
}

float TextSizeDip(const Appearance& a, float defaultDip)
{
    return a.size > 0.0f ? a.size * kPtToDip : defaultDip;
}

int TextWeight(const Appearance& a, int defaultWeight)
{
    return a.weight >= 0 ? a.weight : defaultWeight;
}

namespace
{

struct LayoutCtx
{
    const LayoutHooks& hooks;
    std::vector<Placed>& out;
};

/// The box of a block inside the column: appearance.width is a percent of the column, align says where a narrower box sits
/// (start and end follow the reading direction: the window mirrors the layout, so start is the left here).
void ColumnBox(const Block& b, float x, float w, float& bx, float& bw)
{
    bx = x;
    bw = w;
    if (b.appearance.width > 0 && b.appearance.width < 100)
    {
        bw = w * static_cast<float>(b.appearance.width) / 100.0f;
        const int align = b.appearance.align;
        bx = align == 1 ? x + (w - bw) / 2.0f : align == 2 ? x + w - bw : x;
    }
}

Placed MakePlaced(const Block& b, float x, float y, float w, float h, int depth, float bx, float by, float bw, float bh)
{
    Placed p;
    p.block = &b;
    p.x = x;
    p.y = y;
    p.w = w;
    p.h = h;
    p.depth = depth;
    p.bx = bx;
    p.by = by;
    p.bw = bw;
    p.bh = bh;
    return p;
}

/// Lays one list of blocks in a column that starts at (x, top) and is w wide; returns the height used.
float LayoutList(const std::vector<Block>& blocks, float x, float top, float w, int depth, LayoutCtx& c)
{
    float y = top;
    bool any = false;
    for (const Block& b : blocks)
    {
        if (!c.hooks.visible(b))
        {
            continue;
        }

        const float before = static_cast<float>(b.appearance.spaceBefore), after = static_cast<float>(b.appearance.spaceAfter);
        const float at = y + (any ? kBlockGap : 0.0f) + before;
        float h = 0.0f;
        switch (b.kind)
        {
        case BlockKind::Spacer:
            h = SpacerHeight(b.size);
            y = at + h + after;
            any = true;
            continue;
        case BlockKind::Group:
        {
            float bx = x, bw = w;
            ColumnBox(b, x, w, bx, bw);
            const float inset = GroupInset(b);
            const float innerW = bw - 2 * inset;
            const float heading = b.text.empty() ? 0.0f : (c.hooks.headingHeight ? c.hooks.headingHeight(b, innerW) : kGroupHeadingH);
            const size_t slot = c.out.size();
            c.out.push_back(MakePlaced(b, bx, at, bw, 0.0f, depth, bx, at, bw, 0.0f));
            const float inner = LayoutList(b.blocks, bx + inset, at + inset + heading, innerW, depth + 1, c);
            if (inner <= 0.0f)
            {
                c.out.resize(slot); // nothing inside is shown
                continue;
            }

            h = inset + heading + inner + inset;
            c.out[slot].h = h;
            c.out[slot].bh = h;
            break;
        }
        case BlockKind::Columns:
        {
            const size_t n = b.columns.size();
            if (n == 0)
            {
                continue;
            }

            const float colW = (w - kColumnGap * static_cast<float>(n - 1)) / static_cast<float>(n);
            for (size_t i = 0; i < n; i++)
            {
                const float colX = x + static_cast<float>(i) * (colW + kColumnGap);
                h = std::max(h, LayoutList(b.columns[i], colX, at, colW, depth + 1, c));
            }

            if (h <= 0.0f)
            {
                continue;
            }

            break;
        }
        default:
        {
            float bx = x, bw = w;
            ColumnBox(b, x, w, bx, bw);
            const float inset = BoxInset(b);
            const float contentW = std::max(1.0f, bw - 2 * inset);
            const float content = c.hooks.height ? c.hooks.height(b, contentW) : 0.0f;
            if (content <= 0.0f)
            {
                continue;
            }

            h = content + 2 * inset;
            c.out.push_back(MakePlaced(b, bx + inset, at + inset, contentW, content, depth, bx, at, bw, h));
            break;
        }
        }

        y = at + h + after;
        any = true;
    }

    return y - top;
}

} // namespace

std::vector<Placed> LayoutBlocks(const std::vector<Block>& blocks, float width, const LayoutHooks& hooks, float& totalHeight)
{
    std::vector<Placed> out;
    LayoutCtx ctx{hooks, out};
    totalHeight = LayoutList(blocks, 0.0f, 0.0f, width, 0, ctx);
    return out;
}

// ---------------------------------------------------------------- conditions

namespace
{

enum class Tok { End, LParen, RParen, Str, Num, Ident, Atom, Op, And, Or, Not, Bad };

struct Token
{
    Tok kind = Tok::End;
    std::wstring text;
};

bool IsIdentStart(wchar_t c) { return iswalpha(c) || c == L'_'; }
bool IsIdentPart(wchar_t c) { return iswalnum(c) || c == L'_' || c == L'.'; }

std::wstring Upper(std::wstring s)
{
    for (auto& c : s)
    {
        c = static_cast<wchar_t>(towupper(c));
    }

    return s;
}

std::vector<Token> Lex(const std::wstring& s)
{
    std::vector<Token> out;
    size_t i = 0;
    while (i < s.size())
    {
        const wchar_t c = s[i];
        if (iswspace(c))
        {
            i++;
        }
        else if (c == L'(')
        {
            out.push_back({Tok::LParen, L"("});
            i++;
        }
        else if (c == L')')
        {
            out.push_back({Tok::RParen, L")"});
            i++;
        }
        else if (c == L'"')
        {
            const size_t end = s.find(L'"', i + 1);
            if (end == std::wstring::npos)
            {
                out.push_back({Tok::Bad, L""});
                break;
            }

            out.push_back({Tok::Str, s.substr(i + 1, end - i - 1)});
            i = end + 1;
        }
        else if (iswdigit(c) || (c == L'-' && i + 1 < s.size() && iswdigit(s[i + 1])))
        {
            size_t j = i + 1;
            while (j < s.size() && iswdigit(s[j]))
            {
                j++;
            }

            out.push_back({Tok::Num, s.substr(i, j - i)});
            i = j;
        }
        else if (c == L'&' || c == L'!' || c == L'$' || c == L'?')
        {
            // feature or component atom: &Name=3, !Name<>2, $Comp=3, ?Comp=2
            size_t j = i + 1;
            if (j >= s.size() || !IsIdentStart(s[j]))
            {
                out.push_back({Tok::Bad, L""});
                break;
            }

            const size_t nameStart = j;
            while (j < s.size() && IsIdentPart(s[j]))
            {
                j++;
            }

            const std::wstring name = s.substr(nameStart, j - nameStart);
            while (j < s.size() && iswspace(s[j]))
            {
                j++;
            }

            std::wstring op;
            if (j + 1 < s.size() && s[j] == L'<' && s[j + 1] == L'>')
            {
                op = L"<>";
                j += 2;
            }
            else if (j < s.size() && s[j] == L'=')
            {
                op = L"=";
                j++;
            }
            else
            {
                out.push_back({Tok::Bad, L""});
                break;
            }

            while (j < s.size() && iswspace(s[j]))
            {
                j++;
            }

            const size_t numStart = j;
            while (j < s.size() && iswdigit(s[j]))
            {
                j++;
            }

            if (j == numStart)
            {
                out.push_back({Tok::Bad, L""});
                break;
            }

            out.push_back({Tok::Atom, std::wstring(1, c) + name + op + s.substr(numStart, j - numStart)});
            i = j;
        }
        else if (c == L'=' || c == L'<' || c == L'>')
        {
            std::wstring op(1, c);
            if (i + 1 < s.size() && ((c == L'<' && (s[i + 1] == L'>' || s[i + 1] == L'=')) || (c == L'>' && s[i + 1] == L'=')))
            {
                op.push_back(s[i + 1]);
            }

            i += op.size();
            out.push_back({Tok::Op, op});
        }
        else if (IsIdentStart(c))
        {
            size_t j = i + 1;
            while (j < s.size() && IsIdentPart(s[j]))
            {
                j++;
            }

            const std::wstring word = s.substr(i, j - i);
            const std::wstring up = Upper(word);
            if (up == L"AND")
            {
                out.push_back({Tok::And, word});
            }
            else if (up == L"OR")
            {
                out.push_back({Tok::Or, word});
            }
            else if (up == L"NOT")
            {
                out.push_back({Tok::Not, word});
            }
            else
            {
                out.push_back({Tok::Ident, word});
            }

            i = j;
        }
        else
        {
            out.push_back({Tok::Bad, L""});
            break;
        }
    }

    out.push_back({Tok::End, L""});
    return out;
}

struct Val
{
    bool numLiteral = false;
    std::wstring s;
};

class Evaluator
{
public:
    Evaluator(std::vector<Token> tokens, const CondEnv& env) : t_(std::move(tokens)), env_(env) {}

    bool Run(bool& ok)
    {
        const bool result = Or();
        ok = ok_ && t_[pos_].kind == Tok::End;
        return result;
    }

private:
    const Token& Peek() const { return t_[pos_]; }
    void Next() { if (pos_ + 1 < t_.size()) pos_++; }

    bool Or()
    {
        bool v = And();
        while (Peek().kind == Tok::Or)
        {
            Next();
            const bool r = And();
            v = v || r;
        }

        return v;
    }

    bool And()
    {
        bool v = Not();
        while (Peek().kind == Tok::And)
        {
            Next();
            const bool r = Not();
            v = v && r;
        }

        return v;
    }

    bool Not()
    {
        if (Peek().kind == Tok::Not)
        {
            Next();
            return !Not();
        }

        return Compare();
    }

    bool Compare()
    {
        if (Peek().kind == Tok::LParen)
        {
            Next();
            const bool v = Or();
            if (Peek().kind != Tok::RParen)
            {
                ok_ = false;
                return v;
            }

            Next();
            return v;
        }

        if (Peek().kind == Tok::Atom)
        {
            std::wstring key = Peek().text;
            Next();
            if (!env_.atoms)
            {
                return false;
            }

            const auto it = env_.atoms->find(key);
            return it != env_.atoms->end() && it->second;
        }

        Val left;
        if (!Operand(left))
        {
            ok_ = false;
            return true;
        }

        if (Peek().kind != Tok::Op)
        {
            return Truthy(left);
        }

        const std::wstring op = Peek().text;
        Next();
        Val right;
        if (!Operand(right))
        {
            ok_ = false;
            return true;
        }

        long long a = 0, b = 0;
        const bool numeric = (left.numLiteral || right.numLiteral) && ParseInteger(left.s, a) && ParseInteger(right.s, b);
        int cmp;
        if (numeric)
        {
            cmp = a < b ? -1 : a > b ? 1 : 0;
        }
        else
        {
            cmp = left.s.compare(right.s);
            cmp = cmp < 0 ? -1 : cmp > 0 ? 1 : 0;
        }

        if (op == L"=") return cmp == 0;
        if (op == L"<>") return cmp != 0;
        if (op == L"<") return cmp < 0;
        if (op == L">") return cmp > 0;
        if (op == L"<=") return cmp <= 0;
        return cmp >= 0;
    }

    bool Operand(Val& v)
    {
        const Token& t = Peek();
        switch (t.kind)
        {
        case Tok::Str:
            v.s = t.text;
            v.numLiteral = false;
            Next();
            return true;
        case Tok::Num:
            v.s = t.text;
            v.numLiteral = true;
            Next();
            return true;
        case Tok::Ident:
            v.s = env_.prop ? env_.prop(t.text) : std::wstring();
            v.numLiteral = false;
            Next();
            return true;
        default:
            return false;
        }
    }

    static bool Truthy(const Val& v)
    {
        if (v.s.empty())
        {
            return false;
        }

        long long n = 0;
        if (ParseInteger(v.s, n))
        {
            return n != 0;
        }

        return true;
    }

    std::vector<Token> t_;
    const CondEnv& env_;
    size_t pos_ = 0;
    bool ok_ = true;
};

} // namespace

bool ParseInteger(const std::wstring& text, long long& value)
{
    size_t i = 0;
    bool negative = false;
    if (i < text.size() && (text[i] == L'-' || text[i] == L'+'))
    {
        negative = text[i] == L'-';
        i++;
    }

    if (i >= text.size() || text.size() - i > 18)
    {
        return false;
    }

    long long v = 0;
    for (; i < text.size(); i++)
    {
        if (text[i] < L'0' || text[i] > L'9')
        {
            return false;
        }

        v = v * 10 + (text[i] - L'0');
    }

    value = negative ? -v : v;
    return true;
}

bool EvalCondition(const std::wstring& condition, const CondEnv& env, bool* okOut)
{
    bool blank = true;
    for (const wchar_t c : condition)
    {
        if (!iswspace(c))
        {
            blank = false;
            break;
        }
    }

    if (okOut)
    {
        *okOut = true;
    }

    if (blank)
    {
        return true;
    }

    auto tokens = Lex(condition);
    bool ok = true;
    for (const auto& t : tokens)
    {
        if (t.kind == Tok::Bad)
        {
            ok = false;
        }
    }

    if (!ok)
    {
        if (okOut)
        {
            *okOut = false;
        }

        return true;
    }

    Evaluator ev(std::move(tokens), env);
    const bool result = ev.Run(ok);
    if (okOut)
    {
        *okOut = ok;
    }

    return ok ? result : true;
}

void CollectCondition(const std::wstring& condition, std::set<std::wstring>& identifiers, std::set<std::wstring>& atoms)
{
    for (const auto& t : Lex(condition))
    {
        if (t.kind == Tok::Ident)
        {
            identifiers.insert(t.text);
        }
        else if (t.kind == Tok::Atom)
        {
            atoms.insert(t.text);
        }
    }
}

// ---------------------------------------------------------------- screen action rules

ActionDef ActionOf(const FooterButton& button)
{
    ActionDef a;
    switch (button.action)
    {
    case ButtonAction::Open: a.kind = ActionKind::Open; break;
    case ButtonAction::Run: a.kind = ActionKind::Run; break;
    case ButtonAction::Goto: a.kind = ActionKind::Goto; break;
    case ButtonAction::Copy: a.kind = ActionKind::Copy; break;
    default: return a;
    }

    a.value = button.value;
    a.bundle = button.bundle;
    a.args = button.args;
    a.wait = button.wait;
    return a;
}

bool RuleApplies(const Rule& rule, Trigger on, const std::wstring& target, const CondEnv& env)
{
    return rule.on == on && rule.target == target && EvalCondition(rule.when, env);
}

size_t RunRules(const std::vector<Rule>& rules, Trigger on, const std::wstring& target, const CondEnv& env, const std::function<bool(const ActionDef&)>& run)
{
    size_t ran = 0;
    for (const Rule& rule : rules)
    {
        if (!RuleApplies(rule, on, target, env))
        {
            continue;
        }

        ran++;
        if (run(rule.action))
        {
            break; // a goto ends the chain
        }
    }

    return ran;
}

bool IsBundleResourceName(const std::wstring& name)
{
    if (name.size() < 6 || name.size() > 40 || name.compare(0, 3, L"doc") != 0)
    {
        return false;
    }

    size_t i = 3;
    while (i < name.size() && name[i] >= L'0' && name[i] <= L'9')
    {
        i++;
    }

    if (i == 3 || i >= name.size() - 1 || name[i] != L'.')
    {
        return false;
    }

    std::wstring ext = name.substr(i); // with the dot
    if (ext.size() > 11)
    {
        return false;
    }

    for (size_t k = 1; k < ext.size(); k++)
    {
        const wchar_t c = ext[k];
        if (!((c >= L'a' && c <= L'z') || (c >= L'A' && c <= L'Z') || (c >= L'0' && c <= L'9')))
        {
            return false;
        }

        ext[k] = static_cast<wchar_t>(towlower(c));
    }

    static const wchar_t* const never[] = {L".exe", L".com", L".scr", L".bat", L".cmd", L".ps1", L".psm1", L".vbs", L".vbe", L".js", L".jse", L".wsf", L".wsh", L".hta",
                                           L".msi", L".msp", L".msix", L".appx", L".lnk", L".url", L".pif", L".cpl", L".reg", L".dll", L".sys", L".jar", L".msc",
                                           L".gadget", L".application", L".appref-ms"};
    for (const wchar_t* n : never)
    {
        if (ext == n)
        {
            return false;
        }
    }

    return true;
}

bool IsRelativeInstalledPath(const std::wstring& path)
{
    if (path.empty() || path.size() > 260 || path[0] == L'\\' || path[0] == L'/')
    {
        return false;
    }

    for (const wchar_t c : path)
    {
        if (c < 0x20 || c == L':' || c == L'*' || c == L'?' || c == L'"' || c == L'<' || c == L'>' || c == L'|')
        {
            return false; // a drive or a stream (':'), a wildcard, a control character
        }
    }

    size_t start = 0;
    while (start <= path.size())
    {
        size_t end = path.find_first_of(L"\\/", start);
        if (end == std::wstring::npos)
        {
            end = path.size();
        }

        const std::wstring segment = path.substr(start, end - start);
        if (segment.empty() || segment == L"." || segment == L".." || segment.back() == L'.' || segment.back() == L' ')
        {
            return false;
        }

        if (end == path.size())
        {
            break;
        }

        start = end + 1;
    }

    return true;
}

namespace
{

/// The canonical path of an existing folder (wantFolder) or file on a disk, links followed, without the \\?\ prefix.
bool CanonicalPath(const std::wstring& path, bool wantFolder, std::wstring& out)
{
    HANDLE h = CreateFileW(path.c_str(), 0, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr, OPEN_EXISTING, FILE_FLAG_BACKUP_SEMANTICS, nullptr);
    if (h == INVALID_HANDLE_VALUE)
    {
        return false;
    }

    BY_HANDLE_FILE_INFORMATION info{};
    const bool isDisk = GetFileType(h) == FILE_TYPE_DISK && GetFileInformationByHandle(h, &info) != 0;
    const bool isFolder = (info.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0;
    std::wstring name;
    if (isDisk && isFolder == wantFolder)
    {
        const DWORD need = GetFinalPathNameByHandleW(h, nullptr, 0, VOLUME_NAME_DOS);
        if (need > 0)
        {
            name.assign(need, L'\0');
            const DWORD got = GetFinalPathNameByHandleW(h, name.data(), need, VOLUME_NAME_DOS);
            name.resize(got < need ? got : 0);
        }
    }

    CloseHandle(h);
    if (name.rfind(L"\\\\?\\UNC\\", 0) == 0)
    {
        name = L"\\\\" + name.substr(8);
    }
    else if (name.rfind(L"\\\\?\\", 0) == 0)
    {
        name = name.substr(4);
    }

    out = name;
    return !name.empty();
}

} // namespace

bool ResolveInstalledFile(const std::wstring& installDir, const std::wstring& relative, std::wstring& fullPath)
{
    fullPath.clear();
    if (installDir.empty() || !IsRelativeInstalledPath(relative))
    {
        return false;
    }

    std::wstring root = installDir;
    if (root.back() != L'\\')
    {
        root.push_back(L'\\');
    }

    std::wstring rel = relative;
    std::replace(rel.begin(), rel.end(), L'/', L'\\');
    std::wstring rootFinal, fileFinal;
    if (!CanonicalPath(root, true, rootFinal) || !CanonicalPath(root + rel, false, fileFinal))
    {
        return false;
    }

    if (rootFinal.back() != L'\\')
    {
        rootFinal.push_back(L'\\');
    }

    if (fileFinal.size() <= rootFinal.size() || _wcsnicmp(fileFinal.c_str(), rootFinal.c_str(), rootFinal.size()) != 0)
    {
        return false; // a link inside the install folder that leads out of it
    }

    fullPath = fileFinal;
    return true;
}

const std::wstring* PickProperty(const std::wstring* shownField, const std::wstring* overlay, const std::wstring* hiddenField, const std::wstring* snapshot)
{
    if (shownField)
    {
        return shownField;
    }

    if (overlay)
    {
        return overlay;
    }

    return hiddenField ? hiddenField : snapshot;
}

// ---------------------------------------------------------------- validation

namespace
{

bool HasSpace(const std::wstring& s)
{
    for (const wchar_t c : s)
    {
        if (iswspace(c))
        {
            return true;
        }
    }

    return false;
}

bool LooksLikeEmail(const std::wstring& v)
{
    const size_t at = v.find(L'@');
    if (at == std::wstring::npos || at == 0 || at != v.rfind(L'@') || HasSpace(v))
    {
        return false;
    }

    const std::wstring domain = v.substr(at + 1);
    const size_t dot = domain.find(L'.');
    return dot != std::wstring::npos && dot > 0 && domain.back() != L'.' && domain.find(L"..") == std::wstring::npos;
}

bool LooksLikeUrl(const std::wstring& v)
{
    const size_t sep = v.find(L"://");
    if (sep == std::wstring::npos || sep == 0 || HasSpace(v))
    {
        return false;
    }

    for (size_t i = 0; i < sep; i++)
    {
        if (!iswalpha(v[i]) && !(i > 0 && (iswdigit(v[i]) || v[i] == L'+' || v[i] == L'-' || v[i] == L'.')))
        {
            return false;
        }
    }

    const size_t hostStart = sep + 3;
    const size_t hostEnd = v.find_first_of(L"/?#", hostStart);
    const std::wstring host = v.substr(hostStart, hostEnd == std::wstring::npos ? std::wstring::npos : hostEnd - hostStart);
    return !host.empty() && host[0] != L':';
}

} // namespace

Problem Validate(const Field& field, const std::wstring& value)
{
    if (field.type == FieldType::Checkbox)
    {
        return field.required && value != L"1" ? Problem::Required : Problem::None;
    }

    if (value.empty())
    {
        return field.required ? Problem::Required : Problem::None;
    }

    long long n = 0;
    switch (field.type)
    {
    case FieldType::Number:
        if (!ParseInteger(value, n))
        {
            return Problem::NotNumber;
        }

        if ((field.hasMin && n < field.min) || (field.hasMax && n > field.max))
        {
            return Problem::NumberRange;
        }

        break;
    case FieldType::Port:
        if (!ParseInteger(value, n) || value[0] == L'-' || value[0] == L'+' || n < 1 || n > 65535)
        {
            return Problem::Port;
        }

        break;
    case FieldType::Email:
        if (!LooksLikeEmail(value))
        {
            return Problem::Email;
        }

        break;
    case FieldType::Url:
        if (!LooksLikeUrl(value))
        {
            return Problem::Url;
        }

        break;
    default:
        break;
    }

    if (!field.pattern.empty() && field.type != FieldType::Password)
    {
        // std::wregex matches recursively: a long input can overflow the stack. Longer values (and absurd patterns) do not match.
        if (value.size() > kMaxPatternInput || field.pattern.size() > kMaxPatternLength)
        {
            return Problem::Pattern;
        }

        try
        {
            const std::wregex re(field.pattern, std::regex::ECMAScript);
            if (!std::regex_search(value, re))
            {
                return Problem::Pattern;
            }
        }
        catch (const std::regex_error&)
        {
            // The pattern uses .NET syntax that ECMAScript does not know. Do not block the user because of it.
        }
    }

    return Problem::None;
}

// ---------------------------------------------------------------- arguments

std::vector<NamedValue> SplitArguments(const std::wstring& argumentTemplate)
{
    std::vector<NamedValue> out;
    size_t pos = 0;
    while (pos <= argumentTemplate.size())
    {
        size_t end = argumentTemplate.find(L';', pos);
        if (end == std::wstring::npos)
        {
            end = argumentTemplate.size();
        }

        const std::wstring part = argumentTemplate.substr(pos, end - pos);
        pos = end + 1;
        if (part.find_first_not_of(L" \t") == std::wstring::npos)
        {
            continue;
        }

        const size_t eq = part.find(L'=');
        NamedValue nv;
        if (eq == std::wstring::npos)
        {
            nv.value = part;
        }
        else
        {
            nv.name = part.substr(0, eq);
            nv.value = part.substr(eq + 1);
        }

        const auto trim = [](std::wstring& s)
        {
            const size_t a = s.find_first_not_of(L" \t");
            const size_t b = s.find_last_not_of(L" \t");
            s = a == std::wstring::npos ? std::wstring() : s.substr(a, b - a + 1);
        };
        trim(nv.name);
        trim(nv.value);
        out.push_back(std::move(nv));
    }

    return out;
}

namespace
{
bool IsRtlChar(wchar_t c)
{
    return (c >= 0x0590 && c <= 0x08FF) || (c >= 0xFB1D && c <= 0xFEFF) || c == 0x200F || c == 0x061C;
}

// A letter or digit that reads left to right: ASCII, Latin, Greek and Cyrillic.
bool IsLtrStrong(wchar_t c)
{
    return (c >= L'0' && c <= L'9') || (c >= L'A' && c <= L'Z') || (c >= L'a' && c <= L'z') || (c >= 0x00C0 && c <= 0x024F && c != 0x00D7 && c != 0x00F7)
        || (c >= 0x0370 && c <= 0x03FF) || (c >= 0x0400 && c <= 0x04FF);
}

// Characters that may sit between two left to right letters or digits without ending the run: "3-Axis Mill", "C:\\Program Files", "a.b/c?d=1".
bool IsRunConnector(wchar_t c)
{
    return c == L' ' || c == L'-' || c == L'.' || c == L',' || c == L':' || c == L';' || c == L'/' || c == L'\\' || c == L'_' || c == L'@' || c == L'#' || c == L'%'
        || c == L'+' || c == L'&' || c == L'\'' || c == L'(' || c == L')' || c == L'=' || c == L'?' || c == L'!' || c == L'~' || c == L'$' || c == L'*' || c == L'['
        || c == L']' || c == L'"' || c == 0x2013 || c == 0x00A0;
}
} // namespace

bool HasRtl(const std::wstring& text)
{
    return std::any_of(text.begin(), text.end(), IsRtlChar);
}

bool HasLtr(const std::wstring& text)
{
    return std::any_of(text.begin(), text.end(), IsLtrStrong);
}

std::wstring IsolateLtr(const std::wstring& text)
{
    if (!HasRtl(text))
    {
        return text; // nothing to protect: plain left to right text
    }

    std::wstring out;
    size_t i = 0;
    while (i < text.size())
    {
        if (!IsLtrStrong(text[i]))
        {
            out.push_back(text[i++]);
            continue;
        }

        // The run starts at a left to right letter or digit and goes on through letters, digits and connectors as long as another
        // letter or digit follows (a Hebrew letter, a line break or the end of the text stops it).
        size_t end = i + 1; // one past the last letter or digit of the run
        for (size_t k = i + 1; k < text.size(); k++)
        {
            if (IsLtrStrong(text[k]))
            {
                end = k + 1;
            }
            else if (!IsRunConnector(text[k]))
            {
                break;
            }
        }

        // a trailing backslash, slash or percent sign belongs to the run ("C:\\App\\", "50%"); so does a closing parenthesis of one opened inside it
        // (a closing square bracket too: "[TOOLKIT_PATH]" keeps its "]" inside the run; the opening "[" just before the run is pulled in)
        int opened = 0, openedSquare = i > 0 && text[i - 1] == L'[' ? 1 : 0;
        for (size_t k = i; k < end; k++)
        {
            if (text[k] == L'(') { opened++; }
            else if (text[k] == L')' && opened > 0) { opened--; }
            else if (text[k] == L'[') { openedSquare++; }
            else if (text[k] == L']' && openedSquare > 0) { openedSquare--; }
        }

        while (end < text.size() && (text[end] == L'\\' || text[end] == L'/' || text[end] == L'%' || (text[end] == L')' && opened > 0) || (text[end] == L']' && openedSquare > 0)))
        {
            if (text[end] == L')') { opened--; }
            if (text[end] == L']') { openedSquare--; }
            end++;
        }

        out += L"\x202A" + text.substr(i, end - i) + L"\x202C";
        i = end;
    }

    return out;
}

std::wstring ExpandReferences(const std::wstring& text, const std::function<std::wstring(const std::wstring&)>& getValue)
{
    std::wstring out;
    size_t i = 0;
    while (i < text.size())
    {
        if (text[i] == L'[')
        {
            if (text.compare(i, 4, L"[\\[]") == 0)
            {
                out.push_back(L'[');
                i += 4;
                continue;
            }

            if (text.compare(i, 4, L"[\\]]") == 0)
            {
                out.push_back(L']');
                i += 4;
                continue;
            }

            const size_t end = text.find(L']', i + 1);
            if (end != std::wstring::npos)
            {
                out += getValue(text.substr(i + 1, end - i - 1));
                i = end + 1;
                continue;
            }
        }

        out.push_back(text[i++]);
    }

    return out;
}

// ---------------------------------------------------------------- feature tree

namespace
{

/// Splits "A,B;C" into trimmed ids.
std::vector<std::wstring> SplitIds(const std::wstring& list)
{
    std::vector<std::wstring> ids;
    std::wstring current;
    const auto flush = [&]
    {
        size_t b = 0, e = current.size();
        while (b < e && iswspace(current[b]))
        {
            b++;
        }

        while (e > b && iswspace(current[e - 1]))
        {
            e--;
        }

        if (e > b)
        {
            ids.push_back(current.substr(b, e - b));
        }

        current.clear();
    };

    for (const wchar_t c : list)
    {
        if (c == L',' || c == L';')
        {
            flush();
        }
        else
        {
            current.push_back(c);
        }
    }

    flush();
    return ids;
}

} // namespace

void FeatureTree::Init(const std::vector<Feature>& features, const std::wstring& addLocal, const std::wstring& remove)
{
    nodes_.clear();
    nodes_.reserve(features.size());
    for (const Feature& f : features)
    {
        Node n;
        n.def = f;
        for (size_t i = 0; i < nodes_.size(); i++)
        {
            if (!f.parent.empty() && nodes_[i].def.id == f.parent)
            {
                n.parent = static_cast<int>(i);
                n.depth = nodes_[i].depth + 1;
                if (nodes_[i].def.hidden)
                {
                    n.def.hidden = true; // the features inside a hidden feature are hidden
                }
            }
        }

        n.checked = (f.isDefault || f.required) && (n.parent < 0 || nodes_[static_cast<size_t>(n.parent)].checked);
        nodes_.push_back(std::move(n));
    }

    const auto find = [&](const std::wstring& id) -> int
    {
        for (size_t i = 0; i < nodes_.size(); i++)
        {
            if (_wcsicmp(nodes_[i].def.id.c_str(), id.c_str()) == 0)
            {
                return static_cast<int>(i);
            }
        }

        return -1;
    };

    for (const std::wstring& id : SplitIds(addLocal))
    {
        if (_wcsicmp(id.c_str(), L"ALL") == 0)
        {
            for (Node& n : nodes_)
            {
                n.checked = true;
            }

            continue;
        }

        for (int i = find(id); i >= 0; i = nodes_[static_cast<size_t>(i)].parent)
        {
            nodes_[static_cast<size_t>(i)].checked = true; // a feature is installed together with its parents
        }
    }

    for (const std::wstring& id : SplitIds(remove))
    {
        if (const int i = find(id); i >= 0 && !nodes_[static_cast<size_t>(i)].def.required)
        {
            SetSubtree(static_cast<size_t>(i), false, false);
        }
    }

    Follow();
}

std::vector<size_t> FeatureTree::Rows() const
{
    std::vector<size_t> rows;
    for (size_t i = 0; i < nodes_.size(); i++)
    {
        if (!nodes_[i].def.hidden)
        {
            rows.push_back(i);
        }
    }

    return rows;
}

FeatureTree::Check FeatureTree::StateOf(size_t index) const
{
    if (index >= nodes_.size() || !nodes_[index].checked)
    {
        return Check::Off;
    }

    for (size_t i = index + 1; i < nodes_.size(); i++)
    {
        // the nodes inside a feature follow it in the list; the first node that is not deeper ends the subtree
        if (nodes_[i].depth <= nodes_[index].depth)
        {
            break;
        }

        if (!nodes_[i].def.hidden && !nodes_[i].checked)
        {
            return Check::Mixed;
        }
    }

    return Check::On;
}

bool FeatureTree::HasRequiredInside(size_t index) const
{
    for (size_t i = index + 1; i < nodes_.size() && nodes_[i].depth > nodes_[index].depth; i++)
    {
        if (nodes_[i].def.required)
        {
            return true;
        }
    }

    return false;
}

bool FeatureTree::CanToggle(size_t index) const
{
    return index < nodes_.size() && !nodes_[index].def.required && !HasRequiredInside(index);
}

void FeatureTree::SetSubtree(size_t index, bool checked, bool defaultsOnly)
{
    nodes_[index].checked = checked;
    for (size_t i = index + 1; i < nodes_.size() && nodes_[i].depth > nodes_[index].depth; i++)
    {
        const Node& n = nodes_[i];
        // when checking with defaultsOnly a nested feature that is off by default stays off, unless an ancestor in between is off
        bool value = checked;
        if (checked && defaultsOnly)
        {
            value = (n.def.isDefault || n.def.required) && nodes_[static_cast<size_t>(n.parent)].checked;
        }

        nodes_[i].checked = value || n.def.required;
    }
}

bool FeatureTree::Toggle(size_t index)
{
    if (!CanToggle(index))
    {
        return false;
    }

    const Check state = StateOf(index);
    if (state == Check::On)
    {
        SetSubtree(index, false, false);
    }
    else
    {
        for (int i = nodes_[index].parent; i >= 0; i = nodes_[static_cast<size_t>(i)].parent)
        {
            nodes_[static_cast<size_t>(i)].checked = true;
        }

        SetSubtree(index, true, state == Check::Off);
    }

    Follow();
    return true;
}

void FeatureTree::Follow()
{
    for (Node& n : nodes_)
    {
        if (n.def.hidden)
        {
            n.checked = n.parent >= 0 ? nodes_[static_cast<size_t>(n.parent)].checked || n.def.required : n.def.isDefault || n.def.required;
        }
    }
}

std::wstring FeatureTree::AddLocal() const
{
    std::wstring out;
    for (const Node& n : nodes_)
    {
        if (n.checked)
        {
            out += (out.empty() ? L"" : L",") + n.def.id;
        }
    }

    return out;
}

std::wstring FeatureTree::Remove() const
{
    std::wstring out;
    for (const Node& n : nodes_)
    {
        if (!n.checked)
        {
            out += (out.empty() ? L"" : L",") + n.def.id;
        }
    }

    return out;
}

long long FeatureTree::SelectedSize() const
{
    long long total = 0;
    for (const Node& n : nodes_)
    {
        if (n.checked)
        {
            total += n.def.size;
        }
    }

    return total;
}

std::wstring FormatSize(long long bytes)
{
    wchar_t text[48] = {};
    const double kb = static_cast<double>(bytes < 0 ? 0 : bytes) / 1024.0;
    if (kb >= 1024.0 * 1024.0)
    {
        swprintf(text, 48, L"%.1f GB", kb / (1024.0 * 1024.0));
    }
    else if (kb >= 1024.0)
    {
        swprintf(text, 48, L"%.0f MB", kb / 1024.0);
    }
    else
    {
        swprintf(text, 48, L"%.0f KB", std::ceil(kb));
    }

    return text;
}

} // namespace pages
} // namespace eui
