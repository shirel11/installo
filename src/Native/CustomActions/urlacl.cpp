// HTTP.SYS URL ACL reservations through HttpSetServiceConfiguration(HttpServiceConfigUrlAclInfo).
// Table InstalloUrlAcl: UrlAcl, Component_, Url (for example http://+:8080/), Account, Rights (Listen|Delegate|Both), Sddl.
// When Sddl is empty it is built from Account: D:(A;;<rights>;;;<SID>), Listen=GX, Delegate=GW, Both=GXGW.
// Journal: line 1 is the state (added, replaced, removed, same), line 2 is the previous SDDL when there was one.
#include "common.h"

#include <http.h>


#pragma comment(lib, "httpapi.lib")

namespace installo {
namespace urlacl {

namespace {

class HttpApi {
public:
    HttpApi() {
        const ULONG rc = HttpInitialize(HTTPAPI_VERSION_1, HTTP_INITIALIZE_CONFIG, nullptr);
        if (rc != NO_ERROR) {
            FailWin32(L"Could not initialise the HTTP Server API", rc);
        }
    }

    ~HttpApi() { HttpTerminate(HTTP_INITIALIZE_CONFIG, nullptr); }
    HttpApi(const HttpApi&) = delete;
    HttpApi& operator=(const HttpApi&) = delete;
};

std::wstring BuildSddl(const Record& r) {
    if (!r.Get(L"Sddl").empty()) {
        return r.Get(L"Sddl");
    }

    const std::wstring account = r.Get(L"Account");
    if (account.empty()) {
        Fail(L"The URL reservation '" + r.Get(L"Url") + L"' needs an account or an SDDL string.");
    }

    const std::wstring rights = r.Get(L"Rights").empty() ? L"Listen" : r.Get(L"Rights");
    const wchar_t* flags = nullptr;
    if (EqualsIgnoreCase(rights, L"Listen")) {
        flags = L"GX";
    } else if (EqualsIgnoreCase(rights, L"Delegate")) {
        flags = L"GW";
    } else if (EqualsIgnoreCase(rights, L"Both")) {
        flags = L"GXGW";
    } else {
        Fail(L"Unknown URL reservation right '" + rights + L"' (use Listen, Delegate or Both).");
    }

    return std::wstring(L"D:(A;;") + flags + L";;;" + SidToString(LookupAccountSid(account)) + L")";
}

std::wstring UrlOf(const Record& r) {
    const std::wstring url = r.Require(L"Url");
    if (url.back() != L'/') {
        Fail(L"The URL reservation '" + url + L"' must end with '/'.");
    }

    return url;
}

// Returns true and the SDDL when a reservation exists for the exact URL.
bool Query(const std::wstring& url, std::wstring& sddl) {
    HTTP_SERVICE_CONFIG_URLACL_QUERY query{};
    query.QueryDesc = HttpServiceConfigQueryExact;
    query.KeyDesc.pUrlPrefix = const_cast<PWSTR>(url.c_str());

    ULONG length = 0;
    ULONG rc = HttpQueryServiceConfiguration(nullptr, HttpServiceConfigUrlAclInfo, &query, sizeof(query), nullptr, 0, &length, nullptr);
    if (rc == ERROR_FILE_NOT_FOUND) {
        return false;
    }

    if (rc != ERROR_INSUFFICIENT_BUFFER) {
        FailWin32(L"Could not query the URL reservation '" + url + L"'", rc);
    }

    std::vector<BYTE> buffer(length);
    rc = HttpQueryServiceConfiguration(nullptr, HttpServiceConfigUrlAclInfo, &query, sizeof(query), buffer.data(), length, &length, nullptr);
    if (rc == ERROR_FILE_NOT_FOUND) {
        return false;
    }

    if (rc != NO_ERROR) {
        FailWin32(L"Could not query the URL reservation '" + url + L"'", rc);
    }

    const auto* set = reinterpret_cast<const HTTP_SERVICE_CONFIG_URLACL_SET*>(buffer.data());
    sddl = set->ParamDesc.pStringSecurityDescriptor == nullptr ? L"" : set->ParamDesc.pStringSecurityDescriptor;
    return true;
}

void SetReservation(const std::wstring& url, const std::wstring& sddl) {
    HTTP_SERVICE_CONFIG_URLACL_SET set{};
    set.KeyDesc.pUrlPrefix = const_cast<PWSTR>(url.c_str());
    set.ParamDesc.pStringSecurityDescriptor = const_cast<PWSTR>(sddl.c_str());
    const ULONG rc = HttpSetServiceConfiguration(nullptr, HttpServiceConfigUrlAclInfo, &set, sizeof(set), nullptr);
    if (rc != NO_ERROR) {
        FailWin32(L"Could not reserve the URL '" + url + L"'", rc);
    }
}

void DeleteReservation(const std::wstring& url, const std::wstring& sddl) {
    HTTP_SERVICE_CONFIG_URLACL_SET set{};
    set.KeyDesc.pUrlPrefix = const_cast<PWSTR>(url.c_str());
    set.ParamDesc.pStringSecurityDescriptor = const_cast<PWSTR>(sddl.c_str());
    const ULONG rc = HttpDeleteServiceConfiguration(nullptr, HttpServiceConfigUrlAclInfo, &set, sizeof(set), nullptr);
    if (rc != NO_ERROR && rc != ERROR_FILE_NOT_FOUND) {
        FailWin32(L"Could not delete the URL reservation '" + url + L"'", rc);
    }
}

void Apply(MSIHANDLE h, const Record& r) {
    const std::wstring url = UrlOf(r);
    HttpApi api;
    const std::wstring state = journal::PathFor(r, L"state");
    std::wstring existing;
    const bool exists = Query(url, existing);
    if (r.Get(L"Op") == L"remove") {
        if (exists) {
            journal::Write(state, "removed\n" + ToUtf8(existing));
            DeleteReservation(url, existing);
            LogInfo(h, L"URL reservation removed: " + url);
        }

        return;
    }

    const std::wstring sddl = BuildSddl(r);
    if (exists && existing == sddl) {
        journal::Write(state, "same");
        LogInfo(h, L"URL reservation already present: " + url);
        return;
    }

    if (exists) {
        journal::Write(state, "replaced\n" + ToUtf8(existing));
        DeleteReservation(url, existing);
    } else {
        journal::Write(state, "added");
    }

    SetReservation(url, sddl);
    LogInfo(h, L"URL reservation set: " + url);
}

void Undo(MSIHANDLE h, const Record& r) {
    std::string state;
    if (!journal::Read(journal::PathFor(r, L"state"), state)) {
        return;
    }

    const size_t newline = state.find('\n');
    const std::string kind = state.substr(0, newline);
    const std::wstring previous = newline == std::string::npos ? L"" : FromUtf8(state.substr(newline + 1));
    const std::wstring url = UrlOf(r);
    HttpApi api;
    if (kind == "added") {
        std::wstring current;
        if (Query(url, current)) {
            DeleteReservation(url, current);
        }

        LogInfo(h, L"rollback: URL reservation removed: " + url);
    } else if (kind == "replaced") {
        std::wstring current;
        if (Query(url, current)) {
            DeleteReservation(url, current);
        }

        SetReservation(url, previous);
        LogInfo(h, L"rollback: URL reservation restored: " + url);
    } else if (kind == "removed") {
        SetReservation(url, previous);
        LogInfo(h, L"rollback: URL reservation restored: " + url);
    }
}

}  // namespace

UINT Schedule(MSIHANDLE h) {
    const ScheduleSpec spec{
        L"UrlAcl", L"InstalloUrlAcl", {L"UrlAcl", L"Component_", L"Url", L"Account", L"Rights", L"Sddl"},
        L"InstalloUrlAclExec", L"InstalloUrlAclRollback", false};
    return RunSchedule(h, spec);
}

UINT Execute(MSIHANDLE h) { return RunExecute(h, L"UrlAcl", Apply); }
UINT Rollback(MSIHANDLE h) { return RunRollback(h, L"UrlAcl", Undo); }

}  // namespace urlacl
}  // namespace installo
