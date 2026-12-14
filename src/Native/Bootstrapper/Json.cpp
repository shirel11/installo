// Installo bootstrapper: a small JSON parser (the manifest is machine written, so this is strict and minimal) and the manifest loader.
#include "Common.h"

#include <cstdlib>

namespace bs
{

const Json* Json::Get(const wchar_t* key) const
{
    for (const auto& m : members)
    {
        if (m.first == key)
        {
            return &m.second;
        }
    }

    return nullptr;
}

std::wstring Json::Str(const wchar_t* key, const wchar_t* def) const
{
    const Json* j = Get(key);
    return j && j->type == Type::String ? j->text : std::wstring(def);
}

int64_t Json::Int(const wchar_t* key, int64_t def) const
{
    const Json* j = Get(key);
    return j && j->type == Type::Number ? static_cast<int64_t>(j->number) : def;
}

bool Json::Bool(const wchar_t* key, bool def) const
{
    const Json* j = Get(key);
    return j && j->type == Type::Bool ? j->boolean : def;
}

namespace
{

class Parser
{
public:
    explicit Parser(const std::string& s) : s_(s) {}

    bool Parse(Json& out, std::wstring& error)
    {
        if (s_.size() >= 3 && static_cast<unsigned char>(s_[0]) == 0xEF && static_cast<unsigned char>(s_[1]) == 0xBB && static_cast<unsigned char>(s_[2]) == 0xBF)
        {
            pos_ = 3;
        }

        if (!Value(out, 0))
        {
            error = L"JSON error at offset " + std::to_wstring(pos_) + L": " + error_;
            return false;
        }

        Skip();
        if (pos_ != s_.size())
        {
            error = L"JSON error: unexpected data after the value";
            return false;
        }

        return true;
    }

private:
    void Skip()
    {
        while (pos_ < s_.size() && (s_[pos_] == ' ' || s_[pos_] == '\t' || s_[pos_] == '\r' || s_[pos_] == '\n'))
        {
            pos_++;
        }
    }

    bool Fail(const wchar_t* why)
    {
        error_ = why;
        return false;
    }

    bool Value(Json& out, int depth)
    {
        if (depth > 32)
        {
            return Fail(L"nesting too deep");
        }

        Skip();
        if (pos_ >= s_.size())
        {
            return Fail(L"unexpected end");
        }

        const char c = s_[pos_];
        if (c == '{')
        {
            pos_++;
            out.type = Json::Type::Object;
            Skip();
            if (pos_ < s_.size() && s_[pos_] == '}')
            {
                pos_++;
                return true;
            }

            for (;;)
            {
                Skip();
                Json key;
                if (pos_ >= s_.size() || s_[pos_] != '"' || !String(key.text))
                {
                    return Fail(L"object key expected");
                }

                Skip();
                if (pos_ >= s_.size() || s_[pos_] != ':')
                {
                    return Fail(L"':' expected");
                }

                pos_++;
                Json value;
                if (!Value(value, depth + 1))
                {
                    return false;
                }

                out.members.emplace_back(std::move(key.text), std::move(value));
                Skip();
                if (pos_ < s_.size() && s_[pos_] == ',')
                {
                    pos_++;
                    continue;
                }

                if (pos_ < s_.size() && s_[pos_] == '}')
                {
                    pos_++;
                    return true;
                }

                return Fail(L"',' or '}' expected");
            }
        }

        if (c == '[')
        {
            pos_++;
            out.type = Json::Type::Array;
            Skip();
            if (pos_ < s_.size() && s_[pos_] == ']')
            {
                pos_++;
                return true;
            }

            for (;;)
            {
                Json item;
                if (!Value(item, depth + 1))
                {
                    return false;
                }

                out.items.push_back(std::move(item));
                Skip();
                if (pos_ < s_.size() && s_[pos_] == ',')
                {
                    pos_++;
                    continue;
                }

                if (pos_ < s_.size() && s_[pos_] == ']')
                {
                    pos_++;
                    return true;
                }

                return Fail(L"',' or ']' expected");
            }
        }

        if (c == '"')
        {
            out.type = Json::Type::String;
            return String(out.text);
        }

        if (s_.compare(pos_, 4, "true") == 0)
        {
            pos_ += 4;
            out.type = Json::Type::Bool;
            out.boolean = true;
            return true;
        }

        if (s_.compare(pos_, 5, "false") == 0)
        {
            pos_ += 5;
            out.type = Json::Type::Bool;
            return true;
        }

        if (s_.compare(pos_, 4, "null") == 0)
        {
            pos_ += 4;
            return true;
        }

        if (c == '-' || (c >= '0' && c <= '9'))
        {
            char* end = nullptr;
            out.number = strtod(s_.c_str() + pos_, &end);
            if (end == s_.c_str() + pos_)
            {
                return Fail(L"bad number");
            }

            pos_ = static_cast<size_t>(end - s_.c_str());
            out.type = Json::Type::Number;
            return true;
        }

        return Fail(L"unexpected character");
    }

    // Exactly four hex digits at the current position.
    bool Hex4(unsigned& value)
    {
        if (pos_ + 4 > s_.size())
        {
            return false;
        }

        value = 0;
        for (size_t i = 0; i < 4; i++)
        {
            const char h = s_[pos_ + i];
            unsigned digit;
            if (h >= '0' && h <= '9') digit = static_cast<unsigned>(h - '0');
            else if (h >= 'a' && h <= 'f') digit = static_cast<unsigned>(h - 'a' + 10);
            else if (h >= 'A' && h <= 'F') digit = static_cast<unsigned>(h - 'A' + 10);
            else return false;
            value = value * 16 + digit;
        }

        pos_ += 4;
        return true;
    }

    bool String(std::wstring& out)
    {
        pos_++; // opening quote
        std::string bytes;
        while (pos_ < s_.size())
        {
            const char c = s_[pos_++];
            if (c == '"')
            {
                out = Utf8ToWide(bytes);
                return true;
            }

            if (c != '\\')
            {
                bytes.push_back(c);
                continue;
            }

            if (pos_ >= s_.size())
            {
                break;
            }

            const char e = s_[pos_++];
            switch (e)
            {
            case '"': bytes.push_back('"'); break;
            case '\\': bytes.push_back('\\'); break;
            case '/': bytes.push_back('/'); break;
            case 'b': bytes.push_back('\b'); break;
            case 'f': bytes.push_back('\f'); break;
            case 'n': bytes.push_back('\n'); break;
            case 'r': bytes.push_back('\r'); break;
            case 't': bytes.push_back('\t'); break;
            case 'u':
            {
                unsigned code = 0;
                if (!Hex4(code))
                {
                    return Fail(L"bad \\u escape");
                }

                if (code >= 0xD800 && code <= 0xDBFF)
                {
                    // a high surrogate must be followed by an escaped low surrogate (DC00 to DFFF)
                    unsigned low = 0;
                    if (pos_ + 2 > s_.size() || s_[pos_] != '\\' || s_[pos_ + 1] != 'u')
                    {
                        return Fail(L"unpaired surrogate");
                    }

                    pos_ += 2;
                    if (!Hex4(low) || low < 0xDC00 || low > 0xDFFF)
                    {
                        return Fail(L"unpaired surrogate");
                    }

                    code = 0x10000 + ((code - 0xD800) << 10) + (low - 0xDC00);
                }
                else if (code >= 0xDC00 && code <= 0xDFFF)
                {
                    return Fail(L"unpaired surrogate"); // a low surrogate without its high half
                }

                // encode as UTF-8
                if (code < 0x80) bytes.push_back(static_cast<char>(code));
                else if (code < 0x800)
                {
                    bytes.push_back(static_cast<char>(0xC0 | (code >> 6)));
                    bytes.push_back(static_cast<char>(0x80 | (code & 0x3F)));
                }
                else if (code < 0x10000)
                {
                    bytes.push_back(static_cast<char>(0xE0 | (code >> 12)));
                    bytes.push_back(static_cast<char>(0x80 | ((code >> 6) & 0x3F)));
                    bytes.push_back(static_cast<char>(0x80 | (code & 0x3F)));
                }
                else
                {
                    bytes.push_back(static_cast<char>(0xF0 | (code >> 18)));
                    bytes.push_back(static_cast<char>(0x80 | ((code >> 12) & 0x3F)));
                    bytes.push_back(static_cast<char>(0x80 | ((code >> 6) & 0x3F)));
                    bytes.push_back(static_cast<char>(0x80 | (code & 0x3F)));
                }

                break;
            }
            default:
                return Fail(L"bad escape");
            }
        }

        return Fail(L"unterminated string");
    }

    const std::string& s_;
    size_t pos_ = 0;
    std::wstring error_;
};

std::vector<uint32_t> Codes(const Json* arr)
{
    std::vector<uint32_t> v;
    if (arr)
    {
        for (const auto& i : arr->items)
        {
            v.push_back(static_cast<uint32_t>(static_cast<int64_t>(i.number)));
        }
    }

    return v;
}

} // namespace

bool ParseJson(const std::string& utf8, Json& out, std::wstring& error)
{
    return Parser(utf8).Parse(out, error);
}

bool LoadManifest(const Json& root, Manifest& m, std::wstring& error)
{
    if (root.Int(L"format") != 1)
    {
        error = L"Unsupported bundle manifest format.";
        return false;
    }

    const Json* product = root.Get(L"product");
    const Json* msi = root.Get(L"msi");
    if (!product || !msi)
    {
        error = L"The bundle manifest is incomplete.";
        return false;
    }

    m.productName = product->Str(L"name");
    m.productVersion = product->Str(L"version");
    m.manufacturer = product->Str(L"manufacturer");
    m.platform = product->Str(L"platform");
    m.scope = product->Str(L"scope");
    m.language = static_cast<int>(product->Int(L"language", 1033));
    const int primary = m.language & 0x3FF;
    m.hebrew = primary == 0x0D;
    m.rtl = primary == 0x0D || primary == 0x01 || primary == 0x29 || primary == 0x20;
    if (const Json* ui = root.Get(L"ui"))
    {
        m.accent = ui->Str(L"accent");
    }

    m.msiPayload = msi->Str(L"payload");
    m.msiFileName = SanitizeFileName(msi->Str(L"fileName"));
    m.msiSha256 = msi->Str(L"sha256");
    m.msiSize = static_cast<uint64_t>(msi->Int(L"size"));
    if (m.productName.empty() || m.msiPayload.empty() || m.msiFileName.empty())
    {
        error = L"The bundle manifest has no product name or MSI.";
        return false;
    }

    if (const Json* list = root.Get(L"prerequisites"))
    {
        for (const auto& j : list->items)
        {
            Prereq p;
            p.id = j.Str(L"id");
            p.name = j.Str(L"displayName", p.id.c_str());
            p.optional = j.Bool(L"optional");
            p.url = j.Str(L"url");
            p.sha256 = j.Str(L"sha256");
            p.expectedProduct = j.Str(L"expectedProduct");
            p.fileName = SanitizeFileName(j.Str(L"fileName"));
            p.kind = j.Str(L"kind", L"exe");
            p.verifyAfterReboot = j.Bool(L"verifyAfterReboot");
            if (const Json* f = j.Get(L"files"))
            {
                for (const auto& x : f->items)
                {
                    p.files.push_back(x.text);
                }
            }
            p.args = j.Str(L"args");
            p.payload = j.Str(L"payload");
            p.size = static_cast<uint64_t>(j.Int(L"size"));
            p.requiresAdmin = j.Bool(L"requiresAdmin", true);
            p.success = Codes(j.Get(L"successExitCodes"));
            p.reboot = Codes(j.Get(L"rebootExitCodes"));
            if (const Json* s = j.Get(L"signers"))
            {
                for (const auto& x : s->items)
                {
                    p.signers.push_back(x.text);
                }
            }

            if (const Json* d = j.Get(L"detection"))
            {
                p.matchAny = d->Str(L"match") == L"any";
                if (const Json* rules = d->Get(L"rules"))
                {
                    for (const auto& r : rules->items)
                    {
                        Rule rule;
                        rule.type = r.Str(L"type");
                        rule.hive = r.Str(L"hive");
                        rule.view = r.Str(L"view");
                        rule.key = r.Str(L"key");
                        rule.value = r.Str(L"value");
                        rule.op = r.Str(L"op");
                        rule.data = r.Str(L"data");
                        rule.framework = r.Str(L"framework");
                        rule.arch = r.Str(L"arch");
                        rule.packageFamily = r.Str(L"packageFamily");
                        rule.major = static_cast<int>(r.Int(L"major"));
                        rule.path = r.Str(L"path");
                        rule.productCode = r.Str(L"productCode");
                        rule.upgradeCode = r.Str(L"upgradeCode");
                        rule.minVersion = r.Str(L"minVersion");
                        rule.serviceName = r.Str(L"serviceName");
                        rule.state = r.Str(L"state");
                        rule.inf = r.Str(L"inf");
                        p.rules.push_back(std::move(rule));
                    }
                }
            }

            const bool kindOk = p.kind == L"exe" || p.kind == L"msi" || p.kind == L"msu" || p.kind == L"driver";
            if (!kindOk || (p.kind == L"driver" && (p.payload.empty() || p.files.empty())))
            {
                error = L"A prerequisite in the bundle manifest has an invalid kind.";
                return false;
            }

            if (p.id.empty() || p.fileName.empty() || (p.url.empty() && p.payload.empty()))
            {
                error = L"A prerequisite in the bundle manifest is incomplete.";
                return false;
            }

            // Defense in depth (the builder refuses this too): a download needs a pinned hash or accepted signers, else anything would run elevated.
            if (p.payload.empty() && !p.url.empty() && p.sha256.empty() && p.signers.empty())
            {
                error = L"A prerequisite in the bundle manifest is downloaded without a SHA-256 or accepted signers.";
                return false;
            }

            m.prereqs.push_back(std::move(p));
        }
    }

    return true;
}

} // namespace bs
