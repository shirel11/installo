// Installo bootstrapper: self test of the detection rules. Runs Detect.cpp against fake probes and checks the same truth table as
// the C# DetectionEvaluatorTests (tests/Installo.Core.Tests/Bundle/CustomPrerequisiteTests.cs). Exit code 0 = all checks passed.
// Not shipped; built by build-native.ps1 into bin\<arch>\<Configuration>\BootstrapperSelfTest.exe.
#include "Common.h"

#include <cstdio>
#include <map>
#include <set>

using namespace bs;

namespace
{

int g_failures = 0, g_checks = 0;

void Check(bool condition, const char* what, int line)
{
    g_checks++;
    if (!condition)
    {
        g_failures++;
        std::printf("FAIL line %d: %s\n", line, what);
    }
}

#define CHECK(c) Check((c), #c, __LINE__)

// Mirrors the Probe class of the C# tests. Keys are "HKLM\key" and "HKLM\key\value".
struct FakeProbe final : IProbe
{
    std::map<std::wstring, std::wstring> values;
    std::set<std::wstring> keys;
    std::map<std::wstring, std::wstring> files;
    std::vector<std::wstring> msi;
    std::map<std::wstring, std::wstring> services;
    std::vector<std::wstring> drivers;

    bool RegistryKeyExists(const std::wstring& hive, const std::wstring&, const std::wstring& key) const override { return keys.count(hive + L"\\" + key) != 0; }

    bool RegistryValue(const std::wstring& hive, const std::wstring&, const std::wstring& key, const std::wstring& value, std::wstring& text) const override
    {
        const auto it = values.find(hive + L"\\" + key + L"\\" + value);
        if (it == values.end()) return false;
        text = it->second;
        return true;
    }

    bool FileVersion(const std::wstring& path, std::wstring& version) const override
    {
        const auto it = files.find(path);
        if (it == files.end()) return false;
        version = it->second;
        return true;
    }

    std::vector<std::wstring> MsiProductVersions(const std::wstring&, const std::wstring&) const override { return msi; }

    bool ServiceState(const std::wstring& name, std::wstring& state) const override
    {
        const auto it = services.find(name);
        if (it == services.end()) return false;
        state = it->second;
        return true;
    }

    std::vector<std::wstring> DriverVersions(const std::wstring& inf) const override { return inf == L"contoso.inf" ? drivers : std::vector<std::wstring>(); }
    bool DotnetShared(const std::wstring& framework, int major, const std::wstring&) const override { return framework == L"Microsoft.NETCore.App" && major == 8; }
    bool AppxInstalled(const std::wstring& family) const override { return family == L"Pkg_1"; }
};

Rule Reg(const wchar_t* op, const wchar_t* data)
{
    Rule r;
    r.type = L"registryValue";
    r.hive = L"HKLM";
    r.view = L"default";
    r.key = L"SOFTWARE\\C";
    r.value = L"Version";
    r.op = op;
    r.data = data ? data : L"";
    return r;
}

Rule KeyRule(const wchar_t* key)
{
    Rule r;
    r.type = L"registryValue";
    r.hive = L"HKLM";
    r.key = key;
    r.op = L"exists";
    return r;
}

Prereq Spec(bool any, std::vector<Rule> rules)
{
    Prereq p;
    p.id = L"t";
    p.matchAny = any;
    p.rules = std::move(rules);
    return p;
}

void Versions()
{
    struct Row
    {
        const wchar_t *actual, *wanted;
        bool expected;
    };
    const Row rows[] = {
        {L"3.10.0", L"3.2", true},         // numeric, not text
        {L"3.2", L"3.2.0.0", true},        // missing parts are 0
        {L"3.1.9.9", L"3.2", false},
        {L"v14.30.1", L"14.30.0.0", true}, // leading text is skipped
        {L"2", L"10", false},
        {L"10.0.2", L"10.0.10", false},    // the classic text comparison trap
        {L"10.0.10", L"10.0.2", true},
        {L"10.0.10", L"10.0.10", true},
        {L"1.2.3.4", L"1.2.3.5", false},
        {L"1.2.3.5", L"1.2.3.4", true},
        {L"1.0", L"1.0.0.1", false},
        {L"6.0.0.0", L"5.99.99.99", true},
        {L"1.2.3.4.5", L"1.2.3.4", true},  // a fifth part is ignored
        {L"1.2-beta.3", L"1.2.3", true},   // same piece rules as the C# evaluator
        {L"1.x.3", L"1.0.2", true},
        {L"", L"0", true},                 // nothing numeric reads as 0
        {L"", L"1", false},
        {L"abc", L"0.0.1", false},
    };
    for (const auto& r : rows)
    {
        if (VersionAtLeast(r.actual, r.wanted) != r.expected)
        {
            g_failures++;
            std::printf("FAIL VersionAtLeast(\"%ls\", \"%ls\") expected %d\n", r.actual, r.wanted, r.expected ? 1 : 0);
        }

        g_checks++;
    }
}

void RegistryRules()
{
    FakeProbe p;
    p.values[L"HKLM\\SOFTWARE\\C\\Version"] = L"3.2.1";
    p.keys.insert(L"HKLM\\SOFTWARE\\C");
    CHECK(EvaluateRule(Reg(L"versionAtLeast", L"3.2"), p));
    CHECK(!EvaluateRule(Reg(L"versionAtLeast", L"3.3"), p));
    CHECK(EvaluateRule(Reg(L"stringEquals", L"3.2.1"), p));
    CHECK(EvaluateRule(Reg(L"stringEquals", L"3.2.1"), p));
    CHECK(!EvaluateRule(Reg(L"stringEquals", L"3.2.2"), p));
    CHECK(EvaluateRule(Reg(L"exists", nullptr), p));
    Rule keyOnly = Reg(L"exists", nullptr);
    keyOnly.value.clear();
    CHECK(EvaluateRule(keyOnly, p));
    CHECK(!EvaluateRule(KeyRule(L"SOFTWARE\\Nope"), p));
    Rule missing = Reg(L"versionAtLeast", L"1.0");
    missing.value = L"Missing";
    CHECK(!EvaluateRule(missing, p));
    Rule missingExists = Reg(L"exists", nullptr);
    missingExists.value = L"Missing";
    CHECK(!EvaluateRule(missingExists, p));
    // the hive defaults to HKLM
    Rule noHive = Reg(L"exists", nullptr);
    noHive.hive.clear();
    CHECK(EvaluateRule(noHive, p));
    Rule hkcu = Reg(L"exists", nullptr);
    hkcu.hive = L"HKCU";
    CHECK(!EvaluateRule(hkcu, p));

    // DWORD values come from the probe as decimal text
    p.values[L"HKLM\\SOFTWARE\\C\\Release"] = L"533320";
    Rule dw = Reg(L"dwordEquals", L"533320");
    dw.value = L"Release";
    CHECK(EvaluateRule(dw, p));
    dw.data = L"533321";
    CHECK(!EvaluateRule(dw, p));
    Rule atLeast = Reg(L"dwordAtLeast", L"528040");
    atLeast.value = L"Release";
    CHECK(EvaluateRule(atLeast, p));
    atLeast.data = L"533320";
    CHECK(EvaluateRule(atLeast, p));
    atLeast.data = L"533321";
    CHECK(!EvaluateRule(atLeast, p));
    Rule notNumber = Reg(L"dwordEquals", L"abc");
    notNumber.value = L"Release";
    CHECK(!EvaluateRule(notNumber, p));
    p.values[L"HKLM\\SOFTWARE\\C\\Empty"] = L"";
    Rule empty = Reg(L"versionAtLeast", L"0");
    empty.value = L"Empty";
    CHECK(!EvaluateRule(empty, p)); // an empty value never satisfies versionAtLeast
    empty.op = L"exists";
    CHECK(EvaluateRule(empty, p));
}

void FileMsiServiceDriverRules()
{
    FakeProbe p;
    Rule file;
    file.type = L"file";
    file.path = L"C:\\x.dll";
    file.minVersion = L"3.2.0.0";
    CHECK(!EvaluateRule(file, p));
    p.files[L"C:\\x.dll"] = L"3.1.0.0";
    CHECK(!EvaluateRule(file, p));
    p.files[L"C:\\x.dll"] = L"3.2.0.5";
    CHECK(EvaluateRule(file, p));
    p.files[L"C:\\x.dll"] = L"";
    CHECK(!EvaluateRule(file, p)); // no version resource cannot satisfy minVersion
    Rule fileAny = file;
    fileAny.minVersion.clear();
    CHECK(EvaluateRule(fileAny, p));
    p.files[L"C:\\x.dll"] = L"10.0.10";
    file.minVersion = L"10.0.2";
    CHECK(EvaluateRule(file, p));
    file.minVersion = L"10.0.11";
    CHECK(!EvaluateRule(file, p));

    Rule msi;
    msi.type = L"msiProduct";
    msi.upgradeCode = L"{G}";
    msi.minVersion = L"3.2";
    CHECK(!EvaluateRule(msi, p));
    p.msi.push_back(L"3.1");
    CHECK(!EvaluateRule(msi, p));
    p.msi.push_back(L"3.2.5");
    CHECK(EvaluateRule(msi, p));
    Rule msiAny = msi;
    msiAny.minVersion.clear();
    CHECK(EvaluateRule(msiAny, p));
    FakeProbe none;
    CHECK(!EvaluateRule(msiAny, none));

    Rule svc;
    svc.type = L"service";
    svc.serviceName = L"ContosoScan";
    svc.state = L"running";
    CHECK(!EvaluateRule(svc, p));
    p.services[L"ContosoScan"] = L"stopped";
    CHECK(!EvaluateRule(svc, p));
    Rule exists = svc;
    exists.state = L"exists";
    CHECK(EvaluateRule(exists, p));
    exists.state.clear();
    CHECK(EvaluateRule(exists, p));
    p.services[L"ContosoScan"] = L"running";
    CHECK(EvaluateRule(svc, p));

    Rule drv;
    drv.type = L"driver";
    drv.inf = L"contoso.inf";
    drv.minVersion = L"2.1.0.0";
    CHECK(!EvaluateRule(drv, p));
    p.drivers.push_back(L"2.0.0.0");
    CHECK(!EvaluateRule(drv, p));
    p.drivers.push_back(L"2.1.0.0");
    CHECK(EvaluateRule(drv, p));
    Rule other = drv;
    other.inf = L"other.inf";
    CHECK(!EvaluateRule(other, p));
}

void DotnetAppxAndUnknownRules()
{
    FakeProbe p;
    Rule dotnet;
    dotnet.type = L"dotnetSharedFramework";
    dotnet.framework = L"Microsoft.NETCore.App";
    dotnet.major = 8;
    dotnet.arch = L"x64";
    CHECK(EvaluateRule(dotnet, p));
    dotnet.major = 9;
    CHECK(!EvaluateRule(dotnet, p));
    Rule appx;
    appx.type = L"appxPackageFamily";
    appx.packageFamily = L"Pkg_1";
    CHECK(EvaluateRule(appx, p));
    appx.packageFamily = L"Pkg_2";
    CHECK(!EvaluateRule(appx, p));
    Rule unknown;
    unknown.type = L"somethingNew";
    CHECK(!EvaluateRule(unknown, p));
}

void MatchAllAnyAndEmpty()
{
    FakeProbe p;
    p.keys.insert(L"HKLM\\SOFTWARE\\C");
    const Rule yes = KeyRule(L"SOFTWARE\\C"), no = KeyRule(L"SOFTWARE\\Nope");
    CHECK(!IsInstalled(Spec(false, {yes, no}), nullptr, p));
    CHECK(IsInstalled(Spec(true, {yes, no}), nullptr, p));
    CHECK(IsInstalled(Spec(false, {yes}), nullptr, p));
    CHECK(!IsInstalled(Spec(false, {}), nullptr, p)); // no rules means "not installed"
    CHECK(!IsInstalled(Spec(true, {}), nullptr, p));
    CHECK(!IsInstalled(Spec(false, {no}), nullptr, p));
    CHECK(!IsInstalled(Spec(true, {no, no}), nullptr, p));
    CHECK(IsInstalled(Spec(true, {no, yes, no}), nullptr, p));

    // the failure text names the rules that did not pass
    std::wstring failed;
    CHECK(!IsInstalled(Spec(false, {yes, Reg(L"versionAtLeast", L"3.2")}), &failed, p));
    CHECK(failed == L"HKLM\\SOFTWARE\\C\\Version >= 3.2");
    CHECK(IsInstalled(Spec(false, {yes}), &failed, p));
    CHECK(failed.empty());
    Rule drv;
    drv.type = L"driver";
    drv.inf = L"contoso.inf";
    drv.minVersion = L"2.1.0.0";
    CHECK(!IsInstalled(Spec(false, {drv}), &failed, p));
    CHECK(failed == L"driver contoso.inf >= 2.1.0.0");
    Rule svc;
    svc.type = L"service";
    svc.serviceName = L"S";
    svc.state = L"running";
    CHECK(!IsInstalled(Spec(false, {svc}), &failed, p));
    CHECK(failed == L"service S (running)");
}

} // namespace

int main()
{
    Versions();
    RegistryRules();
    FileMsiServiceDriverRules();
    DotnetAppxAndUnknownRules();
    MatchAllAnyAndEmpty();
    std::printf("%d checks, %d failed\n", g_checks, g_failures);
    return g_failures == 0 ? 0 : 1;
}
