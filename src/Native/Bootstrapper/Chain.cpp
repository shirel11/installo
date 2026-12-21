// Installo bootstrapper: pure helpers of the package chain (conditions, versions, command lines). No system calls, so the self test runs them.
#include "Common.h"

namespace bs
{

int CompareVersions(const std::wstring& a, const std::wstring& b)
{
    const bool ab = VersionAtLeast(a, b), ba = VersionAtLeast(b, a);
    return ab && ba ? 0 : ab ? 1 : -1;
}

bool IdListed(const std::vector<std::wstring>& ids, const std::wstring& id)
{
    for (const auto& x : ids)
    {
        if (EqualsNoCase(x, id)) return true;
    }

    return false;
}

bool WhenHolds(const Prereq& p, const std::wstring& arch, uint32_t build, const std::vector<std::pair<std::wstring, std::wstring>>& properties)
{
    if (!p.whenArch.empty() && !IdListed(p.whenArch, arch)) return false;
    if (p.whenMinBuild != 0 && build < p.whenMinBuild) return false;
    if (p.whenProperty.empty()) return true;
    const size_t eq = p.whenProperty.find(L'=');
    const std::wstring name = p.whenProperty.substr(0, eq);
    for (const auto& kv : properties)
    {
        if (kv.first != name) continue; // MSI property names are case sensitive
        return eq == std::wstring::npos ? !kv.second.empty() : EqualsNoCase(kv.second, p.whenProperty.substr(eq + 1));
    }

    return false;
}

std::wstring MsiProperty(const std::wstring& name, const std::wstring& value)
{
    std::wstring v;
    for (wchar_t c : value)
    {
        v += c;
        if (c == L'"') v += L'"';
    }

    return L" " + name + L"=\"" + v + L"\"";
}

std::wstring MsiexecArgs(const Prereq& p, ChainAction action, const std::wstring& path, const std::wstring& target, const std::wstring& log)
{
    std::wstring cmd;
    const bool msi = p.kind == L"msi" || p.kind == L"product";
    if (msi && action == ChainAction::Uninstall)
    {
        if (p.productCode.empty()) return {};
        cmd = L"/x " + p.productCode;
    }
    else if (msi)
    {
        cmd = L"/i \"" + path + L"\"";
        if (action == ChainAction::Repair) cmd += L" REINSTALL=ALL REINSTALLMODE=vomus";
    }
    else if (p.kind == L"msp" && action == ChainAction::Uninstall)
    {
        if (p.patchCode.empty() || target.empty()) return {};
        cmd = L"/package " + target + MsiProperty(L"MSIPATCHREMOVE", p.patchCode);
    }
    else if (p.kind == L"msp" && action == ChainAction::Install)
    {
        cmd = L"/update \"" + path + L"\"";
    }
    else
    {
        return {}; // an exe, or repairing a patch (repairing its product covers it)
    }

    cmd += L" /qn /norestart";
    if (!log.empty()) cmd += L" /l*v \"" + log + L"\"";
    if (action == ChainAction::Uninstall) return cmd;
    // Only the bundle is listed in Apps & Features unless the package asks to keep its own entry.
    if (msi && !p.visible) cmd += MsiProperty(L"ARPSYSTEMCOMPONENT", L"1");
    for (const auto& kv : p.properties) cmd += MsiProperty(kv.first, kv.second);
    if (!p.args.empty()) cmd += L" " + p.args;
    return cmd;
}

std::wstring ExeArgs(const Prereq& p, ChainAction action)
{
    switch (action)
    {
    case ChainAction::Install: return p.args;
    case ChainAction::Uninstall: return p.uninstallArgs;
    default: return p.repairArgs;
    }
}

} // namespace bs
