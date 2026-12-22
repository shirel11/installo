// Scripts that run as LocalSystem (the "scripts" section of the YAML without impersonate). One immediate scheduler reads the InstalloScript table
// and sets the CustomActionData of every script action; each action is deferred and runs its own script. Which action runs, and when, is decided by
// the sequence table. See pinned.cpp for where the property values come from.
//
// Safety rules:
//  - a property value never adds an argument or a command: it is quoted when it needs to be, and refused when it holds a quote (or, for a .cmd or
//    .bat file, any character cmd.exe interprets). The author's own text is used as written;
//  - as LocalSystem, a program is not started from a folder that ordinary users can change.
#include "common.h"

namespace installo {
namespace scripts {
namespace {

std::wstring Extension(const std::wstring& path) {
    const size_t dot = path.find_last_of(L".\\");
    std::wstring extension = dot == std::wstring::npos || path[dot] != L'.' ? L"" : path.substr(dot);
    for (wchar_t& c : extension) {
        c = static_cast<wchar_t>(towlower(c));
    }

    return extension;
}

size_t TrailingBackslashes(const std::wstring& text) {
    const size_t last = text.find_last_not_of(L'\\');
    return text.size() - (last == std::wstring::npos ? 0 : last + 1);
}

std::wstring Render(const std::vector<Piece>& pieces, bool batch) {
    std::wstring line;
    bool quoted = false;  // inside a quoted part of the author's text
    for (size_t i = 0; i < pieces.size(); ++i) {
        if (!pieces[i].value) {
            const std::wstring& text = pieces[i].text;
            size_t slashes = 0;
            for (const wchar_t c : text) {
                if (c == L'"' && (batch || slashes % 2 == 0)) {
                    quoted = !quoted;
                }

                slashes = c == L'\\' ? slashes + 1 : 0;
            }

            line += text;
            continue;
        }

        std::wstring value = pieces[i].text;
        while (i + 1 < pieces.size() && pieces[i + 1].value) {
            value += pieces[++i].text;
        }

        // The value itself is not shown: it can be a secret.
        if (value.find_first_of(L"\"\r\n") != std::wstring::npos) {
            Fail(L"A property value used in the arguments holds a quotation mark or a line break, which is not allowed.");
        }

        if (batch && value.find_first_of(L"&|<>^%!") != std::wstring::npos) {
            Fail(L"A property value used in the arguments of a .cmd or .bat file holds a character cmd.exe would interpret (& | < > ^ % !). Use a .ps1 or .exe file instead.");
        }

        const bool wrap = !quoted && value.find_first_of(batch ? L" \t,;=" : L" \t") != std::wstring::npos;
        if (!batch) {
            // A backslash right before a quote escapes it (CommandLineToArgvW), so the ones that end up there are doubled.
            const std::wstring next = i + 1 < pieces.size() ? pieces[i + 1].text : L"";
            const size_t after = next.find_first_not_of(L'\\');
            if (wrap || (after != std::wstring::npos && next[after] == L'"')) {
                value.append(TrailingBackslashes(value), L'\\');
            }

            if (wrap) {
                line.append(TrailingBackslashes(line), L'\\');
            }
        }

        line += wrap ? L"\"" + value + L"\"" : value;
    }

    return line;
}

// Reports or logs the failure; ignoreExitCode turns every failure into a log line.
UINT Failed(MSIHANDLE h, const std::wstring& message, bool ignore) {
    if (ignore) {
        LogInfo(h, L"Scripts: " + message + L" (ignored)");
        return ERROR_SUCCESS;
    }

    ReportError(h, L"Scripts: " + message);
    return ERROR_INSTALL_FAILURE;
}

}  // namespace

std::wstring CommandLine(const std::wstring& file, const std::vector<Piece>& arguments, const std::wstring& systemFolder) {
    if (file.find_first_of(L"\"%") != std::wstring::npos) {
        Fail(L"The path '" + file + L"' has a character that is not allowed in the path of a script.");
    }

    const std::wstring extension = Extension(file);
    const bool batch = extension == L".cmd" || extension == L".bat";
    const std::wstring text = Render(arguments, batch);
    const std::wstring tail = text.empty() ? L"" : L" " + text;
    const std::wstring quoted = L"\"" + file + L"\"";
    if (batch) {
        return L"\"" + systemFolder + L"\\cmd.exe\" /d /c \"" + quoted + tail + L"\"";
    }

    if (extension == L".ps1") {
        return L"\"" + systemFolder + L"\\WindowsPowerShell\\v1.0\\powershell.exe\" -NoProfile -NonInteractive -ExecutionPolicy Bypass -File " + quoted + tail;
    }

    if (extension != L".exe") {
        Fail(L"The file '" + file + L"' is not a .ps1, .exe, .cmd or .bat file.");
    }

    return quoted + tail;
}

UINT Schedule(MSIHANDLE h) {
    try {
        PMSIHANDLE database = MsiGetActiveDatabase(h);
        PMSIHANDLE view;
        UINT rc = MsiDatabaseOpenViewW(database, L"SELECT `Script`, `Phase`, `Run`, `Arguments`, `IgnoreExitCode` FROM `InstalloScript`", &view);
        if (rc != ERROR_SUCCESS || (rc = MsiViewExecute(view, 0)) != ERROR_SUCCESS) {
            FailWin32(L"Could not read the table InstalloScript", rc);
        }

        pinned::Scheduler scheduler(h, database);
        while (true) {
            PMSIHANDLE row;
            rc = MsiViewFetch(view, &row);
            if (rc == ERROR_NO_MORE_ITEMS) {
                break;
            }

            if (rc != ERROR_SUCCESS) {
                FailWin32(L"Could not read the table InstalloScript", rc);
            }

            const std::wstring action = internal::FetchString(row, 1);
            const std::wstring phase = internal::FetchString(row, 2);
            Record record = scheduler.NewRecord(phase == L"Uninstall" ? L"remove" : L"install");
            scheduler.Add(record, L"Run", internal::FetchString(row, 3));
            scheduler.Add(record, L"Folder", L"[INSTALLDIR]");
            scheduler.Add(record, L"Arguments", internal::FetchString(row, 4));
            record.Set(L"IgnoreExitCode", internal::FetchString(row, 5));
            rc = MsiSetPropertyW(h, action.c_str(), EncodeData({record}).c_str());
            if (rc != ERROR_SUCCESS) {
                FailWin32(L"Could not pass the script " + action + L" to the install script", rc);
            }
        }

        scheduler.Finish();
        return ERROR_SUCCESS;
    } catch (const Error& e) {
        ReportError(h, L"Scripts: " + e.message);
    } catch (...) {
        ReportError(h, L"Scripts: unexpected internal error.");
    }

    return ERROR_INSTALL_FAILURE;
}

UINT Execute(MSIHANDLE h) {
    bool ignore = false;
    try {
        const std::vector<Record> records = ParseData(GetProperty(h, L"CustomActionData"));
        if (records.size() != 1) {
            Fail(L"The script action has no data. Is the InstalloScheduleScripts action in the sequence?");
        }

        ignore = records[0].Get(L"IgnoreExitCode") == L"Yes";
        const bool system = pinned::RunsAsSystem();
        const Record record = pinned::Resolve(records[0], system);
        const std::wstring file = pinned::JoinPieces(pinned::GetPieces(record, L"Run"));
        std::wstring folder = pinned::JoinPieces(pinned::GetPieces(record, L"Folder"));
        while (folder.size() > 3 && folder.back() == L'\\') {
            folder.pop_back();
        }

        if (system) {
            std::wstring reason = UnprotectedProgramReason(file);
            if (reason.empty() && IsFolderWritableByUsers(folder)) {
                reason = L"the install folder '" + folder + L"' can be changed by ordinary users";
            }

            if (!reason.empty()) {
                const std::wstring message = L"'" + file + L"' is not run as LocalSystem: " + reason + L". Install below Program Files or restrict the folder permissions.";
                if (record.Get(L"Op") == L"remove") {
                    LogInfo(h, L"Scripts: " + message + L" The removal continues without it.");  // the product must stay removable
                    return ERROR_SUCCESS;
                }

                return Failed(h, message, ignore);
            }
        }

        const DWORD code = internal::RunCommand(h, file, CommandLine(file, pinned::GetPieces(record, L"Arguments"), internal::SystemFolder()), folder, INFINITE, nullptr);
        return code == 0 ? ERROR_SUCCESS : Failed(h, L"'" + file + L"' ended with exit code " + std::to_wstring(code) + L".", ignore);
    } catch (const Error& e) {
        return Failed(h, e.message, ignore);
    } catch (...) {
        return Failed(h, L"unexpected internal error.", ignore);
    }
}

}  // namespace scripts
}  // namespace installo
