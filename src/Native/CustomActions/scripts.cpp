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

// A program with an ANSI entry point gets its command line through the ANSI code page, where Windows replaces a character it does not have by a similar
// one: a fullwidth quotation mark becomes a real one and ends the argument. True for such a character.
bool BecomesQuoteOrBackslash(wchar_t c) {
    if (c == 0xFF02 || c == 0xFF3C) {
        return true;  // on nearly every code page; also refused elsewhere, so that a package behaves the same everywhere
    }

    char ansi[8]{};
    return c > 0x7F && WideCharToMultiByte(CP_ACP, 0, &c, 1, ansi, sizeof(ansi), nullptr, nullptr) == 1 && (ansi[0] == '"' || ansi[0] == '\\');
}

std::wstring Render(const std::vector<Piece>& pieces, bool batch) {
    const wchar_t* const separators = batch ? L" \t,;=" : L" \t";
    std::wstring line;
    bool quoted = false;  // inside a quoted part of the author's text
    for (size_t i = 0; i < pieces.size(); ++i) {
        if (!pieces[i].value) {
            const std::wstring& text = pieces[i].text;
            if (!batch && i > 0) {
                // Backslashes right before a quote escape it (CommandLineToArgvW). Those that end up there through a value, or through author text
                // in front of an empty value, are data: they are doubled. The author's own \" keeps its meaning.
                const size_t after = text.find_first_not_of(L'\\');
                if (after != std::wstring::npos && text[after] == L'"') {
                    line.append(TrailingBackslashes(line), L'\\');
                }
            }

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
        for (const wchar_t c : value) {
            if (c == L'"' || c == L'\r' || c == L'\n' || BecomesQuoteOrBackslash(c)) {
                Fail(L"A property value used in the arguments holds a quotation mark (or a character some programs read as one) or a line break, which is not allowed.");
            }
        }

        if (batch && value.find_first_of(L"&|<>^%!") != std::wstring::npos) {
            Fail(L"A property value used in the arguments of a .cmd or .bat file holds a character cmd.exe would interpret (& | < > ^ % !). Use a .ps1 or .exe file instead.");
        }

        // An empty value that is an argument of its own stays one, so the arguments after it do not move.
        const bool starts = line.empty() || wcschr(separators, line.back()) != nullptr;
        const bool ends = i + 1 == pieces.size() || wcschr(separators, pieces[i + 1].text.front()) != nullptr;
        const bool wrap = !quoted && (value.empty() ? starts && ends : value.find_first_of(separators) != std::wstring::npos);
        if (!wrap) {
            line += value;
            continue;
        }

        if (!batch) {
            line.append(TrailingBackslashes(line), L'\\');
            value.append(TrailingBackslashes(value), L'\\');
        }

        line += L"\"" + value + L"\"";
    }

    return line;
}

// First value of a query, or found = false (also when the table does not exist).
std::wstring FirstValue(MSIHANDLE database, const std::wstring& sql, bool& found) {
    PMSIHANDLE view;
    PMSIHANDLE row;
    found = MsiDatabaseOpenViewW(database, sql.c_str(), &view) == ERROR_SUCCESS && MsiViewExecute(view, 0) == ERROR_SUCCESS && MsiViewFetch(view, &row) == ERROR_SUCCESS;
    return found ? internal::FetchString(row, 1) : L"";
}

// Stops a first install before anything is copied or removed when a script of any phase could not run later: a value that cannot be passed (an
// uninstall script would otherwise never work), or a folder in which setup refuses to run a script as LocalSystem.
void CheckFirstInstall(MSIHANDLE h, MSIHANDLE database, const Record& record, const std::wstring& action, const std::wstring& phase, bool packageSetsPermissions) {
    const Record live = pinned::Resolve(record, false);
    const std::wstring file = pinned::JoinPieces(pinned::GetPieces(live, L"Run"));
    try {
        CommandLine(file, pinned::GetPieces(live, L"Arguments"), internal::SystemFolder());
    } catch (const Error& e) {
        Fail(L"The script '" + file + L"' (" + phase + L") cannot run with these settings, so the product is not installed. " + e.message);
    }

    // The permissions of the package itself may close the folder, a failure may be ignored, and a condition may switch the script off.
    if (packageSetsPermissions || record.Get(L"IgnoreExitCode") == L"Yes" || (phase != L"Install" && phase != L"Upgrade") || !installdir::InstallsPerMachine(h)) {
        return;
    }

    bool found = false;
    const std::wstring condition = FirstValue(database, L"SELECT `Condition` FROM `InstallExecuteSequence` WHERE `Action`='" + action + L"'", found);
    if (!found || MsiEvaluateConditionW(h, condition.c_str()) == MSICONDITION_FALSE) {
        return;
    }

    std::wstring reason;
    try {
        reason = UnprotectedTargetReason(file);
    } catch (const Error& e) {
        LogInfo(h, L"Scripts: the install folder could not be checked now, it is checked again before the script runs. " + e.message);
    }

    if (!reason.empty()) {
        Fail(L"The product cannot be installed in this folder: its script '" + file + L"' runs as LocalSystem, and " + reason + L". Choose a folder below Program Files.");
    }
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
        bool packageSetsPermissions = false;
        FirstValue(database, L"SELECT `LockObject` FROM `MsiLockPermissionsEx` WHERE `Table`='CreateFolder'", packageSetsPermissions);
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
            scheduler.Add(record, L"Arguments", internal::FetchString(row, 4));
            record.Set(L"IgnoreExitCode", internal::FetchString(row, 5));
            if (!scheduler.Maintenance()) {
                CheckFirstInstall(h, database, record, action, phase, packageSetsPermissions);
            }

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
    bool remove = false;
    // Whatever keeps a script from starting must not keep the product from being removed. (A script that ran and failed still stops the removal.)
    const auto failed = [&](const std::wstring& message) {
        if (remove) {
            LogInfo(h, L"Scripts: " + message + L" The removal continues without it.");
            return static_cast<UINT>(ERROR_SUCCESS);
        }

        return Failed(h, message, ignore);
    };

    try {
        const std::vector<Record> records = ParseData(GetProperty(h, L"CustomActionData"));
        if (records.size() != 1) {
            Fail(L"The script action has no data. Is the InstalloScheduleScripts action in the sequence?");
        }

        ignore = records[0].Get(L"IgnoreExitCode") == L"Yes";
        remove = records[0].Get(L"Op") == L"remove";
        const bool system = pinned::RunsAsSystem();
        Record request = records[0];
        request.Set(L"InstallFolder", kRefOpen + std::wstring(L"INSTALLDIR") + kRefClose);  // from here, not from the data: the script must be below it
        const Record record = pinned::Resolve(request, system);
        const std::wstring file = pinned::JoinPieces(pinned::GetPieces(record, L"Run"));
        std::wstring folder = record.Get(L"InstallFolder");
        while (folder.size() > 3 && folder.back() == L'\\') {
            folder.pop_back();
        }

        const std::wstring below = folder.empty() || folder.back() == L'\\' ? folder : folder + L"\\";
        if (below.empty() || file.size() <= below.size() || !EqualsIgnoreCase(file.substr(0, below.size()), below) || file.find(L"\\..") != std::wstring::npos) {
            Fail(L"'" + file + L"' is not a file below the install folder.");
        }

        if (system) {
            std::wstring reason = UnprotectedProgramReason(file);
            if (reason.empty() && IsFolderWritableByUsers(folder)) {
                reason = L"the install folder '" + folder + L"' can be changed by ordinary users";
            }

            if (!reason.empty()) {
                return failed(L"'" + file + L"' is not run as LocalSystem: " + reason + L". Install below Program Files or restrict the folder permissions.");
            }
        }

        const DWORD code = internal::RunCommand(h, file, CommandLine(file, pinned::GetPieces(record, L"Arguments"), internal::SystemFolder()), folder, INFINITE, nullptr);
        return code == 0 ? ERROR_SUCCESS : Failed(h, L"'" + file + L"' ended with exit code " + std::to_wstring(code) + L".", ignore);
    } catch (const Error& e) {
        return failed(e.message);
    } catch (...) {
        return failed(L"unexpected internal error.");
    }
}

}  // namespace scripts
}  // namespace installo
