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
        CHECK(!ParseModel("{\"version\":4,\"pages\":[]}", bad));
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

    std::printf(failures == 0 ? "OK\n" : "%d failure(s)\n", failures);
    return failures == 0 ? 0 : 1;
}
