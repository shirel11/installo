// Property values for code that runs as LocalSystem on behalf of a package: scripts (scripts.cpp) and .NET custom actions (managed.cpp).
//
// A standard user can start a repair of a per-machine product and pass public properties, so a value of the current command line must not reach
// that code. The immediate scheduler (which runs as the user and cannot read the protected store) hands over a template with property markers plus
// the live values ("P." keys) and the authored defaults ("D." keys). The deferred action decides with its own token: as LocalSystem it uses the
// values saved at first install in every maintenance run; when it runs as the installing user there is no privilege to protect (and no access to
// the store), so it uses the live values.
//
// The text is handed over in pieces, author text and property values apart, so the consumer can quote or encode a value for its own format.
#include "common.h"

#include <set>

namespace installo {
namespace pinned {
namespace {

constexpr const wchar_t* kSaveProperty = L"InstalloSettingsExec";
constexpr const wchar_t* kRollbackProperty = L"InstalloSettingsRollback";

// Identity of the package itself. Private properties, so nobody can pass them, and a minor upgrade changes them: always read from the package.
bool IsPackageIdentity(const std::wstring& name) {
    for (const wchar_t* fixed : {L"ProductName", L"ProductVersion", L"ProductCode", L"ProductLanguage", L"Manufacturer", L"UpgradeCode"}) {
        if (name == fixed) {
            return true;
        }
    }

    return false;
}

// Properties of the current run. The first install's value would be wrong in a repair or removal (an upgrade would look like an uninstall), so they
// are taken live. A user can set the upper case ones, so each has a shape that holds no text of the user's choice.
struct RunState {
    const wchar_t* name;
    const wchar_t* characters;  // besides letters and digits
};

constexpr RunState kRunStates[] = {
    {L"UPGRADINGPRODUCTCODE", nullptr}, {L"INSTALLO_OLDER_FOUND", nullptr},  // product codes
    {L"REMOVE", L"_.,"}, {L"REINSTALL", L"_.,"}, {L"ADDLOCAL", L"_.,"}, {L"ADDSOURCE", L"_.,"}, {L"ADDDEFAULT", L"_.,"}, {L"ADVERTISE", L"_.,"},
    {L"REINSTALLMODE", L""}, {L"Installed", L":/-. "}, {L"UILevel", L""}, {L"ProductState", L"-"}, {L"Preselected", L""}, {L"Privileged", L""},
    {L"VersionNT", L""}, {L"VersionNT64", L""}, {L"WindowsBuild", L""}, {L"ServicePackLevel", L""}, {L"MsiNTProductType", L""},
};

const RunState* FindRunState(const std::wstring& name) {
    for (const RunState& state : kRunStates) {
        if (name == state.name) {
            return &state;
        }
    }

    return nullptr;
}

// A [#File], [!File] or [$Component] reference is saved like a property, under a name no property can have on a command line (lower case letters).
constexpr const wchar_t* kReferencePrefix = L"InstalloRef.";

// Replaces those references by markers and collects what Windows Installer makes of them. Everything else stays for BuildTemplate.
std::wstring MarkReferences(MSIHANDLE h, const std::wstring& raw, std::map<std::wstring, std::wstring>& values) {
    std::wstring result;
    size_t i = 0;
    while (i < raw.size()) {
        const size_t close = raw[i] == L'[' ? raw.find(L']', i + 1) : std::wstring::npos;
        if (close == std::wstring::npos) {
            result += raw[i++];
            continue;
        }

        const std::wstring inner = raw.substr(i + 1, close - i - 1);
        const bool escape = inner.size() == 2 && inner[0] == L'\\';
        if (inner.size() > 1 && (inner[0] == L'#' || inner[0] == L'!' || inner[0] == L'$') && IsPropertyName(inner.substr(1))) {
            const std::wstring name = kReferencePrefix + std::wstring(inner[0] == L'#' ? L"File." : inner[0] == L'!' ? L"Short." : L"Folder.") + inner.substr(1);
            values[name] = internal::FormatField(h, L"[" + inner + L"]");
            result += kRefOpen + name + kRefClose;
            i = close + 1;
        } else if (escape || IsPropertyName(inner)) {
            result += raw.substr(i, close - i + 1);
            i = close + 1;
        } else {
            result += raw[i++];
        }
    }

    return result;
}

bool IsDirectory(MSIHANDLE database, const std::wstring& name) {
    PMSIHANDLE view;
    PMSIHANDLE row;
    return MsiDatabaseOpenViewW(database, (L"SELECT `Directory` FROM `Directory` WHERE `Directory`='" + name + L"'").c_str(), &view) == ERROR_SUCCESS &&
           MsiViewExecute(view, 0) == ERROR_SUCCESS && MsiViewFetch(view, &row) == ERROR_SUCCESS;
}

// ProgramFiles64Folder and the like: set by Windows Installer, and with a lower case letter nobody can pass them.
bool IsSystemFolder(const std::wstring& name) {
    return name.size() > 6 && name.compare(name.size() - 6, 6, L"Folder") == 0;
}

void Append(MSIHANDLE h, const wchar_t* property, const std::wstring& data) {
    const std::wstring current = GetProperty(h, property);
    MsiSetPropertyW(h, property, (current.empty() ? data : current + kRecordSeparator + data).c_str());
}

// A value that cannot be used stops an install or repair. In a removal it is left out, so the product stays removable.
void Refuse(MSIHANDLE h, bool lenient, const std::wstring& name, const wchar_t* why) {
    if (!lenient) {
        Fail(L"The property " + name + why + L" Installation stopped.");
    }

    LogInfo(h, L"The property " + name + why + L" The removal continues without it.");
}

std::wstring Number(size_t value) {
    std::wstring text = std::to_wstring(value);
    return std::wstring(text.size() < 5 ? 5 - text.size() : 0, L'0') + text;
}

}  // namespace

bool IsRunState(const std::wstring& name) { return FindRunState(name) != nullptr; }

bool IsRunStateValue(const std::wstring& name, const std::wstring& value) {
    const RunState* state = FindRunState(name);
    if (state == nullptr) {
        return false;
    }

    if (value.empty()) {
        return true;
    }

    if (state->characters == nullptr) {
        for (const std::wstring& code : Split(value, L';')) {
            if (!IsProductCode(code)) {
                return false;
            }
        }

        return true;
    }

    for (const wchar_t c : value) {
        const bool plain = (c >= L'0' && c <= L'9') || (c >= L'A' && c <= L'Z') || (c >= L'a' && c <= L'z');
        if (!plain && wcschr(state->characters, c) == nullptr) {
            return false;
        }
    }

    return true;
}

std::set<std::wstring> HiddenProperties(MSIHANDLE h) {
    std::set<std::wstring> hidden;
    for (const std::wstring& name : Split(GetProperty(h, L"MsiHiddenProperties"), L';')) {
        hidden.insert(Trim(name));
    }

    return hidden;
}

void ResolveLive(MSIHANDLE h, MSIHANDLE database, std::vector<Piece>& pieces, std::set<std::wstring>& refs, bool lenient) {
    for (Piece& piece : pieces) {
        const std::wstring name = piece.value ? piece.text.substr(1, piece.text.size() - 2) : L"";
        if (IsPackageIdentity(name)) {
            piece.text = internal::AuthoredDefault(database, name);
        } else if (IsRunState(name)) {
            piece.text = GetProperty(h, name.c_str());
            if (!IsRunStateValue(name, piece.text)) {
                Refuse(h, lenient, name, L" does not have the form Windows Installer gives it.");
                piece.text.clear();
            }
        } else {
            continue;
        }

        refs.erase(name);
    }
}

bool RunsAsSystem() {
    HANDLE token = nullptr;
    if (OpenThreadToken(GetCurrentThread(), TOKEN_QUERY, TRUE, &token) == FALSE) {
        const DWORD error = GetLastError();
        if (error != ERROR_NO_TOKEN || OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &token) == FALSE) {
            FailWin32(L"Could not read the account of the installer action", GetLastError());
        }
    }

    BYTE buffer[sizeof(TOKEN_USER) + SECURITY_MAX_SID_SIZE];
    DWORD size = 0;
    const BOOL read = GetTokenInformation(token, TokenUser, buffer, sizeof(buffer), &size);
    const DWORD error = GetLastError();
    CloseHandle(token);
    if (read == FALSE) {
        FailWin32(L"Could not read the account of the installer action", error);
    }

    return IsWellKnownSid(reinterpret_cast<const TOKEN_USER*>(buffer)->User.Sid, WinLocalSystemSid) != FALSE;
}

std::vector<Piece> SplitPieces(const std::wstring& text) {
    std::vector<Piece> pieces;
    size_t pos = 0;
    while (pos < text.size()) {
        const size_t open = text.find(kRefOpen, pos);
        if (open != pos) {
            pieces.push_back({false, text.substr(pos, open == std::wstring::npos ? open : open - pos)});
        }

        if (open == std::wstring::npos) {
            break;
        }

        const size_t close = text.find(kRefClose, open);
        if (close == std::wstring::npos) {
            Fail(L"A property reference is malformed.");
        }

        pieces.push_back({true, text.substr(open, close - open + 1)});
        pos = close + 1;
    }

    return pieces;
}

void PutPieces(Record& record, const std::wstring& prefix, const std::vector<Piece>& pieces) {
    for (size_t i = 0; i < pieces.size(); ++i) {
        record.Set(prefix + L"." + Number(i) + (pieces[i].value ? L"V" : L"T"), pieces[i].text);
    }
}

std::vector<Piece> GetPieces(const Record& record, const std::wstring& prefix) {
    std::vector<Piece> pieces;
    const std::wstring start = prefix + L".";
    for (const auto& pair : record.Values()) {  // sorted by key, and the numbers have a fixed width
        if (pair.first.compare(0, start.size(), start) == 0) {
            pieces.push_back({pair.first.back() == L'V', pair.second});
        }
    }

    return pieces;
}

std::wstring JoinPieces(const std::vector<Piece>& pieces) {
    std::wstring text;
    for (const Piece& piece : pieces) {
        text += piece.text;
    }

    return text;
}

std::wstring EncodePairs(const std::vector<Piece>& pieces) {
    std::wstring text;
    for (const Piece& piece : pieces) {
        for (const wchar_t c : piece.text) {
            if (c == L'%') {
                text += L"%25";
            } else if (piece.value && c == L';') {
                text += L"%3B";
            } else if (piece.value && c == L'=') {
                text += L"%3D";
            } else {
                text += c;
            }
        }
    }

    return text;
}

Scheduler::Scheduler(MSIHANDLE h, MSIHANDLE database) : h_(h), database_(database) {
    productCode_ = GetProperty(h, L"ProductCode");
    if (!IsProductCode(productCode_)) {
        Fail(L"The ProductCode property is not valid.");
    }

    for (wchar_t& c : productCode_) {
        c = static_cast<wchar_t>(towupper(c));
    }

    maintenance_ = !GetProperty(h, L"Installed").empty();
    removing_ = maintenance_ && EqualsIgnoreCase(GetProperty(h, L"REMOVE"), L"ALL");
    hidden_ = HiddenProperties(h);
}

Record Scheduler::NewRecord(const wchar_t* op) const {
    Record record;
    record.Set(L"Op", op);
    record.Set(L"Token", internal::NewToken());
    record.Set(L"Idx", L"0");
    record.Set(L"ProductCode", productCode_);
    record.Set(L"Mode", maintenance_ ? L"maintenance" : L"install");
    return record;
}

void Scheduler::Add(Record& record, const std::wstring& prefix, const std::wstring& raw) {
    const bool lenient = removing_ || (maintenance_ && record.Get(L"Op") == L"remove");
    std::map<std::wstring, std::wstring> references;
    std::set<std::wstring> refs;
    std::vector<Piece> pieces = SplitPieces(internal::BuildTemplate(h_, MarkReferences(h_, raw, references), refs));
    for (const auto& pair : references) {
        refs.insert(pair.first);
    }

    ResolveLive(h_, database_, pieces, refs, lenient);
    PutPieces(record, prefix, pieces);
    for (const std::wstring& name : refs) {
        const auto reference = references.find(name);
        std::wstring value = reference != references.end() ? reference->second : GetProperty(h_, name.c_str());
        if (!IsSafeText(value)) {
            Refuse(h_, lenient, name, L" contains a control character, which is not allowed.");
            value.clear();
        }

        record.Set(L"P." + name, value);
        if (maintenance_) {
            // Only used when nothing was saved. The live value is fine for what Windows Installer itself resolves; a folder without a value is
            // left out, so the action stops (or is skipped in a removal) instead of using a path without its folder.
            std::wstring fallback = internal::AuthoredDefault(database_, name);
            if (fallback.empty() && (reference != references.end() || IsSystemFolder(name))) {
                fallback = value;
            }

            if (!fallback.empty() || !IsDirectory(database_, name)) {
                record.Set(L"D." + name, fallback);
            }
        } else if (hidden_.find(name) == hidden_.end() && !(value.empty() && reference != references.end())) {
            // A hidden property holds a secret: it is used by this run only and never written to the registry. A file that is not being installed
            // has no path yet, so there is nothing to save for it.
            save_[name] = value;
        }
    }
}

void Scheduler::Finish() {
    if (maintenance_ && !removing_) {
        Append(h_, kSaveProperty, EncodeData({NewRecord(L"save")}));  // only recovers INSTALLDIR, before RegisterProduct can rewrite its source
    } else if (!save_.empty()) {
        Record record = NewRecord(L"save");
        for (const auto& pair : save_) {
            record.Set(L"P." + pair.first, pair.second);
        }

        const std::wstring data = EncodeData({record});
        Append(h_, kSaveProperty, data);
        Append(h_, kRollbackProperty, data);
    }

    if (removing_) {
        Record commit;
        commit.Set(L"ProductCode", productCode_);
        commit.Set(L"Purge", L"1");
        internal::AppendCommitRecord(h_, commit);
    }
}

Record Resolve(const Record& record, bool system) {
    ValidateRecord(record);
    Record source = record;
    if (!system) {
        source.Set(L"Mode", L"install");
    }

    std::map<std::wstring, std::wstring> storage;
    std::map<std::wstring, std::wstring> filled;
    bool loaded = false;
    Record expanded;
    std::wstring reason;
    const bool remove = source.Get(L"Op") == L"remove";
    if (!ExpandRecord(source, internal::LoadSaved(source, storage, loaded), expanded, reason, remove ? nullptr : &filled)) {
        Fail(reason + L" Uninstall the product and install it again to change its settings.");
    }

    if (!filled.empty()) {
        propstore::Write(source.Get(L"ProductCode"), filled);
    }

    return expanded;
}

UINT Execute(MSIHANDLE h) {
    try {
        if (!RunsAsSystem()) {
            LogInfo(h, L"Settings: this install does not run as LocalSystem, nothing to save.");
            return ERROR_SUCCESS;
        }

        for (const Record& record : ParseData(GetProperty(h, L"CustomActionData"))) {
            ValidateRecord(record);
            if (record.Get(L"Mode") == L"maintenance") {
                std::map<std::wstring, std::wstring> storage;
                bool loaded = false;
                internal::LoadSaved(record, storage, loaded);
            } else {
                internal::SaveValues(record);
            }
        }

        LogInfo(h, L"Settings: install settings saved.");
        return ERROR_SUCCESS;
    } catch (const Error& e) {
        ReportError(h, L"Settings: " + e.message);
    } catch (...) {
        ReportError(h, L"Settings: unexpected internal error.");
    }

    return ERROR_INSTALL_FAILURE;
}

UINT Rollback(MSIHANDLE h) {
    try {
        if (RunsAsSystem()) {
            for (const Record& record : ParseData(GetProperty(h, L"CustomActionData"))) {
                // Rollback of a first install: the settings must not outlive the product. Its registration is already undone at this point, so a
                // registered product means this was no first install, whatever the record says.
                if (!installdir::IsInstalledForMachine(record.Get(L"ProductCode"))) {
                    propstore::Purge(record.Get(L"ProductCode"));
                }
            }
        }
    } catch (const Error& e) {
        LogInfo(h, L"Settings: rollback: " + e.message);
    } catch (...) {
        LogInfo(h, L"Settings: rollback could not remove the saved settings.");
    }

    return ERROR_SUCCESS;
}

}  // namespace pinned
}  // namespace installo
