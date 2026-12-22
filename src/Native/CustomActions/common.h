// Installo native custom actions: shared helpers.
//
// CustomActionData wire format (must match Installo.Core.Build.CustomActions.CustomActionData in C#):
//   data    = record *( U+001E record )
//   record  = pair *( U+001F pair )
//   pair    = key "=" value        (split at the FIRST '=', so values may contain '=')
// Keys contain no '=', U+001E or U+001F. Values contain no control character below U+0020 except tab, CR and LF (so never U+001E or
// U+001F). No escaping is needed because such characters are rejected when the data is built, and a key may appear only once per record.
// Every record produced by a scheduler carries the keys: Op (install|remove), Idx, Token (32 upper case hex digits), ProductCode,
// Mode (install|maintenance), plus one key per table column. In install mode it also carries "P.<NAME>" keys with the values of the
// properties its templates reference. A template references a property with U+E000 NAME U+E001 (see ExpandRecord).
#pragma once

#include <windows.h>
#include <msiquery.h>

#include <exception>
#include <functional>
#include <map>
#include <set>
#include <string>
#include <vector>

namespace installo {

constexpr wchar_t kFieldSeparator = L'\x1F';
constexpr wchar_t kRecordSeparator = L'\x1E';
constexpr wchar_t kRefOpen = L'\xE000';   // starts a property reference inside a template value
constexpr wchar_t kRefClose = L'\xE001';  // ends a property reference inside a template value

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

// Fails when a key appears twice in one record.
std::vector<Record> ParseData(const std::wstring& data);
// Fails when a key or value contains a separator or another disallowed control character.
std::wstring EncodeData(const std::vector<Record>& records);

// True when the text has no control character below U+0020 other than tab, CR and LF (this excludes U+001E and U+001F).
bool IsSafeText(const std::wstring& text);
// Token: exactly 32 upper case hex digits. Idx: 1 to 9 decimal digits. Property name: [A-Za-z_][A-Za-z0-9_.]* up to 72 characters.
bool IsValidToken(const std::wstring& token);
bool IsValidIdx(const std::wstring& idx);
bool IsPropertyName(const std::wstring& name);
// "{XXXXXXXX-XXXX-XXXX-XXXX-XXXXXXXXXXXX}" (hex digits of either case).
bool IsProductCode(const std::wstring& code);
// Fails unless Op (install, remove or save), Token, Idx, ProductCode and Mode are present and well formed.
void ValidateRecord(const Record& record);

// Prepares the text of a "Value" column: [NAME] property references become U+E000 NAME U+E001 markers (names are added to refs); other MSI
// references ([#FileKey], [$Comp], [!File], [%ENV], [\x]) stay, and every other bracket or brace is escaped so that it stays literal.
// needsFormat tells whether MsiFormatRecord must still run on the result. Exposed for tests.
std::wstring ScanTemplate(const std::wstring& raw, std::set<std::wstring>& refs, bool& needsFormat);

// Replaces the property references of a template record by their values: from the "P.<NAME>" keys of the record in install mode, from the
// saved values (maintenance is a repair, modify or removal of an installed product) otherwise. Returns false and sets reason when a value is
// missing. In maintenance a name that is not in the saved values takes the authored default carried in the record as "D.<NAME>" (never the live
// value) and is added to filled when given. The result has no "P." or "D." keys and no references. Pure function, exposed for tests.
bool ExpandRecord(const Record& record, const std::map<std::wstring, std::wstring>* saved, Record& expanded, std::wstring& reason,
                  std::map<std::wstring, std::wstring>* filled = nullptr);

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
// Plain file helpers for files in the (administrator only) rollback journal. They refuse reparse points.
std::string ReadAllBytes(const std::wstring& path);
void WriteAllBytes(const std::wstring& path, const std::string& bytes);

// A file that SYSTEM is about to change on behalf of a package. Opened once, without following links, and every read and write goes
// through that one handle, so the file cannot be swapped for a link between the check and the write.
// Open refuses (with a clear error): a path that is not a local absolute path, a reparse point (junction, symbolic link, mount point) on any
// path component or on the file, a file with more than one hard link, a handle whose final path differs from the requested path, and (unless
// disabled) a file whose folder can be changed by, or is owned by, an account other than SYSTEM, Administrators and TrustedInstaller.
class VerifiedFile {
public:
    VerifiedFile() = default;
    ~VerifiedFile();
    VerifiedFile(VerifiedFile&& other) noexcept;
    VerifiedFile& operator=(VerifiedFile&& other) noexcept;
    VerifiedFile(const VerifiedFile&) = delete;
    VerifiedFile& operator=(const VerifiedFile&) = delete;

    static VerifiedFile Open(const std::wstring& path, bool requireProtectedFolder = true);
    std::string ReadAll() const;
    // Replaces the whole content through the open handle (write from the start, then SetEndOfFile).
    void Replace(const std::string& bytes) const;

private:
    HANDLE handle_ = INVALID_HANDLE_VALUE;
    std::wstring path_;
};

// True when the DACL of the folder gives write, modify or full control to any trustee other than SYSTEM, Administrators and TrustedInstaller
// (CREATOR OWNER and OWNER RIGHTS count only when the owner is not one of those), or the folder has no DACL. Fails when the DACL cannot be read.
bool IsFolderWritableByUsers(const std::wstring& folder);

// Why a program must not be started as LocalSystem: it is not on a local drive, is behind a link, or the file, its folder or a folder above it can be
// changed or replaced by an account other than SYSTEM, Administrators and TrustedInstaller. Empty when it is fine. Fails when the file is missing.
std::wstring UnprotectedProgramReason(const std::wstring& path);
// The same question before the file is installed: judges the nearest existing folder and what a new folder or file below it would inherit.
std::wstring UnprotectedTargetReason(const std::wstring& path);

// Settings saved at first install under HKLM\SOFTWARE\Installo\Products\<ProductCode>\Properties (administrators and SYSTEM only).
namespace propstore {
bool Read(const std::wstring& productCode, std::map<std::wstring, std::wstring>& values);
void Write(const std::wstring& productCode, const std::map<std::wstring, std::wstring>& values);
void Purge(const std::wstring& productCode);
// Named text values below a sub key of the product key (for example "Certificates"), with the same protection as the Properties key. They
// hold state that must survive between installs. Purge deletes them with the rest of the product key. DeleteValue also removes the sub key
// when it is empty.
bool ReadValue(const std::wstring& productCode, const wchar_t* subKey, const std::wstring& name, std::wstring& value);
void WriteValue(const std::wstring& productCode, const wchar_t* subKey, const std::wstring& name, const std::wstring& value);
void DeleteValue(const std::wstring& productCode, const wchar_t* subKey, const std::wstring& name);
}  // namespace propstore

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

// Rollback journal. Lives in a directory only administrators and SYSTEM can access
// (%CommonProgramFiles%\Installo\Journal, protected DACL), so a standard user cannot plant or read files.
// Files are named <token>.<idx>.<ext>; token and idx are validated and the result is checked to stay inside the folder.
namespace journal {
// Builds the path inside dir from validated parts. Pure function, exposed for tests.
std::wstring PathIn(const std::wstring& dir, const std::wstring& token, const std::wstring& idx, const wchar_t* ext);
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
    bool removeOnly = false;            // true: schedule only removals (no install items, no "save" record)
    bool phases = false;                // true: records get "Phase": install, repair, uninstall or upgrade (removal while a major upgrade replaces the product)
};

UINT RunSchedule(MSIHANDLE h, const ScheduleSpec& spec);
UINT RunExecute(MSIHANDLE h, const wchar_t* feature, RecordHandler apply);
UINT RunRollback(MSIHANDLE h, const wchar_t* feature, RecordHandler undo);

// Feature entry points (implemented in one file each).
namespace firewall {
UINT Schedule(MSIHANDLE h);
UINT Execute(MSIHANDLE h);
UINT Rollback(MSIHANDLE h);
// Pure helpers, exposed for the self test. ParseProtocol: TCP, UDP, Any, ICMPv4 (1) or ICMPv6 (58); fails otherwise.
LONG ParseProtocol(const std::wstring& text);
// "type:code" pairs separated by commas, type 0-255, code 0-255 or "*".
bool IsValidIcmpTypes(const std::wstring& text);
// "All" (also for empty) or a comma list of Lan, Wireless, RemoteAccess; fails otherwise.
std::wstring InterfaceTypesText(const std::wstring& text);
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
// set, ensure, add or remove (see jsonedit.cpp) on JSON text. created tells whether ensure created the value. Exposed for tests.
std::string EditText(const std::string& text, const std::string& pointer, const std::string& action, const std::string& valueType, const std::string& value,
                     bool* created);
// What uninstall does: removes an added array item, or the value an ensure edit created. Exposed for tests.
std::string UndoText(const std::string& text, const std::string& pointer, const std::string& action, const std::string& valueType, const std::string& value);
// Edits a file through a verified handle after saving its content to backup. Exposed for tests.
void EditFile(const std::wstring& file, const std::wstring& pointer, const std::string& valueType, const std::string& value,
              const std::wstring& backup, bool requireProtectedFolder);
// Same, with any text transformation (the file encoding is kept). The file is written only when the text changed.
void EditFileText(const std::wstring& file, const std::wstring& backup, bool requireProtectedFolder,
                  const std::function<std::string(const std::string&)>& edit);
}  // namespace jsonedit
namespace xmledit {
UINT Schedule(MSIHANDLE h);
UINT Execute(MSIHANDLE h);
UINT Rollback(MSIHANDLE h);
// Sets the text of the nodes an XPath selects in XML bytes. Returns the number of nodes. Exposed for tests. Needs COM initialised.
int EditBytes(const std::string& input, const std::wstring& xpath, const std::wstring& value, const std::wstring& namespaces, std::string& output);
// Set, Ensure, Add or Remove (see xmledit.cpp). Returns the number of changes (0: output is the input). created tells whether ensure created the
// path. Exposed for tests. Needs COM initialised.
int EditXml(const std::string& input, const std::wstring& action, const std::wstring& xpath, const std::wstring& value, const std::wstring& namespaces,
            std::string& output, bool* created);
// What uninstall does: removes the added element, or what an ensure edit created. Exposed for tests. Needs COM initialised.
int UndoBytes(const std::string& input, const std::wstring& action, const std::wstring& xpath, const std::wstring& value, const std::wstring& namespaces,
              std::string& output);
// Edits a file through a verified handle after saving its content to backup. Exposed for tests.
void EditFile(const std::wstring& file, const std::wstring& xpath, const std::wstring& value, const std::wstring& namespaces,
              const std::wstring& backup, bool requireProtectedFolder);
// Same, with any edit: edit(input, output) returns the number of changes; with 0 the file is not written.
void EditFileWith(const std::wstring& file, const std::wstring& backup, bool requireProtectedFolder,
                  const std::function<int(const std::string&, std::string&)>& edit);
}  // namespace xmledit
namespace certificate {
// Certificates in LocalMachine stores (deferred, no impersonation: runs as SYSTEM). See certificate.cpp.
UINT Schedule(MSIHANDLE h);
UINT Execute(MSIHANDLE h);
UINT Rollback(MSIHANDLE h);
}  // namespace certificate
namespace usercertificate {
// Certificates in CurrentUser stores (deferred, impersonated: runs as the installing user). See certificate.cpp.
UINT Schedule(MSIHANDLE h);
UINT Execute(MSIHANDLE h);
UINT Rollback(MSIHANDLE h);
UINT Commit(MSIHANDLE h);
}  // namespace usercertificate
namespace iis {
UINT Schedule(MSIHANDLE h);
UINT Execute(MSIHANDLE h);
UINT Rollback(MSIHANDLE h);
// One binding of a site, as carried in the Bindings column ("protocol|ip|port|host|thumbprint|store|sni", entries separated by ';').
struct Binding {
    std::wstring protocol;    // http or https (lower case)
    std::wstring ip;          // * or an IP address
    std::wstring port;        // 1 to 65535
    std::wstring host;        // may be empty
    std::wstring thumbprint;  // https only: 40 hexadecimal digits
    std::wstring store;       // https only: My or WebHosting
    bool sni = false;
};
// Parses and validates the Bindings column (fails with a readable message). Exposed for tests.
std::vector<Binding> ParseBindings(const std::wstring& text);
// "ip:port:host" for IIS ("[ip]:port:host" for IPv6). Exposed for tests.
std::wstring BindingInformation(const Binding& binding);
// Minutes as an IIS time span ("00:20:00", "1.05:00:00"). Exposed for tests.
std::wstring TimeSpanFromMinutes(unsigned minutes);
// Puts records in execution order: save record first, then pools, sites, applications, virtual directories, settings (reversed for removals).
// Exposed for tests.
void OrderRecords(std::vector<Record>& records);
// One setting of a Config row (Section and Setting columns, see iis.cpp).
struct Setting {
    std::wstring section;                                         // allowed configuration section
    std::wstring op;                                              // set or add
    std::wstring element;                                         // child element path below the section ("" is the section itself)
    std::wstring itemName;                                        // add: element name of the new collection item (add or rule)
    bool first = false;                                           // add: insert the item in front of the others
    std::vector<std::pair<std::wstring, std::wstring>> values;    // set: one attribute; add: the key attribute first, then the others
};
// Parses and validates the Section and Setting columns. Exposed for tests.
Setting ParseSetting(const std::wstring& section, const std::wstring& setting);
}  // namespace iis
namespace sql {
// SQL Server scripts through ODBC (sql.cpp). Install and repair scripts run after InstallFiles, see sqlremove for uninstall scripts.
UINT Schedule(MSIHANDLE h);
UINT Execute(MSIHANDLE h);
UINT Rollback(MSIHANDLE h);
// One batch of a script and how often it runs ("GO 5" runs the batch before it five times).
struct Batch {
    std::wstring text;
    unsigned count = 1;
};
// Splits a script into batches at lines that contain only GO or GO n (any case, surrounding white space allowed), like sqlcmd. A GO inside a block
// comment, a string, a bracketed or a double quoted identifier is not a separator. Empty batches are dropped. Fails on GO 0. Exposed for tests.
std::vector<Batch> SplitBatches(const std::wstring& script);
// "[schema].[name]" of a version table ("name" or "schema.name", letters, digits and '_'; empty gives dbo.InstalloScriptVersions). Exposed for tests.
std::wstring QuotedVersionTable(const std::wstring& table);
// Text of a script file: UTF-8 or UTF-16 with a byte order mark, else UTF-8 when valid, else the ANSI code page. Exposed for tests.
std::wstring DecodeScript(const std::string& bytes);
// The preferred installed ODBC driver ("ODBC Driver 18 for SQL Server", then 17, then "SQL Server"), or an empty string. Exposed for tests.
std::wstring ChooseDriver(const std::vector<std::wstring>& installed);
// Connection string for the record. The password is added only when includeSecret is true and the record carries one. Exposed for tests.
std::wstring ConnectionString(const Record& record, const std::wstring& driver, const std::wstring& database, bool includeSecret);
// True when the comma separated list of phases ("install,uninstall") contains the phase. Exposed for tests.
bool WhenIncludes(const std::wstring& when, const std::wstring& phase);
// Drops items whose When does not include their Phase, puts the "save" record first and the items in Position order. Exposed for tests.
std::vector<Record> FilterAndOrder(const std::vector<Record>& records);
// Copy without the script text and the generic "Password" key; the password ("Secret") stays only when the record has a rollback script
// ("RollbackScript"), which needs it. This is what the rollback data may contain. Exposed for tests.
std::vector<Record> StripForRollback(const std::vector<Record>& records);
}  // namespace sql
namespace sqlremove {
// Uninstall scripts: scheduled before RemoveFiles; same table, execute and rollback logic as sql.
UINT Schedule(MSIHANDLE h);
UINT Execute(MSIHANDLE h);
UINT Rollback(MSIHANDLE h);
}  // namespace sqlremove
namespace driver {
// Device driver packages (driver.cpp).
UINT Schedule(MSIHANDLE h);
UINT Execute(MSIHANDLE h);
UINT Rollback(MSIHANDLE h);
struct Options {
    bool force = false;      // DIIRFLAG_FORCE_INF: install even when the package is not a better match than the current driver
    bool stageOnly = false;  // only add the package to the Driver Store, do not install it on devices
};
// The Options column ("force,stageOnly", any case, blanks allowed). Fails on an unknown option. Exposed for tests.
Options ParseOptions(const std::wstring& text);
// The first "oem<digits>.inf" in a path or in pnputil output, in lower case, or an empty string. Exposed for tests.
std::wstring PublishedName(const std::wstring& text);
// What the registry remembers of a package: its published name, and whether it was in the Driver Store before this product added it. Such a package
// belongs to somebody else and is never removed. As text: "oem12.inf|<SHA-256 of that file>" or "kept:oem12.inf"; "oem12.inf" alone was written by an
// older Installo (which in turn finds no name in the other two forms and leaves the package alone).
struct State {
    std::wstring published;
    bool kept = false;
    std::wstring hash;
};
State ParseState(const std::wstring& text);
std::wstring StateText(const State& state);
// The published names (oem<digits>.inf, lower case) in a folder: the INF folder of Windows, or a test folder. Exposed for tests.
std::set<std::wstring> PublishedNames(const std::wstring& folder);
// The state after a package was added: before holds the names that were there, previous is what was remembered. Exposed for tests.
State NextState(const std::wstring& published, const std::wstring& hash, const std::set<std::wstring>& before, const State& previous);
// The SHA-256 of a file as lower case hex digits, or empty when it cannot be read. Exposed for tests.
std::wstring FileHash(const std::wstring& path);
// Whether the published file is still the one of the state: Windows gives the name to another package once ours is gone. A state without a hash is
// compared with the .inf file of the product. Exposed for tests.
bool IsStillOurs(const State& state, const std::wstring& publishedFile, const std::wstring& productInf);
}  // namespace driver
namespace installdir {
// Major upgrade: proposes the install folder of the installed older version (sets INSTALLDIR). Never fails the install.
UINT Inherit(MSIHANDLE h);
// The valid product codes of a ';' separated list (the value of INSTALLO_OLDER_FOUND). Exposed for tests.
std::vector<std::wstring> ProductCodes(const std::wstring& found);
// The folder with a trailing backslash, or empty when it is not a usable absolute path (drive or UNC, no control or wildcard characters). Exposed for tests.
std::wstring NormalizeLocation(const std::wstring& location);
bool InstallsPerMachine(MSIHANDLE h);
// Whether the product is registered as installed for the machine, and its InstallLocation (normalized, empty when unknown). Both come from HKLM.
bool IsInstalledForMachine(const std::wstring& productCode);
std::wstring MachineLocation(const std::wstring& productCode);
}  // namespace installdir
UINT Commit(MSIHANDLE h);

// Helpers of common.cpp that the step scheduler (steps.cpp) shares with the generic scheduler.
namespace internal {
std::wstring NewToken();
std::wstring BuildTemplate(MSIHANDLE h, const std::wstring& raw, std::set<std::wstring>& refs);
std::wstring FormatField(MSIHANDLE h, const std::wstring& text);
std::wstring FetchString(MSIHANDLE record, unsigned field);
std::wstring AuthoredDefault(MSIHANDLE database, const std::wstring& name);
void AppendCommitRecord(MSIHANDLE h, const Record& record);
// The rollback journal folder (created with its protected DACL when missing) and any other folder that only administrators and SYSTEM may use.
std::wstring JournalDirectory();
void ProtectedDirectory(const std::wstring& path);

// True when this process has an elevated token (an administrator after UAC, or SYSTEM).
bool IsProcessElevated();
// True when the folder is a real folder (no link) owned by SYSTEM, Administrators or TrustedInstaller. The owner matters because it may always
// change the permissions of what it owns. Exposed for tests.
bool IsAdminOwnedFolder(const std::wstring& path);

// A new, uniquely named folder for files that this process is about to run; deleted by the destructor.
// Elevated: %CommonProgramFiles%\Installo\<area>\<token>, which only administrators and SYSTEM can change. The user's temp folder would not
// do: the unelevated programs of the same user can write there and could swap a file between the write and the run.
// Not elevated: below the temp folder of the user; there is no privilege boundary to protect.
class RunFolder {
public:
    explicit RunFolder(const wchar_t* area);
    ~RunFolder();
    RunFolder(const RunFolder&) = delete;
    RunFolder& operator=(const RunFolder&) = delete;
    const std::wstring& Path() const { return path_; }

private:
    std::wstring path_;
    std::vector<std::wstring> parents_;
};

// Runs an exported entry point. A C++ exception must never leave it: the caller is Windows Installer, so it would crash the custom action
// server. Entry points handle Error themselves; this is the net for everything else (for example out of memory).
template <typename Call>
UINT GuardEntry(MSIHANDLE h, Call call) noexcept {
    try {
        try {
            return call(h);
        } catch (const Error& e) {
            ReportError(h, e.message);
        } catch (const std::exception& e) {
            ReportError(h, L"The custom action failed unexpectedly: " + FromUtf8(e.what()));
        }
    } catch (...) {
        // Not even the message could be written.
    }
    return ERROR_INSTALL_FAILURE;
}
// The saved values a maintenance record uses (null for an install record or when nothing was saved), and writing the "P." values of a save record.
const std::map<std::wstring, std::wstring>* LoadSaved(const Record& record, std::map<std::wstring, std::wstring>& storage, bool& loaded);
void SaveValues(const Record& record);
// steps.cpp: the system folder, and starting a command line hidden and waiting for it (as the user of the token when given). Returns the exit code.
std::wstring SystemFolder();
DWORD RunCommand(MSIHANDLE h, const std::wstring& file, const std::wstring& command, const std::wstring& directory, DWORD timeoutMs, HANDLE user);
}  // namespace internal

// A part of a formatted text: text of the package author, or the value of a property (before ExpandRecord: its marker).
struct Piece {
    bool value = false;
    std::wstring text;
};

// Property values for scripts and .NET actions that run as LocalSystem (pinned.cpp).
namespace pinned {
// True when the current thread runs as LocalSystem (false for an impersonated action and for a per-user install).
bool RunsAsSystem();
// Splits a template at its property markers. Exposed for tests, like the next four.
std::vector<Piece> SplitPieces(const std::wstring& text);
void PutPieces(Record& record, const std::wstring& prefix, const std::vector<Piece>& pieces);
std::vector<Piece> GetPieces(const Record& record, const std::wstring& prefix);
std::wstring JoinPieces(const std::vector<Piece>& pieces);
// KEY=value;KEY=value text for Session.GetData (Session.cs decodes it): '%' becomes %25, and in a property value ';' becomes %3B and '=' %3D, so a
// value cannot add or change a key.
std::wstring EncodePairs(const std::vector<Piece>& pieces);

// Builds the records of one immediate scheduler and queues what a first install must save.
class Scheduler {
public:
    Scheduler(MSIHANDLE h, MSIHANDLE database);
    // A record with the keys ValidateRecord needs. op: install or remove.
    Record NewRecord(const wchar_t* op) const;
    // Adds the pieces of an author text, and the live value and authored default of every property it refers to. A bad value stops the install or
    // repair; in a removal it becomes empty, so the product stays removable.
    void Add(Record& record, const std::wstring& prefix, const std::wstring& raw);
    bool Removing() const { return removing_; }
    bool Maintenance() const { return maintenance_; }
    // Call once, after the last Add: passes the values to save to the settings action, and the cleanup of an uninstall to the commit action.
    void Finish();

private:
    MSIHANDLE h_;
    MSIHANDLE database_;
    std::wstring productCode_;
    bool maintenance_ = false;
    bool removing_ = false;
    std::set<std::wstring> hidden_;
    std::map<std::wstring, std::wstring> save_;
};

// Properties that describe the current run (UPGRADINGPRODUCTCODE, REMOVE, REINSTALL, Installed, UILevel ...). They are never saved: the value of
// this run is used when it has the expected shape. Exposed for tests: whether the name is one, and whether the value has its shape.
bool IsRunState(const std::wstring& name);
bool IsRunStateValue(const std::wstring& name, const std::wstring& value);
// Replaces the markers of those properties, and of the ones that identify the package (ProductVersion ...), by their values of this run and removes the
// names from refs. A value without the expected shape stops the run; when lenient (a removal) it becomes empty.
void ResolveLive(MSIHANDLE h, MSIHANDLE database, std::vector<Piece>& pieces, std::set<std::wstring>& refs, bool lenient);
// The names in MsiHiddenProperties. They hold secrets: the values are used in the run they are given to and are never saved.
std::set<std::wstring> HiddenProperties(MSIHANDLE h);
// The record with its property values: the saved ones in a maintenance run as LocalSystem, else the live ones.
Record Resolve(const Record& record, bool system);
// Deferred: saves the values of a first install, and recovers a missing INSTALLDIR in maintenance. Rollback: deletes them again.
UINT Execute(MSIHANDLE h);
UINT Rollback(MSIHANDLE h);
}  // namespace pinned

// Scripts that run as LocalSystem (scripts.cpp).
namespace scripts {
// The full command line. Fails when a property value cannot be passed safely. Exposed for tests.
std::wstring CommandLine(const std::wstring& file, const std::vector<Piece>& arguments, const std::wstring& systemFolder);
UINT Schedule(MSIHANDLE h);
UINT Execute(MSIHANDLE h);
}  // namespace scripts

// Steps (steps.cpp): scheduler per stage (before the files, after the files, end), execute and rollback.
namespace steps {
UINT ScheduleBefore(MSIHANDLE h);
UINT ScheduleAfter(MSIHANDLE h);
UINT ScheduleEnd(MSIHANDLE h);
UINT Execute(MSIHANDLE h);
UINT Rollback(MSIHANDLE h);
}  // namespace steps

// Checks at install start (checks.cpp): immediate, runs the "checks" of the YAML with the shared check engine.
UINT RunChecks(MSIHANDLE h);

}  // namespace installo
