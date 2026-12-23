// Self test of the custom action logic. Console program, never shipped. It touches only files below a fresh folder in %TEMP% (no registry,
// no firewall, no services, no installs) and is run by tests/Installo.Core.Tests/Build/CustomActions/NativeCustomActionsSelfTests.cs.
// Built by build-native.ps1 into bin\<x86|x64>\CustomActionsSelfTest.exe (project: CustomActionsSelfTest.vcxproj).
// Manual build from a VS developer prompt in the parent folder:
//   cl /nologo /EHsc /std:c++17 /W4 /DUNICODE /D_UNICODE selftest\SelfTest.cpp common.cpp safefile.cpp propstore.cpp jsonedit.cpp xmledit.cpp
//      /link msi.lib ole32.lib oleaut32.lib shell32.lib advapi32.lib uuid.lib
#include "../certificate.h"
#include "../common.h"
#include "../managed.h"
#include "../../Shared/CheckEngine.h"
#include "../steps.cpp"  // the step logic lives in an unnamed namespace: the test is compiled together with it

#include <sddl.h>
#include <algorithm>
#include <shellapi.h>
#include <shlobj.h>
#include <winioctl.h>

#include <cstdio>
#include <string>

#pragma comment(lib, "crypt32.lib")

using namespace installo;

static int failures = 0;

static void Report(bool ok, const char* name) {
    if (!ok) {
        std::printf("FAIL %s\n", name);
        ++failures;
    }
}

template <typename Fn>
static bool Throws(Fn fn) {
    try {
        fn();
    } catch (const Error&) {
        return true;
    }

    return false;
}

template <typename Fn>
static bool ThrowsText(Fn fn, const wchar_t* part) {
    try {
        fn();
    } catch (const Error& e) {
        return e.message.find(part) != std::wstring::npos;
    }

    return false;
}

// ---------------------------------------------------------------- JSON text editing

static void Expect(const char* name, const std::string& text, const char* pointer, const char* type, const char* value, const std::string& expected) {
    try {
        const std::string actual = jsonedit::SetValue(text, pointer, type, value);
        if (actual != expected) {
            std::printf("FAIL %s\n--- expected\n%s\n--- actual\n%s\n", name, expected.c_str(), actual.c_str());
            ++failures;
        }
    } catch (const Error& e) {
        std::printf("FAIL %s: unexpected error %ls\n", name, e.message.c_str());
        ++failures;
    }
}

static void ExpectError(const char* name, const std::string& text, const char* pointer, const char* type, const char* value) {
    try {
        jsonedit::SetValue(text, pointer, type, value);
        std::printf("FAIL %s: expected an error\n", name);
        ++failures;
    } catch (const Error&) {
    }
}

static void JsonTests() {
    const std::string pretty = "{\n  // comment\n  \"Logging\": {\n    \"LogLevel\": {\n      \"Default\": \"Information\",\n    }\n  },\n  \"Port\": 80\n}\n";
    Expect("replace string keeps comments", pretty, "/Logging/LogLevel/Default", "String", "Debug",
           "{\n  // comment\n  \"Logging\": {\n    \"LogLevel\": {\n      \"Default\": \"Debug\",\n    }\n  },\n  \"Port\": 80\n}\n");
    Expect("replace number", pretty, "/Port", "Number", "8080",
           "{\n  // comment\n  \"Logging\": {\n    \"LogLevel\": {\n      \"Default\": \"Information\",\n    }\n  },\n  \"Port\": 8080\n}\n");
    Expect("add member after trailing comma", pretty, "/Logging/LogLevel/System", "String", "Warning",
           "{\n  // comment\n  \"Logging\": {\n    \"LogLevel\": {\n      \"Default\": \"Information\",\n      \"System\": \"Warning\"\n    }\n  },\n  \"Port\": 80\n}\n");
    Expect("add member to root", pretty, "/Name", "String", "A \"b\"",
           "{\n  // comment\n  \"Logging\": {\n    \"LogLevel\": {\n      \"Default\": \"Information\",\n    }\n  },\n  \"Port\": 80,\n  \"Name\": \"A \\\"b\\\"\"\n}\n");
    Expect("create nested objects", "{\n  \"A\": 1\n}", "/B/C", "Boolean", "TRUE", "{\n  \"A\": 1,\n  \"B\": {\n    \"C\": true\n  }\n}");
    Expect("compact add", "{\"A\":1}", "/B", "Number", "2", "{\"A\":1,\"B\":2}");
    Expect("compact nested", "{\"A\":1}", "/B/C", "Null", "", "{\"A\":1,\"B\":{\"C\":null}}");
    Expect("empty object pretty", "{\n}\n", "/A", "String", "x", "{\n  \"A\": \"x\"\n}\n");
    Expect("crlf preserved", "{\r\n  \"A\": 1\r\n}", "/B", "Number", "2", "{\r\n  \"A\": 1,\r\n  \"B\": 2\r\n}");
    Expect("array index", "{\"L\":[1,2,3]}", "/L/1", "Number", "9", "{\"L\":[1,9,3]}");
    Expect("array append", "{\"L\":[1,2]}", "/L/-", "Number", "3", "{\"L\":[1,2,3]}");
    Expect("json value", "{\"A\":1}", "/A", "Json", " {\"x\": [1,2]} ", "{\"A\":{\"x\": [1,2]}}");
    Expect("escaped pointer", "{\"a/b\":1,\"c~d\":2}", "/a~1b", "Number", "5", "{\"a/b\":5,\"c~d\":2}");
    Expect("unicode escape key", "{\"\\u0041\":1}", "/A", "Number", "2", "{\"\\u0041\":2}");
    Expect("surrogate pair is accepted", "{\"A\":\"\\ud83d\\ude00\"}", "/B", "Number", "2", "{\"A\":\"\\ud83d\\ude00\",\"B\":2}");
    Expect("tab indent", "{\n\t\"A\": 1\n}", "/B", "Number", "2", "{\n\t\"A\": 1,\n\t\"B\": 2\n}");
    ExpectError("bad number", pretty, "/Port", "Number", "abc");
    ExpectError("bad json", "{\"A\":", "/A", "String", "x");
    ExpectError("through scalar", pretty, "/Port/x", "String", "x");
    ExpectError("array out of range", "{\"L\":[1]}", "/L/5", "Number", "1");
    ExpectError("pointer without slash", pretty, "Port", "Number", "1");
    // L6: unpaired surrogates are rejected (a lone low surrogate used to underflow).
    ExpectError("lone high surrogate", "{\"A\":\"\\ud800\"}", "/B", "Number", "1");
    ExpectError("lone high surrogate before text", "{\"A\":\"\\ud800x\"}", "/B", "Number", "1");
    ExpectError("lone low surrogate", "{\"A\":\"\\udc00\"}", "/B", "Number", "1");
    ExpectError("high surrogate then non low surrogate", "{\"A\":\"\\ud800\\u0041\"}", "/B", "Number", "1");
    ExpectError("surrogate in a json value", "{\"A\":1}", "/A", "Json", "\"\\udfff\"");
}

// ---------------------------------------------------------------- CustomActionData

static const std::string config = "<configuration>\n  <appSettings>\n    <add key=\"A\" value=\"1\"/>\n  </appSettings>\n</configuration>";
static void JsonActionTests() {
    const std::string doc = "{\n  \"Urls\": [\"a\"],\n  \"Mode\": \"x\",\n  // keep\n  \"Port\": 80\n}\n";
    bool created = true;
    Report(jsonedit::EditText(doc, "/Mode", "ensure", "String", "y", &created) == doc && !created, "json: ensure keeps an existing value");
    const std::string ensured = jsonedit::EditText(doc, "/Log/Level", "Ensure", "String", "Info", &created);
    Report(created && ensured.find("\"Log\": {") != std::string::npos && ensured.find("\"Level\": \"Info\"") != std::string::npos, "json: ensure creates a missing value");
    Report(jsonedit::UndoText(ensured, "/Log/Level", "Ensure", "String", "Info").find("Level") == std::string::npos, "json: uninstall removes what ensure created");
    const std::string added = jsonedit::EditText(doc, "/Urls", "add", "String", "b", nullptr);
    Report(added.find("[\"a\",\"b\"]") != std::string::npos, "json: add appends to an array");
    Report(jsonedit::EditText(added, "/Urls", "add", "String", "b", nullptr) == added, "json: add does not duplicate an equal item");
    jsonedit::EditText(doc, "/Urls", "add", "String", "b", &created);
    Report(created, "json: add that inserts is remembered for uninstall");
    jsonedit::EditText(added, "/Urls", "add", "String", "b", &created);
    Report(!created, "json: add of an item that is already there is not undone on uninstall");
    Report(jsonedit::UndoText(added, "/Urls", "Add", "String", "b") == doc, "json: uninstall removes the added item");
    Report(jsonedit::EditText(doc, "/Hosts", "add", "Json", "{ \"h\": 1 }", nullptr).find("\"Hosts\": [{ \"h\": 1 }]") != std::string::npos,
           "json: add creates a missing array");
    Report(Throws([&] { jsonedit::EditText(doc, "/Mode", "add", "String", "z", nullptr); }), "json: add to a value that is not an array is refused");
    Report(jsonedit::EditText(doc, "/Mode", "remove", "", "", nullptr) == "{\n  \"Urls\": [\"a\"],\n  // keep\n  \"Port\": 80\n}\n",
           "json: remove takes the whole line and keeps the comment of the next member");
    Report(jsonedit::EditText(doc, "/Port", "remove", "", "", nullptr) == "{\n  \"Urls\": [\"a\"],\n  \"Mode\": \"x\"\n}\n",
           "json: removing the last member removes the comma before it (and its comment)");
    Report(jsonedit::EditText("{\"a\":1,\"b\":2}", "/a", "remove", "", "", nullptr) == "{\"b\":2}", "json: remove in compact text");
    Report(jsonedit::EditText(doc, "/Urls/0", "remove", "", "", nullptr).find("\"Urls\": []") != std::string::npos, "json: remove an array item");
    Report(jsonedit::EditText(doc, "/Nope", "remove", "", "", nullptr) == doc, "json: removing a missing member changes nothing");
}

// MSXML saves with CRLF line ends; the checks compare LF text.
static std::string Lf(std::string text) {
    text.erase(std::remove(text.begin(), text.end(), '\r'), text.end());
    return text;
}

static void XmlActionTests() {
    std::string out;
    bool created = false;
    Report(xmledit::EditXml(config, L"Ensure", L"/configuration/appSettings/add[@key='A']/@value", L"2", L"", out, &created) == 0 && Lf(out) == config && !created,
           "xml: ensure keeps an existing node");
    Report(xmledit::EditXml(config, L"Ensure", L"/configuration/appSettings/add[@key='B']/@value", L"2", L"", out, &created) == 1 && created &&
               Lf(out).find("<add key=\"B\" value=\"2\"/>") != std::string::npos && Lf(out).find("\n    <add key=\"B\"") != std::string::npos,
           "xml: ensure creates the element with its predicate and the attribute, indented like its siblings");
    std::string undone;
    xmledit::UndoBytes(out, L"Ensure", L"/configuration/appSettings/add[@key='B']/@value", L"2", L"", undone);
    Report(Lf(undone).find("key=\"B\"") != std::string::npos && Lf(undone).find("value=\"2\"") == std::string::npos, "xml: uninstall removes the attribute ensure created");
    Report(xmledit::EditXml(config, L"Ensure", L"/configuration/system.web/compilation/@debug", L"false", L"", out, &created) == 1 &&
               Lf(out).find("<system.web>") != std::string::npos && Lf(out).find("<compilation debug=\"false\"/>") != std::string::npos,
           "xml: ensure creates nested missing elements");
    Report(Throws([&] { xmledit::EditXml(config, L"Ensure", L"//add[@key='C']", L"", L"", out, nullptr); }), "xml: ensure refuses a path that is not simple");
    Report(Throws([&] { xmledit::EditXml(config, L"Ensure", L"/other/x", L"", L"", out, nullptr); }), "xml: ensure refuses another document element");

    Report(xmledit::EditXml(config, L"Add", L"/configuration/appSettings", L"<add key=\"C\" value=\"3\" />", L"", out, nullptr) == 1 &&
               Lf(out).find("\n    <add key=\"C\" value=\"3\"/>\n  </appSettings>") != std::string::npos,
           "xml: add appends the element with the indentation of its siblings");
    std::string again;
    Report(xmledit::EditXml(out, L"Add", L"/configuration/appSettings", L"<add key=\"C\" value=\"3\"/>", L"", again, nullptr) == 0 && Lf(again) == Lf(out),
           "xml: add does not duplicate an equal element");
    xmledit::UndoBytes(out, L"Add", L"/configuration/appSettings", L"<add key=\"C\" value=\"3\"/>", L"", undone);
    Report(Lf(undone).find("key=\"C\"") == std::string::npos && Lf(undone).find("key=\"A\"") != std::string::npos, "xml: uninstall removes the added element");
    Report(Throws([&] { xmledit::EditXml(config, L"Add", L"/configuration/appSettings", L"<a/><b/>", L"", out, nullptr); }), "xml: add needs exactly one element");
    Report(Throws([&] { xmledit::EditXml(config, L"Add", L"/configuration/nope", L"<a/>", L"", out, nullptr); }), "xml: add needs a parent");

    Report(xmledit::EditXml(config, L"Remove", L"//add[@key='A']", L"", L"", out, nullptr) == 1 && Lf(out).find("<add") == std::string::npos &&
               Lf(out).find("<appSettings>\n  </appSettings>") != std::string::npos,
           "xml: remove takes the element and its indentation");
    Report(xmledit::EditXml(config, L"Remove", L"//add/@value", L"", L"", out, nullptr) == 1 && Lf(out).find("<add key=\"A\"/>") != std::string::npos,
           "xml: remove an attribute");
    Report(xmledit::EditXml(config, L"Remove", L"//nothing", L"", L"", out, nullptr) == 0 && Lf(out) == config, "xml: removing nothing changes nothing");

    const std::string ns = "<c xmlns=\"urn:x\">\n  <s/>\n</c>";
    Report(xmledit::EditXml(ns, L"Ensure", L"/p:c/p:s/p:item[@id='1']", L"v", L"p=urn:x", out, nullptr) == 1 && Lf(out).find("<item id=\"1\">v</item>") != std::string::npos,
           "xml: ensure with a namespace prefix creates elements in that namespace");
}

static void DataTests() {
    const std::wstring us(1, kFieldSeparator);
    const std::wstring rs(1, kRecordSeparator);

    // C1: a repeated key is an error (a later duplicate used to win).
    Report(Throws([&] { ParseData(L"Op=install" + us + L"Token=A" + us + L"Token=B"); }), "ParseData rejects a duplicate key");
    Report(!Throws([&] { ParseData(L"Op=install" + us + L"Token=A" + rs + L"Op=remove" + us + L"Token=B"); }), "ParseData allows the same key in different records");
    {
        const auto records = ParseData(L"A=1=2" + us + L"B=" + rs + L"C=3");
        Report(records.size() == 2 && records[0].Get(L"A") == L"1=2" && records[0].Has(L"B") && records[1].Get(L"C") == L"3", "ParseData splits at the first equals sign");
    }

    // EncodeData enforces the same rules as the C# encoder, and more.
    Record ok;
    ok.Set(L"Key", L"a\tb\r\nc [x] {y} \"z\" \\");
    Report(!Throws([&] { EncodeData({ok}); }), "EncodeData allows tab, CR, LF and punctuation");
    for (const wchar_t bad : {kFieldSeparator, kRecordSeparator, L'\x01', L'\x08', L'\x1B', L'\0'}) {
        Record r;
        r.Set(L"Key", std::wstring(L"x") + bad + L"y");
        Report(Throws([&] { EncodeData({r}); }), "EncodeData rejects a control character in a value");
    }

    Record badKey;
    badKey.Set(L"a=b", L"v");
    Report(Throws([&] { EncodeData({badKey}); }), "EncodeData rejects '=' in a key");
    Record separatorKey;
    separatorKey.Set(std::wstring(L"a") + kRecordSeparator, L"v");
    Report(Throws([&] { EncodeData({separatorKey}); }), "EncodeData rejects a separator in a key");

    Report(IsSafeText(L"plain\ttext\r\n"), "IsSafeText accepts tab CR LF");
    Report(!IsSafeText(std::wstring(1, L'\x1F')) && !IsSafeText(std::wstring(1, L'\x1E')) && !IsSafeText(std::wstring(L"a\x0b")), "IsSafeText rejects control characters");

    // An injected "Token" through a value cannot survive: the whole text is rejected before it is encoded.
    Record injected;
    injected.Set(L"Value", L"x" + us + L"Token=..\\..\\Users\\me\\p");
    Report(Throws([&] { EncodeData({injected}); }), "a value that tries to add a key is rejected");
}

// ---------------------------------------------------------------- Token, Idx, records, journal paths

static Record GoodRecord() {
    Record r;
    r.Set(L"Op", L"install");
    r.Set(L"Token", L"0123456789ABCDEF0123456789ABCDEF");
    r.Set(L"Idx", L"3");
    r.Set(L"ProductCode", L"{01234567-89AB-CDEF-0123-456789ABCDEF}");
    r.Set(L"Mode", L"install");
    return r;
}

static void IdentityTests() {
    Report(IsValidToken(L"0123456789ABCDEF0123456789ABCDEF"), "valid token");
    Report(!IsValidToken(L"0123456789abcdef0123456789abcdef"), "lower case token is rejected");
    Report(!IsValidToken(L"..\\..\\Users\\me\\p"), "path as token is rejected");
    Report(!IsValidToken(L"0123456789ABCDEF0123456789ABCDE"), "short token is rejected");
    Report(!IsValidToken(L"0123456789ABCDEF0123456789ABCDEFG"), "long token is rejected");
    Report(IsValidIdx(L"0") && IsValidIdx(L"123456789"), "valid idx");
    Report(!IsValidIdx(L"") && !IsValidIdx(L"1234567890") && !IsValidIdx(L"1a") && !IsValidIdx(L"-1") && !IsValidIdx(L"..\\x"), "invalid idx");
    Report(IsPropertyName(L"HTTP_PORT") && IsPropertyName(L"a.b_9") && !IsPropertyName(L"9a") && !IsPropertyName(L"") && !IsPropertyName(L"a b") && !IsPropertyName(L"#File"),
           "property names");
    Report(IsProductCode(L"{01234567-89AB-CDEF-0123-456789abcdef}") && !IsProductCode(L"01234567-89AB-CDEF-0123-456789ABCDEF") && !IsProductCode(L"{x}"), "product code");

    Report(!Throws([] { ValidateRecord(GoodRecord()); }), "a good record is accepted");
    for (const wchar_t* key : {L"Op", L"Token", L"Idx", L"ProductCode", L"Mode"}) {
        Record r = GoodRecord();
        r.Set(key, L"bad value");
        Report(Throws([&] { ValidateRecord(r); }), "a record with a bad value is rejected");
    }

    Record missing;
    Report(Throws([&] { ValidateRecord(missing); }), "an empty record is rejected");

    // Journal paths are built only from validated parts and stay inside the folder.
    const std::wstring dir = L"C:\\JournalTest\\Journal";
    const std::wstring good = journal::PathIn(dir, L"0123456789ABCDEF0123456789ABCDEF", L"3", L"bak");
    Report(good == dir + L"\\0123456789ABCDEF0123456789ABCDEF.3.bak", "journal path of validated parts");
    Report(Throws([&] { journal::PathIn(dir, L"..\\..\\Users\\me\\p", L"3", L"bak"); }), "journal path rejects a traversal token");
    Report(Throws([&] { journal::PathIn(dir, L"0123456789ABCDEF0123456789ABCDEF", L"..\\3", L"bak"); }), "journal path rejects a traversal idx");
    Report(Throws([&] { journal::PathIn(dir, L"0123456789ABCDEF0123456789ABCDEF", L"3", L"..\\bak"); }), "journal path rejects a traversal extension");
    Report(Throws([&] { journal::PathIn(dir, L"0123456789ABCDEF0123456789ABCDEF", L"3", L""); }), "journal path rejects an empty extension");
}

// ---------------------------------------------------------------- Templates and expansion

static void TemplateTests() {
    std::set<std::wstring> refs;
    bool needsFormat = false;
    std::wstring text = ScanTemplate(L"Level=[LOG_LEVEL];Dir=[INSTALLDIR]x", refs, needsFormat);
    Report(refs.size() == 2 && refs.count(L"LOG_LEVEL") == 1 && refs.count(L"INSTALLDIR") == 1 && !needsFormat, "property references are collected");
    Report(text == std::wstring(L"Level=") + kRefOpen + L"LOG_LEVEL" + kRefClose + L";Dir=" + kRefOpen + L"INSTALLDIR" + kRefClose + L"x", "property references become markers");

    refs.clear();
    text = ScanTemplate(L"{\"a\":[1,2],\"b\":[\"x\"]}", refs, needsFormat);
    Report(refs.empty() && needsFormat && text.find(L"[\\[]") != std::wstring::npos, "JSON brackets are escaped, not treated as references");

    refs.clear();
    text = ScanTemplate(L"[#File1] and [$Comp] and [\\[]", refs, needsFormat);
    Report(refs.empty() && needsFormat && text == L"[#File1] and [$Comp] and [\\[]", "file, component and escape references are kept for formatting");

    // An environment reference is never resolved live (a repair is started by a standard user): it stays literal text.
    refs.clear();
    text = ScanTemplate(L"[%TEMP]", refs, needsFormat);
    Report(refs.empty() && needsFormat && text == L"[\\[]%TEMP[\\]]", "an environment reference is escaped to literal text");

    refs.clear();
    text = ScanTemplate(L"//add[@key='Port']/@value", refs, needsFormat);
    Report(refs.empty() && needsFormat, "an XPath in a value column is escaped");

    // Expansion: install mode takes the values carried with the record.
    Record record = GoodRecord();
    record.Set(L"Value", L"v=" + std::wstring(1, kRefOpen) + L"A" + kRefClose + L"/" + kRefOpen + L"B" + kRefClose);
    record.Set(L"P.A", L"one");
    record.Set(L"P.B", L"[A] {x} [#F]");
    record.Set(L"Name", L"literal [A]");
    Record expanded;
    std::wstring reason;
    Report(ExpandRecord(record, nullptr, expanded, reason) && expanded.Get(L"Value") == L"v=one/[A] {x} [#F]", "install mode expands from the carried values, once");
    Report(expanded.Get(L"Name") == L"literal [A]" && !expanded.Has(L"P.A"), "literal columns are untouched and P. keys are dropped");

    // Maintenance ignores the carried (attacker controlled) values and uses the saved ones.
    Record maintenance = record;
    maintenance.Set(L"Mode", L"maintenance");
    maintenance.Set(L"P.A", L"EVIL");
    std::map<std::wstring, std::wstring> saved{{L"A", L"saved-a"}, {L"B", L"saved-b"}};
    Report(ExpandRecord(maintenance, &saved, expanded, reason) && expanded.Get(L"Value") == L"v=saved-a/saved-b", "maintenance mode uses the saved values");
    Report(!ExpandRecord(maintenance, nullptr, expanded, reason) && !reason.empty(), "maintenance without saved values fails");
    std::map<std::wstring, std::wstring> partial{{L"A", L"x"}};
    Report(!ExpandRecord(maintenance, &partial, expanded, reason), "maintenance with a missing value fails");
    std::map<std::wstring, std::wstring> unsafe{{L"A", L"x"}, {L"B", std::wstring(L"y") + kFieldSeparator + L"Token=z"}};
    Report(!ExpandRecord(maintenance, &unsafe, expanded, reason), "a saved value with a control character is refused");

    // N1: a name missing from the store takes the authored default (D. key), never the live/carried value, and is reported for saving.
    Record upgrade = maintenance;
    upgrade.Set(L"Value", std::wstring(L"v=") + kRefOpen + L"A" + kRefClose + L"/" + kRefOpen + L"NEWPROP" + kRefClose);
    upgrade.Set(L"D.NEWPROP", L"authored");
    upgrade.Set(L"D.A", L"authored");
    upgrade.Set(L"P.NEWPROP", L"EVIL");
    std::map<std::wstring, std::wstring> onlyA{{L"A", L"saved-a"}};
    std::map<std::wstring, std::wstring> filled;
    Report(ExpandRecord(upgrade, &onlyA, expanded, reason, &filled) && expanded.Get(L"Value") == L"v=saved-a/authored" &&
               filled.size() == 1 && filled[L"NEWPROP"] == L"authored" && !expanded.Has(L"D.NEWPROP"),
           "maintenance fills a name missing from the store with the authored default");
    filled.clear();
    Report(ExpandRecord(upgrade, nullptr, expanded, reason, &filled) && expanded.Get(L"Value") == L"v=authored/authored" && filled.size() == 2,
           "maintenance without any store uses the authored defaults");
    upgrade.Set(L"D.NEWPROP", std::wstring(L"x") + kFieldSeparator + L"y");
    Report(!ExpandRecord(upgrade, &onlyA, expanded, reason), "an authored default with a control character is refused");
    Record noDefault = maintenance;
    Report(!ExpandRecord(noDefault, &onlyA, expanded, reason), "a missing name without an authored default still fails");

    // N2: the "save" operation (written by the deferred action itself) is a valid record.
    Record save = GoodRecord();
    save.Set(L"Op", L"save");
    save.Set(L"P.A", L"one");
    bool saveOk = true;
    try { ValidateRecord(save); } catch (const Error&) { saveOk = false; }
    Report(saveOk, "a save record is valid");
    save.Set(L"Op", L"purge");
    bool badOk = true;
    try { ValidateRecord(save); } catch (const Error&) { badOk = false; }
    Report(!badOk, "an unknown operation is invalid");

    Record broken = GoodRecord();
    broken.Set(L"Value", std::wstring(1, kRefOpen) + L"NoClose");
    Report(!ExpandRecord(broken, nullptr, expanded, reason), "an unterminated reference fails");
}

// ---------------------------------------------------------------- Files: links, hard links, folder permissions

static std::wstring MakeTempFolder() {
    wchar_t temp[MAX_PATH]{};
    GetTempPathW(MAX_PATH, temp);
    GUID guid{};
    CoCreateGuid(&guid);
    wchar_t name[64]{};
    StringFromGUID2(guid, name, 64);
    std::wstring dir = std::wstring(temp) + L"installo-selftest-" + (name + 1);
    dir.pop_back();  // the closing brace
    CreateDirectoryW(dir.c_str(), nullptr);
    return dir;
}

static void WriteText(const std::wstring& path, const std::string& text) {
    WriteAllBytes(path, text);
}

static void RunHidden(const std::wstring& commandLine) {
    std::wstring mutableLine = commandLine;
    STARTUPINFOW startup{};
    startup.cb = sizeof(startup);
    PROCESS_INFORMATION info{};
    if (CreateProcessW(nullptr, mutableLine.data(), nullptr, nullptr, FALSE, CREATE_NO_WINDOW, nullptr, nullptr, &startup, &info) != FALSE) {
        WaitForSingleObject(info.hProcess, 30000);
        CloseHandle(info.hProcess);
        CloseHandle(info.hThread);
    }
}

static bool OpensWith(const std::wstring& path, bool requireProtectedFolder) {
    try {
        VerifiedFile::Open(path, requireProtectedFolder);
        return true;
    } catch (const Error&) {
        return false;
    }
}

static void FileTests() {
    const std::wstring root = MakeTempFolder();
    const std::wstring real = root + L"\\real";
    const std::wstring file = real + L"\\app.json";
    CreateDirectoryW(real.c_str(), nullptr);
    WriteText(file, "{\"A\":1}");

    // A normal file in a folder only the owner can write is accepted, and read and replace go through the handle.
    Report(OpensWith(file, false), "a normal file is accepted (the user temp folder is writable by its owner, so the folder check is off here)");
    {
        const VerifiedFile verified = VerifiedFile::Open(file, false);
        Report(verified.ReadAll() == "{\"A\":1}", "ReadAll reads through the handle");
        verified.Replace("{\"A\":22}");
        Report(verified.ReadAll() == "{\"A\":22}", "Replace writes through the handle");
        verified.Replace("{}");
        Report(verified.ReadAll() == "{}", "Replace truncates (SetEndOfFile)");
    }
    Report(ReadAllBytes(file) == "{}", "the file has the replaced content");

    // Relative and device paths are refused.
    Report(!OpensWith(L"app.json", true), "a relative path is refused");
    Report(!OpensWith(L"\\\\localhost\\c$\\Windows\\win.ini", false), "a UNC path is refused");
    Report(!OpensWith(real + L"\\missing.json", true), "a missing file is refused");

    // H1: a junction on a path component is refused.
    const std::wstring junction = root + L"\\junction";
    RunHidden(L"cmd.exe /c mklink /J \"" + junction + L"\" \"" + real + L"\"");
    if (GetFileAttributesW(junction.c_str()) == INVALID_FILE_ATTRIBUTES) {
        std::printf("FAIL could not create a junction for the test\n");
        ++failures;
    } else {
        Report(!OpensWith(junction + L"\\app.json", false), "a file behind a junction is refused");
        Report(ThrowsText([&] { VerifiedFile::Open(junction + L"\\app.json", false); }, L"link"), "the junction message mentions a link");
        const std::wstring backup = root + L"\\junction.bak";
        Report(Throws([&] { jsonedit::EditFile(junction + L"\\app.json", L"/A", "Number", "5", backup, false); }), "the JSON edit refuses a junction");
        Report(ReadAllBytes(file) == "{}", "the target of the junction was not changed");
    }

    // H1: a file with a second hard link is refused (editing it would also change the other name).
    const std::wstring linked = real + L"\\linked.json";
    const std::wstring other = root + L"\\other.json";
    WriteText(linked, "{\"B\":1}");
    if (CreateHardLinkW(other.c_str(), linked.c_str(), nullptr) == FALSE) {
        std::printf("FAIL could not create a hard link for the test\n");
        ++failures;
    } else {
        Report(!OpensWith(linked, false), "a file with two hard links is refused");
        Report(ThrowsText([&] { VerifiedFile::Open(linked, false); }, L"hard link"), "the hard link message says so");
        Report(Throws([&] { jsonedit::EditFile(linked, L"/B", "Number", "9", root + L"\\hl.bak", false); }), "the JSON edit refuses a hard linked file");
        Report(ReadAllBytes(other) == "{\"B\":1}", "the other name of the hard link was not changed");
    }

    // The edit itself: the backup holds the original bytes, the file the new value.
    const std::wstring editable = real + L"\\edit.json";
    const std::wstring editBackup = root + L"\\edit.bak";
    WriteText(editable, "{\n  \"Port\": 80\n}\n");
    jsonedit::EditFile(editable, L"/Port", "Number", "8080", editBackup, false);
    Report(ReadAllBytes(editable) == "{\n  \"Port\": 8080\n}\n", "JSON edit through a verified handle");
    Report(ReadAllBytes(editBackup) == "{\n  \"Port\": 80\n}\n", "JSON edit saved the original bytes");

    // XML edit through a verified handle. The XPath brackets survive (it is a literal column).
    const std::wstring xmlFile = real + L"\\app.config";
    const std::wstring xmlBackup = root + L"\\xml.bak";
    WriteText(xmlFile, "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<configuration><appSettings><add key=\"Port\" value=\"80\"/><add key=\"Other\" value=\"x\"/></appSettings></configuration>");
    xmledit::EditFile(xmlFile, L"//add[@key='Port']/@value", L"9000", L"", xmlBackup, false);
    const std::string edited = ReadAllBytes(xmlFile);
    Report(edited.find("key=\"Port\" value=\"9000\"") != std::string::npos && edited.find("key=\"Other\" value=\"x\"") != std::string::npos,
           "XPath with brackets edits only the selected node");
    Report(ReadAllBytes(xmlBackup).find("value=\"80\"") != std::string::npos, "XML edit saved the original bytes");
    Report(Throws([&] { xmledit::EditFile(junction + L"\\app.config", L"//add/@value", L"1", L"", root + L"\\x2.bak", false); }), "the XML edit refuses a junction");

    // XML hardening: a DTD is refused, and a missing node is an error.
    std::string output;
    Report(Throws([&] {
        xmledit::EditBytes("<!DOCTYPE a [<!ENTITY e \"x\">]><a>&e;</a>", L"/a", L"v", L"", output);
    }), "a DOCTYPE is refused");
    Report(Throws([&] { xmledit::EditBytes("<a><b/></a>", L"/a/c", L"v", L"", output); }), "an XPath that matches nothing is an error");
    Report(xmledit::EditBytes("<a xmlns=\"urn:x\"><b>1</b></a>", L"/p:a/p:b", L"2", L"p=urn:x", output) == 1 && output.find(">2<") != std::string::npos, "namespaces work");

    // H1: folder permissions. A folder that grants Users write is refused for an elevated edit; an owner only folder is accepted.
    const std::wstring openFolder = root + L"\\usersWrite";
    const wchar_t* usersSddl = L"D:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;FA;;;OW)(A;OICI;0x1200a9;;;BU)(A;OICI;FA;;;BU)";
    PSECURITY_DESCRIPTOR descriptor = nullptr;
    if (ConvertStringSecurityDescriptorToSecurityDescriptorW(usersSddl, SDDL_REVISION_1, &descriptor, nullptr) != FALSE) {
        SECURITY_ATTRIBUTES attributes{sizeof(attributes), descriptor, FALSE};
        CreateDirectoryW(openFolder.c_str(), &attributes);
        LocalFree(descriptor);
        WriteText(openFolder + L"\\app.json", "{\"A\":1}");
        Report(IsFolderWritableByUsers(openFolder), "a folder with Users full control is reported as writable");
        Report(!OpensWith(openFolder + L"\\app.json", true), "a file in a Users-writable folder is refused");
        Report(OpensWith(openFolder + L"\\app.json", false), "the folder check can be switched off for tests");
    } else {
        std::printf("FAIL could not build a security descriptor for the test\n");
        ++failures;
    }

    const wchar_t* readOnlySddl = L"D:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1200a9;;;BU)(A;OICI;0x1200a9;;;WD)";
    const std::wstring readFolder = root + L"\\usersRead";
    if (ConvertStringSecurityDescriptorToSecurityDescriptorW(readOnlySddl, SDDL_REVISION_1, &descriptor, nullptr) != FALSE) {
        SECURITY_ATTRIBUTES attributes{sizeof(attributes), descriptor, FALSE};
        CreateDirectoryW(readFolder.c_str(), &attributes);
        LocalFree(descriptor);
        Report(!IsFolderWritableByUsers(readFolder), "read and execute for Users and Everyone is not writable");
    }

    const wchar_t* modifySddl = L"D:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1301bf;;;AU)";
    const std::wstring modifyFolder = root + L"\\authModify";
    if (ConvertStringSecurityDescriptorToSecurityDescriptorW(modifySddl, SDDL_REVISION_1, &descriptor, nullptr) != FALSE) {
        SECURITY_ATTRIBUTES attributes{sizeof(attributes), descriptor, FALSE};
        CreateDirectoryW(modifyFolder.c_str(), &attributes);
        LocalFree(descriptor);
        Report(IsFolderWritableByUsers(modifyFolder), "modify for Authenticated Users is writable");
    }

    // Any trustee that is not SYSTEM, Administrators or TrustedInstaller with write access counts (here a made-up domain user SID).
    const wchar_t* oneUserSddl = L"D:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1301bf;;;S-1-5-21-1111111111-2222222222-3333333333-1105)";
    const std::wstring userFolder = root + L"\\oneUser";
    if (ConvertStringSecurityDescriptorToSecurityDescriptorW(oneUserSddl, SDDL_REVISION_1, &descriptor, nullptr) != FALSE) {
        SECURITY_ATTRIBUTES attributes{sizeof(attributes), descriptor, FALSE};
        CreateDirectoryW(userFolder.c_str(), &attributes);
        LocalFree(descriptor);
        Report(IsFolderWritableByUsers(userFolder), "write access for a single non-admin user is writable");
    }

    const wchar_t* adminOnlySddl = L"D:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1200a9;;;BU)";
    const std::wstring adminFolder = root + L"\\adminOnly";
    if (ConvertStringSecurityDescriptorToSecurityDescriptorW(adminOnlySddl, SDDL_REVISION_1, &descriptor, nullptr) != FALSE) {
        SECURITY_ATTRIBUTES attributes{sizeof(attributes), descriptor, FALSE};
        CreateDirectoryW(adminFolder.c_str(), &attributes);
        LocalFree(descriptor);
        Report(!IsFolderWritableByUsers(adminFolder), "SYSTEM and Administrators full control with Users read only is not writable");
    }

    // The owner of a folder can open it at any time, whatever its permissions say now.
    {
        HANDLE token = nullptr;
        BYTE user[sizeof(TOKEN_USER) + SECURITY_MAX_SID_SIZE]{};
        DWORD size = 0;
        LPWSTR sid = nullptr;
        if (OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &token) != FALSE && GetTokenInformation(token, TokenUser, user, sizeof(user), &size) != FALSE &&
            ConvertSidToStringSidW(reinterpret_cast<TOKEN_USER*>(user)->User.Sid, &sid) != FALSE && !pinned::RunsAsSystem()) {
            const std::wstring sddl = L"O:" + std::wstring(sid) + L"D:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;FA;;;" + sid + L")";
            const std::wstring owned = root + L"\\owned";
            if (ConvertStringSecurityDescriptorToSecurityDescriptorW(sddl.c_str(), SDDL_REVISION_1, &descriptor, nullptr) != FALSE) {
                SECURITY_ATTRIBUTES attributes{sizeof(attributes), descriptor, FALSE};
                CreateDirectoryW(owned.c_str(), &attributes);
                LocalFree(descriptor);
                WriteText(owned + L"\\app.json", "{}");
                Report(ThrowsText([&] { VerifiedFile::Open(owned + L"\\app.json"); }, L"is owned by"), "a file in a folder owned by a user is refused");
                DeleteFileW((owned + L"\\app.json").c_str());
                RemoveDirectoryW(owned.c_str());
            }

            LocalFree(sid);
        }

        CloseHandle(token);
    }

    // Clean up (remove the link first so the junction target is not followed).
    RemoveDirectoryW(junction.c_str());
    for (const std::wstring& dir : {openFolder, readFolder, modifyFolder, userFolder, adminFolder}) {
        DeleteFileW((dir + L"\\app.json").c_str());
        RemoveDirectoryW(dir.c_str());
    }

    for (const wchar_t* name : {L"\\real\\app.json", L"\\real\\linked.json", L"\\real\\edit.json", L"\\real\\app.config", L"\\other.json", L"\\edit.bak", L"\\xml.bak"}) {
        DeleteFileW((root + name).c_str());
    }

    RemoveDirectoryW(real.c_str());
    RemoveDirectoryW(root.c_str());
}

// ---------------------------------------------------------------- scripts and .NET action data: property values as SYSTEM

static std::wstring ScriptLine(const wchar_t* file, const std::vector<Piece>& arguments) {
    return scripts::CommandLine(file, arguments, L"C:\\Windows\\System32");
}

static void PinnedTests() {
    const std::wstring open(1, kRefOpen);
    const std::wstring close(1, kRefClose);

    // Pieces survive the record encoding in order, and only values are marked as values.
    const auto pieces = pinned::SplitPieces(L"-Name " + open + L"NAME" + close + open + L"B" + close + L" -End");
    Report(pieces.size() == 4 && !pieces[0].value && pieces[1].value && pieces[2].value && pieces[3].text == L" -End", "a template splits into author text and values");
    Report(Throws([&] { pinned::SplitPieces(open + L"NoClose"); }), "an unterminated marker is refused");
    Record record = GoodRecord();
    record.Set(L"Mode", L"maintenance");
    pinned::PutPieces(record, L"Arguments", pieces);
    record.Set(L"P.NAME", L"EVIL");
    record.Set(L"P.B", L"EVIL");
    record.Set(L"D.NAME", L"");
    record.Set(L"D.B", L"");

    // A repair takes the saved values, also after a trip through CustomActionData.
    std::map<std::wstring, std::wstring> saved{{L"NAME", L"good"}, {L"B", L"[NAME]"}};
    Record expanded;
    std::wstring reason;
    const Record decoded = ParseData(EncodeData({record})).at(0);
    Report(ExpandRecord(decoded, &saved, expanded, reason) && pinned::JoinPieces(pinned::GetPieces(expanded, L"Arguments")) == L"-Name good[NAME] -End",
           "a repair uses the saved values and does not expand a value again");

    // Impersonated or per-user: no privilege to protect, so the values of this run.
    const Record live = pinned::Resolve(record, false);
    Report(pinned::JoinPieces(pinned::GetPieces(live, L"Arguments")) == L"-Name EVILEVIL -End", "without LocalSystem the values of this run are used");

    // KEY=value data: a value cannot add a key.
    Report(pinned::EncodePairs({{false, L"A="}, {true, L"x;B=evil%3B"}, {false, L";B=50%"}}) == L"A=x%3BB%3Devil%253B;B=50%25", "a value cannot add a key to the data");

    // Command lines.
    const wchar_t* exe = L"C:\\App\\Tool.exe";
    const wchar_t* ps1 = L"C:\\App\\a b.ps1";
    const wchar_t* cmd = L"C:\\App\\t.cmd";
    Report(ScriptLine(exe, {}) == L"\"C:\\App\\Tool.exe\"", "no arguments");
    Report(ScriptLine(ps1, {{false, L"-Mode full"}}) ==
               L"\"C:\\Windows\\System32\\WindowsPowerShell\\v1.0\\powershell.exe\" -NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"C:\\App\\a b.ps1\" -Mode full",
           "a PowerShell script runs with -File");
    Report(ScriptLine(cmd, {{false, L"one"}}) == L"\"C:\\Windows\\System32\\cmd.exe\" /d /c \"\"C:\\App\\t.cmd\" one\"", "a batch file runs through cmd.exe");
    Report(ScriptLine(exe, {{false, L"/n "}, {true, L"a /evil"}, {false, L" /q"}}) == L"\"C:\\App\\Tool.exe\" /n \"a /evil\" /q", "a value with a space stays one argument");
    Report(ScriptLine(exe, {{false, L"/n \""}, {true, L"a /evil"}, {false, L"\" /q"}}) == L"\"C:\\App\\Tool.exe\" /n \"a /evil\" /q", "a value inside the author's quotes is not quoted again");
    Report(ScriptLine(exe, {{false, L"/d "}, {true, L"C:\\a"}, {true, L" b\\"}}) == L"\"C:\\App\\Tool.exe\" /d \"C:\\a b\\\\\"", "adjacent values are one argument and the final backslash is doubled");
    Report(ScriptLine(exe, {{false, L"/d \""}, {true, L"C:\\a\\"}, {false, L"\" /q"}}) == L"\"C:\\App\\Tool.exe\" /d \"C:\\a\\\\\" /q", "a backslash before the author's closing quote is doubled");
    Report(ScriptLine(exe, {{false, L"/d \\"}, {true, L"a b"}}) == L"\"C:\\App\\Tool.exe\" /d \\\\\"a b\"", "a backslash before an added quote is doubled");
    {
        // What the program receives, parsed by Windows itself.
        const std::wstring line = ScriptLine(exe, {{false, L"/d \""}, {true, L"C:\\a b\\"}, {false, L"\" "}, {true, L"x y\\"}, {false, L" end"}});
        int count = 0;
        LPWSTR* argv = CommandLineToArgvW(line.c_str(), &count);
        Report(argv != nullptr && count == 5 && std::wstring(argv[2]) == L"C:\\a b\\" && std::wstring(argv[3]) == L"x y\\" && std::wstring(argv[4]) == L"end", "every value arrives as one argument");
        LocalFree(argv);
    }

    for (const wchar_t* bad : {L"a\" /evil \"", L"a\r\nb"}) {
        Report(Throws([&] { ScriptLine(exe, {{true, bad}}); }) && Throws([&] { ScriptLine(cmd, {{true, bad}}); }), "a quote or line break in a value is refused");
    }

    for (const wchar_t* bad : {L"a&calc", L"a|b", L"%PATH%", L"^", L"!x!", L">f", L"<f"}) {
        Report(Throws([&] { ScriptLine(cmd, {{true, bad}}); }), "a cmd.exe character in a value is refused for a batch file");
        Report(!Throws([&] { ScriptLine(exe, {{true, bad}}); }), "the same value is fine for a program");
    }

    Report(Throws([&] { ScriptLine(L"C:\\App\\x.vbs", {}); }), "another file type is refused");
    for (const wchar_t* bad : {L"a\xFF02 /evil", L"a\xFF3C"}) {
        Report(Throws([&] { ScriptLine(exe, {{true, bad}}); }), "a character that becomes a quote or backslash in an ANSI program is refused");
    }

    Report(!Throws([&] { ScriptLine(exe, {{true, L"\x05D0\x00E9\x4E2D"}}); }), "other letters are fine");

    // An empty value stays an argument; inside the author's text or quotes it adds nothing.
    Report(ScriptLine(exe, {{false, L"-A "}, {true, L""}, {false, L" -B"}}) == L"\"C:\\App\\Tool.exe\" -A \"\" -B", "an empty value stays an argument");
    Report(ScriptLine(cmd, {{true, L""}, {false, L" two"}}) == L"\"C:\\Windows\\System32\\cmd.exe\" /d /c \"\"C:\\App\\t.cmd\" \"\" two\"", "an empty value stays an argument of a batch file");
    Report(ScriptLine(exe, {{false, L"/a:"}, {true, L""}, {false, L" \""}, {true, L""}, {false, L"\""}}) == L"\"C:\\App\\Tool.exe\" /a: \"\"", "an empty value in author text or quotes adds nothing");

    // Backslashes on both sides of a value: the quote after them still closes, and the next value is still seen as unquoted.
    for (const wchar_t* sub : {L"", L"\\", L"x\\", L"\\\\"}) {
        const std::wstring line = ScriptLine(exe, {{false, L"\"C:\\"}, {true, sub}, {false, L"\" -Name "}, {true, L"a b"}});
        int count = 0;
        LPWSTR* argv = CommandLineToArgvW(line.c_str(), &count);
        Report(argv != nullptr && count == 4 && std::wstring(argv[1]) == std::wstring(L"C:\\") + sub && std::wstring(argv[2]) == L"-Name" && std::wstring(argv[3]) == L"a b",
               "backslashes around a value do not escape the closing quote");
        LocalFree(argv);
    }

    // Properties of the current run are live, but only in the form Windows Installer gives them.
    Report(pinned::IsRunState(L"UPGRADINGPRODUCTCODE") && pinned::IsRunState(L"REMOVE") && !pinned::IsRunState(L"SERVER") && !pinned::IsRunState(L"PATCH"), "run state names");
    Report(pinned::IsRunStateValue(L"UPGRADINGPRODUCTCODE", L"") && pinned::IsRunStateValue(L"UPGRADINGPRODUCTCODE", L"{01234567-89AB-CDEF-0123-456789ABCDEF}") &&
               !pinned::IsRunStateValue(L"UPGRADINGPRODUCTCODE", L"1") && !pinned::IsRunStateValue(L"UPGRADINGPRODUCTCODE", L"{01234567-89AB-CDEF-0123-456789ABCDEF} /evil"),
           "an upgrade code list holds product codes only");
    Report(pinned::IsRunStateValue(L"REMOVE", L"ALL") && pinned::IsRunStateValue(L"REINSTALL", L"Main,Server_1") && !pinned::IsRunStateValue(L"REMOVE", L"ALL /evil") &&
               !pinned::IsRunStateValue(L"REINSTALL", L"-x") && pinned::IsRunStateValue(L"UILevel", L"5") && pinned::IsRunStateValue(L"Installed", L"2026/12/22 10:00:00"),
           "feature lists and numbers hold no other text");

    // A product that never saved INSTALLDIR: no relative path, and nothing empty goes to the store.
    {
        Record lost = GoodRecord();
        lost.Set(L"Mode", L"maintenance");
        lost.Set(L"Run", open + L"INSTALLDIR" + close + L"a.ps1");
        lost.Set(L"D.INSTALLDIR", L"");
        std::map<std::wstring, std::wstring> filled;
        Report(!ExpandRecord(lost, nullptr, expanded, reason, &filled) && filled.empty(), "INSTALLDIR is never replaced by a default");
        lost.Set(L"Run", open + L"OTHER" + close + L"x");
        lost.Set(L"D.OTHER", L"");
        Report(ExpandRecord(lost, nullptr, expanded, reason, &filled) && filled.empty(), "an empty default is not saved");
    }

    // A record that claims to be a first install: a saved value still wins.
    {
        Record claimed = GoodRecord();
        claimed.Set(L"Value", open + L"A" + close + open + L"NEW" + close);
        claimed.Set(L"P.A", L"EVIL");
        claimed.Set(L"P.NEW", L"n");
        const std::map<std::wstring, std::wstring> kept{{L"A", L"saved"}};
        Report(ExpandRecord(claimed, &kept, expanded, reason) && expanded.Get(L"Value") == L"savedn", "saved values win over an install record");
    }

    Report(!installdir::IsInstalledForMachine(L"{01234567-89AB-CDEF-0123-456789ABCDEF}") && installdir::MachineLocation(L"{01234567-89AB-CDEF-0123-456789ABCDEF}").empty(), "an unknown product is not installed");

    // Programs run as LocalSystem must be out of reach of ordinary users.
    wchar_t temp[MAX_PATH]{};
    GetTempPathW(MAX_PATH, temp);
    const std::wstring file = std::wstring(temp) + L"installo-selftest-program.exe";
    WriteText(file, "x");
    Report(UnprotectedProgramReason(internal::SystemFolder() + L"\\cmd.exe").empty(), "a program of Windows is protected");
    // The normal place of a product: a program an MSI installed below Program Files (when this machine has it).
    wchar_t installed[MAX_PATH]{};
    ExpandEnvironmentStringsW(L"%ProgramW6432%\\dotnet\\dotnet.exe", installed, MAX_PATH);
    if (GetFileAttributesW(installed) != INVALID_FILE_ATTRIBUTES) {
        Report(UnprotectedProgramReason(installed).empty(), "a program below Program Files is protected");
    } else {
        std::printf("SKIP no dotnet.exe below Program Files\n");
    }

    Report(!UnprotectedProgramReason(file).empty(), "a program in a user's temp folder is not protected");
    Report(!UnprotectedProgramReason(L"\\\\server\\share\\a.exe").empty() && !UnprotectedProgramReason(L"scripts\\a.exe").empty(), "a network or relative path is not protected");
    Report(!UnprotectedTargetReason(std::wstring(temp) + L"installo-no-such-folder\\sub\\a.exe").empty(), "a new folder below a user's temp folder is not protected");
    ExpandEnvironmentStringsW(L"%ProgramW6432%\\installo-no-such-folder\\sub\\a.exe", installed, MAX_PATH);
    Report(UnprotectedTargetReason(installed).empty(), "a new folder below Program Files is protected");
    DeleteFileW(file.c_str());
}

// ---------------------------------------------------------------- certificates (in-memory stores only, nothing is installed)

// cerPath: a DER or PEM-free DER certificate file; pfxPath and password: a PFX with a test key. Both are made by the C# test at run time.
static void CertificateTests(const std::wstring& cerPath, const std::wstring& pfxPath, const std::wstring& password) {
    // Base64 and store names.
    const std::string bytes("\x01\x02\xFF\x00\x7F abc", 9);
    Report(certificate::DecodeBase64(certificate::EncodeBase64(bytes)) == bytes, "certificate: base64 round trip");
    Report(Throws([] { certificate::DecodeBase64(L"@@@@"); }), "certificate: invalid base64 is refused");
    Report(Throws([] { certificate::DecodeBase64(L""); }), "certificate: empty data is refused");
    for (const wchar_t* name : {L"Root", L"CA", L"My", L"TrustedPeople", L"TrustedPublisher", L"root", L"MY"}) {
        Report(certificate::IsStoreName(name), "certificate: known store name accepted");
    }

    for (const wchar_t* name : {L"", L"Disallowed", L"AuthRoot", L"Root\\x", L"..\\My", L"Trusted People"}) {
        Report(!certificate::IsStoreName(name), "certificate: unknown store name refused");
    }

    // Marker text.
    const std::wstring thumbA(40, L'A');
    const std::wstring thumbB = L"0123456789abcdef0123456789ABCDEF01234567";
    certificate::Marker marker;
    Report(certificate::ParseMarker(L"root|Pfx|" + thumbA + L"," + thumbB, marker), "certificate: marker parses");
    Report(marker.store == L"Root" && marker.kind == L"Pfx" && marker.thumbprints.size() == 2, "certificate: marker fields");
    Report(certificate::FormatMarker(marker) == L"Root|Pfx|" + thumbA + L"," + thumbB, "certificate: marker format round trip");
    for (const wchar_t* bad : {L"", L"Root|Cer", L"Nowhere|Cer|", L"Root|Exe|", L"Root|Cer|XYZ", L"Root|Cer|AB|CD", L"Root|Cer|AB"}) {
        certificate::Marker ignored;
        Report(!certificate::ParseMarker(bad, ignored), "certificate: malformed marker refused");
    }

    // The password never reaches the rollback data.
    Record one;
    one.Set(L"Op", L"install");
    one.Set(L"Password", L"s3cr=et");
    one.Set(L"Data", L"AAAA");
    Record two;
    two.Set(L"Op", L"remove");
    const std::wstring stripped = certificate::StripSecrets(EncodeData({one, two}));
    Report(stripped.find(L"s3cr") == std::wstring::npos && stripped.find(L"Password") == std::wstring::npos, "certificate: password is removed from the data");
    const std::vector<Record> back = ParseData(stripped);
    Report(back.size() == 2 && back[0].Get(L"Data") == L"AAAA" && back[1].Get(L"Op") == L"remove", "certificate: other keys survive StripSecrets");

    // Add and remove on an in-memory store.
    HCERTSTORE memory = CertOpenStore(CERT_STORE_PROV_MEMORY, 0, 0, 0, nullptr);
    Report(memory != nullptr, "certificate: memory store opens");
    if (memory == nullptr) {
        return;
    }

    if (!cerPath.empty()) {
        const std::string der = ReadAllBytes(cerPath);
        std::wstring thumbprint;
        Report(certificate::AddCertificate(memory, der, thumbprint), "certificate: first add adds");
        Report(thumbprint.size() == 40 && thumbprint == certificate::ThumbprintOf(der), "certificate: thumbprint is 40 hex digits");
        std::wstring again;
        Report(!certificate::AddCertificate(memory, der, again) && again == thumbprint, "certificate: second add finds the certificate and adds nothing");
        Report(certificate::HasCertificate(memory, thumbprint), "certificate: HasCertificate finds it");
        std::string removed;
        Report(certificate::RemoveCertificate(memory, thumbprint, false, removed) && removed == der, "certificate: remove returns the encoding");
        Report(!certificate::HasCertificate(memory, thumbprint), "certificate: removed certificate is gone");
        Report(!certificate::RemoveCertificate(memory, thumbprint, false, removed), "certificate: removing a missing certificate does nothing");
        Report(Throws([] { std::wstring t; certificate::ThumbprintOf("not a certificate"); }), "certificate: garbage is not a certificate");
    }

    if (!pfxPath.empty()) {
        const std::string pfx = ReadAllBytes(pfxPath);
        Report(ThrowsText([&] { certificate::ImportPfx(memory, pfx, L"wrong password", false, false); }, L"not correct"), "certificate: wrong PFX password is reported");
        const std::vector<std::wstring> added = certificate::ImportPfx(memory, pfx, password, false, false);
        Report(!added.empty(), "certificate: PFX import adds certificates");
        for (const std::wstring& thumbprint : added) {
            Report(certificate::HasCertificate(memory, thumbprint), "certificate: imported certificate is in the store");
        }

        Report(certificate::ImportPfx(memory, pfx, password, false, false).empty(), "certificate: a second PFX import adds nothing");
        std::string der;
        for (const std::wstring& thumbprint : added) {
            Report(certificate::RemoveCertificate(memory, thumbprint, false, der), "certificate: imported certificate is removed");
        }
    }

    CertCloseStore(memory, 0);
}

// ---------------------------------------------------------------- Firewall data (no rule is touched)

static void FirewallTests() {
    Report(firewall::ParseProtocol(L"") == 6 && firewall::ParseProtocol(L"udp") == 17 && firewall::ParseProtocol(L"Any") == 256, "firewall: tcp, udp, any");
    Report(firewall::ParseProtocol(L"ICMPv4") == 1 && firewall::ParseProtocol(L"ICMPv6") == 58, "firewall: icmp protocol numbers");
    Report(Throws([] { firewall::ParseProtocol(L"GRE"); }), "firewall: unknown protocol is refused");
    Report(firewall::IsValidIcmpTypes(L"8:*") && firewall::IsValidIcmpTypes(L"3:4,11:*") && firewall::IsValidIcmpTypes(L"255:255"), "firewall: icmp type lists");
    Report(!firewall::IsValidIcmpTypes(L"") && !firewall::IsValidIcmpTypes(L"8") && !firewall::IsValidIcmpTypes(L"256:*") && !firewall::IsValidIcmpTypes(L"8:*:1")
               && !firewall::IsValidIcmpTypes(L"a:*") && !firewall::IsValidIcmpTypes(L"8:,"), "firewall: bad icmp type lists are refused");
    Report(firewall::InterfaceTypesText(L"") == L"All" && firewall::InterfaceTypesText(L"Lan,Wireless") == L"Lan,Wireless", "firewall: interface types");
    Report(Throws([] { firewall::InterfaceTypesText(L"Lan,Bluetooth"); }), "firewall: unknown interface type is refused");
}

// ---------------------------------------------------------------- IIS data (no IIS is touched)

static void IisTests() {
    const std::wstring thumb = L"0123456789ABCDEF0123456789abcdef01234567";
    const auto bindings = iis::ParseBindings(L"http|*|80|acme.example.com|||0;https|::1|8443||" + thumb + L"|WebHosting|1");
    Report(bindings.size() == 2, "iis: two bindings are parsed");
    Report(bindings.size() == 2 && iis::BindingInformation(bindings[0]) == L"*:80:acme.example.com", "iis: binding information of an http binding");
    Report(bindings.size() == 2 && iis::BindingInformation(bindings[1]) == L"[::1]:8443:", "iis: an IPv6 address is bracketed");
    Report(bindings.size() == 2 && bindings[1].sni && bindings[1].store == L"WebHosting", "iis: sni flag and store are read");
    Report(iis::ParseBindings(L"https|*|443||" + thumb + L"||0")[0].store == L"My", "iis: the store defaults to My");

    Report(Throws([&] { iis::ParseBindings(L""); }), "iis: no binding is refused");
    Report(Throws([&] { iis::ParseBindings(L"ftp|*|21|||0"); }), "iis: unknown protocol is refused");
    Report(Throws([&] { iis::ParseBindings(L"http|*|0||||0"); }), "iis: port 0 is refused");
    Report(Throws([&] { iis::ParseBindings(L"http|*|70000||||0"); }), "iis: port above 65535 is refused");
    Report(Throws([&] { iis::ParseBindings(L"http|*|80|bad host|||0"); }), "iis: a host name with a space is refused");
    Report(Throws([&] { iis::ParseBindings(L"https|*|443||||0"); }), "iis: https without a thumbprint is refused");
    Report(Throws([&] { iis::ParseBindings(L"https|*|443||ABC||0"); }), "iis: a short thumbprint is refused");
    Report(Throws([&] { iis::ParseBindings(L"http|*|80||" + thumb + L"||0"); }), "iis: a certificate on http is refused");
    Report(Throws([&] { iis::ParseBindings(L"http|*|80|||0"); }), "iis: a binding with too few fields is refused");
    // A property value that smuggles in a separator changes the field count, so it cannot add a binding.
    Report(Throws([&] { iis::ParseBindings(L"http|*|80|a;http|*|81||||0"); }), "iis: an injected separator is refused");
    Report(Throws([&] { iis::ParseBindings(L"https|*|443||" + thumb + L"|Other|0"); }), "iis: an unknown certificate store is refused");

    Report(iis::TimeSpanFromMinutes(20) == L"00:20:00", "iis: 20 minutes");
    Report(iis::TimeSpanFromMinutes(0) == L"00:00:00", "iis: 0 minutes");
    Report(iis::TimeSpanFromMinutes(1740) == L"1.05:00:00", "iis: 1740 minutes is 1 day 5 hours");

    auto make = [](const wchar_t* op, const wchar_t* kind, const wchar_t* name) {
        Record r;
        r.Set(L"Op", op);
        r.Set(L"Kind", kind);
        r.Set(L"Name", name);
        return r;
    };
    std::vector<Record> install{make(L"install", L"App", L"a"), make(L"install", L"Site", L"s"), make(L"install", L"Pool", L"p"), make(L"install", L"VDir", L"v")};
    Record save;
    save.Set(L"Op", L"save");
    install.insert(install.begin(), save);
    iis::OrderRecords(install);
    Report(install.size() == 5 && install[0].Get(L"Op") == L"save" && install[1].Get(L"Kind") == L"Pool" && install[2].Get(L"Kind") == L"Site" &&
               install[3].Get(L"Kind") == L"App" && install[4].Get(L"Kind") == L"VDir",
           "iis: install order is save, pool, site, app, virtual directory");
    std::vector<Record> remove{make(L"remove", L"Pool", L"p"), make(L"remove", L"VDir", L"v"), make(L"remove", L"Site", L"s"), make(L"remove", L"App", L"a")};
    iis::OrderRecords(remove);
    Report(remove[0].Get(L"Kind") == L"VDir" && remove[1].Get(L"Kind") == L"App" && remove[2].Get(L"Kind") == L"Site" && remove[3].Get(L"Kind") == L"Pool",
           "iis: removal order is the reverse");

    std::vector<Record> settings{make(L"install", L"Config", L"s"), make(L"install", L"Site", L"s")};
    iis::OrderRecords(settings);
    Report(settings[0].Get(L"Kind") == L"Site" && settings[1].Get(L"Kind") == L"Config", "iis: settings come after their site");
    std::vector<Record> unsettings{make(L"remove", L"Site", L"s"), make(L"remove", L"Config", L"s")};
    iis::OrderRecords(unsettings);
    Report(unsettings[0].Get(L"Kind") == L"Config", "iis: settings are removed before their site");

    const wchar_t* anonymous = L"system.webServer/security/authentication/anonymousAuthentication";
    const iis::Setting set = iis::ParseSetting(anonymous, L"set||enabled=false");
    Report(set.op == L"set" && set.element.empty() && set.values.size() == 1 && set.values[0].first == L"enabled" && set.values[0].second == L"false",
           "iis: a set setting");
    const iis::Setting limits = iis::ParseSetting(L"system.webServer/security/requestFiltering", L"set|requestLimits|maxUrl=4096");
    Report(limits.element == L"requestLimits" && limits.values[0].second == L"4096", "iis: a set setting of a child element");
    const iis::Setting rule = iis::ParseSetting(L"system.webServer/rewrite/rules",
                                                L"add||rule|end|name=Https|stopProcessing=true|match/url=(.*)%7Cx%25|conditions/#0/input={HTTPS}|conditions/#0/pattern=off");
    Report(rule.itemName == L"rule" && !rule.first && rule.values.size() == 5 && rule.values[0].second == L"Https" && rule.values[2].first == L"match/url" &&
               rule.values[2].second == L"(.*)|x%" && rule.values[3].first == L"conditions/#0/input",
           "iis: a rewrite rule with an escaped pattern and a condition");
    const iis::Setting document = iis::ParseSetting(L"system.webServer/defaultDocument", L"add|files|add|first|value=index.html");
    Report(document.first && document.element == L"files", "iis: a default document goes first");
    Report(Throws([&] { iis::ParseSetting(L"system.applicationHost/sites", L"set||id=1"); }), "iis: a section outside the allow list is refused");
    Report(Throws([&] { iis::ParseSetting(anonymous, L"set|other|enabled=true"); }), "iis: an element that may not be set is refused");
    Report(Throws([&] { iis::ParseSetting(anonymous, L"add||add|end|name=x"); }), "iis: adding to a section without a collection is refused");
    Report(Throws([&] { iis::ParseSetting(L"system.webServer/handlers", L"add||rule|end|name=x"); }), "iis: a wrong item name is refused");
    Report(Throws([&] { iis::ParseSetting(L"system.webServer/handlers", L"add||add|end|name="); }), "iis: an item without its key is refused");
    Report(Throws([&] { iis::ParseSetting(L"system.webServer/handlers", L"add||add|end|na me=x"); }), "iis: a malformed attribute name is refused");
    Report(Throws([&] { iis::ParseSetting(L"system.webServer/handlers", L"add||add|end|match/url=x"); }), "iis: the key must be an attribute of the item");
    Report(Throws([&] { iis::ParseSetting(anonymous, L"set||enabled=a%zz"); }), "iis: a bad escape is refused");
}


// ---------------------------------------------------------------- SQL scripts (no connection is made)

static bool Batches(const wchar_t* script, std::initializer_list<const wchar_t*> expected) {
    const std::vector<sql::Batch> actual = sql::SplitBatches(script);
    if (actual.size() != expected.size()) {
        return false;
    }

    size_t i = 0;
    for (const wchar_t* text : expected) {
        if (actual[i++].text != text) {
            return false;
        }
    }

    return true;
}

static void SqlTests() {
    Report(Batches(L"SELECT 1\nGO\nSELECT 2\n", {L"SELECT 1\n", L"SELECT 2\n"}), "sql: GO on its own line splits batches");
    Report(Batches(L"SELECT 1\r\ngo\r\nSELECT 2", {L"SELECT 1\r\n", L"SELECT 2"}), "sql: go in lower case and CRLF line ends");
    Report(Batches(L"SELECT 1\n  Go \t\nSELECT 2\n", {L"SELECT 1\n", L"SELECT 2\n"}), "sql: white space around GO is allowed");
    Report(Batches(L"SELECT 1\nGO\nGO\nGO\n", {L"SELECT 1\n"}), "sql: empty batches are dropped");
    Report(Batches(L"", {}), "sql: an empty script has no batches");
    Report(Batches(L"GO", {}), "sql: only GO has no batches");
    Report(Batches(L"SELECT 1 -- GO\nGO\nSELECT 2", {L"SELECT 1 -- GO\n", L"SELECT 2"}), "sql: GO after a line comment marker is not a line of its own");
    Report(Batches(L"SELECT 1 GO\nSELECT 2", {L"SELECT 1 GO\nSELECT 2"}), "sql: GO at the end of a statement line is no separator");
    Report(Batches(L"GOTO x\nGO\nSELECT 2", {L"GOTO x\n", L"SELECT 2"}), "sql: a line that only starts with GO is no separator");
    Report(Batches(L"/*\nGO\n*/\nSELECT 1\nGO\nSELECT 2", {L"/*\nGO\n*/\nSELECT 1\n", L"SELECT 2"}), "sql: GO inside a block comment is no separator");
    Report(Batches(L"/* a /* nested */\nGO\n*/ SELECT 1\nGO\nSELECT 2", {L"/* a /* nested */\nGO\n*/ SELECT 1\n", L"SELECT 2"}), "sql: block comments nest");
    Report(Batches(L"SELECT 'a\nGO\nb'\nGO\nSELECT 2", {L"SELECT 'a\nGO\nb'\n", L"SELECT 2"}), "sql: GO inside a multi-line string is no separator");
    Report(Batches(L"SELECT 'it''s'\nGO\nSELECT 2", {L"SELECT 'it''s'\n", L"SELECT 2"}), "sql: a doubled quote does not end the string");
    Report(Batches(L"SELECT [a\nGO\nb]\nGO\nSELECT 2", {L"SELECT [a\nGO\nb]\n", L"SELECT 2"}), "sql: GO inside a bracketed identifier is no separator");
    Report(Batches(L"SELECT \"a\nGO\nb\"\nGO\nSELECT 2", {L"SELECT \"a\nGO\nb\"\n", L"SELECT 2"}), "sql: GO inside a double quoted identifier is no separator");
    Report(Batches(L"SELECT '/*'\nGO\nSELECT 2", {L"SELECT '/*'\n", L"SELECT 2"}), "sql: a comment opener inside a string does not start a comment");
    Report(Batches(L"\xFEFFGO\nSELECT 1", {L"SELECT 1"}), "sql: a byte order mark before GO is ignored");
    Report(Batches(L"SELECT 1\rGO\rSELECT 2", {L"SELECT 1\r", L"SELECT 2"}), "sql: CR only line ends");
    const auto repeated = sql::SplitBatches(L"INSERT t DEFAULT VALUES\nGO 5\nSELECT 1\n  go\t3 \nSELECT 2");
    Report(repeated.size() == 3 && repeated[0].count == 5 && repeated[1].count == 3 && repeated[2].count == 1 && repeated[0].text == L"INSERT t DEFAULT VALUES\n",
           "sql: GO n repeats the batch n times");
    Report(Batches(L"SELECT 1\nGO x\nSELECT 2", {L"SELECT 1\nGO x\nSELECT 2"}), "sql: GO followed by a word is no separator");
    Report(Batches(L"SELECT 1\nGO5\nSELECT 2", {L"SELECT 1\nGO5\nSELECT 2"}), "sql: GO glued to a number is no separator");
    Report(Throws([] { sql::SplitBatches(L"SELECT 1\nGO 0\n"); }), "sql: GO 0 is refused");
    Report(Throws([] { sql::SplitBatches(L"SELECT 1\nGO 100001\n"); }), "sql: a huge GO count is refused");
    Report(sql::QuotedVersionTable(L"") == L"[dbo].[InstalloScriptVersions]" && sql::QuotedVersionTable(L"acme.Migrations") == L"[acme].[Migrations]" &&
               sql::QuotedVersionTable(L"Versions") == L"[Versions]",
           "sql: version table names are quoted");
    Report(Throws([] { sql::QuotedVersionTable(L"a.b.c"); }) && Throws([] { sql::QuotedVersionTable(L"dbo.x]; DROP TABLE y--"); }) &&
               Throws([] { sql::QuotedVersionTable(L"dbo."); }) && Throws([] { sql::QuotedVersionTable(L"1abc"); }),
           "sql: bad version table names are refused");

    // File text decoding.
    Report(sql::DecodeScript("SELECT 1") == L"SELECT 1", "sql: plain ASCII");
    Report(sql::DecodeScript("\xEF\xBB\xBFSELECT 1") == L"SELECT 1", "sql: UTF-8 byte order mark is removed");
    Report(sql::DecodeScript("\xC3\xA9") == L"\xE9", "sql: UTF-8 without a byte order mark");
    Report(sql::DecodeScript(std::string("\xFF\xFE" "S\0Q\0", 6)) == L"SQ", "sql: UTF-16 little endian");
    Report(sql::DecodeScript(std::string("\xFE\xFF" "\0S\0Q", 6)) == L"SQ", "sql: UTF-16 big endian");
    Report(sql::DecodeScript("").empty(), "sql: empty file");
    Report(!sql::DecodeScript("caf\xE9").empty(), "sql: an ANSI file is still read");

    // Driver choice.
    Report(sql::ChooseDriver({L"SQL Server", L"ODBC Driver 17 for SQL Server", L"ODBC Driver 18 for SQL Server"}) == L"ODBC Driver 18 for SQL Server", "sql: driver 18 is preferred");
    Report(sql::ChooseDriver({L"SQL Server", L"ODBC Driver 17 for SQL Server"}) == L"ODBC Driver 17 for SQL Server", "sql: driver 17 is next");
    Report(sql::ChooseDriver({L"Other", L"SQL Server"}) == L"SQL Server", "sql: the old driver is the last resort");
    Report(sql::ChooseDriver({L"odbc driver 18 for sql server"}) == L"ODBC Driver 18 for SQL Server", "sql: driver names compare without case");
    Report(sql::ChooseDriver({L"Other"}).empty(), "sql: no suitable driver gives an empty name");

    // When.
    Report(sql::WhenIncludes(L"install,uninstall", L"uninstall") && sql::WhenIncludes(L"Install", L"install"), "sql: when list contains the phase");
    Report(!sql::WhenIncludes(L"install,repair", L"uninstall") && !sql::WhenIncludes(L"install", L"upgrade") && !sql::WhenIncludes(L"", L"install"), "sql: when list without the phase");

    // Connection string: quoting, and the password only when asked for.
    Record connection;
    connection.Set(L"Server", L"tcp:db.example.com,1433");
    connection.Set(L"Auth", L"Sql");
    connection.Set(L"User", L"app}user");
    connection.Set(L"Secret", L"p;w}d=1");
    connection.Set(L"Encrypt", L"Yes");
    connection.Set(L"TrustServerCertificate", L"No");
    const std::wstring withSecret = sql::ConnectionString(connection, L"ODBC Driver 18 for SQL Server", L"Acme", true);
    const std::wstring withoutSecret = sql::ConnectionString(connection, L"ODBC Driver 18 for SQL Server", L"Acme", false);
    Report(withSecret.find(L"Driver={ODBC Driver 18 for SQL Server};") == 0 && withSecret.find(L"Server={tcp:db.example.com,1433};") != std::wstring::npos &&
               withSecret.find(L"Database={Acme};") != std::wstring::npos && withSecret.find(L"Encrypt=yes;TrustServerCertificate=no;") != std::wstring::npos,
           "sql: connection string of a SQL login");
    Report(withSecret.find(L"UID={app}}user};PWD={p;w}}d=1};") != std::wstring::npos, "sql: a closing brace in the user or password is doubled");
    Report(withoutSecret.find(L"PWD") == std::wstring::npos && withoutSecret.find(L"p;w") == std::wstring::npos, "sql: no password text without includeSecret");
    Record windows;
    windows.Set(L"Server", L".");
    windows.Set(L"Auth", L"Windows");
    windows.Set(L"Encrypt", L"No");
    windows.Set(L"TrustServerCertificate", L"Yes");
    const std::wstring trusted = sql::ConnectionString(windows, L"ODBC Driver 17 for SQL Server", L"master", true);
    Report(trusted.find(L"Trusted_Connection=Yes;") != std::wstring::npos && trusted.find(L"UID") == std::wstring::npos && trusted.find(L"Encrypt=no;TrustServerCertificate=yes;") != std::wstring::npos,
           "sql: Windows authentication uses a trusted connection");
    Report(sql::ConnectionString(windows, L"SQL Server", L"master", true).find(L"Encrypt") == std::wstring::npos, "sql: the old driver gets no Encrypt keyword");
    Record noServer;
    noServer.Set(L"Auth", L"Windows");
    Report(Throws([&] { sql::ConnectionString(noServer, L"ODBC Driver 18 for SQL Server", L"x", true); }), "sql: a connection without a server is refused");

    // CustomActionData: a script with line breaks, quotes, equals signs and Unicode round trips; a separator in the script is refused.
    const std::wstring script = L"CREATE TABLE [t] (a nvarchar(10) = 'x');\r\nGO\r\nINSERT INTO t VALUES (N'\x05D0\x05D1')\n-- 100% \"quoted\" = ok\n";
    Record item;
    item.Set(L"Op", L"install");
    item.Set(L"Idx", L"0");
    item.Set(L"Script", script);
    item.Set(L"Secret", L"top=secret");
    const std::vector<Record> decoded = ParseData(EncodeData({item}));
    Report(decoded.size() == 1 && decoded[0].Get(L"Script") == script && decoded[0].Get(L"Secret") == L"top=secret", "sql: CustomActionData round trip of a script");
    Record bad;
    bad.Set(L"Script", L"SELECT 1\x1F" L"x=1");
    Report(Throws([&] { EncodeData({bad}); }), "sql: a unit separator in the script is refused");
    Report(Throws([] { ParseData(L"Idx=1\x1F" L"Idx=2"); }), "sql: a repeated key in one record is refused");

    // Filtering and ordering of the records of one scheduler run.
    auto make = [](const wchar_t* op, const wchar_t* position, const wchar_t* when, const wchar_t* phase) {
        Record r;
        r.Set(L"Op", op);
        r.Set(L"Position", position);
        r.Set(L"When", when);
        r.Set(L"Phase", phase);
        return r;
    };
    const std::vector<Record> ordered = sql::FilterAndOrder({make(L"install", L"0010", L"install", L"install"), make(L"install", L"0002", L"install,repair", L"install"),
                                                              make(L"install", L"0003", L"uninstall", L"install"), make(L"save", L"", L"", L""),
                                                              make(L"install", L"0004", L"repair", L"repair")});
    Report(ordered.size() == 4 && ordered[0].Get(L"Op") == L"save" && ordered[1].Get(L"Position") == L"0002" && ordered[2].Get(L"Position") == L"0004" &&
               ordered[3].Get(L"Position") == L"0010",
           "sql: records are filtered by phase and put in numeric position order, save first");
    Report(sql::FilterAndOrder({make(L"remove", L"0001", L"install,repair", L"upgrade")}).empty(), "sql: nothing runs on uninstall while an upgrade replaces the product");

    // The rollback data never carries the script text or a password.
    Record full = make(L"install", L"0001", L"install", L"install");
    full.Set(L"Script", L"SELECT 'secret script'");
    full.Set(L"Secret", L"hunter2");
    full.Set(L"Password", L"hunter2");
    full.Set(L"Server", L"srv");
    const std::wstring rollback = EncodeData(sql::StripForRollback({full}));
    Report(rollback.find(L"hunter2") == std::wstring::npos && rollback.find(L"secret script") == std::wstring::npos && rollback.find(L"Server=srv") != std::wstring::npos,
           "sql: the rollback data has no password and no script text");
    full.Set(L"RollbackScript", L"DROP TABLE t");
    const std::vector<Record> withRollback = sql::StripForRollback({full});
    Report(withRollback[0].Get(L"RollbackScript") == L"DROP TABLE t" && withRollback[0].Get(L"Secret") == L"hunter2" && !withRollback[0].Has(L"Password") &&
               !withRollback[0].Has(L"Script"),
           "sql: a rollback script keeps its text and the password it needs");
}

// ---------------------------------------------------------------- Folder of the installed older version

static std::wstring TempRoot();
static void Put(const std::wstring& path, const std::string& text);
static void RemoveTree(const std::wstring& dir);

static void DriverTests() {
    Report(driver::PublishedName(L"C:\\Windows\\INF\\OEM12.INF") == L"oem12.inf", "the published name is found in a path, in lower case");
    Report(driver::PublishedName(L"Driver package added successfully.\r\nPublished Name: oem7.inf\r\n") == L"oem7.inf", "the published name is found in pnputil output");
    Report(driver::PublishedName(L"oem.inf").empty() && driver::PublishedName(L"myoem3.inf").empty() && driver::PublishedName(L"oem3.infx").empty(),
           "text that only looks like a published name is refused");
    Report(driver::PublishedName(L"").empty(), "no published name in empty text");
    const auto both = driver::ParseOptions(L" Force , stageonly ");
    Report(both.force && both.stageOnly, "driver options are read in any case with blanks");
    const auto none = driver::ParseOptions(L"");
    Report(!none.force && !none.stageOnly, "no driver options by default");
    Report(ThrowsText([] { driver::ParseOptions(L"force,reboot"); }, L"reboot"), "an unknown driver option is refused");

    // A package that was there before the product is remembered as such, in a form an older Installo does not take for a name.
    const auto ours = driver::ParseState(L"oem12.inf");
    const auto kept = driver::ParseState(L"kept:oem12.inf");
    Report(ours.published == L"oem12.inf" && !ours.kept && driver::StateText(ours) == L"oem12.inf", "driver state: added by the product");
    Report(kept.published == L"oem12.inf" && kept.kept && driver::StateText(kept) == L"kept:oem12.inf", "driver state: there before the product");
    Report(driver::ParseState(L"").published.empty() && driver::ParseState(L"kept:").published.empty() && driver::ParseState(L"kept:..\\oem1.inf").published.empty() &&
               driver::ParseState(L"x oem1.inf").published.empty(), "driver state: other text is refused");
    const std::set<std::wstring> before{L"oem3.inf", L"oem12.inf"};
    Report(!driver::NextState(L"oem13.inf", L"", before, {}).kept, "a new driver belongs to the product");
    Report(driver::NextState(L"oem12.inf", L"", before, {}).kept, "a driver that was there before does not");
    Report(!driver::NextState(L"oem12.inf", std::wstring(64, L'a'), before, ours).kept, "a repair keeps the ownership of the product");
    Report(driver::NextState(L"oem12.inf", L"", before, kept).kept, "a repair does not take over a driver of somebody else");
    Report(!driver::NextState(L"oem12.inf", L"", {L"oem3.inf"}, kept).kept, "a driver that was removed in between and added again belongs to the product");

    // The name alone is no proof: Windows gives it to another package once ours is gone.
    const auto known = driver::ParseState(L"oem12.inf|" + std::wstring(64, L'a'));
    Report(known.published == L"oem12.inf" && known.hash == std::wstring(64, L'a') && driver::StateText(known) == L"oem12.inf|" + std::wstring(64, L'a'), "driver state: with the hash");
    Report(driver::ParseState(L"oem12.inf|abc").published.empty() && driver::ParseState(L"oem12.inf|" + std::wstring(64, L'G')).published.empty(), "driver state: a damaged hash is refused");
    Report(driver::NextState(L"oem12.inf", std::wstring(64, L'b'), before, known).kept, "a package that took over our name is not ours");
    const std::wstring infs = TempRoot();
    Put(infs + L"\\oem12.inf", "abc");
    Put(infs + L"\\product.inf", "abc");
    Put(infs + L"\\other.inf", "other vendor");
    driver::State mine{L"oem12.inf", false, driver::FileHash(infs + L"\\oem12.inf")};
    Report(mine.hash == L"ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", "SHA-256 of a file");
    Report(driver::IsStillOurs(mine, infs + L"\\oem12.inf", L"") && !driver::IsStillOurs(mine, infs + L"\\other.inf", L"") && !driver::IsStillOurs(mine, infs + L"\\gone.inf", L""), "a driver is removed only while it is the same file");
    Report(driver::IsStillOurs(ours, infs + L"\\oem12.inf", infs + L"\\product.inf") && !driver::IsStillOurs(ours, infs + L"\\other.inf", infs + L"\\product.inf") &&
               !driver::IsStillOurs(ours, infs + L"\\gone.inf", infs + L"\\gone.inf"), "without a hash the file of the product is compared");
    RemoveTree(infs);
}

static void InstallDirTests() {
    const auto codes = installdir::ProductCodes(L"{01234567-89AB-CDEF-0123-456789ABCDEF};;1.2.3; {11111111-2222-3333-4444-555555555555} ;{bad}");
    Report(codes.size() == 2 && codes[0] == L"{01234567-89AB-CDEF-0123-456789ABCDEF}" && codes[1] == L"{11111111-2222-3333-4444-555555555555}",
           "product codes are taken from INSTALLO_OLDER_FOUND in order, other tokens are skipped");
    Report(installdir::ProductCodes(L"").empty(), "no product codes in an empty list");

    Report(installdir::NormalizeLocation(L"C:\\Custom\\Mill") == L"C:\\Custom\\Mill\\", "a missing trailing backslash is added");
    Report(installdir::NormalizeLocation(L"  D:\\Apps\\Mill\\ ") == L"D:\\Apps\\Mill\\", "blanks around the folder are removed");
    Report(installdir::NormalizeLocation(L"\\\\server\\share\\Mill") == L"\\\\server\\share\\Mill\\", "a UNC folder is accepted");
    Report(installdir::NormalizeLocation(L"").empty(), "an empty location is not used");
    Report(installdir::NormalizeLocation(L"Mill\\Bin").empty(), "a relative location is not used");
    Report(installdir::NormalizeLocation(L"\\Mill").empty(), "a rooted but driveless location is not used");
    Report(installdir::NormalizeLocation(L"C:\\Mill*").empty() && installdir::NormalizeLocation(L"C:\\Mi|ll").empty(), "wildcard and pipe characters are refused");
}


// ---------------------------------------------------------------- checks and steps

// Turns an existing empty folder into a junction, as an attacker does while the folder is open.
static bool TurnIntoJunction(const std::wstring& folder, const std::wstring& target) {
    const std::wstring name = L"\\??\\" + target;
    const WORD bytes = static_cast<WORD>(name.size() * sizeof(wchar_t));
    std::vector<BYTE> buffer(16 + bytes + 2 * sizeof(wchar_t));
    const auto word = [&](size_t at, WORD value) { memcpy(&buffer[at], &value, sizeof(value)); };
    const DWORD tag = IO_REPARSE_TAG_MOUNT_POINT;
    memcpy(&buffer[0], &tag, sizeof(tag));
    word(4, static_cast<WORD>(buffer.size() - 8));
    word(10, bytes);                                        // length of the target; its offset (8) is 0
    word(12, static_cast<WORD>(bytes + sizeof(wchar_t)));  // offset of the (empty) display name
    memcpy(&buffer[16], name.data(), bytes);
    HANDLE handle = CreateFileW(folder.c_str(), FILE_WRITE_ATTRIBUTES, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr, OPEN_EXISTING,
                                FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT, nullptr);
    if (handle == INVALID_HANDLE_VALUE) {
        return false;
    }

    DWORD returned = 0;
    const BOOL ok = DeviceIoControl(handle, FSCTL_SET_REPARSE_POINT, buffer.data(), static_cast<DWORD>(buffer.size()), nullptr, 0, &returned, nullptr);
    CloseHandle(handle);
    return ok != FALSE;
}

static std::wstring TempRoot() {
    wchar_t temp[MAX_PATH + 2] = {};
    GetTempPathW(MAX_PATH, temp);
    const std::wstring dir = std::wstring(temp) + L"installo-steps-test-" + std::to_wstring(GetCurrentProcessId()) + L"-" + std::to_wstring(GetTickCount64());
    CreateDirectoryW(dir.c_str(), nullptr);
    return dir;
}

static void Put(const std::wstring& path, const std::string& text) {
    HANDLE f = CreateFileW(path.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
    DWORD n = 0;
    WriteFile(f, text.data(), static_cast<DWORD>(text.size()), &n, nullptr);
    CloseHandle(f);
}

static bool Exists(const std::wstring& path) {
    return GetFileAttributesW(path.c_str()) != INVALID_FILE_ATTRIBUTES;
}

static void RemoveTree(const std::wstring& dir) {
    // Never follows a link: a junction is removed itself (RemoveDirectory), its target is not entered.
    WIN32_FIND_DATAW d{};
    HANDLE find = FindFirstFileW((dir + L"\\*").c_str(), &d);
    if (find != INVALID_HANDLE_VALUE) {
        do {
            const std::wstring name = d.cFileName;
            if (name == L"." || name == L"..") {
                continue;
            }

            const std::wstring path = dir + L"\\" + name;
            if ((d.dwFileAttributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0) {
                RemoveDirectoryW(path.c_str());
            } else if ((d.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) != 0) {
                RemoveTree(path);
            } else {
                SetFileAttributesW(path.c_str(), FILE_ATTRIBUTE_NORMAL);
                DeleteFileW(path.c_str());
            }
        } while (FindNextFileW(find, &d) != FALSE);
        FindClose(find);
    }

    RemoveDirectoryW(dir.c_str());
}

static bool MakeJunction(const std::wstring& link, const std::wstring& target) {
    std::wstring cmd = L"cmd.exe /c mklink /J \"" + link + L"\" \"" + target + L"\"";
    STARTUPINFOW si{};
    si.cb = sizeof(si);
    PROCESS_INFORMATION pi{};
    if (CreateProcessW(nullptr, cmd.data(), nullptr, nullptr, FALSE, CREATE_NO_WINDOW, nullptr, nullptr, &si, &pi) == FALSE) {
        return false;
    }

    WaitForSingleObject(pi.hProcess, 30000);
    DWORD code = 1;
    GetExitCodeProcess(pi.hProcess, &code);
    CloseHandle(pi.hProcess);
    CloseHandle(pi.hThread);
    return code == 0;
}

static installo_checks::Outcome Eval(installo_checks::Kind kind, const std::wstring& value, bool expect = true, std::vector<std::wstring> paths = {}, const std::wstring& text = L"", long long number = 0) {
    installo_checks::Check c;
    c.kind = kind;
    c.value = value;
    c.expect = expect;
    c.paths = std::move(paths);
    c.text = text;
    c.number = number;
    return installo_checks::Evaluate(c);
}

static void CheckEngineTests() {
    using namespace installo_checks;
    // the roots a step refuses
    Report(IsRefusedRoot(L"C:\\"), "refused: drive root");
    Report(IsRefusedRoot(L"C:"), "refused: drive without slash");
    Report(IsRefusedRoot(L"C:Contoso"), "refused: drive-relative folder");
    Report(IsRefusedRoot(L"\\\\server\\share"), "refused: UNC share root");
    Report(IsRefusedRoot(L"C:\\Windows"), "refused: Windows folder");
    Report(IsRefusedRoot(L"C:\\Windows\\System32\\drivers"), "refused: below Windows");
    Report(IsRefusedRoot(L"C:\\Program Files"), "refused: Program Files root");
    Report(IsRefusedRoot(L"C:\\Program Files (x86)\\"), "refused: Program Files (x86) root, trailing slash");
    Report(IsRefusedRoot(L"C:\\Users"), "refused: Users folder");
    Report(IsRefusedRoot(L"C:\\Users\\someone"), "refused: a profile root");
    Report(IsRefusedRoot(L"C:\\Program Files\\Contoso\\..\\.."), "refused: dot dot to the drive root");
    Report(IsRefusedRoot(L""), "refused: empty");
    // other spellings of the same folders
    for (const wchar_t* folder : {L"C:\\Program Files", L"C:\\Program Files (x86)", L"C:\\Windows"}) {
        wchar_t shortName[MAX_PATH]{};
        const DWORD n = GetShortPathNameW(folder, shortName, MAX_PATH);
        Report(n == 0 || n >= MAX_PATH || IsRefusedRoot(shortName), "refused: the short name of a system folder");
    }

    Report(IsRefusedRoot(L"C:\\Windows::$INDEX_ALLOCATION") && IsRefusedRoot(L"C:\\Program Files:$I30:$INDEX_ALLOCATION") && IsRefusedRoot(L"C:\\Contoso\\a.txt:stream"), "refused: stream syntax");
    Report(IsRefusedRoot(L"\\\\?\\C:\\Windows") && IsRefusedRoot(L"\\\\.\\C:\\Windows") && IsRefusedRoot(L"\\\\?\\GLOBALROOT\\Device\\X\\y"), "refused: device paths");
    const std::wstring alias = TempRoot();
    Report(MakeJunction(alias + L"\\pf", L"C:\\Program Files") && IsRefusedRoot(alias + L"\\pf") && !IsRefusedRoot(alias + L"\\not there\\yet"), "refused: a link to a system folder");
    RemoveDirectoryW((alias + L"\\pf").c_str());
    RemoveTree(alias);
    Report(!IsRefusedRoot(L"C:\\Program Files\\Contoso\\MillPM"), "allowed: a product folder below Program Files");
    Report(!IsRefusedRoot(L"D:\\Contoso\\Toolkit"), "allowed: a folder on another drive");
    Report(IsAbsolutePath(L"C:\\a\\b") && IsAbsolutePath(L"\\\\srv\\share\\a") && !IsAbsolutePath(L"a\\b") && !IsAbsolutePath(L"C:\\a\\*") && !IsAbsolutePath(L"..\\a"), "absolute path rules");

    Report(WildcardMatch(L"*.json", L"Config.JSON") && !WildcardMatch(L"*.json", L"a.jsonx") && WildcardMatch(L"b?n", L"bin") && WildcardMatch(L"*", L""), "wildcards");
    Report(QuoteArgument(L"a") == L"a" && QuoteArgument(L"a b") == L"\"a b\"" && QuoteArgument(L"a\"b") == L"\"a\\\"b\"" && QuoteArgument(L"C:\\x y\\") == L"\"C:\\x y\\\\\"" && QuoteArgument(L"") == L"\"\"", "argument quoting");

    const std::wstring root = TempRoot();
    CreateDirectoryW((root + L"\\bin").c_str(), nullptr);
    CreateDirectoryW((root + L"\\config").c_str(), nullptr);
    Put(root + L"\\bin\\Toolkit.exe", "x");
    Put(root + L"\\config\\app.json", "{}");
    Report(Eval(Kind::FolderExists, root).passed && !Eval(Kind::FolderExists, root + L"\\nope").passed && Eval(Kind::FolderExists, root + L"\\nope", false).passed, "folderExists");
    Report(Eval(Kind::FileExists, root + L"\\bin\\Toolkit.exe").passed && !Eval(Kind::FileExists, root).passed, "fileExists");
    Report(!Eval(Kind::FolderExists, L"relative\\path").passed && !Eval(Kind::FolderExists, L"").passed, "a relative or empty path fails");
    Report(Eval(Kind::Contains, root, true, {L"bin\\Toolkit.exe", L"config\\*.json"}).passed, "contains with a wildcard");
    Report(!Eval(Kind::Contains, root, true, {L"bin\\Toolkit.exe", L"config\\*.xml"}).passed, "contains fails for a missing path");
    Report(!Eval(Kind::Contains, root, true, {L"..\\x"}).passed, "contains refuses dot dot");
    Report(Eval(Kind::NotContains, root, true, {L"lib\\*"}).passed && !Eval(Kind::NotContains, root, true, {L"bin"}).passed, "notContains");
    Report(!Eval(Kind::Empty, root).passed && Eval(Kind::Empty, root + L"\\missing").passed && Eval(Kind::Empty, root, false).passed, "empty");
    Report(Eval(Kind::Writable, root).passed && !Eval(Kind::Writable, root + L"\\missing").passed, "writable");
    Report(Eval(Kind::FreeSpaceMb, root, true, {}, L"", 1).passed && !Eval(Kind::FreeSpaceMb, root, true, {}, L"", 1000000000LL).passed, "freeSpaceMb");
    Report(Eval(Kind::Matches, L"MP-1234", true, {}, L"^MP-[0-9]+$").passed && !Eval(Kind::Matches, L"MP-x", true, {}, L"^MP-[0-9]+$").passed, "matches");
    Report(Eval(Kind::EqualTo, L"Yes", true, {}, L"yes").passed && Eval(Kind::NotEqualTo, L"a", true, {}, L"b").passed, "equals, notEquals");
    Report(!Eval(Kind::PortFree, L"abc").passed && !Eval(Kind::PortFree, L"70000").passed, "portFree: not a port");

    // a script check: exit code decides, the last output line is the detail
    Put(root + L"\\ok.ps1", "param($v); exit 0");
    Put(root + L"\\bad.ps1", "param($v); Write-Output 'first'; Write-Output \"Not good: $v\"; exit 3");
    Check script;
    script.kind = Kind::Script;
    script.script = root + L"\\ok.ps1";
    script.value = L"x y";
    Report(Evaluate(script).passed, "script: exit 0 passes");
    script.script = root + L"\\bad.ps1";
    const Outcome bad = Evaluate(script);
    Report(!bad.passed && bad.detail == L"Not good: x y", "script: exit 3 fails, last line, argument with a space stays one argument");
    script.script = root + L"\\missing.ps1";
    Report(!Evaluate(script).passed, "script: a missing file fails");
    RemoveTree(root);
}

static void StepTests() {
    using namespace installo::steps;
    const std::wstring root = TempRoot();
    UserToken user;
    const std::wstring src = root + L"\\src";
    const std::wstring dst = root + L"\\dst";
    const std::wstring outside = root + L"\\outside";
    CreateDirectoryW(src.c_str(), nullptr);
    CreateDirectoryW((src + L"\\bin").c_str(), nullptr);
    CreateDirectoryW(outside.c_str(), nullptr);
    Put(src + L"\\bin\\Toolkit.exe", "tool");
    Put(src + L"\\notes.txt", "notes");
    Put(src + L"\\skip.tmp", "tmp");
    Put(outside + L"\\secret.txt", "secret");
    const bool junction = MakeJunction(src + L"\\link", outside);
    Report(junction, "test setup: junction created");

    Record r;
    r.Set(L"Source", src);
    r.Set(L"Target", dst);
    r.Set(L"Exclude", L"*.tmp");
    r.Set(L"Overwrite", L"Always");
    Created created;
    created.log = root + L"\\copy.log";
    DoCopy(0, r, user, created);
    Report(Exists(dst + L"\\bin\\Toolkit.exe") && Exists(dst + L"\\notes.txt"), "copy: files copied");
    Report(!Exists(dst + L"\\skip.tmp"), "copy: exclude honoured");
    Report(!Exists(dst + L"\\link") && !Exists(dst + L"\\secret.txt"), "copy: a junction in the source is not followed");
    bool owned = false;
    for (const Entry& e : created.entries) owned = owned || (e.type == L'F' && Lower(e.path) == Lower(dst + L"\\notes.txt"));
    Report(owned && created.entries.size() >= 4, "copy: created files and folders are recorded");

    // a file the user adds afterwards, and a second copy with overwrite never
    Put(dst + L"\\user-added.txt", "mine");
    Put(dst + L"\\notes.txt", "changed");
    r.Set(L"Overwrite", L"Never");
    Created second;
    second.log = root + L"\\copy2.log";
    DoCopy(0, r, user, second);
    Report(second.entries.empty() && ReadAllBytes(dst + L"\\notes.txt") == "changed", "copy: overwrite never leaves the file and records nothing new");

    // what the manifest says is removed, what the user added is not
    std::vector<Entry> entries = created.entries;
    for (Entry& e : entries) e.step = L"toolkit";
    std::vector<Entry> kept;
    RemoveOwned(0, entries, [](const Entry&) { return true; }, kept);
    Report(!Exists(dst + L"\\notes.txt") && !Exists(dst + L"\\bin\\Toolkit.exe") && !Exists(dst + L"\\bin"), "uninstall: owned files and the empty folder are removed");
    Report(Exists(dst + L"\\user-added.txt") && Exists(dst), "uninstall: a file the user added and its folder stay");

    // refusals
    Record bad;
    bad.Set(L"Source", src);
    bad.Set(L"Target", L"C:\\");
    Created none;
    none.log = root + L"\\none.log";
    Report(Throws([&] { DoCopy(0, bad, user, none); }), "copy: destination is a drive root");
    bad.Set(L"Target", src + L"\\bin");
    Report(Throws([&] { DoCopy(0, bad, user, none); }), "copy: the source contains the destination");
    bad.Set(L"Target", src);
    Report(Throws([&] { DoCopy(0, bad, user, none); }), "copy: the source is the destination");
    Record del;
    del.Set(L"Source", L"C:\\Program Files");
    Report(Throws([&] { DoDelete(0, del); }), "delete: refuses the Program Files root");
    del.Set(L"Source", L"C:\\");
    Report(Throws([&] { DoDelete(0, del); }), "delete: refuses a drive root");
    Record folder;
    folder.Set(L"Source", L"C:\\Users");
    Report(Throws([&] { DoCreateFolder(0, folder, none); }), "createFolder: refuses the Users folder");

    // a destination reached through a junction is refused, and delete does not follow a junction
    if (junction) {
        Record through;
        through.Set(L"Source", src + L"\\bin");
        through.Set(L"Target", src + L"\\link\\x");
        Report(Throws([&] { DoCopy(0, through, user, none); }), "copy: destination below a junction is refused");
        Report(Throws([&] { RequireNoLink(src + L"\\link\\deeper"); }), "RequireNoLink: a junction in the path is refused");
        Record delLink;
        delLink.Set(L"Source", src);
        DoDelete(0, delLink);
        Report(Exists(outside + L"\\secret.txt"), "delete: the content behind a junction survives");
    }

    // writeFile: the encodings
    Record w;
    w.Set(L"Source", root + L"\\out\\a.txt");
    w.Set(L"Content", L"h\x00e9llo");
    w.Set(L"Encoding", L"Utf8Bom");
    w.Set(L"Overwrite", L"Always");
    Created wc;
    wc.log = root + L"\\w.log";
    DoWriteFile(0, w, wc);
    const std::string bytes = ReadAllBytes(root + L"\\out\\a.txt");
    Report(bytes.size() >= 3 && bytes.compare(0, 3, "\xEF\xBB\xBF") == 0 && bytes.substr(3) == "h\xC3\xA9llo", "writeFile: utf8 with a BOM");
    Report(wc.entries.size() == 2, "writeFile: the new folder and the file are recorded");
    w.Set(L"Overwrite", L"Never");
    w.Set(L"Content", L"other");
    DoWriteFile(0, w, wc);
    Report(ReadAllBytes(root + L"\\out\\a.txt").size() == 9, "writeFile: overwrite never keeps the file");

    // a shorter text replaces a read only file completely
    SetFileAttributesW((root + L"\\out\\a.txt").c_str(), FILE_ATTRIBUTE_READONLY);
    w.Set(L"Overwrite", L"Always");
    w.Set(L"Encoding", L"Utf8");
    w.Set(L"Content", L"new");
    DoWriteFile(0, w, wc);
    Report(ReadAllBytes(root + L"\\out\\a.txt") == "new" && wc.entries.size() == 2, "writeFile: a read only file is replaced and not recorded as created");

    // a second name of the file (hard link) would be changed too
    if (CreateHardLinkW((root + L"\\other.txt").c_str(), (root + L"\\out\\a.txt").c_str(), nullptr) != FALSE) {
        w.Set(L"Content", L"evil");
        Report(ThrowsText([&] { DoWriteFile(0, w, wc); }, L"hard link") && ReadAllBytes(root + L"\\other.txt") == "new", "writeFile: a file with two hard links is not overwritten");
        DeleteFileW((root + L"\\other.txt").c_str());
    } else {
        Report(false, "test setup: hard link created");
    }

    // delete: a read only file in a sub folder, and the folders below the given one
    CreateDirectoryW((root + L"\\tree").c_str(), nullptr);
    CreateDirectoryW((root + L"\\tree\\a").c_str(), nullptr);
    CreateDirectoryW((root + L"\\tree\\b").c_str(), nullptr);
    Put(root + L"\\tree\\a\\locked.txt", "x");
    Put(root + L"\\tree\\b\\keep.txt", "x");
    SetFileAttributesW((root + L"\\tree\\a\\locked.txt").c_str(), FILE_ATTRIBUTE_READONLY);
    Record tree;
    tree.Set(L"Source", root + L"\\tree");
    tree.Set(L"Exclude", L"keep.txt");
    DoDelete(0, tree);
    Report(!Exists(root + L"\\tree\\a") && Exists(root + L"\\tree\\b\\keep.txt"), "delete: a read only file goes, an excluded file and its folder stay");

    // rollback and uninstall: the parent of a recorded file is a junction by now
    const std::wstring moved = root + L"\\moved";
    CreateDirectoryW(moved.c_str(), nullptr);
    CreateDirectoryW((moved + L"\\sub").c_str(), nullptr);
    Put(moved + L"\\sub\\secret.txt", "mine");
    DWORD error = 0;
    MoveFileW((moved + L"\\sub").c_str(), (moved + L"\\old").c_str());
    Report(MakeJunction(moved + L"\\sub", outside), "test setup: second junction created");
    CreateDirectoryW((outside + L"\\empty").c_str(), nullptr);
    Report(ThrowsText([&] { DeleteRecorded(moved + L"\\sub\\secret.txt", false, error); }, L"link") && Exists(outside + L"\\secret.txt"), "rollback: a file behind a junction survives");
    Report(ThrowsText([&] { DeleteRecorded(moved + L"\\sub\\empty", true, error); }, L"link") && Exists(outside + L"\\empty"), "rollback: a folder behind a junction survives");
    Report(DeleteRecorded(moved + L"\\sub", true, error) == Removal::Changed && Exists(moved + L"\\sub"), "rollback: a junction in place of a folder is left alone");
    Report(DeleteRecorded(moved + L"\\none\\x.txt", false, error) == Removal::Missing, "rollback: what is gone is not an error");
    Report(DeleteRecorded(moved + L"\\old", true, error) == Removal::Failed && error == ERROR_DIR_NOT_EMPTY, "rollback: a folder with content stays");
    Report(Throws([&] { DeleteRecorded(L"C:\\Windows", true, error); }), "rollback: a refused root");

    // the folder is open: it cannot be renamed, and turning it into a junction does not redirect the write
    {
        const std::wstring target = root + L"\\race";
        Created race;
        race.log = root + L"\\race.log";
        const Handle open = EnsureFolder(target, race);
        Report(MoveFileW(target.c_str(), (root + L"\\race2").c_str()) == FALSE, "an open folder cannot be renamed");
        Report(TurnIntoJunction(target, outside), "test setup: the open folder became a junction");
        bool isNew = false;
        try {
            OpenForWriting(open.Get(), target + L"\\planted.txt", isNew);
        } catch (const Error&) {
        }

        Report(!Exists(outside + L"\\planted.txt"), "a write does not go through a folder that became a junction");
        Report(ThrowsText([&] { EnsureFolder(target + L"\\deeper", race); }, L"link") && !Exists(outside + L"\\deeper"), "createFolder: nothing is created behind it");
    }

    // arguments keep their place, whatever the values are; a missing secret stops the step
    Record needs;
    needs.Set(L"Name", L"s");
    needs.Set(L"Phase", L"repair");
    needs.Set(NumberedKey(L"Arguments", 0), L"srv");
    needs.Set(NumberedKey(L"Arguments", 1), L"");
    needs.Set(NumberedKey(L"Arguments", 2), L"my db");
    needs.Set(NumberedKey(L"Arguments", 10), L"last");
    const std::vector<std::wstring> placed = NumberedFields(needs, L"Arguments");
    Report(placed.size() == 4 && placed[1].empty() && placed[2] == L"my db" && placed[3] == L"last", "run: an empty value stays an argument");
    Report(!LacksSecret(0, needs, L"Needs", true), "a step without a secret runs");
    needs.Set(L"Needs.PW", L"");
    needs.Set(L"NeedsRollback.PW", L"");
    Report(ThrowsText([&] { LacksSecret(0, needs, L"Needs", true); }, L"PW") && LacksSecret(0, needs, L"NeedsRollback", false), "a missing secret fails a repair and skips a rollback program");
    needs.Set(L"Phase", L"uninstall");
    Report(LacksSecret(0, needs, L"Needs", true), "a missing secret skips the step in an uninstall");
    needs.Set(L"Needs.PW", L"saved by an older version");
    Report(!LacksSecret(0, needs, L"Needs", true), "a saved secret is used");

    // a repair must leave a good file alone
    Record blank;
    blank.Set(L"Op", L"install");
    blank.Set(L"Kind", L"writeFile");
    blank.Set(L"Name", L"conf");
    blank.Set(L"Phase", L"repair");
    blank.Set(L"Source", root + L"\\good.txt");
    blank.Set(L"Content", L"password=");
    blank.Set(L"NeedsContent.PW", L"");
    Put(root + L"\\good.txt", "password=x");
    Report(ThrowsText([&] { Apply(0, blank); }, L"secret") && ReadAllBytes(root + L"\\good.txt") == "password=x", "a repair does not blank a password in a file");
    blank.Set(L"Phase", L"uninstall");
    Report(!Throws([&] { Apply(0, blank); }) && ReadAllBytes(root + L"\\good.txt") == "password=x", "an uninstall skips it");

    // the installing user: only a run an administrator approved may use another user, or read as the system
    const std::wstring me = L"S-1-5-21-1-2-3-1001";
    const std::wstring other = L"S-1-5-21-1-2-3-1002";
    Report(AcceptsSessionUser(L"repair", me, me) && !AcceptsSessionUser(L"repair", other, me) && !AcceptsSessionUser(L"uninstall", other, L"") && AcceptsSessionUser(L"install", other, me),
           "asUser: a repair runs only as the user who started it");
    Report(AcceptsSystemRead(L"install", me) && AcceptsSystemRead(L"repair", L"S-1-5-18") && !AcceptsSystemRead(L"repair", me) && !AcceptsSystemRead(L"uninstall", L""),
           "copy: a repair by a user never reads as the system");
    DWORD session = 0;
    Report(ProcessIdToSessionId(GetCurrentProcessId(), &session) != FALSE && CurrentSession() == std::to_wstring(session), "the session of the setup");
    Record as;
    as.Set(L"AsUser", L"Yes");
    if (!pinned::RunsAsSystem()) {
        const UserToken self(0, as);
        self.RequireToRun();
        Report(self.Primary() == nullptr && !self.ReadsAsSystem(), "without LocalSystem the action is the user already");
    }

    RemoveTree(root);
}

// ---------------------------------------------------------------- run folder, exception guard and .NET host timeout

static void RunFolderTests() {
    wchar_t windows[MAX_PATH]{};
    GetWindowsDirectoryW(windows, MAX_PATH);
    Report(internal::IsAdminOwnedFolder(windows), "the Windows folder is owned by administrators");
    Report(!internal::IsAdminOwnedFolder(std::wstring(windows) + L"\\explorer.exe"), "a file is not an administrator folder");
    const std::wstring root = TempRoot();
    Report(!internal::IsAdminOwnedFolder(root + L"\\missing"), "a missing folder is not an administrator folder");
    Report(MakeJunction(root + L"\\link", windows) && !internal::IsAdminOwnedFolder(root + L"\\link"), "a junction to an administrator folder is refused");

    std::wstring first;
    {
        const internal::RunFolder a(L"SelfTest");
        const internal::RunFolder b(L"SelfTest");
        first = a.Path();
        Report(Exists(a.Path()) && Exists(b.Path()) && a.Path() != b.Path(), "every run folder is new");
        // The branch that this process can take: the other one needs administrator rights (or is the only one, in an elevated test run).
        const bool inCommonFiles = first.find(L"\\Common Files\\Installo\\SelfTest\\") != std::wstring::npos;
        Report(inCommonFiles == internal::IsProcessElevated(), "an elevated process uses the protected folder, any other the temp folder");
        Report(!inCommonFiles || (internal::IsAdminOwnedFolder(first) && !IsFolderWritableByUsers(first)), "the protected folder is not writable by users");
        CreateDirectoryW((first + L"\\sub").c_str(), nullptr);
        Put(first + L"\\sub\\file.txt", "x");
    }
    Report(!Exists(first), "the run folder is removed with its content");
    RemoveTree(root);
}

static void GuardTests() {
    Report(internal::GuardEntry(0, [](MSIHANDLE) -> UINT { return 1602; }) == 1602, "the guard passes the result on");
    Report(internal::GuardEntry(0, [](MSIHANDLE) -> UINT { throw Error{L"x"}; }) == ERROR_INSTALL_FAILURE, "the guard turns an Error into a failure");
    Report(internal::GuardEntry(0, [](MSIHANDLE) -> UINT { throw std::bad_alloc(); }) == ERROR_INSTALL_FAILURE, "the guard stops a standard exception");
    Report(internal::GuardEntry(0, [](MSIHANDLE) -> UINT { throw 5; }) == ERROR_INSTALL_FAILURE, "the guard stops any other exception");
}

// payload: a packed copy of tests/Installo.ManagedActions.TestActions, made by the C# test that runs this program.
static void ManagedTimeoutTests(const std::wstring& payload) {
    if (payload.empty()) {
        std::printf("skipped: .NET action timeout (no --managed payload)\n");
        return;
    }

    const managed::Payload packed = managed::ParsePayload(ReadAllBytes(payload));
    std::wstring message;
    const auto run = [&](const wchar_t* method, const managed::RequestHandler& handle, DWORD timeout) -> UINT {
        message.clear();
        try {
            return managed::RunHost(packed, std::wstring(L"Installo.ManagedActions.TestActions.TestActions.") + method, L"A=1;B=2", 1, handle,
                                    [](const std::wstring&) {}, timeout);
        } catch (const Error& e) {
            message = e.message;
            std::printf("note: %ls: %s\n", method, ToUtf8(message).c_str());
            return ERROR_INSTALL_FAILURE;
        }
    };
    const managed::RequestHandler answer = [](managed::FrameReader&, managed::FrameWriter&) -> UINT { return ERROR_SUCCESS; };
    const ULONGLONG start = GetTickCount64();
    run(L"Hang", answer, 15000);
    Report(message.find(L"did not respond for 15 seconds") != std::wstring::npos, "a hung .NET action is stopped with a clear message");
    Report(GetTickCount64() - start < 100000, "a hung .NET action is stopped in time");

    // The time the installer itself needs for an answer (a message box, for example) does not count as idle time of the action.
    bool slept = false;
    const managed::RequestHandler slow = [&](managed::FrameReader&, managed::FrameWriter&) -> UINT {
        if (!slept) {
            slept = true;
            Sleep(16000);
        }
        return ERROR_SUCCESS;
    };
    Report(run(L"ReadData", slow, 15000) == ERROR_SUCCESS && slept, "a slow answer of the installer is not a timeout");

    // An exception in the installer side answers the request with an error; the host then reports a failed action.
    const managed::RequestHandler broken = [](managed::FrameReader&, managed::FrameWriter&) -> UINT { throw std::bad_alloc(); };
    Report(run(L"ReadData", broken, 60000) == ERROR_INSTALL_FAILURE, "an exception while answering fails the action, not the process");
}

int main() {
    ComScope com;
    InstallDirTests();
    DriverTests();
    JsonTests();
    JsonActionTests();
    XmlActionTests();
    DataTests();
    IdentityTests();
    TemplateTests();
    PinnedTests();
    FileTests();

    // Optional inputs for the certificate tests: --cer <file> --pfx <file> --password <text>.
    std::wstring cer;
    std::wstring pfx;
    std::wstring password;
    std::wstring managedPayload;
    int count = 0;
    LPWSTR* args = CommandLineToArgvW(GetCommandLineW(), &count);
    for (int i = 1; args != nullptr && i + 1 < count; ++i) {
        const std::wstring flag = args[i];
        if (flag == L"--cer") {
            cer = args[++i];
        } else if (flag == L"--pfx") {
            pfx = args[++i];
        } else if (flag == L"--password") {
            password = args[++i];
        } else if (flag == L"--managed") {
            managedPayload = args[++i];
        }
    }

    if (args != nullptr) {
        LocalFree(args);
    }

    CertificateTests(cer, pfx, password);
    FirewallTests();
    IisTests();
    SqlTests();
    CheckEngineTests();
    StepTests();
    RunFolderTests();
    GuardTests();
    ManagedTimeoutTests(managedPayload);
    std::printf(failures == 0 ? "All custom action self tests passed.\n" : "%d failure(s).\n", failures);
    return failures == 0 ? 0 : 1;
}
