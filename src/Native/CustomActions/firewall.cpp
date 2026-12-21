// Windows Firewall rules through INetFwPolicy2.
// Table InstalloFirewall: Rule, Component_, Name, Description, Program, Port, Protocol (TCP|UDP|Any|ICMPv4|ICMPv6),
// Direction (In|Out), Action (Allow|Block), Profiles ("All" or a comma list of Domain,Private,Public), RemoteAddresses,
// IcmpTypes ("type:code" list, ICMP only), Service (service short name), LocalAddresses, InterfaceTypes ("All" or a comma list of
// Lan,Wireless,RemoteAccess), EdgeTraversal (Yes|No, inbound allow rules only).
// Port applies to local ports for inbound rules and to remote ports for outbound rules.
// Every rule the package adds gets the grouping "Installo <ProductCode>", and only rules with that grouping are ever changed or removed.
// A rule with the same name that has no such grouping (somebody else's) is never touched: install adds the package rule next to it and logs it.
// INetFwRules::Remove deletes by name, so when a foreign rule shares the name our rule is first renamed to a unique temporary name (put_Name on
// our own rule object) and that name is removed, so the foreign rule is never the one deleted and our rule never outlives the product.
// Rollback: an added rule is removed. A rule removed on uninstall is added again from the same definition.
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

std::wstring GroupingOf(const Record& r) {
    return L"Installo " + r.Require(L"ProductCode");
}

struct NameMatches {
    int owned = 0;
    int foreign = 0;
};

// Counts the rules called name: ours (grouping equals grouping) and somebody else's.
// firstOwned (optional) receives the first rule of ours that was found.
NameMatches CountRules(INetFwRules* rules, const std::wstring& name, const std::wstring& grouping, ComPtr<INetFwRule>* firstOwned = nullptr) {
    NameMatches result;
    ComPtr<IUnknown> unknown;
    if (FAILED(rules->get__NewEnum(&unknown)) || unknown == nullptr) {
        FailHr(L"Could not list the firewall rules", E_FAIL);
    }

    ComPtr<IEnumVARIANT> enumerator;
    if (FAILED(unknown.As(&enumerator))) {
        FailHr(L"Could not list the firewall rules", E_FAIL);
    }

    VARIANT item;
    VariantInit(&item);
    ULONG fetched = 0;
    while (enumerator->Next(1, &item, &fetched) == S_OK && fetched == 1) {
        ComPtr<INetFwRule> rule;
        if (item.vt == VT_DISPATCH && item.pdispVal != nullptr && SUCCEEDED(item.pdispVal->QueryInterface(IID_PPV_ARGS(&rule)))) {
            BSTR text = nullptr;
            if (SUCCEEDED(rule->get_Name(&text)) && EqualsIgnoreCase(TakeBstr(text), name)) {
                BSTR group = nullptr;
                const std::wstring current = SUCCEEDED(rule->get_Grouping(&group)) ? TakeBstr(group) : L"";
                if (current == grouping) {
                    if (result.owned == 0 && firstOwned != nullptr) {
                        *firstOwned = rule;
                    }

                    ++result.owned;
                } else {
                    ++result.foreign;
                }
            }
        }

        VariantClear(&item);
    }

    return result;
}

// A name that cannot belong to any other rule, used to remove one of our rules without touching a foreign rule of the same name.
std::wstring UniqueTempName() {
    GUID guid{};
    if (FAILED(CoCreateGuid(&guid))) {
        Fail(L"Could not create a temporary firewall rule name.");
    }

    wchar_t text[64]{};
    StringFromGUID2(guid, text, 64);
    return L"Installo-removing-" + std::wstring(text);
}

// Removes our rules called name (only rules of our grouping are ever removed). Returns false when there is none.
bool RemoveOwnedRule(MSIHANDLE h, INetFwRules* rules, const std::wstring& name, const std::wstring& grouping) {
    bool removed = false;
    // Remove deletes one rule per call; loop in case duplicates of ours exist (bounded).
    for (int i = 0; i < 32; ++i) {
        ComPtr<INetFwRule> owned;
        const NameMatches matches = CountRules(rules, name, grouping, &owned);
        if (matches.owned == 0 || owned == nullptr) {
            break;
        }

        std::wstring target = name;
        if (matches.foreign > 0) {
            target = UniqueTempName();
            const HRESULT renamed = owned->put_Name(Bstr(target));
            if (FAILED(renamed)) {
                FailHr(L"Could not remove the firewall rule '" + name + L"' (another rule has the same name)", renamed);
            }

            LogInfo(h, L"firewall rule '" + name + L"' shares its name with a rule of another owner; only the package rule is removed.");
        }

        const HRESULT hr = rules->Remove(Bstr(target));
        if (FAILED(hr)) {
            if (target != name) {
                owned->put_Name(Bstr(name));  // best effort: give the rule its name back
            }

            FailHr(L"Could not remove the firewall rule '" + name + L"'", hr);
        }

        removed = true;
    }

    return removed;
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

}  // namespace

LONG ParseProtocol(const std::wstring& text) {
    if (text.empty() || EqualsIgnoreCase(text, L"TCP")) {
        return NET_FW_IP_PROTOCOL_TCP;
    }

    if (EqualsIgnoreCase(text, L"UDP")) {
        return NET_FW_IP_PROTOCOL_UDP;
    }

    if (EqualsIgnoreCase(text, L"Any")) {
        return NET_FW_IP_PROTOCOL_ANY;
    }

    if (EqualsIgnoreCase(text, L"ICMPv4")) {
        return 1;
    }

    if (EqualsIgnoreCase(text, L"ICMPv6")) {
        return 58;
    }

    Fail(L"Unknown firewall protocol '" + text + L"' (use TCP, UDP, Any, ICMPv4 or ICMPv6).");
}

bool IsValidIcmpTypes(const std::wstring& text) {
    auto isByte = [](const std::wstring& t) {
        if (t.empty() || t.size() > 3) {
            return false;
        }

        for (wchar_t c : t) {
            if (c < L'0' || c > L'9') {
                return false;
            }
        }

        return std::stoi(t) <= 255;
    };

    for (const std::wstring& part : Split(text, L',')) {
        const size_t colon = part.find(L':');
        if (colon == std::wstring::npos || part.find(L':', colon + 1) != std::wstring::npos) {
            return false;
        }

        const std::wstring code = part.substr(colon + 1);
        if (!isByte(part.substr(0, colon)) || !(code == L"*" || isByte(code))) {
            return false;
        }
    }

    return !text.empty();
}

std::wstring InterfaceTypesText(const std::wstring& text) {
    if (text.empty() || EqualsIgnoreCase(text, L"All")) {
        return L"All";
    }

    std::wstring result;
    for (const std::wstring& raw : Split(text, L',')) {
        const std::wstring item = Trim(raw);
        if (!(EqualsIgnoreCase(item, L"Lan") || EqualsIgnoreCase(item, L"Wireless") || EqualsIgnoreCase(item, L"RemoteAccess"))) {
            Fail(L"Unknown firewall interface type '" + item + L"' (use All, or a comma list of Lan, Wireless, RemoteAccess).");
        }

        result += (result.empty() ? L"" : L",") + item;
    }

    return result;
}

namespace {

void AddRule(INetFwRules* rules, const Record& r) {
    const std::wstring name = r.Require(L"Name");
    LONG protocol = 0;
    try {
        protocol = ParseProtocol(r.Get(L"Protocol"));
    } catch (const Error& e) {
        Fail(e.message + L" Rule: '" + name + L"'.");
    }

    const bool icmp = protocol == 1 || protocol == 58;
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
    const std::wstring service = r.Get(L"Service");
    const std::wstring icmpTypes = r.Get(L"IcmpTypes");
    if (program.empty() && port.empty() && service.empty() && !icmp && r.Get(L"RemoteAddresses").empty()) {
        Fail(L"The firewall rule '" + name + L"' needs a program, a port, a service, an ICMP protocol or remote addresses.");
    }

    if (!port.empty() && protocol != NET_FW_IP_PROTOCOL_TCP && protocol != NET_FW_IP_PROTOCOL_UDP) {
        Fail(L"The firewall rule '" + name + L"' sets a port, so the protocol must be TCP or UDP.");
    }

    if (!icmpTypes.empty() && (!icmp || !IsValidIcmpTypes(icmpTypes))) {
        Fail(L"The firewall rule '" + name + L"' has ICMP types '" + icmpTypes + L"': use type:code pairs such as 8:* with protocol ICMPv4 or ICMPv6.");
    }

    const bool edge = r.Get(L"EdgeTraversal") == L"Yes";
    if (edge && (direction != NET_FW_RULE_DIR_IN || action != NET_FW_ACTION_ALLOW)) {
        Fail(L"The firewall rule '" + name + L"' allows edge traversal, which needs an inbound allow rule.");
    }

    const std::wstring interfaceTypes = InterfaceTypesText(r.Get(L"InterfaceTypes"));

    ComPtr<INetFwRule> rule;
    HRESULT hr = CoCreateInstance(__uuidof(NetFwRule), nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&rule));
    if (FAILED(hr)) {
        FailHr(L"Could not create a firewall rule object", hr);
    }

    rule->put_Name(Bstr(name));
    rule->put_Grouping(Bstr(GroupingOf(r)));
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

    if (!icmpTypes.empty()) {
        hr = rule->put_IcmpTypesAndCodes(Bstr(icmpTypes));
        if (FAILED(hr)) {
            FailHr(L"Invalid ICMP types '" + icmpTypes + L"' in firewall rule '" + name + L"'", hr);
        }
    }

    if (!service.empty()) {
        hr = rule->put_ServiceName(Bstr(service));
        if (FAILED(hr)) {
            FailHr(L"Invalid service name '" + service + L"' in firewall rule '" + name + L"'", hr);
        }
    }

    if (!r.Get(L"RemoteAddresses").empty()) {
        hr = rule->put_RemoteAddresses(Bstr(r.Get(L"RemoteAddresses")));
        if (FAILED(hr)) {
            FailHr(L"Invalid remote address list in firewall rule '" + name + L"'", hr);
        }
    }

    if (!r.Get(L"LocalAddresses").empty()) {
        hr = rule->put_LocalAddresses(Bstr(r.Get(L"LocalAddresses")));
        if (FAILED(hr)) {
            FailHr(L"Invalid local address list in firewall rule '" + name + L"'", hr);
        }
    }

    hr = rule->put_InterfaceTypes(Bstr(interfaceTypes));
    if (FAILED(hr)) {
        FailHr(L"Invalid interface types '" + interfaceTypes + L"' in firewall rule '" + name + L"'", hr);
    }

    rule->put_Direction(direction);
    rule->put_Action(action);
    rule->put_Profiles(ParseProfiles(r.Get(L"Profiles")));
    if (edge) {
        rule->put_EdgeTraversal(VARIANT_TRUE);
    }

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
    const std::wstring grouping = GroupingOf(r);
    const std::wstring state = journal::PathFor(r, L"state");
    if (r.Get(L"Op") == L"remove") {
        if (CountRules(rules.Get(), name, grouping).owned > 0) {
            journal::Write(state, "removed");
            RemoveOwnedRule(h, rules.Get(), name, grouping);
            LogInfo(h, L"firewall rule removed: " + name);
        }

        return;
    }

    const NameMatches matches = CountRules(rules.Get(), name, grouping);
    if (matches.foreign > 0) {
        LogInfo(h, L"a firewall rule named '" + name + L"' that this package did not create exists; it is left alone and the package rule is added next to it.");
    }

    journal::Write(state, "added");
    RemoveOwnedRule(h, rules.Get(), name, grouping);  // replace our own rule instead of duplicating it on repair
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
        RemoveOwnedRule(h, rules.Get(), name, GroupingOf(r));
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
        {L"Rule", L"Component_", L"Name", L"Description", L"Program", L"Port", L"Protocol", L"Direction", L"Action", L"Profiles", L"RemoteAddresses",
         L"IcmpTypes", L"Service", L"LocalAddresses", L"InterfaceTypes", L"EdgeTraversal"},
        L"InstalloFirewallExec", L"InstalloFirewallRollback", false};
    return RunSchedule(h, spec);
}

UINT Execute(MSIHANDLE h) { return RunExecute(h, L"Firewall", Apply); }
UINT Rollback(MSIHANDLE h) { return RunRollback(h, L"Firewall", Undo); }

}  // namespace firewall
}  // namespace installo
