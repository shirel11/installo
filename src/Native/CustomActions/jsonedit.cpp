// JSON file value set.
// Table InstalloJsonEdit: JsonEdit, Component_, File, Pointer (RFC 6901, for example /Logging/LogLevel/Default),
// Value, ValueType (String | Number | Boolean | Null | Json).
//
// Supported subset: standard JSON plus the two extensions appsettings.json files use, // and /* */ comments and trailing commas.
// The editor never re-serialises the document. It parses the text only to learn where each value sits, then replaces
// that one span (or inserts one new member or item), so comments, ordering, indentation and line endings stay byte for byte.
// Missing objects along the pointer are created. The pointer token "-" appends to an array. Encodings: UTF-8 (with or without BOM) and UTF-16 LE with BOM.
// Journal: the original file is copied to <idx>.bak before it is changed; rollback copies it back.
#include <cstdio>
#include <string>

#include "common.h"

namespace installo {
namespace jsonedit {

namespace {

enum class Kind { Object, Array, Scalar };

struct Member;

struct Node {
    Kind kind = Kind::Scalar;
    size_t start = 0;
    size_t end = 0;  // one past the last character
    std::vector<Member> members;
    std::vector<Node> items;
};

struct Member {
    std::string key;  // decoded, UTF-8
    size_t keyStart = 0;
    Node value;
};

[[noreturn]] void Invalid(const std::string& text, size_t position, const std::string& what) {
    size_t line = 1;
    for (size_t i = 0; i < position && i < text.size(); ++i) {
        if (text[i] == '\n') {
            ++line;
        }
    }

    Fail(L"Invalid JSON at line " + std::to_wstring(line) + L": " + FromUtf8(what) + L".");
}

bool IsNumber(const std::string& s) {
    size_t i = 0;
    if (i < s.size() && s[i] == '-') {
        ++i;
    }

    if (i >= s.size() || s[i] < '0' || s[i] > '9') {
        return false;
    }

    if (s[i] == '0') {
        ++i;
    } else {
        while (i < s.size() && s[i] >= '0' && s[i] <= '9') {
            ++i;
        }
    }

    if (i < s.size() && s[i] == '.') {
        ++i;
        const size_t digits = i;
        while (i < s.size() && s[i] >= '0' && s[i] <= '9') {
            ++i;
        }

        if (i == digits) {
            return false;
        }
    }

    if (i < s.size() && (s[i] == 'e' || s[i] == 'E')) {
        ++i;
        if (i < s.size() && (s[i] == '+' || s[i] == '-')) {
            ++i;
        }

        const size_t digits = i;
        while (i < s.size() && s[i] >= '0' && s[i] <= '9') {
            ++i;
        }

        if (i == digits) {
            return false;
        }
    }

    return i == s.size();
}

void AppendUtf8(std::string& out, unsigned long cp) {
    if (cp < 0x80) {
        out += static_cast<char>(cp);
    } else if (cp < 0x800) {
        out += static_cast<char>(0xC0 | (cp >> 6));
        out += static_cast<char>(0x80 | (cp & 0x3F));
    } else if (cp < 0x10000) {
        out += static_cast<char>(0xE0 | (cp >> 12));
        out += static_cast<char>(0x80 | ((cp >> 6) & 0x3F));
        out += static_cast<char>(0x80 | (cp & 0x3F));
    } else {
        out += static_cast<char>(0xF0 | (cp >> 18));
        out += static_cast<char>(0x80 | ((cp >> 12) & 0x3F));
        out += static_cast<char>(0x80 | ((cp >> 6) & 0x3F));
        out += static_cast<char>(0x80 | (cp & 0x3F));
    }
}

class Parser {
public:
    explicit Parser(const std::string& text) : s_(text) {}

    Node ParseDocument() {
        SkipTrivia();
        Node root = ParseValue(0);
        SkipTrivia();
        if (i_ != s_.size()) {
            Invalid(s_, i_, "unexpected text after the JSON value");
        }

        return root;
    }

private:
    void SkipTrivia() {
        while (i_ < s_.size()) {
            const char c = s_[i_];
            if (c == ' ' || c == '\t' || c == '\r' || c == '\n') {
                ++i_;
            } else if (c == '/' && i_ + 1 < s_.size() && s_[i_ + 1] == '/') {
                while (i_ < s_.size() && s_[i_] != '\n') {
                    ++i_;
                }
            } else if (c == '/' && i_ + 1 < s_.size() && s_[i_ + 1] == '*') {
                const size_t close = s_.find("*/", i_ + 2);
                if (close == std::string::npos) {
                    Invalid(s_, i_, "unterminated comment");
                }

                i_ = close + 2;
            } else {
                break;
            }
        }
    }

    Node ParseValue(int depth) {
        if (depth > 200) {
            Invalid(s_, i_, "nesting is too deep");
        }

        if (i_ >= s_.size()) {
            Invalid(s_, i_, "unexpected end of file");
        }

        Node node;
        node.start = i_;
        const char c = s_[i_];
        if (c == '{') {
            node.kind = Kind::Object;
            ++i_;
            SkipTrivia();
            while (true) {
                if (i_ < s_.size() && s_[i_] == '}') {
                    ++i_;
                    break;
                }

                if (i_ >= s_.size() || s_[i_] != '"') {
                    Invalid(s_, i_, "expected a property name in quotes");
                }

                Member member;
                member.keyStart = i_;
                member.key = ParseString();
                SkipTrivia();
                if (i_ >= s_.size() || s_[i_] != ':') {
                    Invalid(s_, i_, "expected ':' after the property name");
                }

                ++i_;
                SkipTrivia();
                member.value = ParseValue(depth + 1);
                node.members.push_back(std::move(member));
                SkipTrivia();
                if (i_ < s_.size() && s_[i_] == ',') {
                    ++i_;
                    SkipTrivia();
                    continue;
                }

                if (i_ < s_.size() && s_[i_] == '}') {
                    ++i_;
                    break;
                }

                Invalid(s_, i_, "expected ',' or '}'");
            }
        } else if (c == '[') {
            node.kind = Kind::Array;
            ++i_;
            SkipTrivia();
            while (true) {
                if (i_ < s_.size() && s_[i_] == ']') {
                    ++i_;
                    break;
                }

                node.items.push_back(ParseValue(depth + 1));
                SkipTrivia();
                if (i_ < s_.size() && s_[i_] == ',') {
                    ++i_;
                    SkipTrivia();
                    continue;
                }

                if (i_ < s_.size() && s_[i_] == ']') {
                    ++i_;
                    break;
                }

                Invalid(s_, i_, "expected ',' or ']'");
            }
        } else if (c == '"') {
            ParseString();
        } else {
            while (i_ < s_.size() && std::string(",}] \t\r\n/").find(s_[i_]) == std::string::npos) {
                ++i_;
            }

            const std::string token = s_.substr(node.start, i_ - node.start);
            if (token != "true" && token != "false" && token != "null" && !IsNumber(token)) {
                Invalid(s_, node.start, "unexpected value '" + token + "'");
            }
        }

        node.end = i_;
        return node;
    }

    // Parses a string starting at the opening quote; returns the decoded UTF-8 text.
    std::string ParseString() {
        const size_t begin = i_;
        ++i_;
        std::string out;
        while (true) {
            if (i_ >= s_.size()) {
                Invalid(s_, begin, "unterminated string");
            }

            const char c = s_[i_++];
            if (c == '"') {
                return out;
            }

            if (static_cast<unsigned char>(c) < 0x20) {
                Invalid(s_, i_ - 1, "control character in a string");
            }

            if (c != '\\') {
                out += c;
                continue;
            }

            if (i_ >= s_.size()) {
                Invalid(s_, begin, "unterminated string");
            }

            const char e = s_[i_++];
            switch (e) {
                case '"': out += '"'; break;
                case '\\': out += '\\'; break;
                case '/': out += '/'; break;
                case 'b': out += '\b'; break;
                case 'f': out += '\f'; break;
                case 'n': out += '\n'; break;
                case 'r': out += '\r'; break;
                case 't': out += '\t'; break;
                case 'u': {
                    unsigned long cp = ReadHex4();
                    if (cp >= 0xD800 && cp <= 0xDBFF) {
                        // A high surrogate must be followed by a \u low surrogate.
                        if (i_ + 1 >= s_.size() || s_[i_] != '\\' || s_[i_ + 1] != 'u') {
                            Invalid(s_, i_ - 1, "unpaired surrogate in a \\u escape");
                        }

                        i_ += 2;
                        const unsigned long low = ReadHex4();
                        if (low < 0xDC00 || low > 0xDFFF) {
                            Invalid(s_, i_ - 1, "unpaired surrogate in a \\u escape");
                        }

                        cp = 0x10000 + ((cp - 0xD800) << 10) + (low - 0xDC00);
                    } else if (cp >= 0xDC00 && cp <= 0xDFFF) {
                        Invalid(s_, i_ - 1, "unpaired surrogate in a \\u escape");
                    }

                    AppendUtf8(out, cp);
                    break;
                }
                default:
                    Invalid(s_, i_ - 1, "invalid escape sequence");
            }
        }
    }

    unsigned long ReadHex4() {
        if (i_ + 4 > s_.size()) {
            Invalid(s_, i_, "invalid \\u escape");
        }

        unsigned long value = 0;
        for (int k = 0; k < 4; ++k) {
            const char c = s_[i_++];
            value <<= 4;
            if (c >= '0' && c <= '9') {
                value |= static_cast<unsigned long>(c - '0');
            } else if (c >= 'a' && c <= 'f') {
                value |= static_cast<unsigned long>(c - 'a' + 10);
            } else if (c >= 'A' && c <= 'F') {
                value |= static_cast<unsigned long>(c - 'A' + 10);
            } else {
                Invalid(s_, i_ - 1, "invalid \\u escape");
            }
        }

        return value;
    }

    const std::string& s_;
    size_t i_ = 0;
};

std::string Quote(const std::string& utf8) {
    std::string out = "\"";
    for (const char c : utf8) {
        switch (c) {
            case '"': out += "\\\""; break;
            case '\\': out += "\\\\"; break;
            case '\b': out += "\\b"; break;
            case '\f': out += "\\f"; break;
            case '\n': out += "\\n"; break;
            case '\r': out += "\\r"; break;
            case '\t': out += "\\t"; break;
            default:
                if (static_cast<unsigned char>(c) < 0x20) {
                    char buffer[8];
                    sprintf_s(buffer, "\\u%04x", static_cast<unsigned>(static_cast<unsigned char>(c)));
                    out += buffer;
                } else {
                    out += c;
                }
        }
    }

    return out + "\"";
}

std::string Lower(std::string s) {
    for (char& c : s) {
        if (c >= 'A' && c <= 'Z') {
            c = static_cast<char>(c - 'A' + 'a');
        }
    }

    return s;
}

std::string TrimAscii(const std::string& s) {
    const size_t begin = s.find_first_not_of(" \t\r\n");
    if (begin == std::string::npos) {
        return "";
    }

    return s.substr(begin, s.find_last_not_of(" \t\r\n") - begin + 1);
}

std::string BuildValue(const std::string& valueType, const std::string& value) {
    const std::string type = valueType.empty() ? "string" : Lower(valueType);
    if (type == "string") {
        return Quote(value);
    }

    const std::string trimmed = TrimAscii(value);
    if (type == "number") {
        if (!IsNumber(trimmed)) {
            Fail(L"'" + FromUtf8(trimmed) + L"' is not a valid JSON number.");
        }

        return trimmed;
    }

    if (type == "boolean") {
        const std::string b = Lower(trimmed);
        if (b != "true" && b != "false") {
            Fail(L"'" + FromUtf8(trimmed) + L"' is not a valid JSON boolean (use true or false).");
        }

        return b;
    }

    if (type == "null") {
        return "null";
    }

    if (type == "json") {
        Parser(trimmed).ParseDocument();  // validates
        return trimmed;
    }

    Fail(L"Unknown JSON value type '" + FromUtf8(valueType) + L"' (use String, Number, Boolean, Null or Json).");
}

std::vector<std::string> ParsePointer(const std::string& pointer) {
    if (pointer.empty() || pointer[0] != '/') {
        Fail(L"The JSON pointer '" + FromUtf8(pointer) + L"' must start with '/'.");
    }

    std::vector<std::string> tokens;
    size_t pos = 1;
    while (true) {
        const size_t next = pointer.find('/', pos);
        std::string raw = pointer.substr(pos, next == std::string::npos ? std::string::npos : next - pos);
        std::string token;
        for (size_t i = 0; i < raw.size(); ++i) {
            if (raw[i] == '~' && i + 1 < raw.size() && raw[i + 1] == '1') {
                token += '/';
                ++i;
            } else if (raw[i] == '~' && i + 1 < raw.size() && raw[i + 1] == '0') {
                token += '~';
                ++i;
            } else {
                token += raw[i];
            }
        }

        tokens.push_back(token);
        if (next == std::string::npos) {
            break;
        }

        pos = next + 1;
    }

    return tokens;
}

struct Layout {
    std::string newline;
    std::string unit;
    bool pretty;
};

Layout DetectLayout(const std::string& text) {
    Layout layout;
    layout.pretty = text.find('\n') != std::string::npos;
    layout.newline = text.find("\r\n") != std::string::npos ? "\r\n" : "\n";
    layout.unit = "  ";
    size_t pos = 0;
    while (pos < text.size()) {
        const size_t eol = text.find('\n', pos);
        const size_t lineEnd = eol == std::string::npos ? text.size() : eol;
        size_t n = 0;
        while (pos + n < lineEnd && (text[pos + n] == ' ' || text[pos + n] == '\t')) {
            ++n;
        }

        if (n > 0 && pos + n < lineEnd) {
            layout.unit = text[pos] == '\t' ? "\t" : std::string(n, ' ');
            break;
        }

        pos = lineEnd + 1;
    }

    return layout;
}

std::string LineIndent(const std::string& text, size_t position) {
    const size_t nl = position == 0 ? std::string::npos : text.rfind('\n', position - 1);
    const size_t begin = nl == std::string::npos ? 0 : nl + 1;
    size_t end = begin;
    while (end < text.size() && (text[end] == ' ' || text[end] == '\t')) {
        ++end;
    }

    return text.substr(begin, end - begin);
}

std::string BuildNested(const std::vector<std::string>& tokens, size_t from, const std::string& value, const std::string& indent, const Layout& layout) {
    if (from >= tokens.size()) {
        return value;
    }

    const std::string inner = indent + layout.unit;
    if (layout.pretty) {
        return "{" + layout.newline + inner + Quote(tokens[from]) + ": " + BuildNested(tokens, from + 1, value, inner, layout) + layout.newline + indent + "}";
    }

    return "{" + Quote(tokens[from]) + ":" + BuildNested(tokens, from + 1, value, indent, layout) + "}";
}

template <typename MakeItem>
void InsertItem(std::string& text, const Node& container, const Layout& layout, MakeItem makeItem) {
    const bool isObject = container.kind == Kind::Object;
    const size_t count = isObject ? container.members.size() : container.items.size();
    const std::string baseIndent = LineIndent(text, container.start);
    if (count == 0) {
        if (layout.pretty) {
            const std::string childIndent = baseIndent + layout.unit;
            text.replace(container.start + 1, container.end - container.start - 2,
                         layout.newline + childIndent + makeItem(childIndent) + layout.newline + baseIndent);
        } else {
            text.replace(container.start + 1, container.end - container.start - 2, makeItem(""));
        }

        return;
    }

    const size_t firstStart = isObject ? container.members.front().keyStart : container.items.front().start;
    const size_t lastEnd = isObject ? container.members.back().value.end : container.items.back().end;
    const bool multiline = text.substr(container.start, firstStart - container.start).find('\n') != std::string::npos;
    const std::string childIndent = multiline ? LineIndent(text, firstStart) : "";
    const std::string separator = multiline ? layout.newline + childIndent : (text[container.start + 1] == ' ' ? " " : "");

    // Skip whitespace and comments after the last child to see whether a trailing comma exists.
    size_t probe = lastEnd;
    while (probe < container.end) {
        const char c = text[probe];
        if (c == ' ' || c == '\t' || c == '\r' || c == '\n') {
            ++probe;
        } else if (c == '/' && probe + 1 < container.end && text[probe + 1] == '/') {
            while (probe < container.end && text[probe] != '\n') {
                ++probe;
            }
        } else if (c == '/' && probe + 1 < container.end && text[probe + 1] == '*') {
            probe = text.find("*/", probe + 2) + 2;
        } else {
            break;
        }
    }

    if (probe < container.end && text[probe] == ',') {
        text.insert(probe + 1, separator + makeItem(childIndent));
    } else {
        text.insert(lastEnd, "," + separator + makeItem(childIndent));
    }
}

bool ParseIndex(const std::string& token, size_t& index) {
    if (token.empty() || token.size() > 9 || token.find_first_not_of("0123456789") != std::string::npos) {
        return false;
    }

    index = static_cast<size_t>(std::stoul(token));
    return true;
}

}  // namespace

std::string SetValue(const std::string& text, const std::string& pointer, const std::string& valueType, const std::string& value) {
    const std::string newValue = BuildValue(valueType, value);
    const std::vector<std::string> tokens = ParsePointer(pointer);
    const Node root = Parser(text).ParseDocument();
    const Layout layout = DetectLayout(text);
    std::string result = text;

    const Node* current = &root;
    for (size_t k = 0; k < tokens.size(); ++k) {
        const std::string& token = tokens[k];
        const bool last = k + 1 == tokens.size();
        if (current->kind == Kind::Object) {
            const Member* found = nullptr;
            for (const Member& m : current->members) {
                if (m.key == token) {
                    found = &m;
                    break;
                }
            }

            if (found != nullptr) {
                current = &found->value;
                continue;
            }

            InsertItem(result, *current, layout, [&](const std::string& indent) {
                return Quote(token) + (layout.pretty ? ": " : ":") + BuildNested(tokens, k + 1, newValue, indent, layout);
            });
            return result;
        }

        if (current->kind == Kind::Array) {
            if (token == "-") {
                if (!last) {
                    Fail(L"The JSON pointer '" + FromUtf8(pointer) + L"' uses '-' (append) before its last segment.");
                }

                InsertItem(result, *current, layout, [&](const std::string&) { return newValue; });
                return result;
            }

            size_t index = 0;
            if (!ParseIndex(token, index) || index >= current->items.size()) {
                Fail(L"The array index '" + FromUtf8(token) + L"' in the JSON pointer '" + FromUtf8(pointer) + L"' does not exist.");
            }

            current = &current->items[index];
            continue;
        }

        Fail(L"The JSON pointer '" + FromUtf8(pointer) + L"' goes through a value that is not an object or array (at '" + FromUtf8(token) + L"').");
    }

    result.replace(current->start, current->end - current->start, newValue);
    return result;
}

namespace {

void Apply(MSIHANDLE h, const Record& r) {
    if (r.Get(L"Op") != L"install") {
        return;
    }

    const std::wstring file = r.Require(L"File");
    EditFile(file, r.Require(L"Pointer"), ToUtf8(r.Get(L"ValueType")), ToUtf8(r.Get(L"Value")), journal::PathFor(r, L"bak"), true);
    LogInfo(h, L"JSON value set in '" + file + L"' at " + r.Get(L"Pointer"));
}

void Undo(MSIHANDLE h, const Record& r) {
    const std::wstring backup = journal::PathFor(r, L"bak");
    std::string original;
    if (!journal::Read(backup, original)) {
        return;
    }

    // Restore through a verified handle: the target must pass the same checks as for the edit.
    const std::wstring file = r.Require(L"File");
    VerifiedFile::Open(file, true).Replace(original);
    LogInfo(h, L"rollback: restored '" + file + L"'");
}

}  // namespace

void EditFile(const std::wstring& file, const std::wstring& pointer, const std::string& valueType, const std::string& value,
              const std::wstring& backup, bool requireProtectedFolder) {
    // One handle for check, backup, read and write: the file cannot be swapped for a link in between.
    const VerifiedFile target = VerifiedFile::Open(file, requireProtectedFolder);
    const std::string bytes = target.ReadAll();
    WriteAllBytes(backup, bytes);

    bool utf16 = false;
    bool utf8Bom = false;
    std::string text;
    if (bytes.size() >= 2 && static_cast<unsigned char>(bytes[0]) == 0xFF && static_cast<unsigned char>(bytes[1]) == 0xFE) {
        utf16 = true;
        text = ToUtf8(std::wstring(reinterpret_cast<const wchar_t*>(bytes.data() + 2), (bytes.size() - 2) / sizeof(wchar_t)));
    } else if (bytes.size() >= 2 && static_cast<unsigned char>(bytes[0]) == 0xFE && static_cast<unsigned char>(bytes[1]) == 0xFF) {
        Fail(L"The JSON file '" + file + L"' is UTF-16 big endian, which is not supported.");
    } else if (bytes.size() >= 3 && static_cast<unsigned char>(bytes[0]) == 0xEF && static_cast<unsigned char>(bytes[1]) == 0xBB &&
               static_cast<unsigned char>(bytes[2]) == 0xBF) {
        utf8Bom = true;
        text = bytes.substr(3);
    } else {
        text = bytes;
    }

    std::string updated;
    try {
        updated = SetValue(text, ToUtf8(pointer), valueType, value);
    } catch (const Error& e) {
        Fail(L"'" + file + L"': " + e.message);
    }

    if (updated != text) {
        std::string output;
        if (utf16) {
            const std::wstring wide = FromUtf8(updated);
            output = std::string("\xFF\xFE", 2) + std::string(reinterpret_cast<const char*>(wide.data()), wide.size() * sizeof(wchar_t));
        } else {
            output = (utf8Bom ? std::string("\xEF\xBB\xBF", 3) : std::string()) + updated;
        }

        target.Replace(output);
    }
}

UINT Schedule(MSIHANDLE h) {
    const ScheduleSpec spec{
        L"JsonEdit", L"InstalloJsonEdit", {L"JsonEdit", L"Component_", L"File", L"Pointer", L"Value", L"ValueType"},
        L"InstalloJsonEditExec", L"InstalloJsonEditRollback", true};
    return RunSchedule(h, spec);
}

UINT Execute(MSIHANDLE h) { return RunExecute(h, L"JsonEdit", Apply); }
UINT Rollback(MSIHANDLE h) { return RunRollback(h, L"JsonEdit", Undo); }

}  // namespace jsonedit
}  // namespace installo
