// Installo bootstrapper: prerequisite detection rules. The reference semantics are Installo.Core.Bundle.DetectionEvaluator (C#);
// the machine is reached only through IProbe (Probe.cpp), so SelfTest.cpp can run the same truth table against fake probes.
#include "Common.h"

namespace bs
{
namespace
{

bool IsAsciiDigit(wchar_t c) { return c >= L'0' && c <= L'9'; }

// Parses "v14.30.1.0" into up to four numbers: skip to the first digit, then take the leading digits of each dot separated piece.
// Missing or non numeric pieces are 0.
void ParseVersion(const std::wstring& text, uint64_t out[4])
{
    out[0] = out[1] = out[2] = out[3] = 0;
    size_t i = 0;
    while (i < text.size() && !IsAsciiDigit(text[i]))
    {
        i++;
    }

    for (int part = 0; part < 4 && i < text.size(); part++)
    {
        uint64_t v = 0;
        while (i < text.size() && IsAsciiDigit(text[i]))
        {
            v = v * 10 + static_cast<uint64_t>(text[i] - L'0');
            i++;
        }

        out[part] = v;
        while (i < text.size() && text[i] != L'.')
        {
            i++;
        }

        if (i < text.size())
        {
            i++; // the dot
        }
        else
        {
            break;
        }
    }
}

// A whole decimal number, optionally negative.
bool TryParseInt64(const std::wstring& text, int64_t& value)
{
    size_t i = 0;
    const bool negative = !text.empty() && text[0] == L'-';
    if (negative) i = 1;
    if (i >= text.size()) return false;
    int64_t v = 0;
    for (; i < text.size(); i++)
    {
        if (!IsAsciiDigit(text[i]) || v > (INT64_MAX - 9) / 10) return false;
        v = v * 10 + (text[i] - L'0');
    }

    value = negative ? -v : v;
    return true;
}

bool CheckRegistryValue(const Rule& r, const IProbe& probe)
{
    const std::wstring hive = r.hive.empty() ? L"HKLM" : r.hive;
    const std::wstring view = r.view.empty() ? L"default" : r.view;
    if (r.value.empty())
    {
        return probe.RegistryKeyExists(hive, view, r.key); // no value name: the key itself is the evidence
    }

    std::wstring value;
    if (!probe.RegistryValue(hive, view, r.key, r.value, value))
    {
        return false;
    }

    if (r.op == L"versionAtLeast") return !value.empty() && VersionAtLeast(value, r.data);
    if (r.op == L"stringEquals") return EqualsNoCase(value, r.data);
    if (r.op == L"dwordEquals" || r.op == L"dwordAtLeast")
    {
        int64_t have = 0, want = 0;
        if (!TryParseInt64(value, have) || !TryParseInt64(r.data, want)) return false;
        return r.op == L"dwordEquals" ? have == want : have >= want;
    }

    return true; // "exists" and any other operator: the value is there
}

} // namespace

bool VersionAtLeast(const std::wstring& actual, const std::wstring& wanted)
{
    uint64_t a[4], w[4];
    ParseVersion(actual, a);
    ParseVersion(wanted, w);
    for (int i = 0; i < 4; i++)
    {
        if (a[i] != w[i])
        {
            return a[i] > w[i];
        }
    }

    return true;
}

bool EvaluateRule(const Rule& r, const IProbe& probe)
{
    if (r.type == L"registryValue") return CheckRegistryValue(r, probe);
    if (r.type == L"dotnetSharedFramework") return probe.DotnetShared(r.framework, r.major, r.arch.empty() ? L"x64" : r.arch);
    if (r.type == L"appxPackageFamily") return probe.AppxInstalled(r.packageFamily);
    if (r.type == L"file")
    {
        std::wstring v;
        if (!probe.FileVersion(r.path, v)) return false;
        return r.minVersion.empty() || (!v.empty() && VersionAtLeast(v, r.minVersion));
    }

    if (r.type == L"msiProduct")
    {
        for (const auto& v : probe.MsiProductVersions(r.productCode, r.upgradeCode))
        {
            if (r.minVersion.empty() || VersionAtLeast(v, r.minVersion)) return true;
        }

        return false;
    }

    if (r.type == L"service")
    {
        std::wstring state;
        if (!probe.ServiceState(r.serviceName, state)) return false;
        return r.state != L"running" || state == L"running";
    }

    if (r.type == L"driver")
    {
        for (const auto& v : probe.DriverVersions(r.inf))
        {
            if (r.minVersion.empty() || VersionAtLeast(v, r.minVersion)) return true;
        }

        return false;
    }

    return false;
}

static std::wstring Describe(const Rule& r)
{
    if (r.type == L"registryValue")
    {
        std::wstring s = (r.hive.empty() ? L"HKLM" : r.hive) + L"\\" + r.key + (r.value.empty() ? L"" : L"\\" + r.value);
        if (r.op == L"versionAtLeast") s += L" >= " + r.data;
        else if (r.op == L"stringEquals") s += L" = " + r.data;
        return s;
    }

    if (r.type == L"dotnetSharedFramework") return Format(L"%s %d.x (%s)", r.framework.c_str(), r.major, r.arch.c_str());
    if (r.type == L"appxPackageFamily") return L"package " + r.packageFamily;
    if (r.type == L"file") return L"file " + r.path + (r.minVersion.empty() ? L"" : L" >= " + r.minVersion);
    if (r.type == L"msiProduct") return L"MSI product " + (r.productCode.empty() ? r.upgradeCode : r.productCode) + (r.minVersion.empty() ? L"" : L" >= " + r.minVersion);
    if (r.type == L"service") return L"service " + r.serviceName + L" (" + (r.state.empty() ? L"exists" : r.state) + L")";
    if (r.type == L"driver") return L"driver " + r.inf + (r.minVersion.empty() ? L"" : L" >= " + r.minVersion);
    return r.type;
}

bool IsInstalled(const Prereq& p, std::wstring* failed, const IProbe& probe)
{
    if (p.rules.empty())
    {
        return false;
    }

    bool all = true, any = false;
    std::wstring missing;
    for (const auto& r : p.rules)
    {
        const bool ok = EvaluateRule(r, probe);
        Log(L"detect %s: rule %s -> %s", p.id.c_str(), r.type.c_str(), ok ? L"true" : L"false");
        all = all && ok;
        any = any || ok;
        if (!ok)
        {
            missing += (missing.empty() ? L"" : L"; ") + Describe(r);
        }
    }

    const bool result = p.matchAny ? any : all;
    if (failed)
    {
        *failed = result ? L"" : missing;
    }

    return result;
}

} // namespace bs
