// Installo native custom actions: shared helpers.
//
// CustomActionData wire format (must match Installo.Core.Build.CustomActions.CustomActionData in C#):
//   data    = record *( U+001E record )
//   record  = pair *( U+001F pair )
//   pair    = key "=" value        (split at the FIRST '=', so values may contain '=')
// Keys contain no '=', U+001E or U+001F. Values contain no U+001E or U+001F. No escaping is needed.
// Every record produced by a scheduler carries the keys: Op (install|remove), Idx, Token, plus one key per table column.
#pragma once

#include <windows.h>
#include <msiquery.h>

#include <map>
#include <string>
#include <vector>

namespace installo {

constexpr wchar_t kFieldSeparator = L'\x1F';
constexpr wchar_t kRecordSeparator = L'\x1E';

// Error carrying a human readable message. All failures inside the DLL are reported through this type.
struct Error {
    std::wstring message;
};

[[noreturn]] void Fail(const std::wstring& message);
[[noreturn]] void FailWin32(const std::wstring& what, DWORD code);
[[noreturn]] void FailHr(const std::wstring& what, HRESULT hr);
std::wstring Win32Message(DWORD code);
std::wstring HexCode(unsigned long value);

// One decoded record of CustomActionData.
class Record {
public:
    void Set(const std::wstring& key, const std::wstring& value) { values_[key] = value; }
    bool Has(const wchar_t* key) const { return values_.find(key) != values_.end(); }
    // Returns the value or an empty string when the key is missing.
    std::wstring Get(const wchar_t* key) const;
    // Returns the value; fails with a readable message when missing or empty.
    std::wstring Require(const wchar_t* key) const;
    const std::map<std::wstring, std::wstring>& Values() const { return values_; }

private:
    std::map<std::wstring, std::wstring> values_;
};

std::vector<Record> ParseData(const std::wstring& data);
std::wstring EncodeData(const std::vector<Record>& records);

// Logging. Every message gets the prefix "Installo: ".
void LogInfo(MSIHANDLE h, const std::wstring& message);
// Shows/logs an INSTALLMESSAGE_ERROR record with a readable message.
void ReportError(MSIHANDLE h, const std::wstring& message);

std::wstring GetProperty(MSIHANDLE h, const wchar_t* name);

// String and file helpers.
std::string ToUtf8(const std::wstring& text);
std::wstring FromUtf8(const std::string& text);
std::vector<std::wstring> Split(const std::wstring& text, wchar_t separator);
std::wstring Trim(const std::wstring& text);
bool EqualsIgnoreCase(const std::wstring& a, const std::wstring& b);
std::string ReadAllBytes(const std::wstring& path);
void WriteAllBytes(const std::wstring& path, const std::string& bytes);

// RAII COM initialisation; tolerates a thread that is already initialised with another apartment model.
class ComScope {
public:
    ComScope();
    ~ComScope();
    ComScope(const ComScope&) = delete;
    ComScope& operator=(const ComScope&) = delete;

private:
    bool uninitialize_ = false;
};

// Account name or "S-1-..." string to SID bytes.
std::vector<BYTE> LookupAccountSid(const std::wstring& account);
std::wstring SidToString(const std::vector<BYTE>& sid);

// Rollback journal. Lives in a directory only administrators and SYSTEM can write
// (%CommonProgramFiles%\Installo\Journal), so a standard user cannot plant files for SYSTEM to trust.
// Files are named <token>.<idx>.<ext>.
namespace journal {
std::wstring PathFor(const Record& record, const wchar_t* ext);
bool Exists(const std::wstring& path);
void Write(const std::wstring& path, const std::string& content);
bool Read(const std::wstring& path, std::string& content);
void DeleteToken(const std::wstring& token);
}  // namespace journal

// Generic drivers used by every feature.
using RecordHandler = void (*)(MSIHANDLE h, const Record& record);

struct ScheduleSpec {
    const wchar_t* feature;             // for log messages
    const wchar_t* table;               // custom table name
    std::vector<std::wstring> columns;  // columns to read; must include "Component_"
    const wchar_t* execProperty;        // CustomActionData property of the deferred action
    const wchar_t* rollbackProperty;    // CustomActionData property of the rollback action
    bool installOnly;                   // true: never schedule removal on uninstall
};

UINT RunSchedule(MSIHANDLE h, const ScheduleSpec& spec);
UINT RunExecute(MSIHANDLE h, const wchar_t* feature, RecordHandler apply);
UINT RunRollback(MSIHANDLE h, const wchar_t* feature, RecordHandler undo);

// Feature entry points (implemented in one file each).
namespace firewall {
UINT Schedule(MSIHANDLE h);
UINT Execute(MSIHANDLE h);
UINT Rollback(MSIHANDLE h);
}  // namespace firewall
namespace serviceright {
UINT Schedule(MSIHANDLE h);
UINT Execute(MSIHANDLE h);
UINT Rollback(MSIHANDLE h);
}  // namespace serviceright
namespace urlacl {
UINT Schedule(MSIHANDLE h);
UINT Execute(MSIHANDLE h);
UINT Rollback(MSIHANDLE h);
}  // namespace urlacl
namespace scheduledtask {
UINT Schedule(MSIHANDLE h);
UINT Execute(MSIHANDLE h);
UINT Rollback(MSIHANDLE h);
}  // namespace scheduledtask
namespace jsonedit {
UINT Schedule(MSIHANDLE h);
UINT Execute(MSIHANDLE h);
UINT Rollback(MSIHANDLE h);
// Sets a value in JSON text, preserving the rest of the text byte for byte. Exposed for tests.
std::string SetValue(const std::string& text, const std::string& pointer, const std::string& valueType, const std::string& value);
}  // namespace jsonedit
namespace xmledit {
UINT Schedule(MSIHANDLE h);
UINT Execute(MSIHANDLE h);
UINT Rollback(MSIHANDLE h);
}  // namespace xmledit
UINT Commit(MSIHANDLE h);

}  // namespace installo
