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
    std::wstring resourcePath;
    std::wstring installDir;    // directory shown on the folder page
    std::wstring logoPath;      // empty when there is no logo
    std::string licenseRtf;     // raw bytes of license.rtf, empty when there is none
    Flow flow = Flow::None;
    Action initialAction = Action::Install;
    bool rtl = false;
    bool hebrew = false;
    bool needsElevation = false;
    bool interactiveFinish = false; // keep the window open on a Finish page until the user closes it
    bool preview = false;           // developer preview (no MSI behind it)
    pages::Model pageModel;         // custom wizard pages (pages.json), empty when the package has none
};

/// What the user decided on the pre-install pages.
struct Choice
{
    Action action = Action::Install;
    std::wstring installDir;
    bool dirChanged = false;
    bool cancelled = false;
    std::vector<std::pair<std::wstring, std::wstring>> properties; // values of the custom page fields, set with MsiSetProperty
};

/// State written by the MSI message thread and read by the UI thread. Always take the lock.
struct Shared
{
    std::mutex lock;
    ProgressTracker tracker;
    std::wstring actionTitle;   // current action (ACTIONSTART)
    std::wstring actionDetail;  // current action data (ACTIONDATA)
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
    DoneInstall, DoneRepair, DoneRemove, DoneSub, DoneReboot,
    FailTitle, FailSub, FailCode, FailNoDetail,
    CancelledTitle, CancelledSub,
    CancelConfirm, CancelConfirmTitle,
    FilesInUseText, RmFilesInUseText, SetupSuffix,
    Count
};

void SetLanguage(bool hebrew);
/// Replaces built in strings with "Key=Value" lines (UTF-8) from the optional strings.txt resource.
void LoadOverrides(const std::string& utf8Text);
const wchar_t* Tr(Str id);
/// Replaces %PRODUCT%, %VERSION%, %OLD%, %DIR%, %CODE%, %MANUFACTURER% in a string.
std::wstring Expand(const wchar_t* text, const std::wstring& product, const std::wstring& version,
                    const std::wstring& old = L"", const std::wstring& dir = L"", const std::wstring& code = L"");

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
