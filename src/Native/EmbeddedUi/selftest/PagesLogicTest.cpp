// Standalone check of the custom page logic (pages.json reader, condition evaluator, validators, argument handling).
// Build and run from src\Native\EmbeddedUi in a VS developer prompt:
//   cl /nologo /EHsc /std:c++17 /W4 /WX /utf-8 /I. selftest\PagesLogicTest.cpp PagesLogic.cpp && PagesLogicTest.exe
#include "../PagesModel.h"

#include <cstdio>
#include <cstring>

static int failures = 0;
#define CHECK(c) do { if (!(c)) { std::printf("FAIL line %d: %s\n", __LINE__, #c); failures++; } } while (0)

using namespace eui::pages;

static bool Cond(const wchar_t* cond, std::map<std::wstring, std::wstring> props, std::map<std::wstring, bool> atoms = {})
{
    CondEnv env;
    env.prop = [&props](const std::wstring& n) { auto it = props.find(n); return it == props.end() ? std::wstring() : it->second; };
    env.atoms = &atoms;
    return EvalCondition(cond, env);
}

int main()
{
    // ---- conditions
    CHECK(Cond(L"", {}));
    CHECK(Cond(L"DB_AUTH = \"SQL\"", {{L"DB_AUTH", L"SQL"}}));
    CHECK(!Cond(L"DB_AUTH = \"SQL\"", {{L"DB_AUTH", L"Windows"}}));
    CHECK(Cond(L"DB_AUTH <> \"SQL\"", {{L"DB_AUTH", L"Windows"}}));
    CHECK(Cond(L"FLAG", {{L"FLAG", L"1"}}));
    CHECK(!Cond(L"FLAG", {{L"FLAG", L""}}));
    CHECK(!Cond(L"FLAG", {{L"FLAG", L"0"}}));
    CHECK(Cond(L"FLAG", {{L"FLAG", L"yes"}}));
    CHECK(!Cond(L"NOT FLAG", {{L"FLAG", L"1"}}));
    CHECK(Cond(L"NOT FLAG", {}));
    CHECK(Cond(L"A = \"1\" AND B = \"2\"", {{L"A", L"1"}, {L"B", L"2"}}));
    CHECK(!Cond(L"A = \"1\" AND B = \"2\"", {{L"A", L"1"}, {L"B", L"3"}}));
    CHECK(Cond(L"A = \"1\" OR B = \"2\"", {{L"A", L"9"}, {L"B", L"2"}}));
    CHECK(Cond(L"(A OR B) AND NOT C", {{L"B", L"1"}}));
    CHECK(!Cond(L"(A OR B) AND NOT C", {{L"B", L"1"}, {L"C", L"1"}}));
    CHECK(Cond(L"not a and b", {{L"B", L"1"}}) == false); // property names are case sensitive: "a" and "b" are unset
    CHECK(Cond(L"PORT > 1000", {{L"PORT", L"1433"}}));
    CHECK(!Cond(L"PORT <= 1000", {{L"PORT", L"1433"}}));
    CHECK(Cond(L"PORT = 1433", {{L"PORT", L"1433"}}));
    CHECK(Cond(L"&Server=3", {}, {{L"&Server=3", true}}));
    CHECK(!Cond(L"&Server=3", {}, {{L"&Server=3", false}}));
    CHECK(Cond(L"&Server = 3 AND DB_AUTH = \"SQL\"", {{L"DB_AUTH", L"SQL"}}, {{L"&Server=3", true}}));
    CHECK(Cond(L"NOT (&Server=3)", {}, {{L"&Server=3", false}}));
    {
        bool ok = true;
        CondEnv env;
        CHECK(EvalCondition(L"A = ", env, &ok) && !ok);   // unparsable: true, flagged
        CHECK(EvalCondition(L"A = \"x", env, &ok) && !ok);
        CHECK(EvalCondition(L"(A", env, &ok) && !ok);
        CHECK(EvalCondition(L"A", env, &ok) == false && ok);
    }
    {
        std::set<std::wstring> ids, atoms;
        CollectCondition(L"&Server=3 AND DB_AUTH = \"SQL\" OR NOT ABC", ids, atoms);
        CHECK(ids.count(L"DB_AUTH") == 1 && ids.count(L"ABC") == 1 && ids.size() == 2);
        CHECK(atoms.count(L"&Server=3") == 1 && atoms.size() == 1);
    }

    // ---- validation
    Field text;
    text.type = FieldType::Text;
    text.required = true;
    CHECK(Validate(text, L"") == Problem::Required);
    CHECK(Validate(text, L"x") == Problem::None);
    text.required = false;
    CHECK(Validate(text, L"") == Problem::None);
    text.pattern = L"^[a-z]+$";
    CHECK(Validate(text, L"abc") == Problem::None);
    CHECK(Validate(text, L"ab1") == Problem::Pattern);
    text.pattern = L"(?<n>x)"; // not ECMAScript: must not block
    CHECK(Validate(text, L"anything") == Problem::None);

    Field num;
    num.type = FieldType::Number;
    num.hasMin = num.hasMax = true;
    num.min = 5;
    num.max = 10;
    CHECK(Validate(num, L"7") == Problem::None);
    CHECK(Validate(num, L"4") == Problem::NumberRange);
    CHECK(Validate(num, L"11") == Problem::NumberRange);
    CHECK(Validate(num, L"7x") == Problem::NotNumber);
    CHECK(Validate(num, L"") == Problem::None);

    Field port;
    port.type = FieldType::Port;
    CHECK(Validate(port, L"1") == Problem::None);
    CHECK(Validate(port, L"65535") == Problem::None);
    CHECK(Validate(port, L"0") == Problem::Port);
    CHECK(Validate(port, L"65536") == Problem::Port);
    CHECK(Validate(port, L"-5") == Problem::Port);
    CHECK(Validate(port, L"abc") == Problem::Port);

    Field mail;
    mail.type = FieldType::Email;
    CHECK(Validate(mail, L"a@b.co") == Problem::None);
    CHECK(Validate(mail, L"a@b") == Problem::Email);
    CHECK(Validate(mail, L"@b.co") == Problem::Email);
    CHECK(Validate(mail, L"a b@c.de") == Problem::Email);
    CHECK(Validate(mail, L"a@@c.de") == Problem::Email);

    Field url;
    url.type = FieldType::Url;
    CHECK(Validate(url, L"https://example.com/x?y=1") == Problem::None);
    CHECK(Validate(url, L"example.com") == Problem::Url);
    CHECK(Validate(url, L"https://") == Problem::Url);
    CHECK(Validate(url, L"http://a b") == Problem::Url);

    Field box;
    box.type = FieldType::Checkbox;
    box.required = true;
    CHECK(Validate(box, L"") == Problem::Required);
    CHECK(Validate(box, L"1") == Problem::None);

    // ---- arguments
    {
        auto parts = SplitArguments(L"Server=[DB_SERVER],[DB_PORT];User=[DB_USER];Password=[DB_PASS];Auth=[DB_AUTH]");
        CHECK(parts.size() == 4);
        CHECK(parts[0].name == L"Server" && parts[0].value == L"[DB_SERVER],[DB_PORT]");
        auto plain = SplitArguments(L"https://x.test/a");
        CHECK(plain.size() == 1 && plain[0].name.empty() && plain[0].value == L"https://x.test/a");
        auto expanded = ExpandReferences(L"[A]:[B] [\\[]x[\\]]", [](const std::wstring& n) { return n == L"A" ? std::wstring(L"1;2=3") : std::wstring(L"b"); });
        CHECK(expanded == L"1;2=3:b [x]");
    }

    // ---- pages.json
    {
        const char* json = u8R"({"version":1,"pages":[{"id":"database","title":"Datenbank ä","description":"d","when":"&Server=3",
          "fields":[{"id":"DB_SERVER","label":"Server","type":"text","default":"localhost","required":true},
                    {"id":"DB_AUTH","label":"Auth","type":"choice","options":["Windows","SQL"],"default":"Windows"},
                    {"id":"DB_PASS","label":"Pass","type":"password","when":"DB_AUTH = \"SQL\""},
                    {"id":"DB_PORT","label":"Port","type":"port","default":"1433","min":1,"max":65535,"hint":"h"}],
          "actions":[{"label":"Test","run":"test-sql","arguments":"Server=[DB_SERVER]"}]}]})";
        Model m;
        CHECK(ParseModel(json, m));
        CHECK(m.pages.size() == 1 && m.pages[0].fields.size() == 4 && m.pages[0].actions.size() == 1);
        CHECK(m.pages[0].id == L"database" && m.pages[0].when == L"&Server=3");
        CHECK(m.pages[0].title == L"Datenbank ä");
        CHECK(m.pages[0].fields[1].type == FieldType::Choice && m.pages[0].fields[1].options.size() == 2);
        CHECK(m.pages[0].fields[0].required && m.pages[0].fields[0].def == L"localhost");
        CHECK(m.pages[0].fields[3].hasMin && m.pages[0].fields[3].max == 65535);
        CHECK(m.pages[0].actions[0].run == L"test-sql");
        Model bad;
        CHECK(!ParseModel("{\"version\":2,\"pages\":[]}", bad));
        CHECK(!ParseModel("{\"version\":1,\"pages\":[{\"id\":\"a\",\"fields\":[{\"id\":\"X\",\"type\":\"nope\"}]}]}", bad));
        CHECK(!ParseModel("not json", bad));
        CHECK(!ParseModel("", bad) && bad.Empty());
        const char* withBom = "\xEF\xBB\xBF{\"version\":1,\"pages\":[]}";
        CHECK(ParseModel(withBom, bad) && bad.Empty());
    }

    // ---- trustServerCertificate is an explicit per-action opt in (default: validate the server certificate)
    {
        Model m;
        CHECK(ParseModel(u8R"({"version":1,"pages":[{"id":"p","fields":[{"id":"X","type":"text"}],
          "actions":[{"label":"a","run":"test-sql"},{"label":"b","run":"test-sql","trustServerCertificate":true},
                     {"label":"c","run":"test-sql","trustServerCertificate":"yes"}]}]})", m));
        CHECK(m.pages.size() == 1 && m.pages[0].actions.size() == 3);
        CHECK(!m.pages[0].actions[0].trustServerCertificate);
        CHECK(m.pages[0].actions[1].trustServerCertificate);
        CHECK(!m.pages[0].actions[2].trustServerCertificate); // only a JSON true counts
    }

    // ---- JSON unicode escapes: unpaired surrogates are refused, a valid pair is kept
    {
        auto parse = [](const char* title, Model& m) {
            const std::string text = std::string("{\"version\":1,\"pages\":[{\"id\":\"p\",\"title\":\"") + title + "\",\"fields\":[{\"id\":\"X\",\"type\":\"text\"}]}]}";
            return ParseModel(text, m);
        };
        Model m;
        CHECK(parse("a\\u00e9b", m) && m.pages[0].title == L"a\u00e9b");
        CHECK(parse("\\ud83d\\ude00", m) && m.pages[0].title.size() == 2 && m.pages[0].title[0] == 0xD83D && m.pages[0].title[1] == 0xDE00);
        CHECK(!parse("\\ude00", m));          // low surrogate alone
        CHECK(!parse("\\ud83d", m));          // high surrogate alone
        CHECK(!parse("\\ud83dx", m));
        CHECK(!parse("\\ud83d\\u0041", m)); // high surrogate then a normal character
        CHECK(!parse("\\u12G4", m));
    }

    // ---- patterns: very long input or pattern never reaches std::wregex (stack overflow); a pattern error does not block
    {
        Field f;
        f.type = FieldType::Text;
        f.pattern = L"^(a|b)*$";
        CHECK(Validate(f, std::wstring(100, L'a')) == Problem::None);
        CHECK(Validate(f, std::wstring(kMaxPatternInput, L'a')) == Problem::None);
        CHECK(Validate(f, std::wstring(kMaxPatternInput + 1, L'a')) == Problem::Pattern);
        CHECK(Validate(f, std::wstring(200000, L'a')) == Problem::Pattern);
        f.pattern = std::wstring(kMaxPatternLength + 1, L'a');
        CHECK(Validate(f, L"a") == Problem::Pattern);
        f.pattern = L"(unclosed";
        CHECK(Validate(f, L"abc") == Problem::None); // a pattern in syntax std::regex does not know is ignored, as before
    }

    std::printf(failures == 0 ? "OK\n" : "%d failure(s)\n", failures);
    return failures == 0 ? 0 : 1;
}
