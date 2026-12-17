// Installo checks: the validations of the YAML section "checks" (folderExists, contains, freeSpaceMb, portFree, script, ...).
// One implementation shared by the embedded UI (when the user presses Next) and the custom action DLL (when the install starts):
// both add this one source file to their project. It has no dependency on either of them and changes nothing on the machine
// (the "writable" check creates a temporary file and removes it again). Values come already expanded (no [PROPERTY] references).
#pragma once

#include <string>
#include <vector>

namespace installo_checks
{

enum class Kind
{
    FolderExists, FileExists, Contains, NotContains, Empty, Writable, FreeSpaceMb, Matches, EqualTo, NotEqualTo, PortFree, Reachable, Script,
};

/// Maps the YAML key (folderExists, ..., equals, notEquals, ..., script) to a kind. False for an unknown name.
bool KindFromName(const std::wstring& name, Kind& kind);

struct Check
{
    Kind kind = Kind::FolderExists;
    std::wstring value;                  // the tested text (a path, a port, a URL ...)
    bool expect = true;                  // boolean kinds: the expected answer
    std::vector<std::wstring> paths;     // contains, notContains: relative paths, wildcards allowed in each segment
    long long number = 0;                // freeSpaceMb
    std::wstring text;                   // matches: the regular expression; equals, notEquals: the other text
    std::wstring script;                 // script: full path of the .ps1 file
    std::vector<std::wstring> arguments; // script: the arguments, one entry each (quoted by the engine); empty: the value is the only argument
};

struct Outcome
{
    bool passed = false;
    std::wstring detail;                 // script: its last output line (may replace the message); other kinds: a short technical reason
};

constexpr size_t kMaxPatternInput = 1024;
constexpr size_t kMaxPatternLength = 512;
constexpr unsigned kScriptTimeoutMs = 30000;
constexpr unsigned kHttpTimeoutMs = 5000;

/// Runs one check. Blocks (a script up to 30 seconds, reachable up to 5 seconds): call it from a worker thread in a window.
/// Never throws. A value that is not usable for the kind (an empty or relative path, a port that is not a number) fails the check.
Outcome Evaluate(const Check& check);

/// Pure helpers, exposed for tests.

/// True when the text matches the pattern, where '*' is any run of characters and '?' any one character (case-insensitive).
bool WildcardMatch(const wchar_t* pattern, const wchar_t* name);

/// A path the checks accept: a drive path ("C:\x") or a UNC path ("\\server\share\x"), with no control character and none of < > " | * ?.
bool IsAbsolutePath(const std::wstring& path);

/// The path without surrounding white space or quotes and without a trailing backslash (a drive root keeps it).
std::wstring CleanPath(const std::wstring& path);

/// True when a relative path (segments separated by '\') exists below the folder; '*' and '?' may be used in any segment.
bool ExistsInside(const std::wstring& folder, const std::wstring& relative);

/// One command line argument quoted for CreateProcess (the rules of CommandLineToArgvW).
std::wstring QuoteArgument(const std::wstring& argument);

/// True when the path is a drive root, the Windows folder, a Program Files or Program Files (x86) root, the Users folder or a user profile root.
/// Steps refuse to delete, copy into or write at such a path. (Shared here because the check "writable" and the steps use the same list.)
bool IsRefusedRoot(const std::wstring& path);

} // namespace installo_checks
