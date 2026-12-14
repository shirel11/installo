// Installo Embedded UI: custom wizard pages. Data model, the pages.json reader, the condition evaluator and the field
// validators. No window code here (see Ui.cpp) and no MSI calls (see Exports.cpp), so everything in PagesLogic.cpp can be
// tested on its own (selftest\PagesLogicTest.cpp).
//
// pages.json (UTF-8, written by the Installo builder, MsiEmbeddedUI resource "pages.json"):
//   { "version": 1,
//     "pages": [ { "id": "database", "title": "...", "description": "...", "when": "&Server=3",
//                  "fields": [ { "id": "DB_SERVER", "label": "Server", "type": "text", "default": "localhost",
//                                "required": true, "when": "DB_AUTH = \"SQL\"", "options": ["Windows", "SQL"],
//                                "pattern": "^[a-z]+$", "min": 1, "max": 9, "hint": "..." } ],
//                  "actions": [ { "label": "Test connection", "run": "test-sql", "arguments": "Server=[DB_SERVER],[DB_PORT]" } ] } ] }
// type is one of text, password, number, port, path, choice, checkbox, url, email. Absent keys are empty/false.
// Password fields never carry a default. The page and field "when" conditions use the MSI condition syntax.
#pragma once

#include <functional>
#include <map>
#include <set>
#include <string>
#include <vector>

namespace eui
{
namespace pages
{

enum class FieldType { Text, Password, Number, Port, Path, Choice, Checkbox, Url, Email };

struct Field
{
    std::wstring id;
    std::wstring label;
    FieldType type = FieldType::Text;
    std::wstring def;
    bool required = false;
    std::wstring when;
    std::vector<std::wstring> options;
    std::wstring pattern;
    bool hasMin = false;
    bool hasMax = false;
    long long min = 0;
    long long max = 0;
    std::wstring hint;
};

struct Action
{
    std::wstring label;
    std::wstring run;       // test-sql, test-port, test-http, test-path
    std::wstring arguments; // template with [PROPERTY] references
    bool trustServerCertificate = false; // test-sql only: accept an untrusted server certificate (pages.json "trustServerCertificate": true)
};

struct PageDef
{
    std::wstring id;
    std::wstring title;
    std::wstring description;
    std::wstring when;
    std::vector<Field> fields;
    std::vector<Action> actions;
};

/// The pages plus what the condition evaluator needs that is not a field: a snapshot of other properties and the
/// results of feature/component conditions (for example "&Server=3"), both taken once while the installer handle is valid.
struct Model
{
    std::vector<PageDef> pages;
    std::map<std::wstring, std::wstring> props;
    std::map<std::wstring, bool> atoms;
    bool Empty() const { return pages.empty(); }
};

/// Parses pages.json. Returns false (and leaves the model empty) for malformed or unsupported input.
bool ParseModel(const std::string& utf8, Model& out);

// ---- conditions ----

struct CondEnv
{
    std::function<std::wstring(const std::wstring&)> prop; // value of a property, empty when unset
    const std::map<std::wstring, bool>* atoms = nullptr;   // results of feature conditions, key like "&Server=3"
};

/// Evaluates a subset of the MSI condition syntax: PROP, NOT, AND, OR, = <> < > <= >=, string ("x") and integer literals,
/// parentheses, and feature atoms (&F=3, !F=3, $C=3, ?C=3) that are looked up in env.atoms. An empty condition is true.
/// A condition that cannot be parsed is true (a typo must not hide a page); ok (optional) reports false in that case.
bool EvalCondition(const std::wstring& condition, const CondEnv& env, bool* ok = nullptr);

/// Property names and feature atoms used by a condition.
void CollectCondition(const std::wstring& condition, std::set<std::wstring>& identifiers, std::set<std::wstring>& atoms);

// ---- validation ----

/// Longest value and longest pattern that are matched with std::wregex (it recurses; long input can overflow the stack).
constexpr size_t kMaxPatternInput = 1024;
constexpr size_t kMaxPatternLength = 512;

enum class Problem
{
    None, Required, Pattern, NotNumber, NumberRange, Port, Email, Url,
};

/// Checks a value against the field (required, number, port, e-mail, url, pattern). Path fields are checked by the window code.
/// An empty value is only a problem for a required field. A checkbox is "empty" unless its value is "1".
Problem Validate(const Field& field, const std::wstring& value);

/// True when the text is a whole number; value receives it.
bool ParseInteger(const std::wstring& text, long long& value);

// ---- checks run by the test buttons (PageChecks.cpp) ----

enum class CheckCode
{
    Ok, BadArguments, NotFound, NotWritable, Refused, Timeout, HttpStatus, NoDriver, LoginFailed, Failed, InsecureDriver,
};

struct CheckResult
{
    bool ok = false;
    CheckCode code = CheckCode::Failed;
    std::wstring detail; // technical text from the system or driver (never contains the password)
    int status = 0;      // HTTP status for test-http
};

struct NamedValue
{
    std::wstring name;
    std::wstring value;
};

/// Splits an arguments template at ';' into Key=Value pairs (before property expansion, so that a value containing ';' or '='
/// cannot change the structure). A part without '=' becomes a pair with an empty name.
std::vector<NamedValue> SplitArguments(const std::wstring& argumentTemplate);

/// Replaces [NAME] with getValue(NAME); "[\[]" and "[\]]" give literal brackets.
std::wstring ExpandReferences(const std::wstring& text, const std::function<std::wstring(const std::wstring&)>& getValue);

/// Runs test-sql, test-port, test-http or test-path with already expanded values. Blocks (at most a few seconds); call from a worker thread.
/// test-sql validates the server certificate unless trustServerCertificate (the page author's explicit opt in) is set; with a password it never
/// uses a driver that cannot encrypt (CheckCode::InsecureDriver). test-path and test-http reach whatever the user typed, a UNC path or a remote
/// host included (Windows may send NTLM credentials to it): they are checks of what the user entered, see docs/security.md.
CheckResult RunCheck(const std::wstring& run, const std::vector<NamedValue>& args, bool trustServerCertificate = false);

} // namespace pages
} // namespace eui
