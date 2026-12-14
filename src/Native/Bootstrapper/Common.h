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
std::wstring FormatBytes(uint64_t bytes);

// ---------------------------------------------------------------- logging (Util.cpp)
void LogOpen(const std::wstring& path);
void Log(const wchar_t* fmt, ...);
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
    std::wstring kind = L"exe";            // exe, msi, msu or driver
    std::vector<std::wstring> files;       // driver: every embedded entry of the driver folder (payload is the .inf)
    bool verifyAfterReboot = false;        // detection failing after a restart-required result: warn and force a restart prompt
    bool optional = false, requiresAdmin = false;
    uint64_t size = 0;
    std::vector<std::wstring> signers;
    std::vector<uint32_t> success, reboot;
    bool matchAny = false;
    std::vector<Rule> rules;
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
};

bool LoadManifest(const Json& root, Manifest& m, std::wstring& error);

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
    /// Opens the exe itself and reads the entry table. False when there is no bundle.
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
/// Authenticode check (WinVerifyTrust, no revocation) and signer name check against the accepted list.
bool VerifySigner(const std::wstring& path, const std::vector<std::wstring>& signers, std::wstring& error);
std::wstring RandomHex(size_t bytes);

// ---------------------------------------------------------------- detection (Detect.cpp)
/// Evaluates the detection rules. When `failed` is given it receives a description of the rules that did not pass.
bool IsInstalled(const Prereq& p, std::wstring* failed = nullptr);

// ---------------------------------------------------------------- download (Net.cpp)
struct DownloadProgress
{
    std::atomic<uint64_t> done{0}, total{0};
    std::atomic<uint64_t> bytesPerSecond{0};
};
bool Download(const std::wstring& url, const std::wstring& path, DownloadProgress& progress, const std::atomic<bool>& cancel, std::wstring& error);

// ---------------------------------------------------------------- command line (Main.cpp)
struct Options
{
    bool quiet = false, passive = false, norestart = false, elevated = false, autostart = false, help = false;
    std::wstring logFile, layoutDir;
    std::vector<std::wstring> skip;                       // prerequisite ids the user unticked (elevated child)
    std::vector<std::pair<std::wstring, std::wstring>> properties; // PROPERTY=value for msiexec
    std::wstring error;                                   // non empty: invalid command line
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
    std::function<void()> notify;   // wakes the UI (may be empty)
    std::function<void(bool)> showUi; // show or hide the window
    /// Runs the whole sequence (prerequisites, then the MSI). Fills progress and returns the exit code.
    uint32_t Run();
    /// /layout: writes every payload and a copy of setup.exe into options.layoutDir.
    uint32_t Layout();
    void DetectAll();
    /// True when a selected, missing prerequisite needs an elevated process and this process is not elevated.
    bool NeedsElevation() const;
private:
    bool PrepareWorkDir();
    void Cleanup();
    bool ObtainPayload(const Prereq& p, const std::wstring& dir, std::wstring& path, std::wstring& error);
    uint32_t RunProcess(const std::wstring& exe, const std::wstring& commandLine, const std::wstring& cwd, bool allowCancel);
    uint32_t RunMsi(const std::wstring& msiPath);
    uint32_t InstallPrereq(const Prereq& p, const std::wstring& payloadPath);
    void Step(int n, const std::wstring& title);
    void Fail(uint32_t code, const std::wstring& text);
    bool pendingReboot_ = false;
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
    Count
};
void SetLanguage(bool hebrew);
const wchar_t* Tr(Str id);
std::wstring Expand(const wchar_t* text, const std::wstring& product, const std::wstring& version);

// ---------------------------------------------------------------- UI (Ui.cpp)
/// Shows the wizard. Returns the process exit code. `engine` is run on a worker thread when the user starts the install.
int RunUi(Engine& engine, bool startAtProgress);

// ---------------------------------------------------------------- elevation and restart (Main.cpp)
/// Starts a second, elevated instance of this exe that skips the pages and runs the install, and waits for it.
/// Returns its exit code; `denied` is true when the user declined the UAC prompt.
uint32_t RelaunchElevated(const Engine& engine, bool& denied);
/// Restarts Windows (planned, application installation).
bool RestartComputer();

// ---------------------------------------------------------------- exit codes
constexpr uint32_t kExitUserCancel = 1602;      // ERROR_INSTALL_USEREXIT
constexpr uint32_t kExitBadCommandLine = 1639;  // ERROR_INVALID_COMMAND_LINE
constexpr uint32_t kExitFailure = 1603;         // ERROR_INSTALL_FAILURE
constexpr uint32_t kExitRebootRequired = 3010;  // ERROR_SUCCESS_REBOOT_REQUIRED
/// A prerequisite installer reported success, but its detection rule still fails afterwards (Installo specific).
constexpr uint32_t kExitVerifyFailed = 20701;

} // namespace bs
