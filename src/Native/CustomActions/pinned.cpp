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

void Append(MSIHANDLE h, const wchar_t* property, const std::wstring& data) {
    const std::wstring current = GetProperty(h, property);
    MsiSetPropertyW(h, property, (current.empty() ? data : current + kRecordSeparator + data).c_str());
}

std::wstring Number(size_t value) {
    std::wstring text = std::to_wstring(value);
    return std::wstring(text.size() < 5 ? 5 - text.size() : 0, L'0') + text;
}

}  // namespace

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
    for (const std::wstring& name : Split(GetProperty(h, L"MsiHiddenProperties"), L';')) {
        hidden_.insert(Trim(name));
    }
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
    std::set<std::wstring> refs;
    std::vector<Piece> pieces = SplitPieces(internal::BuildTemplate(h_, raw, refs));
    for (Piece& piece : pieces) {
        const std::wstring name = piece.value ? piece.text.substr(1, piece.text.size() - 2) : L"";
        if (IsPackageIdentity(name)) {
            piece.text = internal::AuthoredDefault(database_, name);
        }
    }

    PutPieces(record, prefix, pieces);
    for (const std::wstring& name : refs) {
        if (IsPackageIdentity(name)) {
            continue;
        }

        const std::wstring value = GetProperty(h_, name.c_str());
        if (!IsSafeText(value)) {
            Fail(L"The property " + name + L" contains a control character, which is not allowed. Installation stopped.");
        }

        record.Set(L"P." + name, value);
        record.Set(L"D." + name, internal::AuthoredDefault(database_, name));
        // A hidden property holds a secret: it is used by this run only and never written to the registry.
        if (!maintenance_ && hidden_.find(name) == hidden_.end()) {
            save_[name] = value;
        }
    }
}

void Scheduler::Finish() {
    if (!save_.empty()) {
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
            internal::SaveValues(record);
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
                propstore::Purge(record.Get(L"ProductCode"));  // rollback of a first install: the settings must not outlive the product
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
