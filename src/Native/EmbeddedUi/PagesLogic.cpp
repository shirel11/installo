// Installo Embedded UI: custom wizard pages. pages.json reader, condition evaluator, validators. See PagesModel.h.
#include "PagesModel.h"

#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>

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
        {L"email", FieldType::Email},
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

bool ParseModel(const std::string& utf8, Model& out)
{
    out = Model{};
    const std::wstring text = ToWide(utf8);
    Json root;
    if (text.empty() || !JsonReader(text).Parse(root) || root.kind != Json::Obj)
    {
        return false;
    }

    const Json* version = root.Get(L"version");
    if (!version || version->kind != Json::Num || version->n != 1.0)
    {
        return false;
    }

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
        if (page.id.empty())
        {
            return false;
        }

        if (const Json* fields = p.Get(L"fields"); fields && fields->kind == Json::Arr)
        {
            for (const Json& f : fields->items)
            {
                if (f.kind != Json::Obj)
                {
                    return false;
                }

                Field field;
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

                page.fields.push_back(std::move(field));
            }
        }

        if (const Json* actions = p.Get(L"actions"); actions && actions->kind == Json::Arr)
        {
            for (const Json& a : actions->items)
            {
                if (a.kind != Json::Obj)
                {
                    return false;
                }

                Action action;
                action.label = StrOf(a, L"label");
                action.run = StrOf(a, L"run");
                action.arguments = StrOf(a, L"arguments");
                if (const Json* trust = a.Get(L"trustServerCertificate"); trust && trust->kind == Json::Bool)
                {
                    action.trustServerCertificate = trust->b; // explicit opt in of the page author, never taken from a field
                }

                if (action.run.empty())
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

        model.pages.push_back(std::move(page));
    }

    out = std::move(model);
    return true;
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

} // namespace pages
} // namespace eui
