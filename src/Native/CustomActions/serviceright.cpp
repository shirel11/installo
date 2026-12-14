// Account rights (default "Log on as a service") through the LSA policy API.
// Table InstalloServiceRight: ServiceRight, Component_, Account, Privilege (SeServiceLogonRight | SeBatchLogonRight).
// Install only: the right is never revoked on uninstall because other services may depend on it.
// Rollback revokes the right only when this install granted it (it was not present before).
#include "common.h"

#include <ntsecapi.h>


#pragma comment(lib, "advapi32.lib")

namespace installo {
namespace serviceright {

namespace {

constexpr NTSTATUS kStatusSuccess = 0;
constexpr NTSTATUS kStatusObjectNameNotFound = static_cast<NTSTATUS>(0xC0000034L);

class LsaPolicy {
public:
    LsaPolicy() {
        LSA_OBJECT_ATTRIBUTES attributes{};
        const NTSTATUS status = LsaOpenPolicy(nullptr, &attributes, POLICY_CREATE_ACCOUNT | POLICY_LOOKUP_NAMES, &handle_);
        if (status != kStatusSuccess) {
            FailWin32(L"Could not open the local security policy (administrator rights are required)", LsaNtStatusToWinError(status));
        }
    }

    ~LsaPolicy() { LsaClose(handle_); }
    LsaPolicy(const LsaPolicy&) = delete;
    LsaPolicy& operator=(const LsaPolicy&) = delete;
    LSA_HANDLE get() const { return handle_; }

private:
    LSA_HANDLE handle_ = nullptr;
};

LSA_UNICODE_STRING MakeString(const std::wstring& text) {
    LSA_UNICODE_STRING s{};
    s.Buffer = const_cast<PWSTR>(text.c_str());
    s.Length = static_cast<USHORT>(text.size() * sizeof(wchar_t));
    s.MaximumLength = static_cast<USHORT>(s.Length + sizeof(wchar_t));
    return s;
}

bool HasRight(LSA_HANDLE policy, std::vector<BYTE>& sid, const std::wstring& right) {
    PLSA_UNICODE_STRING rights = nullptr;
    ULONG count = 0;
    const NTSTATUS status = LsaEnumerateAccountRights(policy, sid.data(), &rights, &count);
    if (status == kStatusObjectNameNotFound) {
        return false;  // the account has no rights at all
    }

    if (status != kStatusSuccess) {
        FailWin32(L"Could not read the account rights", LsaNtStatusToWinError(status));
    }

    bool found = false;
    for (ULONG i = 0; i < count; ++i) {
        const std::wstring item(rights[i].Buffer, rights[i].Length / sizeof(wchar_t));
        if (EqualsIgnoreCase(item, right)) {
            found = true;
        }
    }

    LsaFreeMemory(rights);
    return found;
}

std::wstring RightOf(const Record& r) {
    const std::wstring right = r.Get(L"Privilege").empty() ? L"SeServiceLogonRight" : r.Get(L"Privilege");
    if (right != L"SeServiceLogonRight" && right != L"SeBatchLogonRight") {
        Fail(L"The account right '" + right + L"' is not supported (use SeServiceLogonRight or SeBatchLogonRight).");
    }

    return right;
}

void Apply(MSIHANDLE h, const Record& r) {
    const std::wstring account = r.Require(L"Account");
    const std::wstring right = RightOf(r);
    std::vector<BYTE> sid = LookupAccountSid(account);
    LsaPolicy policy;
    const std::wstring state = journal::PathFor(r, L"state");
    if (HasRight(policy.get(), sid, right)) {
        journal::Write(state, "present");
        LogInfo(h, L"account '" + account + L"' already has " + right);
        return;
    }

    journal::Write(state, "granted");
    LSA_UNICODE_STRING name = MakeString(right);
    const NTSTATUS status = LsaAddAccountRights(policy.get(), sid.data(), &name, 1);
    if (status != kStatusSuccess) {
        FailWin32(L"Could not grant " + right + L" to '" + account + L"'", LsaNtStatusToWinError(status));
    }

    LogInfo(h, L"granted " + right + L" to '" + account + L"'");
}

void Undo(MSIHANDLE h, const Record& r) {
    std::string state;
    if (!journal::Read(journal::PathFor(r, L"state"), state) || state != "granted") {
        return;  // not touched, or the right existed before this install
    }

    const std::wstring account = r.Require(L"Account");
    const std::wstring right = RightOf(r);
    std::vector<BYTE> sid = LookupAccountSid(account);
    LsaPolicy policy;
    LSA_UNICODE_STRING name = MakeString(right);
    const NTSTATUS status = LsaRemoveAccountRights(policy.get(), sid.data(), FALSE, &name, 1);
    if (status != kStatusSuccess && status != kStatusObjectNameNotFound) {
        FailWin32(L"Could not revoke " + right + L" from '" + account + L"'", LsaNtStatusToWinError(status));
    }

    LogInfo(h, L"rollback: revoked " + right + L" from '" + account + L"'");
}

}  // namespace

UINT Schedule(MSIHANDLE h) {
    const ScheduleSpec spec{
        L"ServiceRight", L"InstalloServiceRight", {L"ServiceRight", L"Component_", L"Account", L"Privilege"},
        L"InstalloServiceRightExec", L"InstalloServiceRightRollback", true};
    return RunSchedule(h, spec);
}

UINT Execute(MSIHANDLE h) { return RunExecute(h, L"ServiceRight", Apply); }
UINT Rollback(MSIHANDLE h) { return RunRollback(h, L"ServiceRight", Undo); }

}  // namespace serviceright
}  // namespace installo
