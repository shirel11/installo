// Windows Firewall rules through INetFwPolicy2.
// Table InstalloFirewall: Rule, Component_, Name, Description, Program, Port, Protocol (TCP|UDP|Any),
// Direction (In|Out), Action (Allow|Block), Profiles ("All" or a comma list of Domain,Private,Public), RemoteAddresses.
// Port applies to local ports for inbound rules and to remote ports for outbound rules.
// Rollback: an added rule is removed. A rule removed on uninstall is added again from the same definition.
// A pre-existing rule with the same name is replaced and is not restored on rollback.
#include "common.h"

#include <netfw.h>
#include <wrl/client.h>

#include "com.h"

namespace installo {
namespace firewall {

namespace {

using Microsoft::WRL::ComPtr;

ComPtr<INetFwRules> OpenRules(ComPtr<INetFwPolicy2>& policy) {
    HRESULT hr = CoCreateInstance(__uuidof(NetFwPolicy2), nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&policy));
    if (FAILED(hr)) {
        FailHr(L"Windows Firewall is not available (is the Windows Defender Firewall service installed?)", hr);
    }

    ComPtr<INetFwRules> rules;
    hr = policy->get_Rules(&rules);
    if (FAILED(hr)) {
        FailHr(L"Could not open the Windows Firewall rule list", hr);
    }

    return rules;
}

bool RuleExists(INetFwRules* rules, const std::wstring& name) {
    ComPtr<INetFwRule> rule;
    return SUCCEEDED(rules->Item(Bstr(name), &rule)) && rule != nullptr;
}

void RemoveRule(INetFwRules* rules, const std::wstring& name) {
    // Remove deletes one rule per call; loop in case duplicates exist (bounded).
    for (int i = 0; i < 32 && RuleExists(rules, name); ++i) {
        const HRESULT hr = rules->Remove(Bstr(name));
        if (FAILED(hr)) {
            FailHr(L"Could not remove the firewall rule '" + name + L"'", hr);
        }
    }
}

long ParseProfiles(const std::wstring& text) {
    long profiles = 0;
    for (const std::wstring& raw : Split(text, L',')) {
        const std::wstring item = Trim(raw);
        if (item.empty() || EqualsIgnoreCase(item, L"All")) {
            return NET_FW_PROFILE2_ALL;
        }

        if (EqualsIgnoreCase(item, L"Domain")) {
            profiles |= NET_FW_PROFILE2_DOMAIN;
        } else if (EqualsIgnoreCase(item, L"Private")) {
            profiles |= NET_FW_PROFILE2_PRIVATE;
        } else if (EqualsIgnoreCase(item, L"Public")) {
            profiles |= NET_FW_PROFILE2_PUBLIC;
        } else {
            Fail(L"Unknown firewall profile '" + item + L"' (use All, Domain, Private or Public).");
        }
    }

    return profiles == 0 ? NET_FW_PROFILE2_ALL : profiles;
}

void AddRule(INetFwRules* rules, const Record& r) {
    const std::wstring name = r.Require(L"Name");
    const std::wstring protocolText = r.Get(L"Protocol").empty() ? L"TCP" : r.Get(L"Protocol");
    LONG protocol = 0;
    if (EqualsIgnoreCase(protocolText, L"TCP")) {
        protocol = NET_FW_IP_PROTOCOL_TCP;
    } else if (EqualsIgnoreCase(protocolText, L"UDP")) {
        protocol = NET_FW_IP_PROTOCOL_UDP;
    } else if (EqualsIgnoreCase(protocolText, L"Any")) {
        protocol = NET_FW_IP_PROTOCOL_ANY;
    } else {
        Fail(L"Unknown firewall protocol '" + protocolText + L"' for rule '" + name + L"'.");
    }

    const std::wstring directionText = r.Get(L"Direction").empty() ? L"In" : r.Get(L"Direction");
    NET_FW_RULE_DIRECTION direction = NET_FW_RULE_DIR_IN;
    if (EqualsIgnoreCase(directionText, L"Out")) {
        direction = NET_FW_RULE_DIR_OUT;
    } else if (!EqualsIgnoreCase(directionText, L"In")) {
        Fail(L"Unknown firewall direction '" + directionText + L"' for rule '" + name + L"'.");
    }

    const std::wstring actionText = r.Get(L"Action").empty() ? L"Allow" : r.Get(L"Action");
    NET_FW_ACTION action = NET_FW_ACTION_ALLOW;
    if (EqualsIgnoreCase(actionText, L"Block")) {
        action = NET_FW_ACTION_BLOCK;
    } else if (!EqualsIgnoreCase(actionText, L"Allow")) {
        Fail(L"Unknown firewall action '" + actionText + L"' for rule '" + name + L"'.");
    }

    const std::wstring program = r.Get(L"Program");
    const std::wstring port = r.Get(L"Port");
    if (program.empty() && port.empty()) {
        Fail(L"The firewall rule '" + name + L"' needs a program or a port.");
    }

    if (!port.empty() && protocol == NET_FW_IP_PROTOCOL_ANY) {
        Fail(L"The firewall rule '" + name + L"' sets a port, so the protocol must be TCP or UDP.");
    }

    ComPtr<INetFwRule> rule;
    HRESULT hr = CoCreateInstance(__uuidof(NetFwRule), nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&rule));
    if (FAILED(hr)) {
        FailHr(L"Could not create a firewall rule object", hr);
    }

    rule->put_Name(Bstr(name));
    if (!r.Get(L"Description").empty()) {
        rule->put_Description(Bstr(r.Get(L"Description")));
    }

    if (!program.empty()) {
        hr = rule->put_ApplicationName(Bstr(program));
        if (FAILED(hr)) {
            FailHr(L"Invalid program path '" + program + L"' in firewall rule '" + name + L"'", hr);
        }
    }

    rule->put_Protocol(protocol);
    if (!port.empty()) {
        hr = direction == NET_FW_RULE_DIR_IN ? rule->put_LocalPorts(Bstr(port)) : rule->put_RemotePorts(Bstr(port));
        if (FAILED(hr)) {
            FailHr(L"Invalid port '" + port + L"' in firewall rule '" + name + L"'", hr);
        }
    }

    if (!r.Get(L"RemoteAddresses").empty()) {
        hr = rule->put_RemoteAddresses(Bstr(r.Get(L"RemoteAddresses")));
        if (FAILED(hr)) {
            FailHr(L"Invalid remote address list in firewall rule '" + name + L"'", hr);
        }
    }

    rule->put_Direction(direction);
    rule->put_Action(action);
    rule->put_Profiles(ParseProfiles(r.Get(L"Profiles")));
    rule->put_Enabled(VARIANT_TRUE);

    hr = rules->Add(rule.Get());
    if (FAILED(hr)) {
        FailHr(L"Could not add the firewall rule '" + name + L"'", hr);
    }
}

void Apply(MSIHANDLE h, const Record& r) {
    ComScope com;
    ComPtr<INetFwPolicy2> policy;
    ComPtr<INetFwRules> rules = OpenRules(policy);
    const std::wstring name = r.Require(L"Name");
    const std::wstring state = journal::PathFor(r, L"state");
    if (r.Get(L"Op") == L"remove") {
        if (RuleExists(rules.Get(), name)) {
            journal::Write(state, "removed");
            RemoveRule(rules.Get(), name);
            LogInfo(h, L"firewall rule removed: " + name);
        }

        return;
    }

    journal::Write(state, "added");
    RemoveRule(rules.Get(), name);  // replace instead of duplicating on repair
    AddRule(rules.Get(), r);
    LogInfo(h, L"firewall rule added: " + name);
}

void Undo(MSIHANDLE h, const Record& r) {
    std::string state;
    if (!journal::Read(journal::PathFor(r, L"state"), state)) {
        return;  // the executor never touched this item
    }

    ComScope com;
    ComPtr<INetFwPolicy2> policy;
    ComPtr<INetFwRules> rules = OpenRules(policy);
    const std::wstring name = r.Require(L"Name");
    if (state == "added") {
        RemoveRule(rules.Get(), name);
        LogInfo(h, L"rollback: firewall rule removed: " + name);
    } else if (state == "removed") {
        AddRule(rules.Get(), r);
        LogInfo(h, L"rollback: firewall rule restored: " + name);
    }
}

}  // namespace

UINT Schedule(MSIHANDLE h) {
    const ScheduleSpec spec{
        L"Firewall", L"InstalloFirewall",
        {L"Rule", L"Component_", L"Name", L"Description", L"Program", L"Port", L"Protocol", L"Direction", L"Action", L"Profiles", L"RemoteAddresses"},
        L"InstalloFirewallExec", L"InstalloFirewallRollback", false};
    return RunSchedule(h, spec);
}

UINT Execute(MSIHANDLE h) { return RunExecute(h, L"Firewall", Apply); }
UINT Rollback(MSIHANDLE h) { return RunRollback(h, L"Firewall", Undo); }

}  // namespace firewall
}  // namespace installo
