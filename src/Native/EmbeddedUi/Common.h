// Installo Embedded UI: shared types between the MSI facing code (Exports.cpp) and the window code (Ui.cpp).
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
#include <msi.h>
#include <msiquery.h>

#include <atomic>
#include <map>
#include <mutex>
#include <string>
#include <utility>
#include <vector>

#include "PagesModel.h"
#include "ProgressTracker.h"

namespace eui
{

constexpr DWORD kUiLevelMask = 0x0F; // INSTALLUILEVEL_MASK (not declared in msi.h)

/// Which pre-install pages run inside InitializeEmbeddedUI.
enum class Flow
{
    None,        // progress only (Basic/Reduced UI level, patches, admin installs)
    Install,     // Welcome, License (optional), Folder, custom pages (optional), Ready
    Maintenance, // Repair or Remove choice, then Ready
    RepairReady, // REINSTALL already set (repair from Programs and Features): Ready only
    RemoveReady, // REMOVE=ALL already set (uninstall from Programs and Features): Ready only
};

enum class Action { Install, Repair, Remove };
enum class Result { Pending, Success, Failed, Cancelled };

/// Immutable description of the session, filled in InitializeEmbeddedUI before the window exists.
struct Config
{
    std::wstring productName;
    std::wstring productVersion;
    std::wstring manufacturer;
    std::wstring oldVersion;    // non empty when an older version is installed (upgrade)
    bool oldVersionKnown = false;
    std::wstring olderFound;    // the value INSTALLO_OLDER_FOUND has for the conditions of the pages in an upgrade (product code, else the old version); empty in a new install
    std::wstring resourcePath;
    std::wstring installDir;    // directory shown on the folder page
    std::wstring logoPath;      // empty when there is no logo
    std::wstring iconPath;      // the product icon (.ico) for the window and the taskbar; empty for the built-in one
    std::map<std::wstring, std::wstring> imageFiles; // preview only: resource name (img0, ...) -> full path of the PNG; a real install reads resourcePath + name
    std::string licenseRtf;     // raw bytes of license.rtf, empty when there is none
    Flow flow = Flow::None;
    Action initialAction = Action::Install;
    bool rtl = false;
    bool hebrew = false;
    bool needsElevation = false;
    std::wstring launchPath;        // ui.launchAfterInstall: path of the program below the install folder, empty when there is none
    bool interactiveFinish = false; // keep the window open on a Finish page until the user closes it
    bool preview = false;           // developer preview (no MSI behind it)
    bool trial = false;             // interactive trial (installo try): the real window and pages, a simulated install, nothing on the machine changes
    std::wstring trialSuffix;       // trial: translated "trial", shown after the title
    std::wstring trialRunNotice;    // trial: translated "Trial: would start {0}" shown instead of starting a program
    std::map<std::wstring, std::wstring> trialFiles; // trial: installed file (lower case, backslashes) -> the source file on the build machine
    std::vector<std::wstring> trialSteps; // trial: the progress text of each step of this kind of setup, in order (steps of the YAML); the simulated progress shows them one by one
    int accent = -1;                // ui.accent as 0xRRGGBB, -1 follows the Windows accent color (ignored in high contrast)
    pages::Model pageModel;         // custom wizard pages (pages.json), empty when the package has none
};

/// Parses "#RRGGBB" (the build writes it in this form) into 0xRRGGBB; -1 when the text is not a color.
inline int ParseAccent(const std::wstring& text)
{
    if (text.size() != 7 || text[0] != L'#')
    {
        return -1;
    }

    int value = 0;
    for (size_t i = 1; i < 7; i++)
    {
        const wchar_t c = text[i];
        const int digit = c >= L'0' && c <= L'9' ? c - L'0' : c >= L'a' && c <= L'f' ? c - L'a' + 10 : c >= L'A' && c <= L'F' ? c - L'A' + 10 : -1;
        if (digit < 0)
        {
            return -1;
        }

        value = value * 16 + digit;
    }

    return value;
}

/// What the user decided on the pre-install pages.
struct Choice
{
    Action action = Action::Install;
    std::wstring installDir;
    bool dirChanged = false;
    bool cancelled = false;
    std::vector<std::pair<std::wstring, std::wstring>> properties; // values of the custom page fields, set with MsiSetProperty
    bool featuresChosen = false;    // the user went through the features screen
    std::wstring addLocal;          // checked features, comma separated (ADDLOCAL)
    std::wstring removeFeatures;    // unchecked features, comma separated (REMOVE)
};

/// State written by the MSI message thread and read by the UI thread. Always take the lock.
struct Shared
{
    std::mutex lock;
    ProgressTracker tracker;
    std::wstring actionTitle;   // current action (ACTIONSTART)
    std::wstring actionDetail;  // current action data (ACTIONDATA)
    double stepPercent = -1.0;  // 0..100 while an Installo step reports "index of total"; below zero otherwise
    bool installing = false;    // INSTALLSTART seen
    bool cancelVisible = true;  // COMMONDATA CancelShow
    bool rollingBack = false;   // backward progress
    bool fatalSeen = false;
    Result result = Result::Pending;
    int resultCode = 0;
    bool rebootNeeded = false;
    std::wstring failText;
    std::vector<std::wstring> messages; // error and warning texts for "copy details"
    std::atomic<bool> cancelRequested{false};
    std::atomic<bool> updatePending{false};
};

Shared& State();

// ---- Strings (Strings.cpp) ----
enum class Str
{
    Back, Next, Install, Repair, Remove, Cancel, Finish, Browse, CopyDetails, Copied,
    WelcomeTitle, WelcomeText, UpgradeText, WelcomeHint,
    LicenseTitle, LicenseSub, LicenseAccept, LicenseMissing,
    FolderTitle, FolderSub, FolderLabel, FolderEmpty, FolderRelative, FolderInvalid, FolderLong, BrowseTitle,
    ReadyTitle, ReadySub, ReadyFolder, ReadyProduct, ReadyAdmin, ReadyRepairTitle, ReadyRepairSub, ReadyRemoveTitle, ReadyRemoveSub,
    MaintTitle, MaintSub, MaintRepair, MaintRepairDesc, MaintRemove, MaintRemoveDesc,
    ProgressInstall, ProgressRepair, ProgressRemove, ProgressPrepare, ProgressCancelling, ProgressSub,
    DoneInstall, DoneRepair, DoneRemove, DoneSub, DoneReboot, Launch,
    FailTitle, FailSub, FailCode, FailNoDetail,
    CancelledTitle, CancelledSub,
    CancelConfirm, CancelConfirmTitle,
    FilesInUseText, RmFilesInUseText, SetupSuffix,
    Count
};

void SetLanguage(bool hebrew);
/// Replaces built in strings with "Key=Value" lines (UTF-8) from the optional strings.txt resource.
void LoadOverrides(const std::string& utf8Text);
/// Language data of the loaded strings resource (the _Rtl and _Base lines).
struct LanguageMeta
{
    bool hasRtl = false;
    bool rtl = false;
    bool hasBase = false;
    bool baseHebrew = false; // the built-in table to start from is Hebrew; otherwise English (every key not in the resource falls back to it)
};
const LanguageMeta& OverrideMeta();
/// Override of a field page validation message (index = enum PageStr in Ui.cpp), or null to use the built-in text.
const wchar_t* PageTextOverride(int id);
/// Project text of a ${text:key} reference (a Text.<key> line of the strings resource); false when the key is unknown.
bool ProjectText(const std::wstring& key, std::wstring& value);
/// Picks the culture of languages.txt (one per line, default first) for INSTALLO_LANG, else the Windows display languages, else the first.
std::wstring ChooseCulture(const std::string& languagesUtf8, const std::wstring& requested);
const wchar_t* Tr(Str id);
/// Replaces %PRODUCT%, %VERSION%, %OLD%, %DIR%, %CODE%, %MANUFACTURER% in a string.
std::wstring Expand(const wchar_t* text, const std::wstring& product, const std::wstring& version,
                    const std::wstring& old = L"", const std::wstring& dir = L"", const std::wstring& code = L"");

// ---- Folders (FolderProperties.cpp) ----
/// Value of a standard folder property (ProgramFilesFolder, ProgramFiles64Folder, CommonFiles64Folder, LocalAppDataFolder, AppDataFolder,
/// CommonAppDataFolder, PersonalFolder, DesktopFolder, WindowsVolume ...) from the known folder APIs, without a trailing backslash.
bool FolderPropertyValue(const std::wstring& name, std::wstring& value);
/// Replaces every [Folder] reference of a path template with its full path. With a session handle the value Windows Installer resolved wins and the known
/// folder is the fallback; with 0 (the preview) only the known folders are used. The result is what every place that shows a path must show.
std::wstring ResolveFolderTemplate(const std::wstring& text, MSIHANDLE session);

// ---- UI (Ui.cpp) ----
enum class ModalKind { MessageBox, FilesInUse, RmFilesInUse };

/// Starts the UI thread and waits until the window exists. False means the caller should fall back to the native UI.
bool UiStart(const Config& config);
/// Blocks the calling (MSI) thread until the user finished the pre-install pages. False when the UI died.
bool UiPreflow(Choice& choice);
/// Wakes the UI thread so it repaints from State() (coalesced, cheap).
void UiPostUpdate();
/// Switches the window to the Finish page (result taken from State()).
void UiPostFinish();
/// Asks the UI thread to close its window and exit.
void UiPostClose();
/// Waits for the UI thread to end. Returns false on timeout. Pass INFINITE to wait for the user to close the Finish page.
bool UiJoin(DWORD timeoutMs);
bool UiFinishShown();
bool UiAlive();
/// Synchronous question to the user on the UI thread (called from the MSI message thread). Returns an ID* value or 0.
int UiModal(ModalKind kind, UINT mbFlags, const std::wstring& text);
/// Developer preview entry (only compiled with INSTALLO_EUI_PREVIEW).
void UiPreviewRun(const wchar_t* commandLine);

} // namespace eui
