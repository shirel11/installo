#include "common.h"

#include <knownfolders.h>
#include <objbase.h>
#include <sddl.h>
#include <shlobj.h>

#include <cstdio>
#include <exception>

namespace installo {

namespace {

constexpr int kScheduleErrorCode = 27001;

// Appends the token of a scheduled feature to the InstalloCommit property (semicolon separated).
void AppendCommitToken(MSIHANDLE h, const std::wstring& token) {
    std::wstring current = GetProperty(h, L"InstalloCommit");
    current += token + L";";
    MsiSetPropertyW(h, L"InstalloCommit", current.c_str());
}

std::wstring NewToken() {
    GUID guid{};
    const HRESULT hr = CoCreateGuid(&guid);
    if (FAILED(hr)) {
        FailHr(L"Could not create a unique token for the rollback journal", hr);
    }

    wchar_t buffer[64]{};
    StringFromGUID2(guid, buffer, 64);
    std::wstring token;
    for (const wchar_t* p = buffer; *p != 0; ++p) {
        if (*p != L'{' && *p != L'}' && *p != L'-') {
            token += *p;
        }
    }

    return token;
}

std::wstring FormatField(MSIHANDLE h, const std::wstring& text) {
    if (text.find(L'[') == std::wstring::npos) {
        return text;
    }

    PMSIHANDLE record = MsiCreateRecord(0);
    MsiRecordSetStringW(record, 0, text.c_str());
    DWORD length = 0;
    wchar_t empty[1] = {};
    UINT rc = MsiFormatRecordW(h, record, empty, &length);
    if (rc != ERROR_MORE_DATA && rc != ERROR_SUCCESS) {
        return text;
    }

    std::wstring buffer(static_cast<size_t>(length) + 1, L'\0');
    DWORD size = length + 1;
    rc = MsiFormatRecordW(h, record, buffer.data(), &size);
    if (rc != ERROR_SUCCESS) {
        return text;
    }

    buffer.resize(size);
    return buffer;
}

std::wstring FetchString(MSIHANDLE record, unsigned field) {
    if (MsiRecordIsNull(record, field) != FALSE) {
        return L"";
    }

    DWORD length = 0;
    wchar_t empty[1] = {};
    UINT rc = MsiRecordGetStringW(record, field, empty, &length);
    if (rc != ERROR_MORE_DATA && rc != ERROR_SUCCESS) {
        FailWin32(L"Could not read a value from the installer database", rc);
    }

    std::wstring buffer(static_cast<size_t>(length) + 1, L'\0');
    DWORD size = length + 1;
    rc = MsiRecordGetStringW(record, field, buffer.data(), &size);
    if (rc != ERROR_SUCCESS) {
        FailWin32(L"Could not read a value from the installer database", rc);
    }

    buffer.resize(size);
    return buffer;
}

std::wstring NarrowToWide(const char* text) {
    return FromUtf8(text == nullptr ? std::string() : std::string(text));
}

}  // namespace

void Fail(const std::wstring& message) {
    throw Error{message};
}

std::wstring HexCode(unsigned long value) {
    wchar_t buffer[32]{};
    swprintf_s(buffer, L"0x%08lX", value);
    return buffer;
}

std::wstring Win32Message(DWORD code) {
    wchar_t* text = nullptr;
    const DWORD length = FormatMessageW(
        FORMAT_MESSAGE_ALLOCATE_BUFFER | FORMAT_MESSAGE_FROM_SYSTEM | FORMAT_MESSAGE_IGNORE_INSERTS,
        nullptr, code, 0, reinterpret_cast<LPWSTR>(&text), 0, nullptr);
    std::wstring result;
    if (length != 0 && text != nullptr) {
        result.assign(text, length);
        while (!result.empty() && (result.back() == L'\r' || result.back() == L'\n' || result.back() == L' ')) {
            result.pop_back();
        }
    } else {
        result = L"unknown error";
    }

    if (text != nullptr) {
        LocalFree(text);
    }

    return result + L" (" + HexCode(code) + L")";
}

void FailWin32(const std::wstring& what, DWORD code) {
    Fail(what + L": " + Win32Message(code));
}

void FailHr(const std::wstring& what, HRESULT hr) {
    DWORD code = static_cast<DWORD>(hr);
    if ((code & 0xFFFF0000UL) == 0x80070000UL) {
        code &= 0xFFFFUL;  // HRESULT_FROM_WIN32 wrapper: show the Win32 text
    }

    Fail(what + L": " + Win32Message(code));
}

std::wstring Record::Get(const wchar_t* key) const {
    const auto it = values_.find(key);
    return it == values_.end() ? std::wstring() : it->second;
}

std::wstring Record::Require(const wchar_t* key) const {
    std::wstring value = Get(key);
    if (value.empty()) {
        Fail(std::wstring(L"The required setting '") + key + L"' is empty.");
    }

    return value;
}

std::vector<Record> ParseData(const std::wstring& data) {
    std::vector<Record> records;
    size_t pos = 0;
    while (pos < data.size()) {
        size_t end = data.find(kRecordSeparator, pos);
        if (end == std::wstring::npos) {
            end = data.size();
        }

        Record record;
        size_t fieldPos = pos;
        while (fieldPos < end) {
            size_t fieldEnd = data.find(kFieldSeparator, fieldPos);
            if (fieldEnd == std::wstring::npos || fieldEnd > end) {
                fieldEnd = end;
            }

            const std::wstring pair = data.substr(fieldPos, fieldEnd - fieldPos);
            const size_t eq = pair.find(L'=');
            if (eq != std::wstring::npos && eq > 0) {
                record.Set(pair.substr(0, eq), pair.substr(eq + 1));
            }

            fieldPos = fieldEnd + 1;
        }

        records.push_back(std::move(record));
        pos = end + 1;
    }

    return records;
}

std::wstring EncodeData(const std::vector<Record>& records) {
    std::wstring data;
    for (size_t i = 0; i < records.size(); ++i) {
        if (i > 0) {
            data += kRecordSeparator;
        }

        bool first = true;
        for (const auto& pair : records[i].Values()) {
            if (!first) {
                data += kFieldSeparator;
            }

            first = false;
            data += pair.first + L"=" + pair.second;
        }
    }

    return data;
}

void LogInfo(MSIHANDLE h, const std::wstring& message) {
    PMSIHANDLE record = MsiCreateRecord(1);
    MsiRecordSetStringW(record, 0, L"Installo: [1]");
    MsiRecordSetStringW(record, 1, message.c_str());
    MsiProcessMessage(h, INSTALLMESSAGE_INFO, record);
}

void ReportError(MSIHANDLE h, const std::wstring& message) {
    PMSIHANDLE record = MsiCreateRecord(2);
    MsiRecordSetStringW(record, 0, L"Installo error [1]: [2]");
    MsiRecordSetInteger(record, 1, kScheduleErrorCode);
    MsiRecordSetStringW(record, 2, message.c_str());
    MsiProcessMessage(h, static_cast<INSTALLMESSAGE>(INSTALLMESSAGE_ERROR | MB_OK | MB_ICONERROR), record);
    LogInfo(h, L"ERROR: " + message);
}

std::wstring GetProperty(MSIHANDLE h, const wchar_t* name) {
    DWORD length = 0;
    wchar_t empty[1] = {};
    UINT rc = MsiGetPropertyW(h, name, empty, &length);
    if (rc == ERROR_SUCCESS) {
        return L"";
    }

    if (rc != ERROR_MORE_DATA) {
        FailWin32(std::wstring(L"Could not read the property ") + name, rc);
    }

    std::wstring buffer(static_cast<size_t>(length) + 1, L'\0');
    DWORD size = length + 1;
    rc = MsiGetPropertyW(h, name, buffer.data(), &size);
    if (rc != ERROR_SUCCESS) {
        FailWin32(std::wstring(L"Could not read the property ") + name, rc);
    }

    buffer.resize(size);
    return buffer;
}

std::string ToUtf8(const std::wstring& text) {
    if (text.empty()) {
        return {};
    }

    const int size = WideCharToMultiByte(CP_UTF8, 0, text.data(), static_cast<int>(text.size()), nullptr, 0, nullptr, nullptr);
    std::string result(static_cast<size_t>(size), '\0');
    WideCharToMultiByte(CP_UTF8, 0, text.data(), static_cast<int>(text.size()), result.data(), size, nullptr, nullptr);
    return result;
}

std::wstring FromUtf8(const std::string& text) {
    if (text.empty()) {
        return {};
    }

    const int size = MultiByteToWideChar(CP_UTF8, 0, text.data(), static_cast<int>(text.size()), nullptr, 0);
    std::wstring result(static_cast<size_t>(size), L'\0');
    MultiByteToWideChar(CP_UTF8, 0, text.data(), static_cast<int>(text.size()), result.data(), size);
    return result;
}

std::vector<std::wstring> Split(const std::wstring& text, wchar_t separator) {
    std::vector<std::wstring> parts;
    size_t pos = 0;
    while (true) {
        const size_t next = text.find(separator, pos);
        if (next == std::wstring::npos) {
            parts.push_back(text.substr(pos));
            break;
        }

        parts.push_back(text.substr(pos, next - pos));
        pos = next + 1;
    }

    return parts;
}

std::wstring Trim(const std::wstring& text) {
    const wchar_t* whitespace = L" \t\r\n";
    const size_t begin = text.find_first_not_of(whitespace);
    if (begin == std::wstring::npos) {
        return L"";
    }

    return text.substr(begin, text.find_last_not_of(whitespace) - begin + 1);
}

bool EqualsIgnoreCase(const std::wstring& a, const std::wstring& b) {
    return a.size() == b.size() &&
           CompareStringOrdinal(a.c_str(), static_cast<int>(a.size()), b.c_str(), static_cast<int>(b.size()), TRUE) == CSTR_EQUAL;
}

std::string ReadAllBytes(const std::wstring& path) {
    HANDLE file = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE) {
        FailWin32(L"Could not open the file '" + path + L"'", GetLastError());
    }

    std::string bytes;
    char buffer[65536];
    DWORD read = 0;
    DWORD error = ERROR_SUCCESS;
    do {
        if (ReadFile(file, buffer, sizeof(buffer), &read, nullptr) == FALSE) {
            error = GetLastError();
            break;
        }

        bytes.append(buffer, read);
    } while (read > 0);

    CloseHandle(file);
    if (error != ERROR_SUCCESS) {
        FailWin32(L"Could not read the file '" + path + L"'", error);
    }

    return bytes;
}

void WriteAllBytes(const std::wstring& path, const std::string& bytes) {
    HANDLE file = CreateFileW(path.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE) {
        FailWin32(L"Could not write the file '" + path + L"'", GetLastError());
    }

    size_t offset = 0;
    while (offset < bytes.size()) {
        DWORD written = 0;
        const DWORD chunk = static_cast<DWORD>(bytes.size() - offset > 1048576 ? 1048576 : bytes.size() - offset);
        if (WriteFile(file, bytes.data() + offset, chunk, &written, nullptr) == FALSE) {
            const DWORD error = GetLastError();
            CloseHandle(file);
            FailWin32(L"Could not write the file '" + path + L"'", error);
        }

        offset += written;
    }

    CloseHandle(file);
}

ComScope::ComScope() {
    const HRESULT hr = CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
    if (hr == S_OK || hr == S_FALSE) {
        uninitialize_ = true;
    } else if (hr != RPC_E_CHANGED_MODE) {
        FailHr(L"Could not initialise COM", hr);
    }
}

ComScope::~ComScope() {
    if (uninitialize_) {
        CoUninitialize();
    }
}

std::vector<BYTE> LookupAccountSid(const std::wstring& account) {
    if (account.size() > 2 && (account[0] == L'S' || account[0] == L's') && account[1] == L'-') {
        PSID raw = nullptr;
        if (ConvertStringSidToSidW(account.c_str(), &raw) != FALSE) {
            const DWORD length = GetLengthSid(raw);
            std::vector<BYTE> sid(static_cast<BYTE*>(raw), static_cast<BYTE*>(raw) + length);
            LocalFree(raw);
            return sid;
        }
    }

    DWORD sidSize = 0;
    DWORD domainSize = 0;
    SID_NAME_USE use{};
    LookupAccountNameW(nullptr, account.c_str(), nullptr, &sidSize, nullptr, &domainSize, &use);
    if (sidSize == 0) {
        FailWin32(L"The account '" + account + L"' could not be resolved to a SID", GetLastError());
    }

    std::vector<BYTE> sid(sidSize);
    std::wstring domain(domainSize, L'\0');
    if (LookupAccountNameW(nullptr, account.c_str(), sid.data(), &sidSize, domain.data(), &domainSize, &use) == FALSE) {
        FailWin32(L"The account '" + account + L"' could not be resolved to a SID", GetLastError());
    }

    return sid;
}

std::wstring SidToString(const std::vector<BYTE>& sid) {
    LPWSTR text = nullptr;
    if (ConvertSidToStringSidW(const_cast<BYTE*>(sid.data()), &text) == FALSE) {
        FailWin32(L"Could not convert a SID to text", GetLastError());
    }

    std::wstring result = text;
    LocalFree(text);
    return result;
}

namespace journal {

namespace {

std::wstring JournalDirectory() {
    PWSTR common = nullptr;
    const HRESULT hr = SHGetKnownFolderPath(FOLDERID_ProgramFilesCommon, 0, nullptr, &common);
    if (FAILED(hr)) {
        FailHr(L"Could not find the Common Files folder for the rollback journal", hr);
    }

    std::wstring base = common;
    CoTaskMemFree(common);
    const std::wstring parent = base + L"\\Installo";
    const std::wstring dir = parent + L"\\Journal";
    for (const std::wstring* path : {&parent, &dir}) {
        if (CreateDirectoryW(path->c_str(), nullptr) == FALSE && GetLastError() != ERROR_ALREADY_EXISTS) {
            FailWin32(L"Could not create the rollback journal folder '" + *path + L"'", GetLastError());
        }
    }

    return dir;
}

}  // namespace

std::wstring PathFor(const Record& record, const wchar_t* ext) {
    return JournalDirectory() + L"\\" + record.Require(L"Token") + L"." + record.Require(L"Idx") + L"." + ext;
}

bool Exists(const std::wstring& path) {
    return GetFileAttributesW(path.c_str()) != INVALID_FILE_ATTRIBUTES;
}

void Write(const std::wstring& path, const std::string& content) {
    WriteAllBytes(path, content);
}

bool Read(const std::wstring& path, std::string& content) {
    if (!Exists(path)) {
        return false;
    }

    content = ReadAllBytes(path);
    return true;
}

void DeleteToken(const std::wstring& token) {
    if (token.empty() || token.find_first_of(L"\\/*?") != std::wstring::npos) {
        return;
    }

    const std::wstring dir = JournalDirectory();
    WIN32_FIND_DATAW data{};
    HANDLE find = FindFirstFileW((dir + L"\\" + token + L".*").c_str(), &data);
    if (find != INVALID_HANDLE_VALUE) {
        do {
            DeleteFileW((dir + L"\\" + data.cFileName).c_str());
        } while (FindNextFileW(find, &data) != FALSE);
        FindClose(find);
    }

    // Remove the folders again when nothing else lives in them (fails harmlessly when not empty).
    RemoveDirectoryW(dir.c_str());
    const size_t slash = dir.find_last_of(L'\\');
    RemoveDirectoryW(dir.substr(0, slash).c_str());
}

}  // namespace journal

UINT RunSchedule(MSIHANDLE h, const ScheduleSpec& spec) {
    try {
        PMSIHANDLE database = MsiGetActiveDatabase(h);
        if (database == 0) {
            Fail(L"The installer database is not available");
        }

        if (MsiDatabaseIsTablePersistentW(database, spec.table) == MSICONDITION_NONE) {
            LogInfo(h, std::wstring(spec.feature) + L": no table " + spec.table + L" in this package, nothing to schedule.");
            return ERROR_SUCCESS;
        }

        std::wstring sql = L"SELECT ";
        size_t componentIndex = 0;
        for (size_t i = 0; i < spec.columns.size(); ++i) {
            sql += (i > 0 ? L", `" : L"`") + spec.columns[i] + L"`";
            if (spec.columns[i] == L"Component_") {
                componentIndex = i;
            }
        }

        sql += std::wstring(L" FROM `") + spec.table + L"`";

        PMSIHANDLE view;
        UINT rc = MsiDatabaseOpenViewW(database, sql.c_str(), &view);
        if (rc != ERROR_SUCCESS) {
            FailWin32(std::wstring(L"Could not read the table ") + spec.table, rc);
        }

        rc = MsiViewExecute(view, 0);
        if (rc != ERROR_SUCCESS) {
            FailWin32(std::wstring(L"Could not read the table ") + spec.table, rc);
        }

        const std::wstring token = NewToken();
        std::vector<Record> records;
        while (true) {
            PMSIHANDLE row;
            rc = MsiViewFetch(view, &row);
            if (rc == ERROR_NO_MORE_ITEMS) {
                break;
            }

            if (rc != ERROR_SUCCESS) {
                FailWin32(std::wstring(L"Could not read the table ") + spec.table, rc);
            }

            const std::wstring component = FetchString(row, static_cast<unsigned>(componentIndex + 1));
            INSTALLSTATE installed = INSTALLSTATE_UNKNOWN;
            INSTALLSTATE action = INSTALLSTATE_UNKNOWN;
            rc = MsiGetComponentStateW(h, component.c_str(), &installed, &action);
            if (rc != ERROR_SUCCESS) {
                FailWin32(L"The component '" + component + L"' referenced by " + spec.table + L" is not part of the package", rc);
            }

            const wchar_t* op = nullptr;
            if (action == INSTALLSTATE_LOCAL || action == INSTALLSTATE_SOURCE) {
                op = L"install";
            } else if (action == INSTALLSTATE_ABSENT && !spec.installOnly) {
                op = L"remove";
            }

            if (op == nullptr) {
                continue;
            }

            Record record;
            for (size_t i = 0; i < spec.columns.size(); ++i) {
                record.Set(spec.columns[i], FormatField(h, FetchString(row, static_cast<unsigned>(i + 1))));
            }

            record.Set(L"Op", op);
            record.Set(L"Token", token);
            record.Set(L"Idx", std::to_wstring(records.size()));
            records.push_back(std::move(record));
        }

        if (records.empty()) {
            LogInfo(h, std::wstring(spec.feature) + L": no item needs work for the current component states.");
            return ERROR_SUCCESS;
        }

        const std::wstring data = EncodeData(records);
        MsiSetPropertyW(h, spec.execProperty, data.c_str());
        MsiSetPropertyW(h, spec.rollbackProperty, data.c_str());
        AppendCommitToken(h, token);
        LogInfo(h, std::wstring(spec.feature) + L": scheduled " + std::to_wstring(records.size()) + L" item(s).");
        return ERROR_SUCCESS;
    } catch (const Error& e) {
        ReportError(h, std::wstring(spec.feature) + L": " + e.message);
    } catch (const std::exception& e) {
        ReportError(h, std::wstring(spec.feature) + L": unexpected internal error: " + NarrowToWide(e.what()));
    } catch (...) {
        ReportError(h, std::wstring(spec.feature) + L": unexpected internal error.");
    }

    return ERROR_INSTALL_FAILURE;
}

UINT RunExecute(MSIHANDLE h, const wchar_t* feature, RecordHandler apply) {
    try {
        const std::vector<Record> records = ParseData(GetProperty(h, L"CustomActionData"));
        for (const Record& record : records) {
            LogInfo(h, std::wstring(feature) + L": " + record.Get(L"Op") + L" item " + record.Get(L"Idx"));
            apply(h, record);
        }

        return ERROR_SUCCESS;
    } catch (const Error& e) {
        ReportError(h, std::wstring(feature) + L": " + e.message);
    } catch (const std::exception& e) {
        ReportError(h, std::wstring(feature) + L": unexpected internal error: " + NarrowToWide(e.what()));
    } catch (...) {
        ReportError(h, std::wstring(feature) + L": unexpected internal error.");
    }

    return ERROR_INSTALL_FAILURE;
}

UINT RunRollback(MSIHANDLE h, const wchar_t* feature, RecordHandler undo) {
    std::vector<Record> records;
    try {
        records = ParseData(GetProperty(h, L"CustomActionData"));
    } catch (...) {
        LogInfo(h, std::wstring(feature) + L": rollback data could not be read, nothing to undo.");
        return ERROR_SUCCESS;
    }

    // Undo in reverse order. A failing undo step is logged and the next one still runs.
    for (auto it = records.rbegin(); it != records.rend(); ++it) {
        try {
            LogInfo(h, std::wstring(feature) + L": rollback item " + it->Get(L"Idx"));
            undo(h, *it);
        } catch (const Error& e) {
            LogInfo(h, std::wstring(feature) + L": rollback step failed: " + e.message);
        } catch (const std::exception& e) {
            LogInfo(h, std::wstring(feature) + L": rollback step failed: " + NarrowToWide(e.what()));
        } catch (...) {
            LogInfo(h, std::wstring(feature) + L": rollback step failed.");
        }
    }

    return ERROR_SUCCESS;
}

UINT Commit(MSIHANDLE h) {
    try {
        for (const std::wstring& token : Split(GetProperty(h, L"CustomActionData"), L';')) {
            journal::DeleteToken(token);
        }
    } catch (...) {
        LogInfo(h, L"commit: could not clean the rollback journal (ignored).");
    }

    return ERROR_SUCCESS;
}

}  // namespace installo
