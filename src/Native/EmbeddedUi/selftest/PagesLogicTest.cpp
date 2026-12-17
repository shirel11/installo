// Standalone check of the custom page logic (pages.json reader, condition evaluator, validators, argument handling).
// Build and run from src\Native\EmbeddedUi in a VS developer prompt:
//   cl /nologo /EHsc /std:c++17 /W4 /WX /utf-8 /I. selftest\PagesLogicTest.cpp PagesLogic.cpp && PagesLogicTest.exe
#include "../PagesModel.h"

#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>

#include <cstdio>
#include <cstdlib>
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
    std::setvbuf(stdout, nullptr, _IONBF, 0); // a crash must not swallow the FAIL lines printed before it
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
        CHECK(!ParseModel("{\"version\":5,\"pages\":[]}", bad));
        CHECK(!ParseModel("{\"version\":1,\"pages\":[{\"id\":\"a\",\"fields\":[{\"id\":\"X\",\"type\":\"nope\"}]}]}", bad));
        CHECK(!ParseModel("not json", bad));
        CHECK(!ParseModel("", bad) && bad.Empty());
        const char* withBom = "\xEF\xBB\xBF{\"version\":1,\"pages\":[]}";
        CHECK(ParseModel(withBom, bad) && bad.Empty());
    }

    // ---- ${text:key} references are resolved while the JSON is read (quotes and newlines in the text are escaped)
    {
        Model m;
        const auto lookup = [](const std::wstring& key, std::wstring& value) {
            if (key == L"greeting") { value = L"Say \"hi\"\nthere"; return true; }
            if (key == L"label") { value = L"Name"; return true; }
            return false;
        };
        CHECK(ParseModel(u8R"({"version":1,"pages":[{"id":"p","title":"${text:greeting} [ProductName]","fields":[{"id":"X","label":"${text: label }","type":"text","hint":"${text:nope}"}]}]})", m, lookup));
        CHECK(m.pages[0].title == L"Say \"hi\"\nthere [ProductName]");
        CHECK(m.pages[0].fields[0].label == L"Name");
        CHECK(m.pages[0].fields[0].hint == L"nope");
        Model plain;
        CHECK(ParseModel(u8R"({"version":1,"pages":[{"id":"p","title":"${text:greeting}","fields":[{"id":"X","type":"text"}]}]})", plain));
        CHECK(plain.pages[0].title == L"${text:greeting}");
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


    // ---- version 2: blocks and screens
    {
        const char* json = u8R"JSON({"version":2,"pages":[
          {"id":"database","title":"Database","description":"d","when":"",
           "blocks":[
             {"kind":"text","text":"Enter [ProductName] data","style":"heading","when":"A = 1"},
             {"kind":"field","field":{"id":"DB_SERVER","label":"Server","type":"text","default":"localhost","required":true}},
             {"kind":"image","image":"img0","height":120,"align":"center"},
             {"kind":"link","text":"Help","url":"https://example.com/help"},
             {"kind":"action","action":{"label":"Test","run":"test-sql","arguments":"Server=[DB_SERVER]"}},
             {"kind":"group","text":"Sign in","blocks":[
                {"kind":"field","field":{"id":"DB_USER","type":"text","when":"DB_AUTH = \"SQL\""}},
                {"kind":"spacer","size":"large"}]},
             {"kind":"columns","columns":[
                [{"kind":"field","field":{"id":"C1","type":"checkbox"}}],
                [{"kind":"text","text":"right","style":"note"},{"kind":"spacer"}],
                [{"kind":"spacer","size":"medium"}]]}]},
          {"id":"simple","title":"Simple","fields":[{"id":"X","type":"text"}],"actions":[{"label":"t","run":"test-port"}]}],
          "screens":{
            "welcome":{"title":"Hello","description":"Desc","hidden":true,"blocks":[{"kind":"part","part":"upgradeNotice"},{"kind":"text","text":"hi"}]},
            "license":{"blocks":[{"kind":"part","part":"licenseText"},{"kind":"part","part":"licenseAccept"}]},
            "folder":{"hidden":false},
            "finish":{"blocks":[{"kind":"part","part":"resultMessage"},{"kind":"part","part":"launchApp"}]}}})JSON";
        Model m;
        CHECK(ParseModel(json, m));
        CHECK(m.pages.size() == 2);
        const PageDef& page = m.pages[0];
        CHECK(page.UsesBlocks() && page.fields.empty() && page.blocks.size() == 7);
        CHECK(page.blocks[0].kind == BlockKind::Text && page.blocks[0].style == TextStyle::Heading && page.blocks[0].when == L"A = 1");
        CHECK(page.blocks[1].kind == BlockKind::Field && page.blocks[1].field.id == L"DB_SERVER" && page.blocks[1].field.required);
        CHECK(page.blocks[1].field.label == L"Server" && page.blocks[1].field.def == L"localhost");
        CHECK(page.blocks[2].kind == BlockKind::Image && page.blocks[2].image == L"img0" && page.blocks[2].height == 120 && page.blocks[2].align == Align::Center);
        CHECK(page.blocks[3].kind == BlockKind::Link && page.blocks[3].text == L"Help" && page.blocks[3].url == L"https://example.com/help");
        CHECK(page.blocks[4].kind == BlockKind::Action && page.blocks[4].action.run == L"test-sql");
        CHECK(page.blocks[5].kind == BlockKind::Group && page.blocks[5].text == L"Sign in" && page.blocks[5].blocks.size() == 2);
        CHECK(page.blocks[5].blocks[0].field.id == L"DB_USER" && page.blocks[5].blocks[0].field.label == L"DB_USER");
        CHECK(page.blocks[5].blocks[1].kind == BlockKind::Spacer && page.blocks[5].blocks[1].size == SpacerSize::Large);
        CHECK(page.blocks[6].kind == BlockKind::Columns && page.blocks[6].columns.size() == 3);
        CHECK(page.blocks[6].columns[0][0].field.type == FieldType::Checkbox);
        CHECK(page.blocks[6].columns[1][0].style == TextStyle::Note && page.blocks[6].columns[1][1].size == SpacerSize::Small);
        CHECK(page.blocks[6].columns[2][0].size == SpacerSize::Medium);
        // the page written with fields is read as in version 1
        CHECK(!m.pages[1].UsesBlocks() && m.pages[1].fields.size() == 1 && m.pages[1].actions.size() == 1);
        // screens
        CHECK(!m.Empty());
        const ScreenDef* welcome = m.Screen(ScreenId::Welcome);
        CHECK(welcome && welcome->hasTitle && welcome->title == L"Hello" && welcome->hasDescription && welcome->hidden && welcome->blocks.size() == 2);
        CHECK(welcome->blocks[0].kind == BlockKind::Part && welcome->blocks[0].part == PartKind::UpgradeNotice);
        const ScreenDef* folder = m.Screen(ScreenId::Folder);
        CHECK(folder && !folder->hasTitle && !folder->hidden && folder->blocks.empty());
        CHECK(m.Screen(ScreenId::Finish) && m.Screen(ScreenId::Finish)->blocks[1].part == PartKind::LaunchApp);
        CHECK(!m.Screen(ScreenId::Ready) && !m.Screen(ScreenId::Fail) && !m.Screen(ScreenId::Cancel));
        // fields of every page and block, in order
        const std::vector<const Field*> all = AllFields(m);
        CHECK(all.size() == 4 && all[0]->id == L"DB_SERVER" && all[1]->id == L"DB_USER" && all[2]->id == L"C1" && all[3]->id == L"X");
        // references: conditions and [PROPERTY] in texts and in action arguments
        std::set<std::wstring> ids, atoms;
        CollectModelReferences(m, ids, atoms);
        CHECK(ids.count(L"A") == 1 && ids.count(L"DB_AUTH") == 1 && ids.count(L"ProductName") == 1 && ids.count(L"DB_SERVER") == 1);
    }

    // ---- version 2: a version 1 file still ignores blocks and screens, an empty version 2 file is valid
    {
        Model m;
        CHECK(ParseModel(u8R"({"version":1,"pages":[{"id":"p","fields":[{"id":"X","type":"text"}],"blocks":[{"kind":"nope"}]}],"screens":{"nope":{}}})", m));
        CHECK(m.pages.size() == 1 && !m.pages[0].UsesBlocks() && m.Screen(ScreenId::Welcome) == nullptr);
        CHECK(ParseModel(u8R"({"version":2,"pages":[],"screens":{"ready":{"hidden":true}}})", m));
        CHECK(m.pages.empty() && !m.Empty() && m.Screen(ScreenId::Ready)->hidden);
        CHECK(ParseModel(u8R"({"version":2,"pages":[]})", m) && m.Empty());
    }

    // ---- version 2: malformed input is rejected
    {
        const auto page = [](const std::string& blocks) { return std::string(u8R"({"version":2,"pages":[{"id":"p","blocks":)") + blocks + "}]}"; };
        Model m;
        CHECK(ParseModel(page(u8R"J([{"kind":"text","text":"x"}])J"), m));
        CHECK(!ParseModel(page("[]"), m));                                                              // no block
        CHECK(!ParseModel(page(u8R"J([{"kind":"nope"}])J"), m));                                           // unknown kind
        CHECK(!ParseModel(page(u8R"J([{"text":"x"}])J"), m));                                              // no kind
        CHECK(!ParseModel(page(u8R"J(["text"])J"), m));                                                    // block is not an object
        CHECK(!ParseModel(page(u8R"J([{"kind":"text","text":"x","style":"huge"}])J"), m));
        CHECK(!ParseModel(page(u8R"J([{"kind":"field"}])J"), m));                                          // no field
        CHECK(!ParseModel(page(u8R"J([{"kind":"field","field":{"id":"X","type":"nope"}}])J"), m));
        CHECK(!ParseModel(page(u8R"J([{"kind":"action","action":{"label":"a"}}])J"), m));                  // no run
        CHECK(!ParseModel(page(u8R"J([{"kind":"image","image":""}])J"), m));
        CHECK(!ParseModel(page(u8R"J([{"kind":"image","image":"img0","align":"left"}])J"), m));
        CHECK(!ParseModel(page(u8R"J([{"kind":"link","text":"a","url":"http://example.com"}])J"), m));     // only https
        CHECK(!ParseModel(page(u8R"J([{"kind":"link","text":"a","url":"javascript:alert(1)"}])J"), m));
        CHECK(!ParseModel(page(u8R"J([{"kind":"link","text":"","url":"https://example.com"}])J"), m));
        CHECK(!ParseModel(page(u8R"J([{"kind":"group","text":"g","blocks":[]}])J"), m));
        CHECK(!ParseModel(page(u8R"J([{"kind":"group","text":"g"}])J"), m));
        CHECK(!ParseModel(page(u8R"J([{"kind":"columns","columns":[[{"kind":"text","text":"a"}]]}])J"), m)); // one column
        CHECK(!ParseModel(page(u8R"J([{"kind":"columns","columns":[[],[],[],[]]}])J"), m));                 // four columns
        CHECK(!ParseModel(page(u8R"J([{"kind":"columns","columns":[[{"kind":"columns","columns":[[],[]]}],[]]}])J"), m)); // nested
        CHECK(!ParseModel(page(u8R"J([{"kind":"spacer","size":"huge"}])J"), m));
        CHECK(!ParseModel(page(u8R"J([{"kind":"part","part":"nope"}])J"), m));
        // too deep
        CHECK(!ParseModel(page(u8R"J([{"kind":"group","blocks":[{"kind":"group","blocks":[{"kind":"group","blocks":[{"kind":"group","blocks":[{"kind":"group","blocks":[{"kind":"group","blocks":[{"kind":"group","blocks":[{"kind":"text","text":"x"}]}]}]}]}]}]}])J"), m));
        // fields and blocks together, unknown screen
        CHECK(!ParseModel(u8R"({"version":2,"pages":[{"id":"p","fields":[{"id":"X","type":"text"}],"blocks":[{"kind":"text","text":"x"}]}]})", m));
        CHECK(!ParseModel(u8R"({"version":2,"pages":[{"id":"p"}]})", m));
        CHECK(!ParseModel(u8R"({"version":2,"pages":[],"screens":{"nope":{}}})", m));
        CHECK(!ParseModel(u8R"({"version":2,"pages":[],"screens":{"welcome":{"blocks":[{"kind":"nope"}]}}})", m));
        CHECK(!ParseModel(u8R"({"version":2,"pages":[],"screens":[]})", m));
        CHECK(m.Empty());
    }

    // ---- IsolateLtr keeps a closing square bracket inside its run
    {
        const std::wstring r = IsolateLtr(L"\x05D1\x05D3\x05D9\x05E7\x05D4 [TOOLKIT_PATH] \x05E1\x05D9\x05D5\x05DD");
        CHECK(r.find(L"\x202ATOOLKIT_PATH]\x202C") != std::wstring::npos || r.find(L"\x202A[TOOLKIT_PATH]\x202C") != std::wstring::npos);
    }

    // ---- the welcome hero as parts (logo, title, subtitle, hint) and the launch definition
    {
        Model m;
        CHECK(ParseModel(u8R"J({"version":2,"pages":[],"launch":{"checked":false,"text":"Open the app","when":"A = 1"},"screens":{
            "welcome":{"blocks":[{"kind":"part","part":"logo"},{"kind":"part","part":"title"},{"kind":"field","field":{"id":"F1","type":"checkbox"}},
                                 {"kind":"part","part":"subtitle"},{"kind":"part","part":"hint"}]},
            "ready":{"blocks":[{"kind":"part","part":"summary"}]}}})J", m));
        CHECK(m.launch.present && !m.launch.checked && m.launch.text == L"Open the app" && m.launch.when == L"A = 1" && !m.Empty());
        const ScreenDef* welcome = m.Screen(ScreenId::Welcome);
        CHECK(welcome && welcome->blocks.size() == 5 && welcome->blocks[1].part == PartKind::Title && welcome->blocks[4].part == PartKind::Hint);
        CHECK(ScreenLayoutUsable(ScreenId::Welcome, *welcome) && HasHeroPart(welcome->blocks));
        CHECK(!HasHeroPart(m.Screen(ScreenId::Ready)->blocks));
        CHECK(PartBelongsTo(PartKind::Hint, ScreenId::Welcome) && !PartBelongsTo(PartKind::Hint, ScreenId::Ready));
        // a hero part on another screen makes the layout unusable (the built in screen stays)
        ScreenDef ready = *m.Screen(ScreenId::Ready);
        ready.blocks[0].part = PartKind::Title;
        CHECK(!ScreenLayoutUsable(ScreenId::Ready, ready));
        // a launch object with only "present": ticked by default, no own text or condition
        CHECK(ParseModel(u8R"J({"version":2,"pages":[],"launch":{}})J", m) && m.launch.present && m.launch.checked && m.launch.text.empty() && m.launch.when.empty());
        std::set<std::wstring> ids, atoms;
        CHECK(ParseModel(u8R"J({"version":2,"pages":[],"launch":{"when":"OPEN_APP = 1","text":"Open [ProductName]"}})J", m));
        CollectModelReferences(m, ids, atoms);
        CHECK(ids.count(L"OPEN_APP") == 1 && ids.count(L"ProductName") == 1);
        // a version 1 file has no launch definition
        CHECK(ParseModel(u8R"J({"version":1,"pages":[{"id":"p","fields":[{"id":"X","type":"text"}]}],"launch":{"checked":false}})J", m) && !m.launch.present);
    }

    // ---- block layout of fields: a field with nothing to say under it takes no message line, the others keep theirs (checked by the preview tests)
    {
        Block cb;
        cb.kind = BlockKind::Field;
        cb.field.type = FieldType::Checkbox;
        std::vector<Block> list(3, cb);
        LayoutHooks hooks;
        hooks.visible = [](const Block&) { return true; };
        hooks.height = [](const Block&, float) { return 28.0f; };
        float total = 0;
        const std::vector<Placed> placed = LayoutBlocks(list, 500.0f, hooks, total);
        CHECK(placed.size() == 3 && placed[1].y == 28.0f + kBlockGap && placed[2].y == 2 * (28.0f + kBlockGap) && total == 3 * 28.0f + 2 * kBlockGap);
    }

    // ---- standard screens: which block layouts replace the built in screen
    {
        const auto screen = [](std::vector<PartKind> parts)
        {
            ScreenDef def;
            def.present = true;
            for (PartKind p : parts)
            {
                Block b;
                b.kind = BlockKind::Part;
                b.part = p;
                def.blocks.push_back(b);
            }

            return def;
        };
        CHECK(!ScreenLayoutUsable(ScreenId::Welcome, ScreenDef{}));                                   // no blocks: built in layout
        CHECK(ScreenLayoutUsable(ScreenId::Welcome, screen({PartKind::UpgradeNotice})));
        CHECK(ScreenLayoutUsable(ScreenId::Ready, screen({PartKind::Summary})));
        CHECK(!ScreenLayoutUsable(ScreenId::Welcome, screen({PartKind::Summary})));                    // a part of another screen
        CHECK(ScreenLayoutUsable(ScreenId::License, screen({PartKind::LicenseText, PartKind::LicenseAccept})));
        CHECK(!ScreenLayoutUsable(ScreenId::License, screen({PartKind::LicenseText})));                // required part missing
        CHECK(!ScreenLayoutUsable(ScreenId::Folder, screen({PartKind::DiskSpace})));
        CHECK(ScreenLayoutUsable(ScreenId::Folder, screen({PartKind::DiskSpace, PartKind::FolderPicker})));
        CHECK(!ScreenLayoutUsable(ScreenId::Progress, screen({PartKind::ProgressStatus})));
        CHECK(ScreenLayoutUsable(ScreenId::Progress, screen({PartKind::ProgressBar})));
        CHECK(ScreenLayoutUsable(ScreenId::Maint, screen({PartKind::MaintenanceOptions})));
        CHECK(ScreenLayoutUsable(ScreenId::Fail, screen({PartKind::ErrorDetails, PartKind::LogLink})));
        CHECK(!ScreenLayoutUsable(ScreenId::Fail, screen({PartKind::ResultMessage})));
        ScreenDef conditional = screen({PartKind::FolderPicker});
        conditional.blocks[0].when = L"X";
        CHECK(!ScreenLayoutUsable(ScreenId::Folder, conditional));                                     // a required part has no condition
        // a part inside a group counts
        ScreenDef nested;
        nested.present = true;
        Block group;
        group.kind = BlockKind::Group;
        group.blocks = screen({PartKind::MaintenanceOptions}).blocks;
        nested.blocks.push_back(group);
        CHECK(ScreenLayoutUsable(ScreenId::Maint, nested));
        CHECK(PartBelongsTo(PartKind::LogLink, ScreenId::Fail) && !PartBelongsTo(PartKind::LogLink, ScreenId::Finish));
        CHECK(std::wstring(ScreenName(ScreenId::Maint)) == L"maint" && std::wstring(ScreenName(ScreenId::Cancel)) == L"cancel");
    }

    // ---- block layout (pure): heights, gaps, groups, columns, spacers, hidden blocks
    {
        const auto leaf = [](BlockKind kind, const wchar_t* text = L"")
        {
            Block b;
            b.kind = kind;
            b.text = text;
            return b;
        };
        LayoutHooks hooks;
        hooks.visible = [](const Block& b) { return b.when != L"hide"; };
        hooks.height = [](const Block& b, float width) { return b.kind == BlockKind::Text ? 10.0f + width / 100.0f : b.kind == BlockKind::Image ? 0.0f : 20.0f; };

        // top to bottom with the gap between blocks; a block without height takes no place and no gap
        {
            std::vector<Block> blocks{leaf(BlockKind::Text), leaf(BlockKind::Image), leaf(BlockKind::Field), leaf(BlockKind::Link)};
            float total = 0;
            const auto placed = LayoutBlocks(blocks, 400.0f, hooks, total);
            CHECK(placed.size() == 3);
            CHECK(placed[0].block == &blocks[0] && placed[0].x == 0 && placed[0].y == 0 && placed[0].w == 400.0f && placed[0].h == 14.0f);
            CHECK(placed[1].block == &blocks[2] && placed[1].y == 14.0f + kBlockGap && placed[1].h == 20.0f);
            CHECK(placed[2].block == &blocks[3] && placed[2].y == 14.0f + kBlockGap + 20.0f + kBlockGap);
            CHECK(total == 14.0f + kBlockGap + 20.0f + kBlockGap + 20.0f);
        }

        // hidden blocks take no place; an empty list has no height
        {
            std::vector<Block> blocks{leaf(BlockKind::Field), leaf(BlockKind::Field), leaf(BlockKind::Field)};
            blocks[0].when = L"hide";
            blocks[2].when = L"hide";
            float total = -1;
            const auto placed = LayoutBlocks(blocks, 300.0f, hooks, total);
            CHECK(placed.size() == 1 && placed[0].y == 0.0f && total == 20.0f);
            CHECK(LayoutBlocks({}, 300.0f, hooks, total).empty() && total == 0.0f);
        }

        // spacers: 8, 16 and 32 DIPs, between two blocks (gaps on both sides), not part of the result
        {
            Block s1 = leaf(BlockKind::Spacer), s2 = leaf(BlockKind::Spacer), s3 = leaf(BlockKind::Spacer);
            s1.size = SpacerSize::Small;
            s2.size = SpacerSize::Medium;
            s3.size = SpacerSize::Large;
            CHECK(SpacerHeight(SpacerSize::Small) == 8.0f && SpacerHeight(SpacerSize::Medium) == 16.0f && SpacerHeight(SpacerSize::Large) == 32.0f);
            std::vector<Block> blocks{leaf(BlockKind::Field), s3, leaf(BlockKind::Field)};
            float total = 0;
            auto placed = LayoutBlocks(blocks, 300.0f, hooks, total);
            CHECK(placed.size() == 2 && placed[1].y == 20.0f + kBlockGap + 32.0f + kBlockGap);
            blocks = {s1, s2, leaf(BlockKind::Field)};
            placed = LayoutBlocks(blocks, 300.0f, hooks, total);
            CHECK(placed.size() == 1 && placed[0].y == 8.0f + kBlockGap + 16.0f + kBlockGap && total == placed[0].y + 20.0f);
        }

        // group: frame first, padding and heading around the blocks, narrower by the padding; an empty group disappears
        {
            Block group = leaf(BlockKind::Group, L"Heading");
            group.blocks = {leaf(BlockKind::Field), leaf(BlockKind::Field)};
            std::vector<Block> blocks{leaf(BlockKind::Field), group};
            float total = 0;
            auto placed = LayoutBlocks(blocks, 300.0f, hooks, total);
            CHECK(placed.size() == 4);
            const float groupY = 20.0f + kBlockGap;
            const float inner = 20.0f + kBlockGap + 20.0f;
            CHECK(placed[1].block == &blocks[1] && placed[1].y == groupY && placed[1].w == 300.0f && placed[1].depth == 0);
            CHECK(placed[1].h == kGroupPad + kGroupHeadingH + inner + kGroupPad);
            CHECK(placed[2].x == kGroupPad && placed[2].w == 300.0f - 2 * kGroupPad && placed[2].y == groupY + kGroupPad + kGroupHeadingH && placed[2].depth == 1);
            CHECK(placed[3].y == placed[2].y + 20.0f + kBlockGap);
            CHECK(total == groupY + placed[1].h);
            blocks[1].text.clear(); // no heading: no heading space
            placed = LayoutBlocks(blocks, 300.0f, hooks, total);
            CHECK(placed[1].h == kGroupPad + inner + kGroupPad && placed[2].y == groupY + kGroupPad);
            blocks[1].blocks[0].when = L"hide";
            blocks[1].blocks[1].when = L"hide";
            placed = LayoutBlocks(blocks, 300.0f, hooks, total);
            CHECK(placed.size() == 1 && total == 20.0f);
        }

        // columns: equal widths with the column gap, the height of the tallest column, blocks keep order
        {
            Block cols = leaf(BlockKind::Columns);
            cols.columns = {{leaf(BlockKind::Field), leaf(BlockKind::Field)}, {leaf(BlockKind::Text)}, {}};
            std::vector<Block> blocks{leaf(BlockKind::Field), cols, leaf(BlockKind::Link)};
            float total = 0;
            const auto placed = LayoutBlocks(blocks, 592.0f, hooks, total);
            const float colW = (592.0f - 2 * kColumnGap) / 3.0f;
            const float y0 = 20.0f + kBlockGap;
            CHECK(placed.size() == 5);
            CHECK(placed[1].block == &blocks[1].columns[0][0] && placed[1].x == 0 && placed[1].y == y0 && placed[1].w == colW);
            CHECK(placed[2].block == &blocks[1].columns[0][1] && placed[2].y == y0 + 20.0f + kBlockGap && placed[2].x == 0);
            CHECK(placed[3].block == &blocks[1].columns[1][0] && placed[3].x == colW + kColumnGap && placed[3].y == y0 && placed[3].w == colW);
            CHECK(placed[3].h == 10.0f + colW / 100.0f); // a column is narrower: the height callback gets the column width
            const float colsH = 20.0f + kBlockGap + 20.0f;
            CHECK(placed[4].block == &blocks[2] && placed[4].y == y0 + colsH + kBlockGap);
            CHECK(total == y0 + colsH + kBlockGap + 20.0f);
            // two columns
            blocks[1].columns.pop_back();
            const auto two = LayoutBlocks(blocks, 592.0f, hooks, total);
            CHECK(two[3].x == (592.0f - kColumnGap) / 2.0f + kColumnGap && two[3].w == (592.0f - kColumnGap) / 2.0f);
        }

        // a group inside a column, and a column that is hidden entirely
        {
            Block group = leaf(BlockKind::Group, L"G");
            group.blocks = {leaf(BlockKind::Field)};
            Block cols = leaf(BlockKind::Columns);
            cols.columns = {{group}, {leaf(BlockKind::Field)}};
            cols.columns[1][0].when = L"hide";
            std::vector<Block> blocks{cols};
            float total = 0;
            const auto placed = LayoutBlocks(blocks, 400.0f, hooks, total);
            const float colW = (400.0f - kColumnGap) / 2.0f;
            CHECK(placed.size() == 2 && placed[0].w == colW && placed[0].depth == 1 && placed[1].w == colW - 2 * kGroupPad && placed[1].depth == 2);
            CHECK(total == kGroupPad + kGroupHeadingH + 20.0f + kGroupPad);
        }

        // VisibleBlocks follows the same rules: a hidden group hides what is inside it
        {
            Block group = leaf(BlockKind::Group, L"G");
            group.blocks = {leaf(BlockKind::Field)};
            Block cols = leaf(BlockKind::Columns);
            cols.columns = {{leaf(BlockKind::Text)}, {leaf(BlockKind::Link)}};
            std::vector<Block> blocks{group, cols, leaf(BlockKind::Field)};
            const auto all = VisibleBlocks(blocks, hooks.visible);
            CHECK(all.size() == 6 && all[0] == &blocks[0] && all[1] == &blocks[0].blocks[0] && all[2] == &blocks[1] && all[3] == &blocks[1].columns[0][0]);
            blocks[0].when = L"hide";
            CHECK(VisibleBlocks(blocks, hooks.visible).size() == 4);
        }
    }

    // ---- features: pages.json "features" and the "features" screen
    {
        const char* json = R"JSON({"version":2,"pages":[],
          "screens":{"features":{"title":"Pick","blocks":[{"kind":"part","part":"featureList"},{"kind":"part","part":"diskSpace"}]}},
          "features":[
            {"id":"App","title":"Application","default":true,"required":true,"size":5000},
            {"id":"Tools","title":"Tools","description":"Command line","default":true,"size":2048},
            {"id":"Comp","parent":"Tools","title":"Completion","default":false,"size":100},
            {"id":"Help","parent":"Tools","title":"Help","default":true,"size":50},
            {"id":"Docs","title":"Docs","default":false,"size":1000},
            {"id":"Tele","title":"Tele","default":true,"hidden":true,"size":7},
            {"id":"TeleChild","parent":"Tele","title":"x","default":true}]})JSON";
        Model m;
        CHECK(ParseModel(json, m));
        CHECK(m.features.size() == 7 && !m.Empty());
        CHECK(m.features[0].required && m.features[0].isDefault && m.features[0].size == 5000);
        CHECK(m.features[1].description == L"Command line" && m.features[2].parent == L"Tools" && !m.features[2].isDefault);
        CHECK(m.features[5].hidden && m.features[6].title == L"x");

        // the screen: featureList is required, diskSpace is allowed, a part of another screen is not
        const ScreenDef* screen = m.Screen(ScreenId::Features);
        CHECK(screen && screen->hasTitle && screen->title == L"Pick" && ScreenLayoutUsable(ScreenId::Features, *screen));
        CHECK(PartBelongsTo(PartKind::FeatureList, ScreenId::Features) && !PartBelongsTo(PartKind::FeatureList, ScreenId::Folder));
        CHECK(PartBelongsTo(PartKind::DiskSpace, ScreenId::Features) && PartBelongsTo(PartKind::DiskSpace, ScreenId::Folder));
        CHECK(std::wstring(ScreenName(ScreenId::Features)) == L"features");
        ScreenDef withoutList;
        withoutList.present = true;
        Block disk;
        disk.kind = BlockKind::Part;
        disk.part = PartKind::DiskSpace;
        withoutList.blocks = {disk};
        CHECK(!ScreenLayoutUsable(ScreenId::Features, withoutList));

        // a model with only features is not empty; a version 1 file ignores features
        Model only;
        CHECK(ParseModel(R"({"version":2,"pages":[],"features":[{"id":"A","title":"A"}]})", only) && !only.Empty() && only.features[0].isDefault);
        Model v1;
        CHECK(ParseModel(R"({"version":1,"pages":[],"features":[{"id":"A"}]})", v1) && v1.features.empty());
        Model bad;
        CHECK(!ParseModel(R"({"version":2,"pages":[],"features":[{"title":"no id"}]})", bad));

        // defaults: required and default features are on, a nested feature is on only with its parent
        FeatureTree tree;
        tree.Init(m.features, L"", L"");
        CHECK(tree.Nodes().size() == 7);
        CHECK(tree.Nodes()[1].depth == 0 && tree.Nodes()[2].depth == 1 && tree.Nodes()[2].parent == 1 && tree.Nodes()[6].depth == 1);
        CHECK(tree.Nodes()[0].checked && tree.Nodes()[1].checked && !tree.Nodes()[2].checked && tree.Nodes()[3].checked && !tree.Nodes()[4].checked);
        CHECK(tree.Nodes()[5].checked && tree.Nodes()[6].checked); // hidden features follow their parent
        // rows skip the hidden feature and what is inside it
        const std::vector<size_t> rows = tree.Rows();
        CHECK(rows.size() == 5 && rows[0] == 0 && rows[4] == 4);
        CHECK(tree.StateOf(0) == FeatureTree::Check::On && tree.StateOf(1) == FeatureTree::Check::Mixed && tree.StateOf(2) == FeatureTree::Check::Off);
        CHECK(!tree.CanToggle(0) && tree.CanToggle(1) && !tree.Toggle(0) && tree.Nodes()[0].checked);
        CHECK(tree.AddLocal() == L"App,Tools,Help,Tele,TeleChild" && tree.Remove() == L"Comp,Docs");
        CHECK(tree.SelectedSize() == 5000 + 2048 + 50 + 7);

        // a click on a mixed parent selects everything inside it, another click clears it
        CHECK(tree.Toggle(1) && tree.StateOf(1) == FeatureTree::Check::On && tree.Nodes()[2].checked && tree.Nodes()[3].checked);
        CHECK(tree.Toggle(1) && tree.StateOf(1) == FeatureTree::Check::Off && !tree.Nodes()[2].checked && !tree.Nodes()[3].checked);
        // a click on an unchecked parent selects the features inside it that are on by default
        CHECK(tree.Toggle(1) && tree.Nodes()[1].checked && !tree.Nodes()[2].checked && tree.Nodes()[3].checked);
        // checking a child checks its parents; unchecking a child leaves the parent
        CHECK(tree.Toggle(1) && tree.Toggle(1)); // Mixed -> On -> Off
        CHECK(tree.Toggle(2) && tree.Nodes()[2].checked && tree.Nodes()[1].checked && tree.StateOf(1) == FeatureTree::Check::Mixed);
        CHECK(tree.Toggle(2) && !tree.Nodes()[2].checked && tree.Nodes()[1].checked);
        // a hidden feature follows its parent
        FeatureTree follow;
        std::vector<Feature> two(2);
        two[0].id = L"P";
        two[0].title = L"P";
        two[1].id = L"H";
        two[1].parent = L"P";
        two[1].hidden = true;
        follow.Init(two, L"", L"");
        CHECK(follow.Nodes()[1].checked && follow.Toggle(0) && !follow.Nodes()[1].checked && follow.AddLocal().empty() && follow.Remove() == L"P,H");
        CHECK(follow.Toggle(0) && follow.Nodes()[1].checked);

        // a command line selection: ADDLOCAL checks (with the parents), REMOVE unchecks (with what is inside)
        FeatureTree cmd;
        cmd.Init(m.features, L"Comp, Docs", L"");
        CHECK(cmd.Nodes()[2].checked && cmd.Nodes()[1].checked && cmd.Nodes()[4].checked && cmd.Nodes()[3].checked);
        cmd.Init(m.features, L"", L"Tools;docs");
        CHECK(!cmd.Nodes()[1].checked && !cmd.Nodes()[2].checked && !cmd.Nodes()[3].checked && !cmd.Nodes()[4].checked && cmd.Nodes()[0].checked);
        cmd.Init(m.features, L"all", L"App");
        CHECK(cmd.Nodes()[0].checked && cmd.Nodes()[2].checked && cmd.Nodes()[4].checked && cmd.Remove().empty());

        // a required feature inside a feature: the parent cannot be unchecked
        std::vector<Feature> req(2);
        req[0].id = L"P";
        req[1].id = L"R";
        req[1].parent = L"P";
        req[1].required = true;
        FeatureTree locked;
        locked.Init(req, L"", L"P");
        CHECK(!locked.CanToggle(0) && locked.Nodes()[1].checked);

        // a hidden feature hides the features inside it, whatever pages.json says
        std::vector<Feature> nested(2);
        nested[0].id = L"H";
        nested[0].hidden = true;
        nested[1].id = L"C";
        nested[1].parent = L"H";
        FeatureTree hiddenTree;
        hiddenTree.Init(nested, L"", L"");
        CHECK(hiddenTree.Rows().empty());

        CHECK(FormatSize(0) == L"0 KB" && FormatSize(100) == L"1 KB" && FormatSize(5 * 1024 * 1024) == L"5 MB" && FormatSize(3LL * 1024 * 1024 * 1024 / 2) == L"1.5 GB");
    }


    // ---- footer buttons: parsing, effective list, row layout (docs/ui-blocks.md "Buttons")
    {
        Model m;
        const char* json = "{\"version\":3,\"pages\":[{\"id\":\"p\",\"card\":false,\"blocks\":[{\"kind\":\"text\",\"text\":\"x\"}],\"buttons\":["
                           "{\"button\":\"next\",\"text\":\"Go\"},{\"id\":\"help\",\"text\":\"Help\",\"action\":{\"open\":\"https://example.com\"},\"side\":\"start\"}"
                           "]}],"
                           "\"screens\":{\"welcome\":{\"description\":\"\"}}}";
        CHECK(ParseModel(json, m));
        CHECK(m.pages.size() == 1 && m.pages[0].card == 0);
        // the http button is dropped (only https is ever opened), the other two stay
        CHECK(m.pages[0].buttons.size() == 2);
        CHECK(m.pages[0].buttons[0].standard && m.pages[0].buttons[0].role == ButtonRole::Next && m.pages[0].buttons[0].text == L"Go");
        CHECK(!m.pages[0].buttons[1].standard && m.pages[0].buttons[1].startSide && m.pages[0].buttons[1].action == ButtonAction::Open);
        // an explicit empty description removes the built in subtitle
        const ScreenDef* welcome = m.Screen(ScreenId::Welcome);
        CHECK(welcome && welcome->hasDescription && welcome->description.empty());

        // only https addresses are ever opened: an http button makes the file invalid
        Model bad;
        CHECK(!ParseModel("{\"version\":3,\"pages\":[{\"id\":\"p\",\"blocks\":[{\"kind\":\"text\",\"text\":\"x\"}],\"buttons\":[{\"id\":\"b\",\"text\":\"B\",\"action\":{\"open\":\"http://example.com\"}}]}]}", bad));

        // the next button can never be hidden
        Model hide;
        CHECK(ParseModel("{\"version\":3,\"pages\":[{\"id\":\"p\",\"blocks\":[{\"kind\":\"text\",\"text\":\"x\"}],\"buttons\":[{\"button\":\"next\",\"hidden\":true}]}]}", hide));
        CHECK(hide.pages[0].buttons.empty() || !hide.pages[0].buttons[0].hidden);

        // version 2 files carry no buttons: they are ignored
        Model v2;
        CHECK(ParseModel("{\"version\":2,\"pages\":[{\"id\":\"p\",\"blocks\":[{\"kind\":\"text\",\"text\":\"x\"}],\"buttons\":[{\"button\":\"next\",\"text\":\"Go\"}]}]}", v2));
        CHECK(v2.pages[0].buttons.empty());

        // effective list: the unlisted standard buttons keep the default relative order, unavailable ones are dropped
        std::vector<FooterButton> list;
        FooterButton next;
        next.standard = true;
        next.role = ButtonRole::Next;
        list.push_back(next);
        const std::vector<FooterButton> eff = EffectiveButtons(list, {ButtonRole::Back, ButtonRole::Next, ButtonRole::Cancel});
        CHECK(eff.size() == 3 && eff[0].role == ButtonRole::Back && eff[1].role == ButtonRole::Next && eff[2].role == ButtonRole::Cancel);
        const std::vector<FooterButton> only = EffectiveButtons(list, {ButtonRole::Next});
        CHECK(only.size() == 1 && only[0].role == ButtonRole::Next);

        // row layout: end group packed from the end edge (24 margin, 8 gap), a lone button sits at the end edge
        std::vector<FooterItem> row(3);
        for (int i = 0; i < 3; i++)
        {
            row[static_cast<size_t>(i)].key = i;
        }

        LayoutFooterRow(row, 640.0f);
        CHECK(row[2].x == 640.0f - 24.0f - 104.0f && row[1].x == row[2].x - 8.0f - 104.0f && row[0].x == row[1].x - 8.0f - 104.0f);
        std::vector<FooterItem> one(1);
        LayoutFooterRow(one, 640.0f);
        CHECK(one[0].x == 640.0f - 24.0f - 104.0f && one[0].w == 104.0f);

        // start group from the start edge in list order, then the end group; custom buttons shrink and drop when the row is full
        std::vector<FooterItem> mix(4);
        mix[0].end = false;
        mix[0].custom = true;
        mix[0].want = 224.0f;
        mix[0].minWidth = 72.0f;
        mix[1].end = false;
        mix[1].custom = true;
        mix[1].want = 224.0f;
        mix[1].minWidth = 72.0f;
        LayoutFooterRow(mix, 640.0f);
        CHECK(mix[0].x == 24.0f && mix[1].x > mix[0].x && mix[0].shown);
        std::vector<FooterItem> crowded(4);
        for (size_t i = 0; i < 4; i++)
        {
            crowded[i].end = false;
            crowded[i].custom = true;
            crowded[i].want = 224.0f;
            crowded[i].minWidth = 150.0f;
        }

        crowded.push_back(FooterItem());
        crowded.push_back(FooterItem());
        crowded.push_back(FooterItem());
        LayoutFooterRow(crowded, 640.0f);
        CHECK(!crowded[3].shown && crowded[4].shown && crowded[5].shown && crowded[6].shown); // standard buttons are never left out
    }

    // ---- right to left: left to right parts keep their own order
    {
        const std::wstring plain = L"hello";
        CHECK(IsolateLtr(plain) == plain);
        CHECK(IsolateLtr(L"\x05D0 \x05D1") == L"\x05D0 \x05D1");
        const std::wstring path = IsolateLtr(L"\x05E0\x05EA\x05D9\x05D1 C:\\Program Files\\App\\ \x05D5\x05E2\x05D5\x05D3");
        CHECK(path.find(L"\x202A" L"C:\\Program Files\\App\\\x202C") != std::wstring::npos);
        const std::wstring ver = IsolateLtr(L"\x05D2\x05E8\x05E1\x05D4 1.2.3.");
        CHECK(ver.find(L"\x202A" L"1.2.3\x202C.") != std::wstring::npos);
        const std::wstring amount = IsolateLtr(L"\x05D0: 54 MB \x05D1");
        CHECK(amount.find(L"\x202A" L"54 MB\x202C") != std::wstring::npos);
        const std::wstring addr = IsolateLtr(L"\x05D0 https://example.com/a?b=1 \x05D1");
        CHECK(addr.find(L"\x202A" L"https://example.com/a?b=1\x202C") != std::wstring::npos);

        // a product name that starts with a digit and has a hyphen is one run, also next to a version number and a Hebrew prefix
        const std::wstring product = L"3-Axis Mill Controller";
        const std::wstring titled = IsolateLtr(L"\x05D4\x05EA\x05E7\x05E0\x05EA " + product + L" 1.0.0-12.");
        CHECK(titled.find(L"\x202A" + product + L" 1.0.0-12\x202C.") != std::wstring::npos);
        const std::wstring label = IsolateLtr(L"\x05E0\x05EA\x05D9\x05D1 \x05D4-Toolkit: C:\\Program Files\\Toolkit 12\\");
        CHECK(label.find(L"\x05D4-\x202A" L"Toolkit: C:\\Program Files\\Toolkit 12\\\x202C") != std::wstring::npos);
        CHECK(IsolateLtr(L"\x05D0 (Windows Installer) \x05D1").find(L"\x202A" L"Windows Installer\x202C") != std::wstring::npos);
        CHECK(IsolateLtr(L"\x05D0\r\nabc 1\r\n\x05D1") == L"\x05D0\r\n\x202A" L"abc 1\x202C\r\n\x05D1"); // a line break ends a run
        CHECK(IsolateLtr(product) == product); // no right to left letter: nothing to protect
        CHECK(HasRtl(L"a\x05D0") && !HasRtl(product) && HasLtr(L"\x05D0 7") && !HasLtr(L"\x05D0 ."));
    }

    // ---- screen action rules (pages.json version 4, docs/ui-blocks.md "Actions")
    {
        // parsing: a page with blocks and a finish screen with rules, a link with an id
        Model m;
        const char* json =
            "{\"version\":4,\"pages\":[{\"id\":\"p\",\"blocks\":[{\"kind\":\"field\",\"field\":{\"id\":\"SHOW\",\"label\":\"Show\",\"type\":\"checkbox\"}},"
            "{\"kind\":\"link\",\"id\":\"help\",\"text\":\"Help\",\"url\":\"https://example.com\"}],"
            "\"rules\":[{\"on\":\"change\",\"target\":\"SHOW\",\"set\":\"SHOWN\",\"value\":\"1\"},"
            "{\"on\":\"click\",\"target\":\"help\",\"when\":\"SHOW = \\\"1\\\"\",\"copy\":\"[ProductName]\"},"
            "{\"on\":\"next\",\"message\":\"Careful\",\"title\":\"Hi\",\"kind\":\"warning\"}]}],"
            "\"screens\":{\"finish\":{\"rules\":[{\"on\":\"next\",\"when\":\"NOTES = \\\"1\\\"\",\"open\":\"docs/ReleaseNotes.html\"},"
            "{\"on\":\"enter\",\"run\":\"app.exe\",\"args\":\"/x\",\"wait\":true},{\"on\":\"enter\",\"open\":\"https://example.com/n\"}]}}}";
        CHECK(ParseModel(json, m));
        CHECK(m.pages.size() == 1 && m.pages[0].rules.size() == 3);
        const auto& r = m.pages[0].rules;
        CHECK(r[0].on == Trigger::Change && r[0].target == L"SHOW" && r[0].action.kind == ActionKind::Set && r[0].action.value == L"SHOWN" && r[0].action.setValue == L"1");
        CHECK(r[1].on == Trigger::Click && r[1].target == L"help" && r[1].when == L"SHOW = \"1\"" && r[1].action.kind == ActionKind::Copy);
        CHECK(r[2].on == Trigger::Next && r[2].target.empty() && r[2].action.kind == ActionKind::Message && r[2].action.title == L"Hi"
              && r[2].action.messageKind == MessageKind::Warning);
        CHECK(m.pages[0].blocks.size() == 2 && m.pages[0].blocks[1].id == L"help" && m.pages[0].blocks[0].id.empty());
        const ScreenDef* fin = m.Screen(ScreenId::Finish);
        CHECK(fin && fin->rules.size() == 3);
        CHECK(fin->rules[0].action.kind == ActionKind::Open && fin->rules[0].action.value == L"docs/ReleaseNotes.html");
        CHECK(fin->rules[1].action.kind == ActionKind::Run && fin->rules[1].action.args == L"/x" && fin->rules[1].action.wait);
        CHECK(fin->rules[2].action.kind == ActionKind::Open && fin->rules[2].action.value == L"https://example.com/n");
        CHECK(!m.Empty());

        // flow: a page and a screen limited to a new install or an upgrade, and the remembered fields
        Model flows;
        CHECK(ParseModel("{\"version\":4,\"pages\":[{\"id\":\"a\",\"flow\":\"install\",\"fields\":[{\"id\":\"P\",\"label\":\"P\",\"type\":\"path\"}]},"
                         "{\"id\":\"b\",\"flow\":\"upgrade\",\"fields\":[{\"id\":\"Q\",\"label\":\"Q\",\"type\":\"text\"}]},{\"id\":\"c\",\"fields\":[{\"id\":\"R\",\"label\":\"R\",\"type\":\"text\"}]}],"
                         "\"screens\":{\"license\":{\"flow\":\"upgrade\"},\"welcome\":{\"title\":\"x\"}},"
                         "\"remember\":{\"key\":\"Software\\\\Contoso\\\\Mill\\\\Settings\",\"fields\":[\"P\"]}}", flows));
        CHECK(flows.pages[0].flow == ScreenFlow::Install && flows.pages[1].flow == ScreenFlow::Upgrade && flows.pages[2].flow == ScreenFlow::Both);
        CHECK(flows.Screen(ScreenId::License)->flow == ScreenFlow::Upgrade && flows.Screen(ScreenId::Welcome)->flow == ScreenFlow::Both);
        CHECK(flows.remember.key == L"Software\\Contoso\\Mill\\Settings" && flows.remember.fields.size() == 1 && flows.remember.fields[0] == L"P");
        Model noFlow;
        CHECK(!ParseModel("{\"version\":4,\"pages\":[{\"id\":\"a\",\"flow\":\"sometimes\",\"fields\":[{\"id\":\"P\",\"label\":\"P\",\"type\":\"text\"}]}]}", noFlow));
        CHECK(!ParseModel("{\"version\":4,\"pages\":[],\"screens\":{\"welcome\":{\"flow\":\"later\"}}}", noFlow));

        // version 3 files carry no rules: they are ignored, nothing is refused
        Model v3;
        CHECK(ParseModel("{\"version\":3,\"pages\":[{\"id\":\"p\",\"blocks\":[{\"kind\":\"text\",\"text\":\"x\"}],\"rules\":[{\"on\":\"enter\",\"copy\":\"x\"}]}]}", v3));
        CHECK(v3.pages[0].rules.empty());

        // a rule the reader cannot understand makes the file unusable, like blocks and buttons
        const char* head = "{\"version\":4,\"pages\":[{\"id\":\"p\",\"blocks\":[{\"kind\":\"text\",\"text\":\"x\"}],\"rules\":[";
        const char* tail = "]}]}";
        const auto bad = [&](const char* rule)
        {
            Model b;
            return !ParseModel(std::string(head) + rule + tail, b);
        };
        CHECK(bad("{\"on\":\"later\",\"copy\":\"x\"}"));                           // unknown trigger
        CHECK(bad("{\"copy\":\"x\"}"));                                              // no trigger
        CHECK(bad("{\"on\":\"change\",\"copy\":\"x\"}"));                            // change needs a target
        CHECK(bad("{\"on\":\"click\",\"copy\":\"x\"}"));                             // click needs a target
        CHECK(bad("{\"on\":\"enter\",\"target\":\"T\",\"copy\":\"x\"}"));            // enter has no target
        CHECK(bad("{\"on\":\"next\",\"target\":\"T\",\"copy\":\"x\"}"));             // next has no target
        CHECK(bad("{\"on\":\"enter\"}"));                                            // no action
        CHECK(bad("{\"on\":\"enter\",\"copy\":\"x\",\"goto\":\"welcome\"}"));        // two actions
        CHECK(bad("{\"on\":\"enter\",\"open\":\"http://example.com\"}"));            // only https
        CHECK(bad("{\"on\":\"enter\",\"open\":\"../x.html\"}"));                     // outside the install folder
        CHECK(bad("{\"on\":\"enter\",\"open\":\"C:\\\\x.html\"}"));                  // a drive
        CHECK(bad("{\"on\":\"enter\",\"open\":\"file:///x\"}"));                     // a scheme
        CHECK(bad("{\"on\":\"enter\",\"message\":\"x\",\"kind\":\"loud\"}"));        // unknown message kind
        // a file the installer carries: "open" is the name shown, "bundle" the resource; programs and scripts are refused
        Model bundled;
        CHECK(ParseModel(std::string(head) + "{\"on\":\"next\",\"open\":\"UserGuide.html\",\"bundle\":\"doc0.html\"}" + tail, bundled));
        CHECK(bundled.pages[0].rules[0].action.kind == ActionKind::Open && bundled.pages[0].rules[0].action.value == L"UserGuide.html"
              && bundled.pages[0].rules[0].action.bundle == L"doc0.html");
        CHECK(!IsBundleResourceName(L"doc.html") && !IsBundleResourceName(L"doc1") && !IsBundleResourceName(L"doc1.exe") && !IsBundleResourceName(L"DOC2.MSI")
              && !IsBundleResourceName(L"doc1.ps1") && !IsBundleResourceName(L"..\\doc1.pdf") && !IsBundleResourceName(L"doc1.pd f") && !IsBundleResourceName(L"img0")
              && IsBundleResourceName(L"doc0.html") && IsBundleResourceName(L"doc12.pdf") && IsBundleResourceName(L"doc3.docx"));
        Model badBundle;
        CHECK(!ParseModel(std::string(head) + "{\"on\":\"next\",\"open\":\"x.exe\",\"bundle\":\"doc0.exe\"}" + tail, badBundle));
        CHECK(!ParseModel(std::string(head) + "{\"on\":\"next\",\"open\":\"..\\\\x.html\",\"bundle\":\"doc0.html\"}" + tail, badBundle));
        Model button;
        CHECK(ParseModel("{\"version\":4,\"pages\":[{\"id\":\"p\",\"blocks\":[{\"kind\":\"text\",\"text\":\"x\"}],\"buttons\":[{\"id\":\"g\",\"text\":\"Guide\","
                         "\"action\":{\"open\":\"Guide.pdf\",\"bundle\":\"doc0.pdf\"}}]}]}", button));
        CHECK(ActionOf(button.pages[0].buttons[0]).bundle == L"doc0.pdf");

        Model ok2;
        CHECK(ParseModel(std::string(head) + "{\"on\":\"enter\",\"set\":\"EMPTYME\"}" + tail, ok2));
        CHECK(ok2.pages[0].rules[0].action.kind == ActionKind::Set && ok2.pages[0].rules[0].action.setValue.empty()); // no value: clears the property
        Model many;
        std::string lots;
        for (int i = 0; i < 65; i++)
        {
            lots += std::string(i ? "," : "") + "{\"on\":\"enter\",\"copy\":\"x\"}";
        }

        CHECK(!ParseModel(std::string(head) + lots + tail, many));

        // references: the condition and the texts of the rules, and the property a "set" writes, are loaded from the installer
        std::set<std::wstring> ids, atoms;
        CollectModelReferences(m, ids, atoms);
        CHECK(ids.count(L"SHOW") == 1 && ids.count(L"NOTES") == 1 && ids.count(L"SHOWN") == 1 && ids.count(L"ProductName") == 1);
    }

    {
        // selection and order: only the trigger and target asked for, a false "when" skips the rule, a set earlier in the list changes what follows
        std::map<std::wstring, std::wstring> props = {{L"FLAG", L"1"}};
        CondEnv env;
        env.prop = [&props](const std::wstring& n) { auto it = props.find(n); return it == props.end() ? std::wstring() : it->second; };
        const auto rule = [](Trigger on, const wchar_t* target, const wchar_t* when, ActionKind kind, const wchar_t* value)
        {
            Rule r;
            r.on = on;
            r.target = target;
            r.when = when;
            r.action.kind = kind;
            r.action.value = value;
            return r;
        };
        const std::vector<Rule> rules = {
            rule(Trigger::Next, L"", L"", ActionKind::Copy, L"a"),
            rule(Trigger::Change, L"X", L"", ActionKind::Copy, L"b"),
            rule(Trigger::Next, L"", L"FLAG = \"0\"", ActionKind::Copy, L"c"),   // false: skipped
            rule(Trigger::Next, L"", L"", ActionKind::Set, L"FLAG"),              // sets FLAG (the callback does it)
            rule(Trigger::Next, L"", L"FLAG = \"0\"", ActionKind::Copy, L"d"),   // true now, because of the set before it
            rule(Trigger::Next, L"", L"", ActionKind::Goto, L"welcome"),         // ends the chain
            rule(Trigger::Next, L"", L"", ActionKind::Copy, L"e"),               // never reached
        };
        std::vector<std::wstring> seen;
        const auto run = [&](const ActionDef& a)
        {
            seen.push_back(a.value);
            if (a.kind == ActionKind::Set)
            {
                props[a.value] = L"0";
            }

            return a.kind == ActionKind::Goto;
        };
        CHECK(RunRules(rules, Trigger::Next, L"", env, run) == 4);
        CHECK(seen == (std::vector<std::wstring>{L"a", L"FLAG", L"d", L"welcome"}));
        seen.clear();
        CHECK(RunRules(rules, Trigger::Change, L"X", env, run) == 1 && seen == (std::vector<std::wstring>{L"b"}));
        seen.clear();
        CHECK(RunRules(rules, Trigger::Change, L"Y", env, run) == 0 && seen.empty());   // another target
        CHECK(RunRules(rules, Trigger::Enter, L"", env, run) == 0);                    // another trigger
        CHECK(RunRules({}, Trigger::Next, L"", env, run) == 0);
        CHECK(RuleApplies(rules[1], Trigger::Change, L"X", env) && !RuleApplies(rules[1], Trigger::Change, L"x", env) && !RuleApplies(rules[1], Trigger::Click, L"X", env));

        // a footer button becomes the same action that a rule has
        FooterButton b;
        b.action = ButtonAction::Run;
        b.value = L"app.exe";
        b.args = L"/x";
        b.wait = true;
        const ActionDef a = ActionOf(b);
        CHECK(a.kind == ActionKind::Run && a.value == L"app.exe" && a.args == L"/x" && a.wait);
        CHECK(ActionOf(FooterButton{}).kind == ActionKind::None);   // a standard button has no action
    }

    {
        // property precedence: a shown field, then the set overlay, then a field that is not shown, then the snapshot
        const std::wstring field = L"F", overlay = L"O", hidden = L"H", snap = L"S";
        CHECK(*PickProperty(&field, &overlay, &hidden, &snap) == L"F");
        CHECK(*PickProperty(nullptr, &overlay, &hidden, &snap) == L"O");
        CHECK(*PickProperty(nullptr, nullptr, &hidden, &snap) == L"H");
        CHECK(*PickProperty(nullptr, nullptr, nullptr, &snap) == L"S");
        CHECK(PickProperty(nullptr, nullptr, nullptr, nullptr) == nullptr);
        const std::wstring cleared;
        CHECK(PickProperty(nullptr, &cleared, nullptr, &snap)->empty()); // a set to the empty text clears the snapshot value too
    }

    {
        // installed file paths: relative, clean, no drive, no ..
        CHECK(IsRelativeInstalledPath(L"docs/ReleaseNotes.html") && IsRelativeInstalledPath(L"docs\\a b\\n.txt") && IsRelativeInstalledPath(L"n.txt"));
        CHECK(!IsRelativeInstalledPath(L"") && !IsRelativeInstalledPath(L"/n.txt") && !IsRelativeInstalledPath(L"\\n.txt"));
        CHECK(!IsRelativeInstalledPath(L"C:\\n.txt") && !IsRelativeInstalledPath(L"C:n.txt") && !IsRelativeInstalledPath(L"file:///n"));
        CHECK(!IsRelativeInstalledPath(L"..\\n.txt") && !IsRelativeInstalledPath(L"a/../n.txt") && !IsRelativeInstalledPath(L"a/./n.txt"));
        CHECK(!IsRelativeInstalledPath(L"a//n.txt") && !IsRelativeInstalledPath(L"a/") && !IsRelativeInstalledPath(L"a/n.txt."));
        CHECK(!IsRelativeInstalledPath(L"a*.txt") && !IsRelativeInstalledPath(L"a|b") && !IsRelativeInstalledPath(L"a\nb") && !IsRelativeInstalledPath(L"n.txt:stream"));

        // resolution against a real folder under the temp folder: an existing file inside resolves, everything else is refused
        wchar_t temp[MAX_PATH] = {};
        GetTempPathW(MAX_PATH, temp);
        const std::wstring root = std::wstring(temp) + L"installo-rules-test-" + std::to_wstring(GetCurrentProcessId());
        const std::wstring outside = root + L"-outside";
        CreateDirectoryW(root.c_str(), nullptr);
        CreateDirectoryW((root + L"\\docs").c_str(), nullptr);
        CreateDirectoryW(outside.c_str(), nullptr);
        const auto touch = [](const std::wstring& path)
        {
            HANDLE h = CreateFileW(path.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
            if (h != INVALID_HANDLE_VALUE)
            {
                CloseHandle(h);
            }
        };
        touch(root + L"\\docs\\Notes.html");
        touch(outside + L"\\secret.txt");
        std::wstring full;
        CHECK(ResolveInstalledFile(root, L"docs/Notes.html", full) && full.size() > 10 && _wcsicmp(full.c_str() + full.size() - 10, L"Notes.html") == 0);
        CHECK(ResolveInstalledFile(root + L"\\", L"docs\\Notes.html", full));             // a trailing slash on the folder is fine
        CHECK(!ResolveInstalledFile(root, L"docs/Missing.html", full) && full.empty());   // does not exist
        CHECK(!ResolveInstalledFile(root, L"docs", full));                                // a folder is not a file
        CHECK(!ResolveInstalledFile(root, L"..\\" + outside.substr(outside.find_last_of(L'\\') + 1) + L"\\secret.txt", full)); // out by ..
        CHECK(!ResolveInstalledFile(root, outside + L"\\secret.txt", full));              // absolute path
        CHECK(!ResolveInstalledFile(L"", L"docs/Notes.html", full));                      // no install folder
        // a junction inside the folder that leads outside is refused (a link must not walk out of the install folder)
        const std::wstring cmd = L"cmd /c mklink /J \"" + root + L"\\link\" \"" + outside + L"\" >nul 2>nul";
        if (_wsystem(cmd.c_str()) == 0)
        {
            CHECK(!ResolveInstalledFile(root, L"link/secret.txt", full));
            RemoveDirectoryW((root + L"\\link").c_str());
        }

        DeleteFileW((root + L"\\docs\\Notes.html").c_str());
        DeleteFileW((outside + L"\\secret.txt").c_str());
        RemoveDirectoryW((root + L"\\docs").c_str());
        RemoveDirectoryW(root.c_str());
        RemoveDirectoryW(outside.c_str());
    }

    // ---- version 4: new blocks and appearance
    {
        const auto page = [](const std::string& blocks) { return std::string(u8R"({"version":4,"pages":[{"id":"p","blocks":)") + blocks + "}]}"; };
        Model m;
        CHECK(ParseModel(page(u8R"J([
            {"kind":"button","id":"notes","text":"Notes","style":"primary","appearance":{"radius":12,"background":"#102030","color":"accent"}},
            {"kind":"divider","appearance":{"color":"danger","spaceBefore":4}},
            {"kind":"callout","title":"T","text":"Body","tone":"warning","appearance":{"size":12.5,"weight":"bold","italic":true,"width":80,"align":"center","padding":20}},
            {"kind":"list","items":["a","b"],"marker":"number"},
            {"kind":"field","field":{"id":"NOTES","label":"Notes","type":"multiline","rows":5},"appearance":{"size":11}}])J"), m));
        const auto& b = m.pages[0].blocks;
        CHECK(b.size() == 5);
        CHECK(b[0].kind == BlockKind::Button && b[0].id == L"notes" && b[0].buttonStyle == ButtonStyle::Primary);
        CHECK(b[0].appearance.radius == 12 && b[0].appearance.background.kind == ColorSpec::Kind::Rgb && b[0].appearance.background.rgb == 0x102030);
        CHECK(b[0].appearance.color.kind == ColorSpec::Kind::Theme && b[0].appearance.color.theme == ThemeColor::Accent);
        CHECK(b[1].kind == BlockKind::Divider && b[1].appearance.color.theme == ThemeColor::Danger && b[1].appearance.spaceBefore == 4);
        CHECK(b[2].kind == BlockKind::Callout && b[2].tone == CalloutTone::Warning && b[2].title == L"T" && b[2].appearance.size == 12.5f);
        CHECK(b[2].appearance.weight == 2 && b[2].appearance.italic == 1 && b[2].appearance.width == 80 && b[2].appearance.align == 1 && b[2].appearance.present);
        CHECK(b[3].kind == BlockKind::List && b[3].items.size() == 2 && b[3].marker == ListMarker::Number && !b[3].appearance.present);
        CHECK(b[4].field.type == FieldType::Multiline && b[4].field.rows == 5 && b[4].appearance.size == 11.0f);

        // defaults: nothing written means the old look
        CHECK(ParseModel(page(u8R"J([{"kind":"callout","text":"x"},{"kind":"field","field":{"id":"N","type":"multiline"}}])J"), m));
        CHECK(m.pages[0].blocks[0].tone == CalloutTone::Info && m.pages[0].blocks[1].field.rows == kDefaultRows);

        // malformed
        CHECK(!ParseModel(page(u8R"J([{"kind":"button","text":"x"}])J"), m));                                  // a button needs an id
        CHECK(!ParseModel(page(u8R"J([{"kind":"button","id":"a","text":"x","style":"big"}])J"), m));
        CHECK(!ParseModel(page(u8R"J([{"kind":"callout","text":"x","tone":"loud"}])J"), m));
        CHECK(!ParseModel(page(u8R"J([{"kind":"callout","text":""}])J"), m));
        CHECK(!ParseModel(page(u8R"J([{"kind":"list","items":[]}])J"), m));
        CHECK(!ParseModel(page(u8R"J([{"kind":"list","items":["a"],"marker":"dash"}])J"), m));
        CHECK(!ParseModel(page(u8R"J([{"kind":"field","field":{"id":"N","type":"multiline","rows":9}}])J"), m));
        CHECK(!ParseModel(page(u8R"J([{"kind":"field","field":{"id":"N","type":"multiline","rows":1}}])J"), m));
        CHECK(!ParseModel(page(u8R"J([{"kind":"text","text":"x","appearance":{"size":7}}])J"), m));          // out of range
        CHECK(!ParseModel(page(u8R"J([{"kind":"text","text":"x","appearance":{"size":49}}])J"), m));
        CHECK(!ParseModel(page(u8R"J([{"kind":"text","text":"x","appearance":{"weight":"heavy"}}])J"), m));
        CHECK(!ParseModel(page(u8R"J([{"kind":"text","text":"x","appearance":{"color":"#12345"}}])J"), m));
        CHECK(!ParseModel(page(u8R"J([{"kind":"text","text":"x","appearance":{"color":"purple"}}])J"), m));
        CHECK(!ParseModel(page(u8R"J([{"kind":"text","text":"x","appearance":{"width":5}}])J"), m));
        CHECK(!ParseModel(page(u8R"J([{"kind":"text","text":"x","appearance":{"padding":33}}])J"), m));
        CHECK(!ParseModel(page(u8R"J([{"kind":"text","text":"x","appearance":{"italic":"yes"}}])J"), m));
        CHECK(!ParseModel(page(u8R"J([{"kind":"text","text":"x","appearance":"big"}])J"), m));
        CHECK(ParseModel(page(u8R"J([{"kind":"text","text":"x","appearance":{}}])J"), m));                   // an empty map is fine
    }

    // ---- appearance: the measuring rules that do not need a window
    {
        Appearance none;
        CHECK(TextSizeDip(none, 14.0f) == 14.0f && TextWeight(none, 1) == 1);          // nothing written: the default of the kind
        Appearance big;
        big.size = 10.5f;
        big.weight = 2;
        CHECK(std::fabs(TextSizeDip(big, 18.0f) - 14.0f) < 0.001f && TextWeight(big, 0) == 2);   // 10.5 pt is the 14 DIP body size
        Appearance twenty;
        twenty.size = 20.0f;
        CHECK(std::fabs(TextSizeDip(twenty, 14.0f) - 26.6667f) < 0.01f);

        Block callout;
        callout.kind = BlockKind::Callout;
        CHECK(BoxPadding(callout) == 12.0f && BoxBorderWidth(callout) == 1.0f && BoxRadius(callout) == 8.0f && BoxInset(callout) == 13.0f);
        callout.appearance.padding = 4;
        callout.appearance.borderWidth = 0;
        CHECK(BoxInset(callout) == 4.0f);
        Block plainText;
        plainText.kind = BlockKind::Text;
        CHECK(BoxInset(plainText) == 0.0f);                                                  // a plain text has no box
        plainText.appearance.padding = 6;
        plainText.appearance.border.kind = ColorSpec::Kind::Rgb;
        CHECK(BoxInset(plainText) == 7.0f);                                                  // padding plus the default 1 DIP border of a drawn border
        Block group;
        group.kind = BlockKind::Group;
        CHECK(GroupInset(group) == kGroupPad);
        group.appearance.padding = 16;
        group.appearance.borderWidth = 2;
        CHECK(GroupInset(group) == 18.0f);

        // layout: box inset, width percent with align, spacing, and no overlap
        std::vector<Block> list(4);
        list[0].kind = BlockKind::Text;
        list[0].appearance.padding = 10;
        list[0].appearance.background.kind = ColorSpec::Kind::Rgb;
        list[1].kind = BlockKind::Text;
        list[1].appearance.width = 50;
        list[1].appearance.align = 2;
        list[1].appearance.spaceBefore = 5;
        list[1].appearance.spaceAfter = 7;
        list[2].kind = BlockKind::Divider;
        list[3].kind = BlockKind::Text;
        LayoutHooks hooks;
        hooks.visible = [](const Block&) { return true; };
        hooks.height = [](const Block& b, float) { return b.kind == BlockKind::Divider ? 1.0f : 20.0f; };
        float total = 0.0f;
        const std::vector<Placed> placed = LayoutBlocks(list, 400.0f, hooks, total);
        CHECK(placed.size() == 4);
        CHECK(placed[0].bx == 0.0f && placed[0].bw == 400.0f && placed[0].x == 10.0f && placed[0].w == 380.0f && placed[0].y == 10.0f && placed[0].h == 20.0f && placed[0].bh == 40.0f);
        CHECK(placed[1].bw == 200.0f && placed[1].bx == 200.0f && placed[1].by == 40.0f + 8.0f + 5.0f);   // half the column, at the end, 8 + 5 below
        CHECK(placed[2].by == placed[1].by + 20.0f + 7.0f + 8.0f && placed[2].h == 1.0f);                // spaceAfter 7 then the 8 gap
        CHECK(placed[3].y == placed[2].by + 1.0f + 8.0f);
        CHECK(std::fabs(total - (placed[3].y + 20.0f)) < 0.001f);
        for (size_t i = 1; i < placed.size(); i++)
        {
            CHECK(placed[i].by >= placed[i - 1].by + placed[i - 1].bh);                                   // consecutive boxes never overlap
        }

        // a group with padding and a border: its children start inside both, the frame is as high as the content plus the insets
        std::vector<Block> grouped(1);
        grouped[0].kind = BlockKind::Group;
        grouped[0].text = L"Heading";
        grouped[0].appearance.padding = 16;
        grouped[0].appearance.borderWidth = 2;
        grouped[0].blocks.resize(1);
        grouped[0].blocks[0].kind = BlockKind::Text;
        LayoutHooks gh = hooks;
        gh.headingHeight = [](const Block&, float) { return 30.0f; };
        const std::vector<Placed> gp = LayoutBlocks(grouped, 300.0f, gh, total);
        CHECK(gp.size() == 2 && gp[0].block->kind == BlockKind::Group);
        CHECK(gp[1].x == 18.0f && gp[1].y == 18.0f + 30.0f && gp[1].w == 300.0f - 36.0f);
        CHECK(gp[0].h == 18.0f + 30.0f + 20.0f + 18.0f && gp[0].bh == gp[0].h);
    }


    // ---- checks (version 4): on a field and at the top level
    {
        Model m;
        CHECK(ParseModel(u8R"J({"version":4,"pages":[{"id":"toolkit","fields":[{"id":"TOOLKIT_PATH","label":"Toolkit","type":"path","checks":[
            {"kind":"folderExists","message":"Choose an existing folder."},
            {"kind":"contains","message":"Not a Toolkit folder.","severity":"warning","id":"layout","paths":["bin\\Toolkit.exe","config\\*.json"]},
            {"kind":"script","message":"Bad.","script":"chk0.ps1","arguments":"[TOOLKIT_PATH] two"}]}]}],
            "checks":[{"kind":"freeSpaceMb","message":"Space.","value":"[INSTALLDIR]","on":"ready","number":2000},{"kind":"equals","message":"Same.","value":"a","on":"toolkit","text":"b","expect":false}]})J", m));
        const auto& c = m.pages[0].fields[0].checks;
        CHECK(c.size() == 3);
        CHECK(c[0].kind == installo_checks::Kind::FolderExists && !c[0].warning && c[0].message == L"Choose an existing folder.");
        CHECK(c[1].kind == installo_checks::Kind::Contains && c[1].warning && c[1].id == L"layout" && c[1].paths.size() == 2 && c[1].paths[1] == L"config\\*.json");
        CHECK(c[2].kind == installo_checks::Kind::Script && c[2].script == L"chk0.ps1" && c[2].arguments == L"[TOOLKIT_PATH] two");
        CHECK(m.checks.size() == 2 && m.checks[0].value == L"[INSTALLDIR]" && m.checks[0].on == L"ready" && m.checks[0].number == 2000);
        CHECK(m.checks[1].kind == installo_checks::Kind::EqualTo && m.checks[1].text == L"b" && !m.checks[1].expect);
        // an unknown kind makes the whole file unusable (the build never writes one)
        Model bad;
        CHECK(!ParseModel(u8R"J({"version":4,"pages":[{"id":"p","fields":[{"id":"F","label":"F","type":"text","checks":[{"kind":"nope","message":"x"}]}]}]})J", bad));
        // a model with only top-level checks is not empty
        Model only;
        CHECK(ParseModel(u8R"J({"version":4,"pages":[],"checks":[{"kind":"fileExists","message":"x","value":"C:\\a","on":"ready"}]})J", only));
        CHECK(!only.Empty());
    }

    std::printf(failures == 0 ? "OK\n" : "%d failure(s)\n", failures);
    return failures == 0 ? 0 : 1;
}
