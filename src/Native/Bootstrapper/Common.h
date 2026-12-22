// Installo bootstrapper (setup.exe): shared types and function declarations.
//
// Payload container (written by Installo.Core.Bundle.BundleBuilder), appended to this exe BEFORE Authenticode signing:
//   entry*  : u32 nameLength | name (UTF-8) | u64 size | byte[32] sha256 | byte[size] data     (little endian)
//   footer  : u64 containerOffset | u64 manifestOffset | u32 entryCount | u32 0 | "INSTALLO_BUNDLE_V1"
//   padding : zero bytes up to a multiple of 8
// The footer is found at the end of the data: the start of the PE certificate table when the exe is signed, else the file end.
#pragma once

#ifndef UNICODE
#define UNICODE
#endif
#ifndef _UNICODE
#define _UNICODE
#endif
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>

#include <atomic>
#include <cstdint>
#include <functional>
#include <initializer_list>
#include <map>
#include <memory>
#include <mutex>
#include <string>
#include <vector>

namespace bs
{

// ---------------------------------------------------------------- text helpers (Util.cpp)
std::wstring Utf8ToWide(const std::string& s);
std::string WideToUtf8(const std::wstring& s);
std::wstring Format(const wchar_t* fmt, ...);
std::wstring Lower(std::wstring s);
bool EqualsNoCase(const std::wstring& a, const std::wstring& b);
std::wstring SanitizeFileName(const std::wstring& s);
std::wstring HexOf(const unsigned char* data, size_t size);
bool HexToBytes(const std::wstring& hex, std::vector<unsigned char>& out);
std::wstring SelfPath();
std::wstring DirOf(const std::wstring& path);
std::wstring Timestamp();
bool IsElevated();
/// The elevation type of this process: full (elevated through UAC, the same user also runs unelevated programs), limited or default (no split token:
/// a standard user, SYSTEM, the built-in Administrator or UAC off). Full when it cannot be read.
TOKEN_ELEVATION_TYPE TokenElevationKind();
std::wstring FormatBytes(uint64_t bytes);
/// Deletes a folder tree (links are removed, never followed, also when `dir` itself is one).
void DeleteTree(const std::wstring& dir);

/// While it lives, this thread has the rights the user has without elevation: a copy of the process token without the administrators group and
/// privileges, at medium integrity. An elevated process uses it for files and registry keys the user controls (the profile, HKCU), so a link the
/// user planted there, even in the middle of the work, leads nowhere the user could not write anyway.
class AsPlainUser
{
public:
    /// needed = false: does nothing and Ok() is true.
    explicit AsPlainUser(bool needed);
    ~AsPlainUser();
    AsPlainUser(const AsPlainUser&) = delete;
    AsPlainUser& operator=(const AsPlainUser&) = delete;
    /// False when the rights could not be dropped: do not touch the files then.
    bool Ok() const { return ok_; }

private:
    bool active_ = false;
    bool ok_ = true;
};

// ---------------------------------------------------------------- security helpers (Security.cpp, also built into the self test)
/// The command line for the log: every PROPERTY=value argument keeps its name and its value becomes "***" (values may be passwords).
std::wstring MaskCommandLine(const std::wstring& commandLine);
/// SDDL of the work folder. Elevated: SYSTEM and Administrators only (no user ACE, protected) plus a high integrity label, so code of the
/// unelevated user (same SID, medium integrity) cannot change what the elevated process runs. Not elevated: also the current user.
std::wstring WorkDirSddl(bool elevated, const std::wstring& userSid);
/// SDDL of the folder that hands the elevated logs back to the unelevated parent: SYSTEM and Administrators full control, the interactive
/// user may read and delete (not write), no write up for lower integrity.
std::wstring LogDirSddl();
/// May this process run the cached setup.exe of an older bundle? A per machine cache is below Program Files, which only administrators can write.
/// A per user cache and the registry value that names it belong to the user, so a process elevated through UAC must not run what is there: an
/// unelevated program of the same user could have replaced it.
bool MayRunCachedSetup(bool perUser, TOKEN_ELEVATION_TYPE elevation);
/// Does an Apps & Features entry have the form setup writes: a GUID in braces as the key, a version of 1 to 4 numbers? A per user entry can be
/// changed by any program of the user, so anything else is ignored.
bool IsBundleEntry(const std::wstring& key, const std::wstring& version);
/// True for a hex string of min..max characters (the /logtoken value).
bool IsHexToken(const std::wstring& s, size_t minLength, size_t maxLength);
/// %windir%\Temp\Installo-log-<token>: where the elevated instance leaves its logs for the parent.
std::wstring ElevatedLogDir(const std::wstring& token);
/// <log without extension>-msi.log
std::wstring DerivedMsiLogPath(const std::wstring& logPath);
/// Name of the marker file that /layout writes next to the payloads.
const wchar_t* LayoutMarkerName();
/// Text of the marker: the hash of the bundle manifest and the SHA-256 of every payload file, one "name=hash" line each.
std::string BuildLayoutMarker(const std::wstring& manifestHash, const std::vector<std::pair<std::wstring, std::wstring>>& files);
/// Looks a file up in marker text. False (and `hash` untouched) when the marker is not for this bundle (manifest hash differs) or has no such file.
bool LookupLayoutMarker(const std::string& marker, const std::wstring& manifestHash, const std::wstring& fileName, std::wstring& hash);
/// Hard limit of one download (2 GB).
constexpr uint64_t kMaxDownloadBytes = 2ull * 1024 * 1024 * 1024;
/// Computes how many bytes a download may deliver: the manifest size when known, else the Content-Length when known, capped at kMaxDownloadBytes.
/// False when the announced length already exceeds the limit.
bool DownloadLimit(uint64_t manifestSize, uint64_t contentLength, uint64_t& limit);
/// True when one of the '|' separated alternatives of `expected` is contained (ignoring case) in one of the candidates. Empty `expected` never matches.
bool ProductMatches(const std::wstring& expected, const std::vector<std::wstring>& candidates);
/// Exact (case insensitive) comparison of a signer display name with the accepted names; a substring never matches.
bool SignerNameAccepted(const std::wstring& signer, const std::vector<std::wstring>& accepted);
/// WinVerifyTrust results that only say "revocation could not be checked". Acceptable only offline.
bool RevocationUnreachable(long status);
/// File identity (volume serial plus 128 bit file id) of an open handle, as text; empty on failure.
std::wstring FileIdText(HANDLE file);
/// True when `held` (an open handle of the exe the container is read from) is the file this process was started from: its identity equals that of
/// the file the loader mapped (which follows a rename). On false `error` says why. When the mapped file cannot be queried it logs and returns true.
// failClosed (used by the elevated child): when the identity of the running image cannot be determined the check fails instead of passing.
// mappedName is a test hook that replaces the name the loader reports.
bool IsRunningImage(HANDLE held, std::wstring& error, bool failClosed = false, const wchar_t* mappedName = nullptr);
/// True when both paths name the same file (same volume and file id). Opens both with read sharing only.
bool SameFile(const std::wstring& a, const std::wstring& b);

// ---------------------------------------------------------------- logging (Util.cpp)
/// Opens the log with CREATE_NEW (never follows or reuses a planted file when elevated). An empty path means no log.
void LogOpen(const std::wstring& path);
void Log(const wchar_t* fmt, ...);
/// Appends the text of another log file (the elevated instance's) to this log between two marker lines.
void LogAppendFrom(const std::wstring& path, const wchar_t* title);
const std::wstring& LogPath();

// ---------------------------------------------------------------- JSON (Json.cpp)
struct Json
{
    enum class Type { Null, Bool, Number, String, Array, Object };
    Type type = Type::Null;
    bool boolean = false;
    double number = 0;
    std::wstring text;
    std::vector<Json> items;
    std::vector<std::pair<std::wstring, Json>> members;

    const Json* Get(const wchar_t* key) const;
    std::wstring Str(const wchar_t* key, const wchar_t* def = L"") const;
    int64_t Int(const wchar_t* key, int64_t def = 0) const;
    bool Bool(const wchar_t* key, bool def = false) const;
};
bool ParseJson(const std::string& utf8, Json& out, std::wstring& error);

// ---------------------------------------------------------------- manifest
struct Rule
{
    std::wstring type, hive, view, key, value, op, data, framework, arch, packageFamily;
    std::wstring path, productCode, upgradeCode, minVersion, serviceName, state, inf; // file, msiProduct, service, driver
    int major = 0;
};

struct Prereq
{
    std::wstring id, name, url, sha256, fileName, args, payload;
    std::wstring expectedProduct;          // version resource product family of an unpinned (evergreen) download, '|' separated alternatives
    std::wstring kind = L"exe";            // exe, msi, msu or driver
    std::vector<std::wstring> files;       // driver: every embedded entry of the driver folder (payload is the .inf)
    bool verifyAfterReboot = false;        // detection failing after a restart-required result: warn and force a restart prompt
    bool optional = false, requiresAdmin = false;
    uint64_t size = 0;
    std::vector<std::wstring> signers;
    std::vector<uint32_t> success, reboot;
    bool matchAny = false;
    std::vector<Rule> rules;
    // chain packages only (bundle.chain): kind is msi, msp, exe or product (the main MSI)
    std::wstring uninstallArgs, repairArgs;            // exe
    std::wstring productCode, patchCode;               // msi and product; msp
    std::vector<std::wstring> targets;                 // msp: target ProductCodes
    std::vector<std::pair<std::wstring, std::wstring>> properties; // msi and msp
    bool vital = true, visible = false;
    std::vector<std::wstring> whenArch;                // empty: any
    uint32_t whenMinBuild = 0;
    std::wstring whenProperty;                         // NAME or NAME=value from the command line
    // run time state
    bool installed = false;
    bool selected = true;
};

struct Manifest
{
    std::wstring productName, productVersion, manufacturer, platform, scope, accent;
    int language = 1033;
    std::wstring msiPayload, msiFileName, msiSha256;
    uint64_t msiSize = 0;
    std::vector<Prereq> prereqs;
    bool hebrew = false, rtl = false;
    // chained bundle (format 2): the packages after the prerequisites, the main MSI included, and the Apps & Features entry
    std::vector<Prereq> chain;
    std::wstring bundleId, bundleUpgradeCode, bundleVersion, displayName, publisher;
    bool perUser = false;
};

bool LoadManifest(const Json& root, Manifest& m, std::wstring& error);

// ---------------------------------------------------------------- chain helpers (Chain.cpp, also built into the self test)
enum class ChainAction { Install, Uninstall, Repair };
/// -1, 0 or 1: dotted versions compared numerically.
int CompareVersions(const std::wstring& a, const std::wstring& b);
/// True when the package's `when` holds on a machine with this architecture (x86, x64, arm64), Windows build and command line properties.
bool WhenHolds(const Prereq& p, const std::wstring& arch, uint32_t build, const std::vector<std::pair<std::wstring, std::wstring>>& properties);
/// The msiexec arguments (after the program name) for an msi, msp or product package. `path` is the extracted file, `target` the
/// ProductCode an msp is removed from, `log` the verbose log file (empty: none). Empty for an action the package kind does not support.
std::wstring MsiexecArgs(const Prereq& p, ChainAction action, const std::wstring& path, const std::wstring& target, const std::wstring& log);
/// The exe arguments of an exe package for the action (empty: the package does not support it).
std::wstring ExeArgs(const Prereq& p, ChainAction action);
/// True when `id` is in the list (ignoring case).
bool IdListed(const std::vector<std::wstring>& ids, const std::wstring& id);
/// " NAME=\"value\"" with quotes doubled, for msiexec.
std::wstring MsiProperty(const std::wstring& name, const std::wstring& value);

// ---------------------------------------------------------------- container (Container.cpp)
struct Entry
{
    std::wstring name;
    uint64_t dataOffset = 0, size = 0;
    unsigned char sha256[32] = {};
};

class Container
{
public:
    ~Container();
    /// Opens the exe itself (kept open without write or delete sharing for the whole run), checks that it is the running image
    /// and reads the entry table. False when there is no bundle or the file is not the image this process runs.
    bool Open(const std::wstring& exePath, std::wstring& error);
    const Entry* Find(const std::wstring& name) const;
    /// Reads a whole entry to memory (manifest). Verifies the stored hash.
    bool ReadAll(const Entry& e, std::string& data, std::wstring& error);
    /// Copies an entry to a file and verifies the stored hash. On failure the file is deleted.
    bool ExtractTo(const Entry& e, const std::wstring& path, std::wstring& error, const std::atomic<bool>* cancel);
private:
    HANDLE file_ = INVALID_HANDLE_VALUE;
    std::vector<Entry> entries_;
    uint64_t manifestOffset_ = 0;
    size_t manifestEntryIndex_ = static_cast<size_t>(-1);
public:
    uint64_t ManifestOffset() const { return manifestOffset_; }
    const Entry* ManifestEntry() const;
};

// ---------------------------------------------------------------- crypto (Crypto.cpp)
bool Sha256File(const std::wstring& path, std::vector<unsigned char>& hash, const std::atomic<bool>* cancel = nullptr);
/// SHA-256 of an open file (from its start), read through the handle so a path swap cannot change what is hashed.
bool Sha256Handle(HANDLE file, std::vector<unsigned char>& hash, const std::atomic<bool>* cancel = nullptr);
/// What VerifySigner demands besides a valid signature by an accepted signer name.
struct SignerPolicy
{
    bool strict = false;               // no pinned hash: the chain must end at a Microsoft root and the product must match
    std::wstring expectedProduct;      // strict: '|' separated alternatives matched against the version resource (see ProductMatches)
    bool offline = false;              // the file did not come from the network now: revocation that cannot be reached is tolerated
};
/// Authenticode check (WinVerifyTrust with whole chain revocation checking, on the open handle) and exact signer name check.
/// With policy.strict also a Microsoft root and the product family from the version resource.
bool VerifySigner(const std::wstring& path, HANDLE file, const std::vector<std::wstring>& signers, const SignerPolicy& policy, std::wstring& error);
/// Random hex text; EMPTY when the system random number generator fails (callers must treat that as an error).
std::wstring RandomHex(size_t bytes);

// ---------------------------------------------------------------- detection (Detect.cpp rules, Probe.cpp machine queries)
/// What the detection rules need from the machine. The C# twin is Installo.Core.Bundle.IDetectionProbe; the self test
/// (SelfTest.cpp) feeds fake probes to EvaluateRule and IsInstalled. SystemProbe() answers with Win32 calls.
struct IProbe
{
    virtual ~IProbe() = default;
    /// True when the registry key exists.
    virtual bool RegistryKeyExists(const std::wstring& hive, const std::wstring& view, const std::wstring& key) const = 0;
    /// False when the value does not exist. A DWORD comes back as decimal text, a string as is, any other type as empty text.
    virtual bool RegistryValue(const std::wstring& hive, const std::wstring& view, const std::wstring& key, const std::wstring& value, std::wstring& text) const = 0;
    /// False when the file is missing; `version` is dotted, or empty when the file has no version resource.
    virtual bool FileVersion(const std::wstring& path, std::wstring& version) const = 0;
    /// Versions of the installed MSI products that match the product code, or else the upgrade code.
    virtual std::vector<std::wstring> MsiProductVersions(const std::wstring& productCode, const std::wstring& upgradeCode) const = 0;
    /// False when the service does not exist; `state` is "running" or "stopped" (any other state).
    virtual bool ServiceState(const std::wstring& name, std::wstring& state) const = 0;
    /// DriverVer versions of the Driver Store packages whose original .inf name is `inf`.
    virtual std::vector<std::wstring> DriverVersions(const std::wstring& inf) const = 0;
    virtual bool DotnetShared(const std::wstring& framework, int major, const std::wstring& arch) const = 0;
    virtual bool AppxInstalled(const std::wstring& packageFamily) const = 0;
};

/// The real machine (Probe.cpp).
const IProbe& SystemProbe();
/// Compares dotted versions numerically (missing parts are 0).
bool VersionAtLeast(const std::wstring& actual, const std::wstring& wanted);
/// Evaluates one rule.
bool EvaluateRule(const Rule& r, const IProbe& probe);
/// Evaluates the detection rules (no rules means "not installed"). When `failed` is given it receives a description of the rules that did not pass.
bool IsInstalled(const Prereq& p, std::wstring* failed = nullptr, const IProbe& probe = SystemProbe());

// ---------------------------------------------------------------- download (Net.cpp)
struct DownloadProgress
{
    std::atomic<uint64_t> done{0}, total{0};
    std::atomic<uint64_t> bytesPerSecond{0};
};
/// `expectedSize` is the size known from the manifest (0 when unknown); see DownloadLimit.
bool Download(const std::wstring& url, const std::wstring& path, DownloadProgress& progress, const std::atomic<bool>& cancel, std::wstring& error,
              uint64_t expectedSize = 0);

// ---------------------------------------------------------------- command line (Main.cpp)
struct Options
{
    bool quiet = false, passive = false, norestart = false, elevated = false, autostart = false, help = false;
    bool uninstall = false, repair = false;               // chained bundle maintenance (Apps & Features)
    std::vector<std::wstring> keep;                       // internal (/keep=): chain ids a newer bundle still owns, not removed by /uninstall
    std::wstring logFile, layoutDir;
    std::wstring logToken;                                // internal: random hex naming the folder where the elevated instance leaves its logs
    std::vector<std::wstring> skip;                       // prerequisite ids the user unticked (elevated child)
    std::vector<std::pair<std::wstring, std::wstring>> properties; // PROPERTY=value for msiexec
    std::wstring error;                                   // non empty: invalid command line (English, for the log)
    std::wstring errorArg;                                // the offending argument
    bool errorIncomplete = false;                         // an option that needs a value, or an unknown option
    bool preview = false;                                 // developer preview build only (see Preview.cpp)
    std::vector<std::pair<std::wstring, std::wstring>> previewArgs; // key=value pairs after /preview
};
Options ParseCommandLine();

// ---------------------------------------------------------------- engine (Engine.cpp)
enum class Phase { Idle, Preparing, Downloading, Installing, RunningMsi, Done };

struct Progress
{
    std::mutex lock;
    Phase phase = Phase::Idle;
    int step = 0, steps = 0;
    std::wstring title, detail;
    DownloadProgress download;
    std::atomic<bool> cancel{false};
    std::atomic<bool> hideUi{false}; // the MSI shows its own window
    std::atomic<bool> noCancel{false};
    bool finished = false;
    uint32_t exitCode = 0;
    bool failed = false, cancelled = false, rebootPending = false;
    std::wstring failText;
};

struct Engine
{
    Manifest manifest;
    Options options;
    Progress progress;
    std::unique_ptr<Container> container;
    std::wstring workDir;
    std::wstring msiLogPath;        // elevated instance: the msiexec log inside the log hand-back folder (empty: derive from the log)
    std::function<void()> notify;   // wakes the UI (may be empty)
    std::function<void(bool)> showUi; // show or hide the window
    /// Runs the whole sequence (prerequisites, then the MSI). Fills progress and returns the exit code.
    uint32_t Run();
    /// /layout: writes every payload and a copy of setup.exe into options.layoutDir.
    uint32_t Layout();
    void DetectAll();
    /// True when a selected, missing prerequisite needs an elevated process and this process is not elevated.
    bool NeedsElevation() const;
    /// The unelevated parent calls this with the exit code of the elevated instance it started: a per user bundle removes the older versions
    /// here, as the user, because the elevated instance does not run their setup.exe (see MayRunCachedSetup). Returns the exit code to report.
    uint32_t FinishElevatedRun(uint32_t code);
private:
    /// A payload file held open (read sharing only: nobody can write, replace or delete it) from verification until the process that uses it ended.
    struct Lock
    {
        std::wstring group, path;
        HANDLE handle = INVALID_HANDLE_VALUE;
        std::vector<unsigned char> hash;
    };
    bool PrepareWorkDir();
    void Cleanup();
    bool LockFile(const std::wstring& group, const std::wstring& path, std::wstring& error, std::vector<unsigned char>* hashOut = nullptr);
    /// Hashes every file locked in the group again through its open handle and compares with the hash taken when it was locked.
    bool RecheckGroup(const std::wstring& group, std::wstring& error);
    void ReleaseGroup(const std::wstring& group);
    bool ObtainPayload(const Prereq& p, const std::wstring& dir, std::wstring& path, std::wstring& error);
    uint32_t RunProcess(const std::wstring& exe, const std::wstring& commandLine, const std::wstring& cwd, bool allowCancel, const std::wstring& lockGroup = L"");
    uint32_t RunMsi(const std::wstring& msiPath, const std::wstring& extra = L"");
    /// Installs the missing, selected prerequisites. 0 or the exit code after Fail and Cleanup.
    uint32_t InstallPrereqs(int& step);
    /// The chained bundle: install, repair (/repair) or uninstall (/uninstall), with rollback, registration and upgrade of older versions.
    uint32_t RunChain();
    bool Detected(const Prereq& p) const;
    uint32_t RunPackage(const Prereq& p, ChainAction action, const std::wstring& path);
    std::wstring ChainLog(const std::wstring& id) const;
    struct Related { std::wstring key, version, cache; std::vector<std::wstring> owns; };  // owns: chain ids that bundle installed
    std::vector<Related> FindRelatedBundles() const;
    void RemoveOlderBundles(const std::vector<Related>& related);
    std::wstring CacheDir() const;
    /// A per user bundle keeps its cache and its registry entry where the user can write: an elevated process does not use its rights there.
    bool WritesToUserProfile() const { return manifest.perUser && IsElevated(); }
    bool Register(const std::vector<std::wstring>& owns, std::wstring& error);
    void Unregister();
    uint32_t InstallPrereq(const Prereq& p, const std::wstring& payloadPath);
    void Step(int n, const std::wstring& title);
    void Fail(uint32_t code, const std::wstring& text);
    bool pendingReboot_ = false;
    std::vector<Lock> locks_;
    HANDLE workDirHandle_ = INVALID_HANDLE_VALUE;      // the work folder itself, so it cannot be renamed or replaced
    std::vector<std::pair<std::wstring, std::wstring>> layoutHashes_; // /layout: file name and SHA-256 of what was written
};

// ---------------------------------------------------------------- strings (Strings.cpp)
enum class Str
{
    Back, Next, Install, Cancel, Close, Restart, Retry,
    WelcomeTitle, WelcomeText, WelcomeHint,
    PrereqTitle, PrereqSub, PrereqInstalled, PrereqWillInstall, PrereqOptional, PrereqSkipped, PrereqAdmin, PrereqNone, ElevationDenied,
    ProgressTitle, ProgressSub, StepPrepare, StepDownload, StepInstall, StepMsi, StepVerify, StepOf, MsiRunning,
    DoneTitle, DoneSub, DoneReboot, FailTitle, FailSub, FailCode, CancelledTitle, CancelledSub,
    CancelConfirm, CancelConfirmTitle, SetupSuffix, SpeedPerSecond, NotBundle,
    WaitingElevation, LogFileLabel, Usage, UnknownArgument, UnknownOption,
    StepRemove, StepRepair, StepRollback, StepRegister, UninstallTitle, UninstallDone, RepairTitle,
    // failure texts (with %1, %2, %3 placeholders), see Err
    WorkDirFailed, MsiMissing, CancelledText, PayloadMissing, DriverPayloadInvalid, DriverInfInvalid, HashMismatch, NamedError,
    SignatureInvalid, SignerNotAccepted, PrereqFailed, VerifyFailed, MsiFailed,
    HttpsOnly, WinHttpUnavailable, CannotConnect, RequestCreateFailed, RequestFailed, HttpStatus, CannotCreateFile, DownloadInterrupted,
    CannotWriteDownload, PayloadHashMismatch, CannotExtract,
    ProductNotAccepted, NotMicrosoftRoot, DownloadTooLarge, PayloadChanged,
    NewerInstalled, PackageRolledBack, RegisterFailed,
    Count
};
void SetLanguage(bool hebrew);
bool IsHebrew();
const wchar_t* Tr(Str id);
/// Wraps text that may run against the reading direction (product and prerequisite names, paths, codes) in a Unicode directional embedding
/// (LRE or RLE ... PDF, by its first strong character), so Latin names keep their punctuation in Hebrew text. English text is returned unchanged.
std::wstring Isolate(const std::wstring& s);
std::wstring Expand(const wchar_t* text, const std::wstring& product, const std::wstring& version);
/// The string with %1 .. %9 replaced by the (isolated) arguments, in the current language.
std::wstring Trf(Str id, std::initializer_list<std::wstring> args = {});
/// Like Trf for a failure text: the English text is written to the log, the localized text is returned for the user.
std::wstring Err(Str id, std::initializer_list<std::wstring> args = {});
/// MB_RTLREADING | MB_RIGHT for Hebrew message boxes, else 0.
UINT MessageBoxDirection();

// ---------------------------------------------------------------- UI (Ui.cpp)
/// Shows the wizard. Returns the process exit code. `engine` is run on a worker thread when the user starts the install.
int RunUi(Engine& engine, bool startAtProgress);

#ifdef INSTALLO_BS_PREVIEW
/// Developer preview (build-native.ps1 -Preview only): what to show, rendered from a fake manifest without touching the system.
struct PreviewSpec
{
    std::wstring page = L"welcome";  // welcome, prereqs, progress, finish, error, denied
    std::wstring kind;               // error page: verify (default), download, hash, signer, install, msi, cancelled
    std::wstring shot;               // PNG path; empty keeps the window open
    int dark = -1;                   // -1 system, 0 light, 1 dark
    int pct = 42;                    // download percent on the progress page
    int dpi = 0;                     // 0 = the monitor DPI
    int scroll = 0;                  // prerequisite list scroll offset in DIPs, -1 = the end
    int focus = -1;                  // focused list row, -1 none
    bool reboot = false;             // finish page: restart pending
};
int RunUiPreview(Engine& engine, const PreviewSpec& spec);
/// Parses the /preview arguments, builds the fake manifest and shows the page.
int RunPreview(const Options& options);
#endif

// ---------------------------------------------------------------- elevation and restart (Main.cpp)
/// Starts a second, elevated instance of this exe that skips the pages and runs the install, and waits for it.
/// Returns its exit code; `denied` is true when the user declined the UAC prompt. `started` runs once the elevated process exists.
uint32_t RelaunchElevated(Engine& engine, bool& denied, const std::function<void()>& started = {});
/// Restarts Windows (planned, application installation).
bool RestartComputer();

// ---------------------------------------------------------------- exit codes
constexpr uint32_t kExitUserCancel = 1602;      // ERROR_INSTALL_USEREXIT
constexpr uint32_t kExitBadCommandLine = 1639;  // ERROR_INVALID_COMMAND_LINE
constexpr uint32_t kExitFailure = 1603;         // ERROR_INSTALL_FAILURE
constexpr uint32_t kExitRebootRequired = 3010;  // ERROR_SUCCESS_REBOOT_REQUIRED
constexpr uint32_t kExitNewerInstalled = 1638;  // ERROR_PRODUCT_VERSION: a newer version of the bundle is installed
/// A prerequisite installer reported success, but its detection rule still fails afterwards (Installo specific).
constexpr uint32_t kExitVerifyFailed = 20701;

} // namespace bs
