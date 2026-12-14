// Self test for the JSON editor (pure text logic, touches no system state). Not part of the DLL.
// Build and run from a VS developer prompt in this folder:
//   cl /nologo /EHsc /std:c++17 /W4 /DUNICODE /D_UNICODE jsonedit_selftest.cpp jsonedit.cpp common.cpp /link msi.lib ole32.lib shell32.lib advapi32.lib
#include <cstdio>

#include "common.h"

static int failures = 0;

static void Expect(const char* name, const std::string& text, const char* pointer, const char* type, const char* value, const std::string& expected) {
    try {
        const std::string actual = installo::jsonedit::SetValue(text, pointer, type, value);
        if (actual != expected) {
            std::printf("FAIL %s\n--- expected\n%s\n--- actual\n%s\n", name, expected.c_str(), actual.c_str());
            ++failures;
        }
    } catch (const installo::Error& e) {
        std::printf("FAIL %s: unexpected error %ls\n", name, e.message.c_str());
        ++failures;
    }
}

static void ExpectError(const char* name, const std::string& text, const char* pointer, const char* type, const char* value) {
    try {
        installo::jsonedit::SetValue(text, pointer, type, value);
        std::printf("FAIL %s: expected an error\n", name);
        ++failures;
    } catch (const installo::Error&) {
    }
}

int main() {
    const std::string pretty = "{\n  // comment\n  \"Logging\": {\n    \"LogLevel\": {\n      \"Default\": \"Information\",\n    }\n  },\n  \"Port\": 80\n}\n";
    Expect("replace string keeps comments", pretty, "/Logging/LogLevel/Default", "String", "Debug",
           "{\n  // comment\n  \"Logging\": {\n    \"LogLevel\": {\n      \"Default\": \"Debug\",\n    }\n  },\n  \"Port\": 80\n}\n");
    Expect("replace number", pretty, "/Port", "Number", "8080",
           "{\n  // comment\n  \"Logging\": {\n    \"LogLevel\": {\n      \"Default\": \"Information\",\n    }\n  },\n  \"Port\": 8080\n}\n");
    Expect("add member after trailing comma", pretty, "/Logging/LogLevel/System", "String", "Warning",
           "{\n  // comment\n  \"Logging\": {\n    \"LogLevel\": {\n      \"Default\": \"Information\",\n      \"System\": \"Warning\"\n    }\n  },\n  \"Port\": 80\n}\n");
    Expect("add member to root", pretty, "/Name", "String", "A \"b\"",
           "{\n  // comment\n  \"Logging\": {\n    \"LogLevel\": {\n      \"Default\": \"Information\",\n    }\n  },\n  \"Port\": 80,\n  \"Name\": \"A \\\"b\\\"\"\n}\n");
    Expect("create nested objects", "{\n  \"A\": 1\n}", "/B/C", "Boolean", "TRUE",
           "{\n  \"A\": 1,\n  \"B\": {\n    \"C\": true\n  }\n}");
    Expect("compact add", "{\"A\":1}", "/B", "Number", "2", "{\"A\":1,\"B\":2}");
    Expect("compact nested", "{\"A\":1}", "/B/C", "Null", "", "{\"A\":1,\"B\":{\"C\":null}}");
    Expect("empty object pretty", "{\n}\n", "/A", "String", "x", "{\n  \"A\": \"x\"\n}\n");
    Expect("crlf preserved", "{\r\n  \"A\": 1\r\n}", "/B", "Number", "2", "{\r\n  \"A\": 1,\r\n  \"B\": 2\r\n}");
    Expect("array index", "{\"L\":[1,2,3]}", "/L/1", "Number", "9", "{\"L\":[1,9,3]}");
    Expect("array append", "{\"L\":[1,2]}", "/L/-", "Number", "3", "{\"L\":[1,2,3]}");
    Expect("json value", "{\"A\":1}", "/A", "Json", " {\"x\": [1,2]} ", "{\"A\":{\"x\": [1,2]}}");
    Expect("escaped pointer", "{\"a/b\":1,\"c~d\":2}", "/a~1b", "Number", "5", "{\"a/b\":5,\"c~d\":2}");
    Expect("unicode escape key", "{\"\\u0041\":1}", "/A", "Number", "2", "{\"\\u0041\":2}");
    Expect("tab indent", "{\n\t\"A\": 1\n}", "/B", "Number", "2", "{\n\t\"A\": 1,\n\t\"B\": 2\n}");
    ExpectError("bad number", pretty, "/Port", "Number", "abc");
    ExpectError("bad json", "{\"A\":", "/A", "String", "x");
    ExpectError("through scalar", pretty, "/Port/x", "String", "x");
    ExpectError("array out of range", "{\"L\":[1]}", "/L/5", "Number", "1");
    ExpectError("pointer without slash", pretty, "Port", "Number", "1");
    std::printf(failures == 0 ? "All JSON edit tests passed.\n" : "%d failure(s).\n", failures);
    return failures == 0 ? 0 : 1;
}
