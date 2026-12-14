// Certificates in the Windows certificate stores.
// Tables InstalloCertificate (LocalMachine stores, runs as SYSTEM) and InstalloUserCertificate (CurrentUser stores, runs as the installing user):
//   Certificate, Component_, Store (Root|CA|My|TrustedPeople|TrustedPublisher), Kind (Cer|Pfx), Name (file name, for messages),
//   Data (base64 of the DER certificate or of the PFX), PasswordProperty (name of the public, hidden property that holds the PFX password).
// The password is read by the scheduler at first install only (see common.cpp), carried as "Password" to the deferred action only, removed
// from the rollback data here and never written to the log or to the saved install settings.
//
// What was added is remembered, because uninstall must only remove what this package added:
//   marker = "Store|Kind|THUMBPRINT1,THUMBPRINT2", one per table row, a text value below the product key
//   (LocalMachine: HKLM\SOFTWARE\Installo\Products\<ProductCode>\Certificates, protected like the saved settings; CurrentUser: the same path in HKCU).
// A certificate that was already in the store is never marked, so it is never removed.
//
// Rollback journal (file <token>.<idx>.state), text lines:
//   same                                    nothing was changed
//   added \n <marker of the added> \n <marker before, or empty>
//   removed \n <marker before> \n <thumbprint> <base64 DER> ...   (one line per removed certificate)
// LocalMachine uses the protected journal folder of the other features. CurrentUser has no access to it, so its journal is in
// %LOCALAPPDATA%\Installo\Journal and is deleted by the rollback action or by the user commit action.
#include "certificate.h"

#include <knownfolders.h>
#include <ncrypt.h>
#include <shlobj.h>

#include <algorithm>
#include <set>

#pragma comment(lib, "crypt32.lib")
#pragma comment(lib, "ncrypt.lib")

namespace installo {
namespace certificate {

namespace {

constexpr DWORD kEncoding = X509_ASN_ENCODING | PKCS_7_ASN_ENCODING;
constexpr const wchar_t* kStoreNames[] = {L"Root", L"CA", L"My", L"TrustedPeople", L"TrustedPublisher"};
constexpr const wchar_t* kMarkerKey = L"Certificates";

class CertContext {
public:
    explicit CertContext(PCCERT_CONTEXT context = nullptr) : context_(context) {}
    ~CertContext() {
        if (context_ != nullptr) {
            CertFreeCertificateContext(context_);
        }
    }

    CertContext(CertContext&& other) noexcept : context_(other.context_) { other.context_ = nullptr; }
    CertContext(const CertContext&) = delete;
    CertContext& operator=(const CertContext&) = delete;
    CertContext& operator=(CertContext&&) = delete;
    PCCERT_CONTEXT get() const { return context_; }

private:
    PCCERT_CONTEXT context_;
};

class Store {
public:
    explicit Store(HCERTSTORE store) : store_(store) {}
    ~Store() {
        if (store_ != nullptr) {
            CertCloseStore(store_, 0);
        }
    }

    Store(Store&& other) noexcept : store_(other.store_) { other.store_ = nullptr; }
    Store(const Store&) = delete;
    Store& operator=(const Store&) = delete;
    Store& operator=(Store&&) = delete;
    HCERTSTORE get() const { return store_; }

private:
    HCERTSTORE store_;
};

std::wstring ToHex(const BYTE* data, DWORD size) {
    static const wchar_t digits[] = L"0123456789ABCDEF";
    std::wstring text;
    for (DWORD i = 0; i < size; ++i) {
        text += digits[data[i] >> 4];
        text += digits[data[i] & 0xF];
    }

    return text;
}

bool FromHex(const std::wstring& text, std::vector<BYTE>& bytes) {
    if (text.size() % 2 != 0) {
        return false;
    }

    bytes.clear();
    for (size_t i = 0; i < text.size(); i += 2) {
        int value = 0;
        for (size_t j = 0; j < 2; ++j) {
            const wchar_t c = text[i + j];
            int digit = -1;
            if (c >= L'0' && c <= L'9') {
                digit = c - L'0';
            } else if (c >= L'A' && c <= L'F') {
                digit = c - L'A' + 10;
            } else if (c >= L'a' && c <= L'f') {
                digit = c - L'a' + 10;
            }

            if (digit < 0) {
                return false;
            }

            value = value * 16 + digit;
        }

        bytes.push_back(static_cast<BYTE>(value));
    }

    return true;
}

bool IsThumbprint(const std::wstring& text) {
    std::vector<BYTE> bytes;
    return text.size() == 40 && FromHex(text, bytes);
}

std::wstring ThumbprintOfContext(PCCERT_CONTEXT context) {
    BYTE hash[20];
    DWORD size = sizeof(hash);
    if (CertGetCertificateContextProperty(context, CERT_HASH_PROP_ID, hash, &size) == FALSE) {
        FailWin32(L"Could not compute the thumbprint of a certificate", GetLastError());
    }

    return ToHex(hash, size);
}

// Returns the context of the certificate with the thumbprint (caller frees it) or null.
PCCERT_CONTEXT Find(HCERTSTORE store, const std::wstring& thumbprint) {
    std::vector<BYTE> hash;
    if (!IsThumbprint(thumbprint) || !FromHex(thumbprint, hash)) {
        Fail(L"The certificate thumbprint '" + thumbprint + L"' is not valid.");
    }

    CRYPT_HASH_BLOB blob{static_cast<DWORD>(hash.size()), hash.data()};
    return CertFindCertificateInStore(store, kEncoding, 0, CERT_FIND_SHA1_HASH, &blob, nullptr);
}

std::string EncodingOf(PCCERT_CONTEXT context) {
    return std::string(reinterpret_cast<const char*>(context->pbCertEncoded), context->cbCertEncoded);
}

// Deletes the private key container the certificate refers to (best effort; a key that is not there is fine).
void DeleteKeyOf(PCCERT_CONTEXT context) {
    DWORD size = 0;
    if (CertGetCertificateContextProperty(context, CERT_KEY_PROV_INFO_PROP_ID, nullptr, &size) == FALSE || size == 0) {
        return;
    }

    std::vector<BYTE> buffer(size);
    if (CertGetCertificateContextProperty(context, CERT_KEY_PROV_INFO_PROP_ID, buffer.data(), &size) == FALSE) {
        return;
    }

    const auto* info = reinterpret_cast<const CRYPT_KEY_PROV_INFO*>(buffer.data());
    if (info->pwszContainerName == nullptr) {
        return;
    }

    if (info->dwProvType == 0) {
        NCRYPT_PROV_HANDLE provider = 0;
        if (NCryptOpenStorageProvider(&provider, info->pwszProvName, 0) != ERROR_SUCCESS) {
            return;
        }

        NCRYPT_KEY_HANDLE key = 0;
        if (NCryptOpenKey(provider, &key, info->pwszContainerName, info->dwKeySpec, info->dwFlags & NCRYPT_MACHINE_KEY_FLAG) == ERROR_SUCCESS) {
            if (NCryptDeleteKey(key, 0) != ERROR_SUCCESS) {
                NCryptFreeObject(key);
            }
        }

        NCryptFreeObject(provider);
    } else {
        HCRYPTPROV provider = 0;
        CryptAcquireContextW(&provider, info->pwszContainerName, info->pwszProvName, info->dwProvType,
                             CRYPT_DELETEKEYSET | (info->dwFlags & CRYPT_MACHINE_KEYSET));
    }
}

std::wstring CanonicalStoreName(const std::wstring& name) {
    for (const wchar_t* known : kStoreNames) {
        if (EqualsIgnoreCase(name, known)) {
            return known;
        }
    }

    return L"";
}

Store OpenStore(bool machine, const std::wstring& name) {
    const std::wstring canonical = CanonicalStoreName(name);
    if (canonical.empty()) {
        Fail(L"The certificate store '" + name + L"' is not one of Root, CA, My, TrustedPeople, TrustedPublisher.");
    }

    HCERTSTORE store = CertOpenStore(CERT_STORE_PROV_SYSTEM_W, 0, 0, machine ? CERT_SYSTEM_STORE_LOCAL_MACHINE : CERT_SYSTEM_STORE_CURRENT_USER,
                                     canonical.c_str());
    if (store == nullptr) {
        FailWin32(std::wstring(L"Could not open the ") + (machine ? L"LocalMachine" : L"CurrentUser") + L"\\" + canonical + L" certificate store", GetLastError());
    }

    return Store(store);
}

// ---------------------------------------------------------------- markers and journal

std::wstring UserMarkerPath(const Record& r) { return L"SOFTWARE\\Installo\\Products\\" + r.Require(L"ProductCode") + L"\\" + kMarkerKey; }

bool ReadMarkerText(bool machine, const Record& r, std::wstring& text) {
    const std::wstring id = r.Require(L"Certificate");
    if (machine) {
        return propstore::ReadValue(r.Require(L"ProductCode"), kMarkerKey, id, text);
    }

    HKEY key = nullptr;
    const LONG open = RegOpenKeyExW(HKEY_CURRENT_USER, UserMarkerPath(r).c_str(), 0, KEY_READ | KEY_WOW64_64KEY, &key);
    if (open == ERROR_FILE_NOT_FOUND || open == ERROR_PATH_NOT_FOUND) {
        return false;
    }

    if (open != ERROR_SUCCESS) {
        FailWin32(L"Could not read the saved certificate state", static_cast<DWORD>(open));
    }

    DWORD type = 0;
    DWORD size = 0;
    LONG status = RegQueryValueExW(key, id.c_str(), nullptr, &type, nullptr, &size);
    if (status == ERROR_SUCCESS && type == REG_SZ) {
        std::vector<wchar_t> data(size / sizeof(wchar_t) + 2, L'\0');
        DWORD dataSize = size;
        status = RegQueryValueExW(key, id.c_str(), nullptr, &type, reinterpret_cast<BYTE*>(data.data()), &dataSize);
        if (status == ERROR_SUCCESS) {
            text = data.data();
        }
    }

    RegCloseKey(key);
    if (status == ERROR_FILE_NOT_FOUND) {
        return false;
    }

    if (status != ERROR_SUCCESS) {
        FailWin32(L"Could not read the saved certificate state", static_cast<DWORD>(status));
    }

    return true;
}

void WriteMarkerText(bool machine, const Record& r, const std::wstring& text) {
    const std::wstring id = r.Require(L"Certificate");
    if (machine) {
        propstore::WriteValue(r.Require(L"ProductCode"), kMarkerKey, id, text);
        return;
    }

    HKEY key = nullptr;
    LONG rc = RegCreateKeyExW(HKEY_CURRENT_USER, UserMarkerPath(r).c_str(), 0, nullptr, 0, KEY_WRITE | KEY_WOW64_64KEY, nullptr, &key, nullptr);
    if (rc == ERROR_SUCCESS) {
        rc = RegSetValueExW(key, id.c_str(), 0, REG_SZ, reinterpret_cast<const BYTE*>(text.c_str()), static_cast<DWORD>((text.size() + 1) * sizeof(wchar_t)));
        RegCloseKey(key);
    }

    if (rc != ERROR_SUCCESS) {
        FailWin32(L"Could not save the certificate state", static_cast<DWORD>(rc));
    }
}

void DeleteMarkerText(bool machine, const Record& r) {
    const std::wstring id = r.Require(L"Certificate");
    if (machine) {
        propstore::DeleteValue(r.Require(L"ProductCode"), kMarkerKey, id);
        return;
    }

    const std::wstring path = UserMarkerPath(r);
    HKEY key = nullptr;
    if (RegOpenKeyExW(HKEY_CURRENT_USER, path.c_str(), 0, KEY_READ | KEY_WRITE | KEY_WOW64_64KEY, &key) != ERROR_SUCCESS) {
        return;
    }

    RegDeleteValueW(key, id.c_str());
    DWORD values = 0;
    DWORD subKeys = 0;
    RegQueryInfoKeyW(key, nullptr, nullptr, nullptr, &subKeys, nullptr, nullptr, &values, nullptr, nullptr, nullptr, nullptr);
    RegCloseKey(key);
    if (values == 0 && subKeys == 0) {
        // Remove the empty keys again, innermost first (each call fails harmlessly when something else lives there).
        std::wstring current = path;
        for (int level = 0; level < 4; ++level) {
            if (RegDeleteKeyExW(HKEY_CURRENT_USER, current.c_str(), KEY_WOW64_64KEY, 0) != ERROR_SUCCESS) {
                break;
            }

            const size_t slash = current.find_last_of(L'\\');
            if (slash == std::wstring::npos) {
                break;
            }

            current.resize(slash);
        }
    }
}

std::wstring UserJournalDirectory(bool create) {
    PWSTR local = nullptr;
    const HRESULT hr = SHGetKnownFolderPath(FOLDERID_LocalAppData, 0, nullptr, &local);
    if (FAILED(hr)) {
        FailHr(L"Could not find the local application data folder for the rollback journal", hr);
    }

    const std::wstring parent = std::wstring(local) + L"\\Installo";
    CoTaskMemFree(local);
    const std::wstring dir = parent + L"\\Journal";
    if (create) {
        for (const std::wstring& folder : {parent, dir}) {
            if (CreateDirectoryW(folder.c_str(), nullptr) == FALSE && GetLastError() != ERROR_ALREADY_EXISTS) {
                FailWin32(L"Could not create the rollback journal folder '" + folder + L"'", GetLastError());
            }
        }
    }

    return dir;
}

std::wstring StatePath(const Record& r, bool machine) {
    if (machine) {
        return journal::PathFor(r, L"state");
    }

    return journal::PathIn(UserJournalDirectory(true), r.Get(L"Token"), r.Get(L"Idx"), L"state");
}

void DeleteUserToken(const std::wstring& token) {
    if (!IsValidToken(token)) {
        return;
    }

    const std::wstring dir = UserJournalDirectory(false);
    WIN32_FIND_DATAW data{};
    HANDLE find = FindFirstFileW((dir + L"\\" + token + L".*").c_str(), &data);
    if (find != INVALID_HANDLE_VALUE) {
        do {
            if ((data.dwFileAttributes & FILE_ATTRIBUTE_DIRECTORY) == 0) {
                DeleteFileW((dir + L"\\" + data.cFileName).c_str());
            }
        } while (FindNextFileW(find, &data) != FALSE);
        FindClose(find);
    }

    // Remove the folders again when nothing else lives in them (fails harmlessly when not empty).
    RemoveDirectoryW(dir.c_str());
    RemoveDirectoryW(dir.substr(0, dir.find_last_of(L'\\')).c_str());
}

// ---------------------------------------------------------------- the work

void Install(MSIHANDLE h, const Record& r, bool machine) {
    const std::wstring name = r.Get(L"Name").empty() ? r.Require(L"Certificate") : r.Get(L"Name");
    const std::wstring storeName = CanonicalStoreName(r.Require(L"Store"));
    const std::wstring kind = r.Require(L"Kind");
    if (kind != L"Cer" && kind != L"Pfx") {
        Fail(L"The certificate '" + name + L"' has an unknown kind '" + kind + L"' (use Cer or Pfx).");
    }

    const std::wstring state = StatePath(r, machine);
    std::wstring previousText;
    Marker previous;
    const bool hasPrevious = ReadMarkerText(machine, r, previousText) && ParseMarker(previousText, previous);
    if (!hasPrevious) {
        previousText.clear();
    }

    Store store = OpenStore(machine, storeName);
    const std::wstring where = std::wstring(machine ? L"LocalMachine\\" : L"CurrentUser\\") + storeName;
    const std::string der = DecodeBase64(r.Require(L"Data"));

    if (kind == L"Cer") {
        const std::wstring thumbprint = ThumbprintOf(der);
        if (HasCertificate(store.get(), thumbprint)) {
            journal::Write(state, "same");
            LogInfo(h, L"certificate '" + name + L"' is already in " + where + L"; it is left as it is and is not removed on uninstall.");
            return;
        }

        const Marker added{storeName, kind, {thumbprint}};
        journal::Write(state, "added\n" + ToUtf8(FormatMarker(added)) + "\n" + ToUtf8(previousText));
        std::wstring ignored;
        AddCertificate(store.get(), der, ignored);
        WriteMarkerText(machine, r, FormatMarker(added));
        LogInfo(h, L"certificate '" + name + L"' added to " + where + L" (thumbprint " + thumbprint + L").");
        return;
    }

    std::wstring password = r.Get(L"Password");
    if (password.empty()) {
        if (r.Get(L"Mode") == L"maintenance") {
            journal::Write(state, "same");
            LogInfo(h, L"the PFX '" + name + L"' is not imported again: its password is only available at the first install.");
            return;
        }

        const std::wstring property = r.Get(L"PasswordProperty");
        Fail(L"The certificate '" + name + L"' is a PFX file and needs its password. Set the property " + property +
             L" when installing, for example: msiexec /i <package>.msi " + property + L"=<password>");
    }

    std::vector<std::wstring> added;
    try {
        added = ImportPfx(store.get(), der, password, machine, true);
    } catch (...) {
        SecureZeroMemory(password.data(), password.size() * sizeof(wchar_t));
        throw;
    }

    SecureZeroMemory(password.data(), password.size() * sizeof(wchar_t));
    if (added.empty()) {
        journal::Write(state, "same");
        LogInfo(h, L"the certificates of the PFX '" + name + L"' are already in " + where + L"; nothing was imported.");
        return;
    }

    try {
        Marker merged{storeName, kind, added};
        if (hasPrevious && previous.kind == kind && previous.store == storeName) {
            for (const std::wstring& thumbprint : previous.thumbprints) {
                if (std::find(merged.thumbprints.begin(), merged.thumbprints.end(), thumbprint) == merged.thumbprints.end()) {
                    merged.thumbprints.push_back(thumbprint);
                }
            }
        }

        const Marker addedOnly{storeName, kind, added};
        journal::Write(state, "added\n" + ToUtf8(FormatMarker(addedOnly)) + "\n" + ToUtf8(previousText));
        WriteMarkerText(machine, r, FormatMarker(merged));
    } catch (...) {
        // The state could not be recorded: undo the import so that nothing is left that rollback and uninstall do not know about.
        for (const std::wstring& thumbprint : added) {
            std::string ignored;
            RemoveCertificate(store.get(), thumbprint, true, ignored);
        }

        throw;
    }

    LogInfo(h, L"PFX '" + name + L"' imported into " + where + L": " + std::to_wstring(added.size()) + L" certificate(s) added.");
}

void Remove(MSIHANDLE h, const Record& r, bool machine) {
    const std::wstring name = r.Get(L"Name").empty() ? r.Require(L"Certificate") : r.Get(L"Name");
    std::wstring text;
    Marker marker;
    if (!ReadMarkerText(machine, r, text) || !ParseMarker(text, marker)) {
        LogInfo(h, L"certificate '" + name + L"' was not added by this package (or was already removed); it is left in place.");
        return;
    }

    Store store = OpenStore(machine, marker.store);
    std::string journalText = "removed\n" + ToUtf8(text);
    for (const std::wstring& thumbprint : marker.thumbprints) {
        const CertContext found(Find(store.get(), thumbprint));
        if (found.get() != nullptr) {
            journalText += "\n" + ToUtf8(thumbprint) + " " + ToUtf8(EncodeBase64(EncodingOf(found.get())));
        }
    }

    journal::Write(StatePath(r, machine), journalText);
    for (const std::wstring& thumbprint : marker.thumbprints) {
        std::string ignored;
        RemoveCertificate(store.get(), thumbprint, marker.kind == L"Pfx", ignored);
    }

    DeleteMarkerText(machine, r);
    LogInfo(h, L"certificate '" + name + L"' removed from the store (" + std::to_wstring(marker.thumbprints.size()) + L" certificate(s)).");
}

void Apply(MSIHANDLE h, const Record& r, bool machine) {
    if (r.Get(L"Op") == L"remove") {
        Remove(h, r, machine);
    } else {
        Install(h, r, machine);
    }
}

void Undo(MSIHANDLE h, const Record& r, bool machine) {
    const std::wstring path = StatePath(r, machine);
    std::string raw;
    if (!journal::Read(path, raw)) {
        return;
    }

    const std::vector<std::wstring> lines = Split(FromUtf8(raw), L'\n');
    const std::wstring kind = lines.empty() ? L"" : lines[0];
    if (kind == L"added" && lines.size() >= 2) {
        Marker added;
        if (ParseMarker(lines[1], added)) {
            Store store = OpenStore(machine, added.store);
            for (const std::wstring& thumbprint : added.thumbprints) {
                std::string ignored;
                RemoveCertificate(store.get(), thumbprint, added.kind == L"Pfx", ignored);
            }
        }

        if (lines.size() >= 3 && !lines[2].empty()) {
            WriteMarkerText(machine, r, lines[2]);
        } else {
            DeleteMarkerText(machine, r);
        }

        LogInfo(h, L"rollback: certificate removed again.");
    } else if (kind == L"removed" && lines.size() >= 2) {
        Marker old;
        if (ParseMarker(lines[1], old)) {
            Store store = OpenStore(machine, old.store);
            for (size_t i = 2; i < lines.size(); ++i) {
                const size_t space = lines[i].find(L' ');
                if (space != std::wstring::npos) {
                    std::wstring ignored;
                    AddCertificate(store.get(), DecodeBase64(lines[i].substr(space + 1)), ignored);
                }
            }

            WriteMarkerText(machine, r, lines[1]);
            LogInfo(h, L"rollback: certificate restored" + std::wstring(old.kind == L"Pfx" ? L" (without its private key, which cannot be restored)." : L"."));
        }
    }

    if (!machine) {
        DeleteFileW(path.c_str());
    }
}

void ApplyMachine(MSIHANDLE h, const Record& r) { Apply(h, r, true); }
void ApplyUser(MSIHANDLE h, const Record& r) { Apply(h, r, false); }
void UndoMachine(MSIHANDLE h, const Record& r) { Undo(h, r, true); }
void UndoUser(MSIHANDLE h, const Record& r) { Undo(h, r, false); }

// Runs the scheduler, then removes the password from the rollback data. Returns the stripped data in stripped.
UINT ScheduleSafely(MSIHANDLE h, const ScheduleSpec& spec, std::wstring& stripped) {
    const UINT rc = RunSchedule(h, spec);
    if (rc != ERROR_SUCCESS) {
        return rc;
    }

    try {
        const std::wstring data = GetProperty(h, spec.rollbackProperty);
        stripped = data.empty() ? data : StripSecrets(data);
        if (!data.empty()) {
            MsiSetPropertyW(h, spec.rollbackProperty, stripped.c_str());
        }

        return ERROR_SUCCESS;
    } catch (const Error& e) {
        // Fail closed: without the stripped data the password could end up in the rollback script.
        MsiSetPropertyW(h, spec.rollbackProperty, L"");
        MsiSetPropertyW(h, spec.execProperty, L"");
        ReportError(h, std::wstring(spec.feature) + L": " + e.message);
    }

    return ERROR_INSTALL_FAILURE;
}

}  // namespace

// ---------------------------------------------------------------- public helpers

std::string DecodeBase64(const std::wstring& text) {
    DWORD size = 0;
    if (text.empty() || CryptStringToBinaryW(text.c_str(), static_cast<DWORD>(text.size()), CRYPT_STRING_BASE64, nullptr, &size, nullptr, nullptr) == FALSE) {
        FailWin32(L"The certificate data is not valid base64", text.empty() ? ERROR_INVALID_DATA : GetLastError());
    }

    std::string bytes(size, '\0');
    if (CryptStringToBinaryW(text.c_str(), static_cast<DWORD>(text.size()), CRYPT_STRING_BASE64, reinterpret_cast<BYTE*>(bytes.data()), &size, nullptr, nullptr) == FALSE) {
        FailWin32(L"The certificate data is not valid base64", GetLastError());
    }

    bytes.resize(size);
    return bytes;
}

std::wstring EncodeBase64(const std::string& bytes) {
    DWORD chars = 0;
    if (CryptBinaryToStringW(reinterpret_cast<const BYTE*>(bytes.data()), static_cast<DWORD>(bytes.size()), CRYPT_STRING_BASE64 | CRYPT_STRING_NOCRLF, nullptr, &chars) == FALSE) {
        FailWin32(L"Could not encode certificate data", GetLastError());
    }

    std::wstring text(chars, L'\0');
    if (CryptBinaryToStringW(reinterpret_cast<const BYTE*>(bytes.data()), static_cast<DWORD>(bytes.size()), CRYPT_STRING_BASE64 | CRYPT_STRING_NOCRLF, text.data(), &chars) == FALSE) {
        FailWin32(L"Could not encode certificate data", GetLastError());
    }

    text.resize(chars);
    return text;
}

bool IsStoreName(const std::wstring& name) { return !CanonicalStoreName(name).empty(); }

std::wstring ThumbprintOf(const std::string& der) {
    const CertContext context(CertCreateCertificateContext(kEncoding, reinterpret_cast<const BYTE*>(der.data()), static_cast<DWORD>(der.size())));
    if (context.get() == nullptr) {
        FailWin32(L"The data is not a valid certificate", GetLastError());
    }

    return ThumbprintOfContext(context.get());
}

bool HasCertificate(HCERTSTORE store, const std::wstring& thumbprint) {
    const CertContext found(Find(store, thumbprint));
    return found.get() != nullptr;
}

bool AddCertificate(HCERTSTORE store, const std::string& der, std::wstring& thumbprint) {
    thumbprint = ThumbprintOf(der);
    if (HasCertificate(store, thumbprint)) {
        return false;
    }

    if (CertAddEncodedCertificateToStore(store, kEncoding, reinterpret_cast<const BYTE*>(der.data()), static_cast<DWORD>(der.size()), CERT_STORE_ADD_NEW, nullptr) == FALSE) {
        FailWin32(L"Could not add the certificate to the store", GetLastError());
    }

    return true;
}

bool RemoveCertificate(HCERTSTORE store, const std::wstring& thumbprint, bool deleteKey, std::string& der) {
    PCCERT_CONTEXT found = Find(store, thumbprint);
    if (found == nullptr) {
        return false;
    }

    der = EncodingOf(found);
    if (deleteKey) {
        DeleteKeyOf(found);
    }

    // CertDeleteCertificateFromStore always frees the context it is given.
    if (CertDeleteCertificateFromStore(found) == FALSE) {
        FailWin32(L"Could not remove the certificate from the store", GetLastError());
    }

    return true;
}

std::vector<std::wstring> ImportPfx(HCERTSTORE target, const std::string& pfx, const std::wstring& password, bool machine, bool persistKey) {
    CRYPT_DATA_BLOB blob{static_cast<DWORD>(pfx.size()), reinterpret_cast<BYTE*>(const_cast<char*>(pfx.data()))};
    const auto open = [&](DWORD flags) {
        HCERTSTORE imported = PFXImportCertStore(&blob, password.c_str(), flags);
        if (imported == nullptr) {
            const DWORD error = GetLastError();
            if (error == ERROR_INVALID_PASSWORD) {
                Fail(L"The PFX password is not correct.");
            }

            FailWin32(L"Could not read the PFX file", error);
        }

        return Store(imported);
    };

    const auto contextsOf = [](const Store& store) {
        std::vector<CertContext> contexts;
        for (PCCERT_CONTEXT c = CertEnumCertificatesInStore(store.get(), nullptr); c != nullptr; c = CertEnumCertificatesInStore(store.get(), c)) {
            contexts.emplace_back(CertDuplicateCertificateContext(c));
        }

        return contexts;
    };

    // First pass without writing any key: which certificates of the file are not in the store yet?
    std::set<std::wstring> missing;
    {
        const Store probe = open(PKCS12_NO_PERSIST_KEY);
        for (const CertContext& c : contextsOf(probe)) {
            const std::wstring thumbprint = ThumbprintOfContext(c.get());
            if (!HasCertificate(target, thumbprint)) {
                missing.insert(thumbprint);
            }
        }
    }

    std::vector<std::wstring> added;
    if (missing.empty()) {
        return added;
    }

    // Second pass: import again, now with the key container written for the certificates that are added.
    const Store imported = open(persistKey ? (machine ? CRYPT_MACHINE_KEYSET : CRYPT_USER_KEYSET) : PKCS12_NO_PERSIST_KEY);
    try {
        for (const CertContext& c : contextsOf(imported)) {
            const std::wstring thumbprint = ThumbprintOfContext(c.get());
            if (missing.count(thumbprint) == 0) {
                continue;
            }

            if (CertAddCertificateContextToStore(target, c.get(), CERT_STORE_ADD_NEW, nullptr) == FALSE) {
                FailWin32(L"Could not add a certificate of the PFX file to the store", GetLastError());
            }

            added.push_back(thumbprint);
        }
    } catch (...) {
        for (const std::wstring& thumbprint : added) {
            std::string ignored;
            RemoveCertificate(target, thumbprint, persistKey, ignored);
        }

        throw;
    }

    return added;
}

std::wstring FormatMarker(const Marker& marker) {
    std::wstring text = marker.store + L"|" + marker.kind + L"|";
    for (size_t i = 0; i < marker.thumbprints.size(); ++i) {
        text += (i > 0 ? L"," : L"") + marker.thumbprints[i];
    }

    return text;
}

bool ParseMarker(const std::wstring& text, Marker& marker) {
    const std::vector<std::wstring> parts = Split(text, L'|');
    if (parts.size() != 3 || !IsStoreName(parts[0]) || (parts[1] != L"Cer" && parts[1] != L"Pfx")) {
        return false;
    }

    Marker result;
    result.store = CanonicalStoreName(parts[0]);
    result.kind = parts[1];
    if (!parts[2].empty()) {
        for (const std::wstring& thumbprint : Split(parts[2], L',')) {
            if (!IsThumbprint(thumbprint)) {
                return false;
            }

            result.thumbprints.push_back(thumbprint);
        }
    }

    marker = std::move(result);
    return true;
}

std::wstring StripSecrets(const std::wstring& data) {
    std::vector<Record> records = ParseData(data);
    std::vector<Record> clean;
    for (const Record& record : records) {
        Record copy;
        for (const auto& pair : record.Values()) {
            if (pair.first != L"Password") {
                copy.Set(pair.first, pair.second);
            }
        }

        clean.push_back(std::move(copy));
    }

    return EncodeData(clean);
}

}  // namespace certificate

// ---------------------------------------------------------------- entry points

namespace certificate {

UINT Schedule(MSIHANDLE h) {
    const ScheduleSpec spec{
        L"Certificate", L"InstalloCertificate", {L"Certificate", L"Component_", L"Store", L"Kind", L"Name", L"Data", L"PasswordProperty"},
        L"InstalloCertificateExec", L"InstalloCertificateRollback", false};
    std::wstring stripped;
    return ScheduleSafely(h, spec, stripped);
}

UINT Execute(MSIHANDLE h) { return RunExecute(h, L"Certificate", ApplyMachine); }
UINT Rollback(MSIHANDLE h) { return RunRollback(h, L"Certificate", UndoMachine); }

}  // namespace certificate

namespace usercertificate {

UINT Schedule(MSIHANDLE h) {
    const ScheduleSpec spec{
        L"UserCertificate", L"InstalloUserCertificate", {L"Certificate", L"Component_", L"Store", L"Kind", L"Name", L"Data", L"PasswordProperty"},
        L"InstalloUserCertificateExec", L"InstalloUserCertificateRollback", false};
    std::wstring stripped;
    const UINT rc = certificate::ScheduleSafely(h, spec, stripped);
    if (rc == ERROR_SUCCESS && !stripped.empty()) {
        // The user commit action needs only the tokens; it gets the stripped data.
        MsiSetPropertyW(h, L"InstalloUserCertificateCommit", stripped.c_str());
    }

    return rc;
}

UINT Execute(MSIHANDLE h) { return RunExecute(h, L"UserCertificate", certificate::ApplyUser); }
UINT Rollback(MSIHANDLE h) { return RunRollback(h, L"UserCertificate", certificate::UndoUser); }

UINT Commit(MSIHANDLE h) {
    try {
        for (const Record& record : ParseData(GetProperty(h, L"CustomActionData"))) {
            certificate::DeleteUserToken(record.Get(L"Token"));
        }
    } catch (...) {
        LogInfo(h, L"commit: could not clean the certificate rollback journal (ignored).");
    }

    return ERROR_SUCCESS;
}

}  // namespace usercertificate
}  // namespace installo
