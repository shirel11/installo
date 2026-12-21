// Checks at install start (the "checks" section of the YAML): an immediate custom action that runs every check again with the final
// property values, also in a silent install and with the classic UI. An error check that fails stops the install with its message; a warning
// check only writes its message to the log. The checks themselves are the shared engine (../Shared/CheckEngine.cpp), the one the embedded UI
// uses when the user presses Next. Nothing is changed on the machine.
#include "common.h"

#include "../Shared/CheckEngine.h"

#include <algorithm>
#include <cwctype>
#include <memory>
#include <string>
#include <vector>

namespace installo {
namespace {

struct Row {
    int position = 0;
    std::wstring id, kind, value, expected, pattern, paths, number, expect, severity, message, condition, flow, binary, arguments;
};

std::wstring Fetch(MSIHANDLE row, unsigned column) {
    DWORD size = 0;
    wchar_t none[1] = {};
    UINT rc = MsiRecordGetStringW(row, column, none, &size);
    if (rc != ERROR_MORE_DATA && rc != ERROR_SUCCESS) {
        return L"";
    }

    std::wstring text(size + 1, L'\0');
    size = static_cast<DWORD>(text.size());
    if (MsiRecordGetStringW(row, column, text.data(), &size) != ERROR_SUCCESS) {
        return L"";
    }

    text.resize(size);
    return text;
}

// Expands [PROPERTY] references with the live values of the running install.
std::wstring Format(MSIHANDLE h, const std::wstring& text) {
    if (text.find(L'[') == std::wstring::npos) {
        return text;
    }

    PMSIHANDLE record = MsiCreateRecord(1);
    MsiRecordSetStringW(record, 0, text.c_str());
    DWORD size = 0;
    wchar_t none[1] = {};
    UINT rc = MsiFormatRecordW(h, record, none, &size);
    if (rc != ERROR_MORE_DATA && rc != ERROR_SUCCESS) {
        return text;
    }

    std::wstring out(size + 1, L'\0');
    size = static_cast<DWORD>(out.size());
    if (MsiFormatRecordW(h, record, out.data(), &size) != ERROR_SUCCESS) {
        return text;
    }

    out.resize(size);
    return out;
}

std::string ReadBinaryStream(MSIHANDLE database, const std::wstring& name) {
    if (!IsPropertyName(name)) {
        Fail(L"The check script name '" + name + L"' is not valid.");
    }

    PMSIHANDLE view;
    UINT rc = MsiDatabaseOpenViewW(database, (L"SELECT `Data` FROM `Binary` WHERE `Name`='" + name + L"'").c_str(), &view);
    if (rc == ERROR_SUCCESS) {
        rc = MsiViewExecute(view, 0);
    }

    PMSIHANDLE row;
    if (rc == ERROR_SUCCESS) {
        rc = MsiViewFetch(view, &row);
    }

    if (rc != ERROR_SUCCESS) {
        FailWin32(L"The check script '" + name + L"' is missing from the package", rc);
    }

    std::string bytes;
    std::vector<char> buffer(16 * 1024);
    while (true) {
        DWORD size = static_cast<DWORD>(buffer.size());
        rc = MsiRecordReadStream(row, 1, buffer.data(), &size);
        if (rc != ERROR_SUCCESS) {
            FailWin32(L"Could not read the check script '" + name + L"'", rc);
        }

        if (size == 0) {
            break;
        }

        bytes.append(buffer.data(), size);
        if (bytes.size() > 128 * 1024) {
            Fail(L"The check script '" + name + L"' is too large.");
        }
    }

    return bytes;
}

// The script goes to a new file in the temp folder of the installing user (the check runs as that user), removed after the run.
class TempScript {
public:
    explicit TempScript(const std::string& bytes) {
        wchar_t dir[MAX_PATH + 2] = {};
        const DWORD n = GetTempPathW(MAX_PATH, dir);
        if (n == 0 || n > MAX_PATH) {
            Fail(L"No temp folder for the check script.");
        }

        for (int attempt = 0; attempt < 8 && path_.empty(); ++attempt) {
            const std::wstring candidate = std::wstring(dir) + L"installo-check-" + std::to_wstring(GetCurrentProcessId()) + L"-" +
                                           std::to_wstring(GetTickCount64() + static_cast<unsigned>(attempt)) + L".ps1";
            HANDLE file = CreateFileW(candidate.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_NEW, FILE_ATTRIBUTE_TEMPORARY, nullptr);
            if (file == INVALID_HANDLE_VALUE) {
                continue;
            }

            DWORD written = 0;
            const bool ok = bytes.empty() || WriteFile(file, bytes.data(), static_cast<DWORD>(bytes.size()), &written, nullptr);
            CloseHandle(file);
            if (!ok) {
                DeleteFileW(candidate.c_str());
                continue;
            }

            path_ = candidate;
        }

        if (path_.empty()) {
            Fail(L"The check script could not be written to the temp folder.");
        }
    }

    ~TempScript() {
        if (!path_.empty()) {
            DeleteFileW(path_.c_str());
        }
    }

    TempScript(const TempScript&) = delete;
    TempScript& operator=(const TempScript&) = delete;
    const std::wstring& Path() const { return path_; }

private:
    std::wstring path_;
};

std::vector<std::wstring> SplitArguments(MSIHANDLE h, const std::wstring& tpl) {
    std::vector<std::wstring> out;
    size_t pos = 0;
    while (pos < tpl.size()) {
        while (pos < tpl.size() && iswspace(tpl[pos])) {
            ++pos;
        }

        size_t end = pos;
        while (end < tpl.size() && !iswspace(tpl[end])) {
            ++end;
        }

        if (end > pos) {
            out.push_back(Format(h, tpl.substr(pos, end - pos)));
        }

        pos = end;
    }

    return out;
}

}  // namespace

UINT RunChecks(MSIHANDLE h) {
    try {
        PMSIHANDLE database = MsiGetActiveDatabase(h);
        if (database == 0 || MsiDatabaseIsTablePersistentW(database, L"InstalloCheck") == MSICONDITION_NONE) {
            LogInfo(h, L"Checks: no checks in this package.");
            return ERROR_SUCCESS;
        }

        PMSIHANDLE view;
        UINT rc = MsiDatabaseOpenViewW(database,
            L"SELECT `Check`, `Position`, `Kind`, `Value`, `Expected`, `Pattern`, `Paths`, `Number`, `Expect`, `Severity`, `Message`, `Condition`, `Flow`, `Binary`, `Arguments` FROM `InstalloCheck`",
            &view);
        if (rc == ERROR_SUCCESS) {
            rc = MsiViewExecute(view, 0);
        }

        if (rc != ERROR_SUCCESS) {
            FailWin32(L"Could not read the table InstalloCheck", rc);
        }

        std::vector<Row> rows;
        while (true) {
            PMSIHANDLE record;
            rc = MsiViewFetch(view, &record);
            if (rc == ERROR_NO_MORE_ITEMS) {
                break;
            }

            if (rc != ERROR_SUCCESS) {
                FailWin32(L"Could not read the table InstalloCheck", rc);
            }

            Row r;
            r.id = Fetch(record, 1);
            r.position = _wtoi(Fetch(record, 2).c_str());
            r.kind = Fetch(record, 3);
            r.value = Fetch(record, 4);
            r.expected = Fetch(record, 5);
            r.pattern = Fetch(record, 6);
            r.paths = Fetch(record, 7);
            r.number = Fetch(record, 8);
            r.expect = Fetch(record, 9);
            r.severity = Fetch(record, 10);
            r.message = Fetch(record, 11);
            r.condition = Fetch(record, 12);
            r.flow = Fetch(record, 13);
            r.binary = Fetch(record, 14);
            r.arguments = Fetch(record, 15);
            rows.push_back(std::move(r));
        }

        std::sort(rows.begin(), rows.end(), [](const Row& a, const Row& b) { return a.position < b.position; });
        const bool upgrading = !GetProperty(h, L"INSTALLO_OLDER_FOUND").empty();
        int failedWarnings = 0;
        for (const Row& r : rows) {
            if ((r.flow == L"install" && upgrading) || (r.flow == L"upgrade" && !upgrading)) {
                continue;  // the page of the check is not shown in this kind of setup
            }

            if (!r.condition.empty() && MsiEvaluateConditionW(h, r.condition.c_str()) != MSICONDITION_TRUE) {
                continue;
            }

            installo_checks::Check check;
            if (!installo_checks::KindFromName(r.kind, check.kind)) {
                Fail(L"Unknown check kind '" + r.kind + L"'.");
            }

            check.value = Format(h, r.value);
            check.expect = r.expect != L"No";
            check.number = _wtoi64(r.number.c_str());
            check.text = check.kind == installo_checks::Kind::Matches ? r.pattern : Format(h, r.expected);
            for (const std::wstring& p : Split(r.paths, L'\n')) {
                const std::wstring t = Trim(p);
                if (!t.empty()) {
                    check.paths.push_back(t);
                }
            }

            std::unique_ptr<TempScript> script;
            if (check.kind == installo_checks::Kind::Script) {
                script = std::make_unique<TempScript>(ReadBinaryStream(database, r.binary));
                check.script = script->Path();
                check.arguments = SplitArguments(h, r.arguments);
            }

            const installo_checks::Outcome outcome = installo_checks::Evaluate(check);
            if (outcome.passed) {
                LogInfo(h, L"Check " + r.id + L" (" + r.kind + L") passed.");
                continue;
            }

            std::wstring message = Format(h, r.message);
            if (check.kind == installo_checks::Kind::Script && !outcome.detail.empty()) {
                message = outcome.detail;
            }

            if (r.severity == L"Warning") {
                ++failedWarnings;
                LogInfo(h, L"Check " + r.id + L" (" + r.kind + L") warning: " + message);
                continue;
            }

            LogInfo(h, L"Check " + r.id + L" (" + r.kind + L") failed: " + message);
            ReportError(h, message);
            return ERROR_INSTALL_FAILURE;
        }

        if (failedWarnings > 0) {
            LogInfo(h, L"Checks: " + std::to_wstring(failedWarnings) + L" warning(s) ignored; warnings never stop an install.");
        }

        return ERROR_SUCCESS;
    } catch (const Error& e) {
        ReportError(h, e.message);
        return ERROR_INSTALL_FAILURE;
    } catch (const std::exception&) {
        ReportError(h, L"Checks: unexpected error.");
        return ERROR_INSTALL_FAILURE;
    }
}

}  // namespace installo
