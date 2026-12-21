// SQL Server scripts through ODBC (sql.h, sqlext.h, odbc32.lib). Nothing is started as a process and no command line is built.
// Table InstalloSql: Sql, Component_, Position, Connection, Server, Database, Auth (Windows|Sql), User, PasswordProperty, Encrypt, TrustServerCertificate,
// CreateDatabase, When ("install,uninstall,repair"), ContinueOnError, Binary, File, Name, RollbackBinary, Version, VersionTable, IfDatabaseExists.
// One row per script, with the settings of its connection.
//   Server, Database and User may hold [PROPERTY] references (expanded at install time, from the values saved at first install when the product is
//   repaired or removed). The script is the stream of the Binary table row named in Binary (read by the scheduler and carried as "Script"), or the
//   installed file in File (read by the deferred action through a verified handle, refused in a folder that ordinary users can write to).
// Two schedulers read the table: Sql (install and repair scripts, after InstallFiles) and SqlRemove (uninstall scripts, before RemoveFiles). Each record
// carries "Phase" (install, repair, uninstall, upgrade) and only scripts whose When includes the phase are kept. Scripts run in Position order.
// Password: the table names a hidden property in PasswordProperty. The scheduler reads its value (in every phase, because the password is never saved) and
// hands it to the deferred action as "Secret". It is never logged, never saved, and not part of the rollback data (neither is the script text).
// Driver: "ODBC Driver 18 for SQL Server", then 17, then the old "SQL Server" driver (which cannot enforce encryption, so it is only used when Encrypt is No).
// The chosen driver is written to the log. The connection string, the batches and the password are never logged; SQL errors are logged with the SQL state.
// Version: a script with a Version runs once per version. The table VersionTable (schema.name, created when missing) records Name and Version after the
// script succeeded; when the pair is already there the script is skipped. IfDatabaseExists: the script is skipped when the database does not exist.
// Rollback: a script cannot be undone by itself. RollbackBinary names the embedded rollback script: it is carried in the rollback data as "RollbackScript"
// and run (best effort, every batch) when the install fails after the script started; then its version row is deleted. A database created for the
// install (CreateDatabase) is dropped again on rollback only when this install created it and the password is known (Windows login, or a SQL login whose
// script has a rollback script: only then the rollback data carries the password). Uninstall never drops a database.
// Journal: line 1 of <token>.<idx>.state is "created" when the install created the database; <token>.<idx>.ran exists once the script started.
#include "common.h"

#include <sql.h>
#include <sqlext.h>

#include <algorithm>
#include <cstdlib>

#pragma comment(lib, "odbc32.lib")

namespace installo {
namespace sql {

namespace {

constexpr size_t kMaxScriptBytes = 16 * 1024 * 1024;

bool IsYes(const std::wstring& value) { return EqualsIgnoreCase(value, L"Yes"); }

// ---------------------------------------------------------------- script text

bool IsBlank(const std::wstring& text) {
    return std::all_of(text.begin(), text.end(), [](wchar_t c) { return c == L' ' || c == L'\t' || c == L'\r' || c == L'\n' || c == 0xFEFF; });
}

// Lexer state that carries from one line to the next.
struct LexState {
    int blockDepth = 0;
    bool inString = false;
    bool inBracket = false;
    bool inQuoted = false;

    bool Clear() const { return blockDepth == 0 && !inString && !inBracket && !inQuoted; }
};

void Scan(const std::wstring& line, LexState& state) {
    for (size_t i = 0; i < line.size(); ++i) {
        const wchar_t c = line[i];
        const wchar_t next = i + 1 < line.size() ? line[i + 1] : L'\0';
        if (state.blockDepth > 0) {
            if (c == L'*' && next == L'/') {
                --state.blockDepth;
                ++i;
            } else if (c == L'/' && next == L'*') {
                ++state.blockDepth;
                ++i;
            }

            continue;
        }

        if (state.inString || state.inBracket || state.inQuoted) {
            const wchar_t closer = state.inString ? L'\'' : (state.inBracket ? L']' : L'"');
            if (c == closer) {
                if (next == closer) {
                    ++i;
                } else {
                    state.inString = state.inBracket = state.inQuoted = false;
                }
            }

            continue;
        }

        if (c == L'-' && next == L'-') {
            return;  // the rest of the line is a comment
        }

        if (c == L'/' && next == L'*') {
            state.blockDepth = 1;
            ++i;
        } else if (c == L'\'') {
            state.inString = true;
        } else if (c == L'[') {
            state.inBracket = true;
        } else if (c == L'"') {
            state.inQuoted = true;
        }
    }
}

// 0 when the line is not a batch separator, else the repeat count: 1 for "GO", n for "GO n" (like sqlcmd). Fails on "GO 0" or a count above 100000.
unsigned GoCount(const std::wstring& line) {
    size_t begin = 0;
    size_t end = line.size();
    while (begin < end && (line[begin] == L' ' || line[begin] == L'\t' || line[begin] == 0xFEFF)) {
        ++begin;
    }

    while (end > begin && (line[end - 1] == L' ' || line[end - 1] == L'\t')) {
        --end;
    }

    if (end - begin < 2 || !(line[begin] == L'G' || line[begin] == L'g') || !(line[begin + 1] == L'O' || line[begin + 1] == L'o')) {
        return 0;
    }

    if (end - begin == 2) {
        return 1;
    }

    size_t digits = begin + 2;
    if (line[digits] != L' ' && line[digits] != L'\t') {
        return 0;  // GOTO, GOOD ...
    }

    while (line[digits] == L' ' || line[digits] == L'\t') {
        ++digits;
    }

    unsigned long long count = 0;
    for (size_t i = digits; i < end; ++i) {
        if (line[i] < L'0' || line[i] > L'9') {
            return 0;  // not "GO <number>": ordinary text, the server reports it
        }

        count = count * 10 + static_cast<unsigned>(line[i] - L'0');
        if (count > 100000) {
            Fail(L"A 'GO n' line repeats a batch more than 100000 times.");
        }
    }

    if (count == 0) {
        Fail(L"A 'GO 0' line does not run its batch; use a count of 1 or more.");
    }

    return static_cast<unsigned>(count);
}

}  // namespace

std::vector<Batch> SplitBatches(const std::wstring& script) {
    std::vector<Batch> batches;
    std::wstring current;
    LexState state;
    size_t pos = 0;
    const auto flush = [&](unsigned count) {
        if (!IsBlank(current)) {
            batches.push_back({current, count});
        }

        current.clear();
    };

    while (pos < script.size()) {
        size_t end = script.find_first_of(L"\r\n", pos);
        if (end == std::wstring::npos) {
            end = script.size();
        }

        size_t next = end;
        if (next < script.size()) {
            next += (script[next] == L'\r' && next + 1 < script.size() && script[next + 1] == L'\n') ? 2 : 1;
        }

        const std::wstring line = script.substr(pos, end - pos);
        const unsigned count = state.Clear() ? GoCount(line) : 0;
        if (count > 0) {
            flush(count);
        } else {
            current += script.substr(pos, next - pos);
            Scan(line, state);
        }

        pos = next;
    }

    flush(1);
    return batches;
}

std::wstring DecodeScript(const std::string& bytes) {
    if (bytes.size() > kMaxScriptBytes) {
        Fail(L"The SQL script is larger than 16 MB.");
    }

    const auto byteAt = [&](size_t i) { return static_cast<unsigned char>(bytes[i]); };
    if (bytes.size() >= 2 && ((byteAt(0) == 0xFF && byteAt(1) == 0xFE) || (byteAt(0) == 0xFE && byteAt(1) == 0xFF))) {
        const bool bigEndian = byteAt(0) == 0xFE;
        std::wstring text;
        for (size_t i = 2; i + 1 < bytes.size(); i += 2) {
            text += static_cast<wchar_t>(bigEndian ? (byteAt(i) << 8) | byteAt(i + 1) : (byteAt(i + 1) << 8) | byteAt(i));
        }

        return text;
    }

    size_t start = 0;
    if (bytes.size() >= 3 && byteAt(0) == 0xEF && byteAt(1) == 0xBB && byteAt(2) == 0xBF) {
        start = 3;
    }

    if (start == bytes.size()) {
        return {};
    }

    const char* data = bytes.data() + start;
    const int length = static_cast<int>(bytes.size() - start);
    UINT codePage = CP_UTF8;
    DWORD flags = MB_ERR_INVALID_CHARS;
    int size = MultiByteToWideChar(codePage, flags, data, length, nullptr, 0);
    if (size == 0) {
        codePage = CP_ACP;  // not valid UTF-8: an ANSI file
        flags = 0;
        size = MultiByteToWideChar(codePage, flags, data, length, nullptr, 0);
        if (size == 0) {
            FailWin32(L"The SQL script could not be converted to text", GetLastError());
        }
    }

    std::wstring result(static_cast<size_t>(size), L'\0');
    MultiByteToWideChar(codePage, flags, data, length, result.data(), size);
    return result;
}

bool WhenIncludes(const std::wstring& when, const std::wstring& phase) {
    for (const std::wstring& part : Split(when, L',')) {
        if (EqualsIgnoreCase(Trim(part), phase)) {
            return true;
        }
    }

    return false;
}

std::wstring ChooseDriver(const std::vector<std::wstring>& installed) {
    for (const wchar_t* wanted : {L"ODBC Driver 18 for SQL Server", L"ODBC Driver 17 for SQL Server", L"SQL Server"}) {
        for (const std::wstring& name : installed) {
            if (EqualsIgnoreCase(name, wanted)) {
                return wanted;
            }
        }
    }

    return L"";
}

namespace {

bool IsLegacyDriver(const std::wstring& driver) { return EqualsIgnoreCase(driver, L"SQL Server"); }

// Value of a connection string attribute: in braces, a closing brace is doubled.
std::wstring Brace(const std::wstring& value) {
    std::wstring result = L"{";
    for (const wchar_t c : value) {
        result += c;
        if (c == L'}') {
            result += L'}';
        }
    }

    return result + L"}";
}

}  // namespace

std::wstring ConnectionString(const Record& record, const std::wstring& driver, const std::wstring& database, bool includeSecret) {
    std::wstring text = L"Driver=" + Brace(driver) + L";Server=" + Brace(record.Require(L"Server")) + L";Database=" + Brace(database) + L";APP=Installo;";
    if (!IsLegacyDriver(driver)) {
        text += std::wstring(L"Encrypt=") + (IsYes(record.Get(L"Encrypt")) ? L"yes" : L"no") + L";TrustServerCertificate=" +
                (IsYes(record.Get(L"TrustServerCertificate")) ? L"yes" : L"no") + L";";
    }

    if (EqualsIgnoreCase(record.Get(L"Auth"), L"Sql")) {
        text += L"UID=" + Brace(record.Require(L"User")) + L";";
        if (includeSecret && record.Has(L"Secret")) {
            text += L"PWD=" + Brace(record.Get(L"Secret")) + L";";
        }
    } else {
        text += L"Trusted_Connection=Yes;";
    }

    return text;
}

std::vector<Record> FilterAndOrder(const std::vector<Record>& records) {
    std::vector<Record> saves;
    std::vector<Record> items;
    for (const Record& record : records) {
        if (record.Get(L"Op") == L"save") {
            saves.push_back(record);
        } else if (WhenIncludes(record.Get(L"When"), record.Get(L"Phase"))) {
            items.push_back(record);
        }
    }

    std::stable_sort(items.begin(), items.end(), [](const Record& a, const Record& b) {
        return std::wcstoul(a.Get(L"Position").c_str(), nullptr, 10) < std::wcstoul(b.Get(L"Position").c_str(), nullptr, 10);
    });
    saves.insert(saves.end(), items.begin(), items.end());
    return saves;
}

std::vector<Record> StripForRollback(const std::vector<Record>& records) {
    std::vector<Record> clean;
    for (const Record& record : records) {
        // The password is needed by a rollback script, and only then kept.
        const bool keepSecret = !record.Get(L"RollbackScript").empty();
        Record copy;
        for (const auto& pair : record.Values()) {
            if (pair.first != L"Script" && pair.first != L"Password" && (pair.first != L"Secret" || keepSecret)) {
                copy.Set(pair.first, pair.second);
            }
        }

        clean.push_back(std::move(copy));
    }

    return clean;
}

// ---------------------------------------------------------------- ODBC

namespace {

// "[SQLSTATE 42000] (native 156) message" for every diagnostic record of the handle, joined with a space.
std::wstring Diagnostics(SQLSMALLINT type, SQLHANDLE handle) {
    std::wstring text;
    for (SQLSMALLINT i = 1;; ++i) {
        SQLWCHAR state[6] = {};
        SQLWCHAR message[1024] = {};
        SQLINTEGER native = 0;
        SQLSMALLINT length = 0;
        const SQLRETURN rc = SQLGetDiagRecW(type, handle, i, state, &native, message, static_cast<SQLSMALLINT>(sizeof(message) / sizeof(message[0])), &length);
        if (!SQL_SUCCEEDED(rc)) {
            break;
        }

        if (!text.empty()) {
            text += L" ";
        }

        text += L"[SQLSTATE " + std::wstring(reinterpret_cast<wchar_t*>(state)) + L"] (native " + std::to_wstring(native) + L") " +
                std::wstring(reinterpret_cast<wchar_t*>(message));
    }

    return text.empty() ? L"(the driver gave no details)" : text;
}

class OdbcConnection {
public:
    OdbcConnection() {
        if (!SQL_SUCCEEDED(SQLAllocHandle(SQL_HANDLE_ENV, SQL_NULL_HANDLE, &env_))) {
            Fail(L"Could not start ODBC (the ODBC driver manager is not available).");
        }

        SQLSetEnvAttr(env_, SQL_ATTR_ODBC_VERSION, reinterpret_cast<SQLPOINTER>(static_cast<SQLULEN>(SQL_OV_ODBC3)), 0);
        if (!SQL_SUCCEEDED(SQLAllocHandle(SQL_HANDLE_DBC, env_, &dbc_))) {
            const std::wstring why = Diagnostics(SQL_HANDLE_ENV, env_);
            Release();
            Fail(L"Could not allocate an ODBC connection: " + why);
        }

        SQLSetConnectAttr(dbc_, SQL_ATTR_LOGIN_TIMEOUT, reinterpret_cast<SQLPOINTER>(static_cast<SQLULEN>(30)), 0);
    }

    ~OdbcConnection() { Release(); }
    OdbcConnection(const OdbcConnection&) = delete;
    OdbcConnection& operator=(const OdbcConnection&) = delete;

    // Names of the installed ODBC drivers (of the bitness of this DLL).
    std::vector<std::wstring> Drivers() const {
        std::vector<std::wstring> names;
        SQLUSMALLINT direction = SQL_FETCH_FIRST;
        while (true) {
            SQLWCHAR name[256] = {};
            SQLWCHAR attributes[1024] = {};
            SQLSMALLINT nameLength = 0;
            SQLSMALLINT attributesLength = 0;
            const SQLRETURN rc = SQLDriversW(env_, direction, name, static_cast<SQLSMALLINT>(sizeof(name) / sizeof(name[0])), &nameLength, attributes,
                                             static_cast<SQLSMALLINT>(sizeof(attributes) / sizeof(attributes[0])), &attributesLength);
            if (!SQL_SUCCEEDED(rc)) {
                break;
            }

            names.emplace_back(reinterpret_cast<wchar_t*>(name));
            direction = SQL_FETCH_NEXT;
        }

        return names;
    }

    void Connect(const std::wstring& connectionString) {
        SQLWCHAR out[1024] = {};
        SQLSMALLINT outLength = 0;
        const SQLRETURN rc = SQLDriverConnectW(dbc_, nullptr, const_cast<SQLWCHAR*>(reinterpret_cast<const SQLWCHAR*>(connectionString.c_str())), SQL_NTS, out,
                                               static_cast<SQLSMALLINT>(sizeof(out) / sizeof(out[0])), &outLength, SQL_DRIVER_NOPROMPT);
        if (!SQL_SUCCEEDED(rc)) {
            Fail(L"Could not connect to the SQL Server: " + Diagnostics(SQL_HANDLE_DBC, dbc_));
        }

        connected_ = true;
    }

    // Runs one batch. On a SQL error returns false and sets error (SQL state and message). Messages (PRINT output and the like) are added to info.
    bool Execute(const std::wstring& batch, std::wstring& error, std::vector<std::wstring>& info) {
        SQLHSTMT statement = SQL_NULL_HSTMT;
        if (!SQL_SUCCEEDED(SQLAllocHandle(SQL_HANDLE_STMT, dbc_, &statement))) {
            error = Diagnostics(SQL_HANDLE_DBC, dbc_);
            return false;
        }

        bool ok = true;
        SQLRETURN rc = SQLExecDirectW(statement, const_cast<SQLWCHAR*>(reinterpret_cast<const SQLWCHAR*>(batch.c_str())), SQL_NTS);
        while (true) {
            if (rc == SQL_ERROR || rc == SQL_INVALID_HANDLE) {
                error = Diagnostics(SQL_HANDLE_STMT, statement);
                ok = false;
                break;
            }

            if (rc == SQL_SUCCESS_WITH_INFO) {
                info.push_back(Diagnostics(SQL_HANDLE_STMT, statement));
            }

            // A batch can hold several statements; an error in a later one only shows up here.
            rc = SQLMoreResults(statement);
            if (rc == SQL_NO_DATA) {
                break;
            }
        }

        SQLFreeHandle(SQL_HANDLE_STMT, statement);
        return ok;
    }

    // True when the first column of the first row is not NULL (for example SELECT DB_ID(...)).
    bool HasValue(const std::wstring& query) {
        SQLHSTMT statement = SQL_NULL_HSTMT;
        if (!SQL_SUCCEEDED(SQLAllocHandle(SQL_HANDLE_STMT, dbc_, &statement))) {
            Fail(L"Could not run a query: " + Diagnostics(SQL_HANDLE_DBC, dbc_));
        }

        bool found = false;
        std::wstring error;
        SQLRETURN rc = SQLExecDirectW(statement, const_cast<SQLWCHAR*>(reinterpret_cast<const SQLWCHAR*>(query.c_str())), SQL_NTS);
        if (!SQL_SUCCEEDED(rc)) {
            error = Diagnostics(SQL_HANDLE_STMT, statement);
        } else if (SQL_SUCCEEDED(SQLFetch(statement))) {
            SQLINTEGER value = 0;
            SQLLEN indicator = 0;
            found = SQL_SUCCEEDED(SQLGetData(statement, 1, SQL_C_SLONG, &value, 0, &indicator)) && indicator != SQL_NULL_DATA;
        }

        SQLFreeHandle(SQL_HANDLE_STMT, statement);
        if (!error.empty()) {
            Fail(L"A query failed: " + error);
        }

        return found;
    }

private:
    void Release() {
        if (dbc_ != SQL_NULL_HDBC) {
            if (connected_) {
                SQLDisconnect(dbc_);
            }

            SQLFreeHandle(SQL_HANDLE_DBC, dbc_);
            dbc_ = SQL_NULL_HDBC;
        }

        if (env_ != SQL_NULL_HENV) {
            SQLFreeHandle(SQL_HANDLE_ENV, env_);
            env_ = SQL_NULL_HENV;
        }
    }

    SQLHENV env_ = SQL_NULL_HENV;
    SQLHDBC dbc_ = SQL_NULL_HDBC;
    bool connected_ = false;
};

std::wstring EscapeLiteral(const std::wstring& text) {
    std::wstring result;
    for (const wchar_t c : text) {
        result += c;
        if (c == L'\'') {
            result += c;
        }
    }

    return result;
}

std::wstring EscapeIdentifier(const std::wstring& text) {
    std::wstring result;
    for (const wchar_t c : text) {
        result += c;
        if (c == L']') {
            result += c;
        }
    }

    return result;
}

void CheckDatabaseName(const std::wstring& name) {
    if (name.empty() || name.size() > 128 || !IsSafeText(name)) {
        Fail(L"The database name is empty, longer than 128 characters or contains a control character.");
    }
}

}  // namespace

std::wstring QuotedVersionTable(const std::wstring& table) {
    const std::vector<std::wstring> parts = Split(table.empty() ? L"dbo.InstalloScriptVersions" : table, L'.');
    std::wstring result;
    for (const std::wstring& part : parts) {
        bool ok = !part.empty() && part.size() <= 128 && !(part[0] >= L'0' && part[0] <= L'9');
        for (const wchar_t c : part) {
            ok = ok && ((c >= L'A' && c <= L'Z') || (c >= L'a' && c <= L'z') || (c >= L'0' && c <= L'9') || c == L'_');
        }

        if (!ok || parts.size() > 2) {
            Fail(L"The version table '" + table + L"' is not 'name' or 'schema.name' made of letters, digits and '_'.");
        }

        result += (result.empty() ? L"[" : L".[") + part + L"]";
    }

    return result;
}

namespace {

// Opens a connection to the database (or to master when database is "master"), choosing the driver. Logs the driver.
void Open(MSIHANDLE h, OdbcConnection& connection, const Record& r, const std::wstring& database) {
    const std::wstring driver = ChooseDriver(connection.Drivers());
    if (driver.empty()) {
        Fail(L"No ODBC driver for SQL Server is installed. Install \"ODBC Driver 18 for SQL Server\" (msodbcsql.msi) first. Only drivers of the same bitness as this installer are found.");
    }

    if (IsLegacyDriver(driver) && IsYes(r.Get(L"Encrypt"))) {
        Fail(L"Only the old ODBC driver \"SQL Server\" is installed, and it cannot enforce an encrypted connection. Install \"ODBC Driver 18 for SQL Server\", or set encrypt: false for the connection.");
    }

    if (EqualsIgnoreCase(r.Get(L"Auth"), L"Sql") && !r.Has(L"Secret")) {
        Fail(L"The SQL login password is not available.");
    }

    LogInfo(h, L"Sql: ODBC driver '" + driver + L"', server '" + r.Get(L"Server") + L"', database '" + database + L"', " +
                   (EqualsIgnoreCase(r.Get(L"Auth"), L"Sql") ? L"SQL login." : L"Windows authentication."));
    connection.Connect(ConnectionString(r, driver, database, true));
}

std::wstring ScriptText(const Record& r) {
    if (r.Has(L"Script") && !r.Get(L"Script").empty()) {
        return r.Get(L"Script");
    }

    const std::wstring file = r.Get(L"File");
    if (file.empty()) {
        Fail(L"The script '" + r.Get(L"Name") + L"' has neither an embedded text nor an installed file.");
    }

    // An installed script is read through a verified handle and refused in a folder that users can write to (the action runs as SYSTEM).
    const std::wstring text = DecodeScript(VerifiedFile::Open(file).ReadAll());
    if (text.find(kRefOpen) != std::wstring::npos || text.find(kRefClose) != std::wstring::npos || !IsSafeText(text)) {
        Fail(L"The script '" + r.Get(L"Name") + L"' contains a control character or U+E000 or U+E001.");
    }

    return text;
}

// Runs the batches in order, each as often as its GO count says. Returns the number of failures that keepGoing ignored; fails otherwise.
int RunBatches(MSIHANDLE h, OdbcConnection& connection, const std::vector<Batch>& batches, const std::wstring& label, bool keepGoing) {
    int failed = 0;
    for (size_t i = 0; i < batches.size(); ++i) {
        for (unsigned run = 0; run < batches[i].count; ++run) {
            std::wstring error;
            std::vector<std::wstring> info;
            const bool ok = connection.Execute(batches[i].text, error, info);
            for (const std::wstring& message : info) {
                LogInfo(h, L"Sql: " + message.substr(0, 1000));
            }

            if (ok) {
                continue;
            }

            const std::wstring where = L"batch " + std::to_wstring(i + 1) + (batches[i].count > 1 ? L" (run " + std::to_wstring(run + 1) + L")" : L"") + L" of " +
                                       label + L" failed: " + error;
            if (!keepGoing) {
                Fail(where);
            }

            ++failed;
            LogInfo(h, L"Sql: " + where + L" (going on with the next batch)");
        }
    }

    return failed;
}

void Apply(MSIHANDLE h, const Record& r) {
    const std::wstring phase = r.Get(L"Phase");
    const std::wstring name = r.Get(L"Name");
    const std::wstring database = r.Get(L"Database");
    const std::wstring label = L"script '" + name + L"' (connection '" + r.Get(L"Connection") + L"')";
    if (r.Get(L"Server").empty()) {
        Fail(L"The server of the " + label + L" is empty. Pass the property that holds the server name, for example: msiexec /i package.msi DB_SERVER=<server>");
    }

    CheckDatabaseName(database);
    const std::vector<Batch> batches = SplitBatches(ScriptText(r));
    if (batches.empty()) {
        LogInfo(h, L"Sql: " + label + L" has no statements, nothing to run.");
        return;
    }

    if (IsYes(r.Get(L"IfDatabaseExists"))) {
        OdbcConnection master;
        Open(h, master, r, L"master");
        if (!master.HasValue(L"SELECT DB_ID(N'" + EscapeLiteral(database) + L"')")) {
            LogInfo(h, L"Sql: " + label + L" skipped: the database '" + database + L"' does not exist (ifDatabaseExists).");
            return;
        }
    }

    if (IsYes(r.Get(L"CreateDatabase")) && phase != L"uninstall") {
        OdbcConnection master;
        Open(h, master, r, L"master");
        if (!master.HasValue(L"SELECT DB_ID(N'" + EscapeLiteral(database) + L"')")) {
            std::wstring error;
            std::vector<std::wstring> info;
            // Written before the work, so a failure half way still leaves a state that the rollback understands.
            journal::Write(journal::PathFor(r, L"state"), "created");
            if (!master.Execute(L"CREATE DATABASE [" + EscapeIdentifier(database) + L"]", error, info)) {
                Fail(L"Could not create the database '" + database + L"': " + error);
            }

            LogInfo(h, L"Sql: database '" + database + L"' created.");
        } else {
            LogInfo(h, L"Sql: database '" + database + L"' already exists.");
        }
    }

    OdbcConnection connection;
    Open(h, connection, r, database);
    const std::wstring version = r.Get(L"Version");
    std::wstring versionTable;
    if (!version.empty()) {
        versionTable = QuotedVersionTable(r.Get(L"VersionTable"));
        std::wstring error;
        std::vector<std::wstring> info;
        const std::wstring create = L"IF OBJECT_ID(N'" + EscapeLiteral(versionTable) + L"', N'U') IS NULL CREATE TABLE " + versionTable +
                                    L" ([Script] nvarchar(255) NOT NULL, [Version] nvarchar(64) NOT NULL, [AppliedAt] datetime2 NOT NULL DEFAULT SYSUTCDATETIME(), "
                                    L"PRIMARY KEY ([Script], [Version]))";
        if (!connection.Execute(create, error, info)) {
            Fail(L"Could not create the version table " + versionTable + L": " + error);
        }

        if (connection.HasValue(L"SELECT 1 FROM " + versionTable + L" WHERE [Script] = N'" + EscapeLiteral(name) + L"' AND [Version] = N'" +
                                EscapeLiteral(version) + L"'")) {
            LogInfo(h, L"Sql: " + label + L" version " + version + L" already ran (recorded in " + versionTable + L"), skipped.");
            return;
        }
    }

    if (!r.Get(L"RollbackBinary").empty()) {
        journal::Write(journal::PathFor(r, L"ran"), "ran");  // before the work: a failure half way still runs the rollback script
    }

    const bool keepGoing = IsYes(r.Get(L"ContinueOnError"));
    LogInfo(h, L"Sql: running " + label + L" in " + std::to_wstring(batches.size()) + L" batch(es), phase " + phase + L".");
    const int failed = RunBatches(h, connection, batches, label, keepGoing);
    if (!version.empty() && failed == 0) {
        std::wstring error;
        std::vector<std::wstring> info;
        if (!connection.Execute(L"INSERT INTO " + versionTable + L" ([Script], [Version]) VALUES (N'" + EscapeLiteral(name) + L"', N'" + EscapeLiteral(version) + L"')",
                                error, info)) {
            Fail(L"Could not record version " + version + L" of the " + label + L" in " + versionTable + L": " + error);
        }
    }

    LogInfo(h, L"Sql: " + label + L" finished" + (failed == 0 ? L"." : L" with " + std::to_wstring(failed) + L" failed batch(es), which were ignored."));
}

// Runs the rollback script of a script that started, then removes its version row. Best effort: every batch runs, failures are logged.
void RunRollbackScript(MSIHANDLE h, const Record& r) {
    const std::wstring name = r.Get(L"Name");
    const std::wstring label = L"rollback script of '" + name + L"' (connection '" + r.Get(L"Connection") + L"')";
    CheckDatabaseName(r.Get(L"Database"));
    OdbcConnection connection;
    Open(h, connection, r, r.Get(L"Database"));
    const int failed = RunBatches(h, connection, SplitBatches(r.Get(L"RollbackScript")), label, true);
    if (!r.Get(L"Version").empty()) {
        std::wstring error;
        std::vector<std::wstring> info;
        const std::wstring table = QuotedVersionTable(r.Get(L"VersionTable"));
        connection.Execute(L"IF OBJECT_ID(N'" + EscapeLiteral(table) + L"', N'U') IS NOT NULL DELETE FROM " + table + L" WHERE [Script] = N'" + EscapeLiteral(name) +
                               L"' AND [Version] = N'" + EscapeLiteral(r.Get(L"Version")) + L"'",
                           error, info);
    }

    LogInfo(h, L"Sql: rollback: " + label + L" ran" + (failed == 0 ? L"." : L" with " + std::to_wstring(failed) + L" failed batch(es)."));
}

void Undo(MSIHANDLE h, const Record& r) {
    std::string state;
    if (!journal::Read(journal::PathFor(r, L"state"), state) || state != "created") {
        std::string ran;
        if (!r.Get(L"RollbackScript").empty() && journal::Read(journal::PathFor(r, L"ran"), ran)) {
            RunRollbackScript(h, r);
            return;
        }

        LogInfo(h, L"Sql: rollback: nothing to undo for script '" + r.Get(L"Name") + L"' (a script without a rollback script cannot be undone).");
        return;
    }

    const std::wstring database = r.Get(L"Database");
    if (EqualsIgnoreCase(r.Get(L"Auth"), L"Sql") && !r.Has(L"Secret")) {
        LogInfo(h, L"Sql: rollback: the database '" + database +
                       L"' was created by this install and is left in place: a rollback has no SQL password. Drop it yourself when it is not needed.");
        return;
    }

    CheckDatabaseName(database);
    OdbcConnection master;
    Open(h, master, r, L"master");
    std::wstring error;
    std::vector<std::wstring> info;
    const std::wstring quoted = L"[" + EscapeIdentifier(database) + L"]";
    if (master.HasValue(L"SELECT DB_ID(N'" + EscapeLiteral(database) + L"')") &&
        !master.Execute(L"ALTER DATABASE " + quoted + L" SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE " + quoted + L";", error, info)) {
        Fail(L"Could not drop the database '" + database + L"': " + error);
    }

    LogInfo(h, L"Sql: rollback: database '" + database + L"' dropped (this install created it).");
}

// Reads the stream of the Binary table row (installer database of the running install).
std::string ReadBinary(MSIHANDLE database, const std::wstring& name) {
    if (!IsPropertyName(name)) {
        Fail(L"The script name '" + name + L"' is not a valid binary name.");
    }

    PMSIHANDLE view;
    UINT rc = MsiDatabaseOpenViewW(database, (L"SELECT `Data` FROM `Binary` WHERE `Name`='" + name + L"'").c_str(), &view);
    if (rc == ERROR_SUCCESS) {
        rc = MsiViewExecute(view, 0);
    }

    if (rc != ERROR_SUCCESS) {
        FailWin32(L"Could not read the embedded script '" + name + L"'", rc);
    }

    PMSIHANDLE row;
    rc = MsiViewFetch(view, &row);
    if (rc != ERROR_SUCCESS) {
        FailWin32(L"The embedded script '" + name + L"' is missing from the package", rc);
    }

    std::string bytes;
    std::vector<char> buffer(64 * 1024);
    while (true) {
        DWORD size = static_cast<DWORD>(buffer.size());
        rc = MsiRecordReadStream(row, 1, buffer.data(), &size);
        if (rc != ERROR_SUCCESS) {
            FailWin32(L"Could not read the embedded script '" + name + L"'", rc);
        }

        if (size == 0) {
            break;
        }

        bytes.append(buffer.data(), size);
        if (bytes.size() > kMaxScriptBytes) {
            Fail(L"The embedded script '" + name + L"' is larger than 16 MB.");
        }
    }

    return bytes;
}

// After the generic scheduler: keep the scripts of this phase in order, add the script text of embedded scripts and the password of SQL logins, and
// give the rollback action a copy without them.
void PrepareData(MSIHANDLE h, const ScheduleSpec& spec) {
    const std::wstring data = GetProperty(h, spec.execProperty);
    if (data.empty()) {
        return;
    }

    PMSIHANDLE database = MsiGetActiveDatabase(h);
    if (database == 0) {
        Fail(L"The installer database is not available");
    }

    std::vector<Record> records = FilterAndOrder(ParseData(data));
    std::vector<Record> prepared;
    for (Record& record : records) {
        if (record.Get(L"Op") == L"save") {
            prepared.push_back(record);
            continue;
        }

        Record item;
        for (const auto& pair : record.Values()) {
            if (pair.first != L"Password") {  // the generic scheduler's copy of the password: replaced by "Secret" below, in every phase
                item.Set(pair.first, pair.second);
            }
        }

        const std::wstring name = record.Get(L"Name");
        const std::wstring binary = record.Get(L"Binary");
        if (!binary.empty()) {
            const std::wstring text = DecodeScript(ReadBinary(database, binary));
            if (text.find(kRefOpen) != std::wstring::npos || text.find(kRefClose) != std::wstring::npos || !IsSafeText(text)) {
                Fail(L"The script '" + name + L"' contains a control character or U+E000 or U+E001, which cannot be passed to the installer actions.");
            }

            item.Set(L"Script", text);
        }

        const std::wstring rollbackBinary = record.Get(L"RollbackBinary");
        if (!rollbackBinary.empty()) {
            const std::wstring text = DecodeScript(ReadBinary(database, rollbackBinary));
            if (text.find(kRefOpen) != std::wstring::npos || text.find(kRefClose) != std::wstring::npos || !IsSafeText(text)) {
                Fail(L"The rollback script of '" + name + L"' contains a control character or U+E000 or U+E001, which cannot be passed to the installer actions.");
            }

            item.Set(L"RollbackScript", text);
        }

        if (EqualsIgnoreCase(record.Get(L"Auth"), L"Sql")) {
            const std::wstring property = record.Get(L"PasswordProperty");
            if (!IsPropertyName(property)) {
                Fail(L"The script '" + name + L"' uses a SQL login but has no password property.");
            }

            const std::wstring password = GetProperty(h, property.c_str());
            if (password.empty()) {
                // An install cannot go on without the password. An uninstall or repair may skip the script when the author allowed errors.
                if (record.Get(L"Phase") != L"install" && IsYes(record.Get(L"ContinueOnError"))) {
                    LogInfo(h, L"Sql: WARNING: the script '" + name + L"' is skipped because the password property " + property + L" is empty.");
                    continue;
                }

                Fail(L"The password property " + property + L" for the script '" + name +
                     L"' is empty. The password is never saved, so pass it every time, for example: msiexec /i package.msi " + property + L"=<password>");
            }

            if (!IsSafeText(password) || password.find(kRefOpen) != std::wstring::npos || password.find(kRefClose) != std::wstring::npos) {
                Fail(L"The password property " + property + L" contains a character that cannot be used (a control character or U+E000 or U+E001).");
            }

            item.Set(L"Secret", password);
        }

        prepared.push_back(std::move(item));
    }

    if (prepared.empty()) {
        MsiSetPropertyW(h, spec.execProperty, L"");
        MsiSetPropertyW(h, spec.rollbackProperty, L"");
        return;
    }

    // The deferred action does not need the rollback script text: only the rollback data carries it.
    std::vector<Record> execute;
    for (const Record& record : prepared) {
        Record copy;
        for (const auto& pair : record.Values()) {
            if (pair.first != L"RollbackScript") {
                copy.Set(pair.first, pair.second);
            }
        }

        execute.push_back(std::move(copy));
    }

    MsiSetPropertyW(h, spec.execProperty, EncodeData(execute).c_str());
    MsiSetPropertyW(h, spec.rollbackProperty, EncodeData(StripForRollback(prepared)).c_str());
}

UINT ScheduleWith(MSIHANDLE h, const ScheduleSpec& spec) {
    const UINT rc = RunSchedule(h, spec);
    if (rc != ERROR_SUCCESS) {
        return rc;
    }

    try {
        PrepareData(h, spec);
        return ERROR_SUCCESS;
    } catch (const Error& e) {
        // Fail closed: nothing runs and nothing is left in the properties.
        MsiSetPropertyW(h, spec.execProperty, L"");
        MsiSetPropertyW(h, spec.rollbackProperty, L"");
        ReportError(h, std::wstring(spec.feature) + L": " + e.message);
    } catch (...) {
        MsiSetPropertyW(h, spec.execProperty, L"");
        MsiSetPropertyW(h, spec.rollbackProperty, L"");
        ReportError(h, std::wstring(spec.feature) + L": unexpected internal error.");
    }

    return ERROR_INSTALL_FAILURE;
}

}  // namespace

UINT Schedule(MSIHANDLE h) {
    const ScheduleSpec spec{
        L"Sql", L"InstalloSql",
        {L"Sql", L"Component_", L"Position", L"Connection", L"Server", L"Database", L"Auth", L"User", L"PasswordProperty", L"Encrypt",
         L"TrustServerCertificate", L"CreateDatabase", L"When", L"ContinueOnError", L"Binary", L"File", L"Name", L"RollbackBinary", L"Version",
         L"VersionTable", L"IfDatabaseExists"},
        L"InstalloSqlExec", L"InstalloSqlRollback", false, false, true};
    return ScheduleWith(h, spec);
}

UINT Execute(MSIHANDLE h) { return RunExecute(h, L"Sql", Apply); }
UINT Rollback(MSIHANDLE h) { return RunRollback(h, L"Sql", Undo); }

}  // namespace sql

namespace sqlremove {

UINT Schedule(MSIHANDLE h) {
    const ScheduleSpec spec{
        L"SqlRemove", L"InstalloSql",
        {L"Sql", L"Component_", L"Position", L"Connection", L"Server", L"Database", L"Auth", L"User", L"PasswordProperty", L"Encrypt",
         L"TrustServerCertificate", L"CreateDatabase", L"When", L"ContinueOnError", L"Binary", L"File", L"Name", L"RollbackBinary", L"Version",
         L"VersionTable", L"IfDatabaseExists"},
        L"InstalloSqlRemoveExec", L"InstalloSqlRemoveRollback", false, true, true};
    return sql::ScheduleWith(h, spec);
}

UINT Execute(MSIHANDLE h) { return RunExecute(h, L"SqlRemove", sql::Apply); }
UINT Rollback(MSIHANDLE h) { return RunRollback(h, L"SqlRemove", sql::Undo); }

}  // namespace sqlremove
}  // namespace installo
