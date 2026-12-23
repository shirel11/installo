// Installo bootstrapper: self test of the detection rules and of the security helpers. Runs Detect.cpp against fake probes and checks the
// same truth table as the C# DetectionEvaluatorTests (tests/Installo.Core.Tests/Bundle/CustomPrerequisiteTests.cs); checks Security.cpp
// (log masking, ACL text, layout marker, download limit, signer and product matching, file identity) and the JSON reader (Json.cpp)
// without elevation or network. Exit code 0 = all checks passed.
// Not shipped; built by build-native.ps1 into bin\<arch>\<Configuration>\BootstrapperSelfTest.exe.
#include "Common.h"

#include <sddl.h>

#include <cstdio>
#include <cstring>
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


bool Has(const std::wstring& s, const wchar_t* part) { return s.find(part) != std::wstring::npos; }

void LogMasking()
{
    const std::wstring masked = MaskCommandLine(L"\"C:\\Users\\a b\\setup.exe\" /quiet PASSWORD=Secret1 DB_NAME=\"my db\" /log \"C:\\t\\x.log\" PWD2=a=b /elevated");
    CHECK(!Has(masked, L"Secret1"));
    CHECK(!Has(masked, L"my db"));
    CHECK(!Has(masked, L"a=b"));
    CHECK(Has(masked, L"PASSWORD=***"));
    CHECK(Has(masked, L"DB_NAME=***"));
    CHECK(Has(masked, L"PWD2=***"));
    CHECK(Has(masked, L"/quiet"));
    CHECK(Has(masked, L"/elevated"));
    CHECK(Has(masked, L"/log \"C:\\t\\x.log\""));
    CHECK(Has(masked, L"\"C:\\Users\\a b\\setup.exe\""));
    // a path that contains '=' is not a property
    CHECK(MaskCommandLine(L"\"C:\\x=y\\setup.exe\" /q") == L"\"C:\\x=y\\setup.exe\" /q");
    CHECK(MaskCommandLine(L"") == L"");
    // a quoted whole argument
    const std::wstring quoted = MaskCommandLine(L"setup.exe \"TOKEN=abc def\"");
    CHECK(!Has(quoted, L"abc") && Has(quoted, L"TOKEN=***"));
    // a property named like a secret and a plain one are both masked (names only are logged)
    const std::wstring plain = MaskCommandLine(L"setup.exe INSTALLDIR=C:\\Program\" \"Files");
    CHECK(Has(plain, L"INSTALLDIR=***") && !Has(plain, L"Program"));
    // "PROP= value": the value after a bare "NAME=" is masked too, a following switch is not
    const std::wstring spaced = MaskCommandLine(L"setup.exe PASSWORD= Secret2 /quiet");
    CHECK(!Has(spaced, L"Secret2") && Has(spaced, L"PASSWORD=***") && Has(spaced, L"/quiet"));
    const std::wstring spacedQuoted = MaskCommandLine(L"setup.exe TOKEN= \"two words\" X=1");
    CHECK(!Has(spacedQuoted, L"two words") && !Has(spacedQuoted, L"words") && Has(spacedQuoted, L"X=***"));
}

// Number of ACEs and the type and mask of the first ACE of the SACL of an SDDL string.
struct AclInfo
{
    bool parsed = false;
    int daclAces = 0;
    bool daclProtected = false;
    bool hasLabel = false;
    DWORD labelMask = 0;
};

AclInfo Inspect(const std::wstring& sddl)
{
    AclInfo info;
    PSECURITY_DESCRIPTOR sd = nullptr;
    if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(sddl.c_str(), SDDL_REVISION_1, &sd, nullptr))
    {
        return info;
    }

    info.parsed = true;
    SECURITY_DESCRIPTOR_CONTROL control = 0;
    DWORD revision = 0;
    GetSecurityDescriptorControl(sd, &control, &revision);
    info.daclProtected = (control & SE_DACL_PROTECTED) != 0;
    BOOL present = FALSE, defaulted = FALSE;
    PACL dacl = nullptr;
    if (GetSecurityDescriptorDacl(sd, &present, &dacl, &defaulted) && present && dacl)
    {
        info.daclAces = dacl->AceCount;
    }

    PACL sacl = nullptr;
    if (GetSecurityDescriptorSacl(sd, &present, &sacl, &defaulted) && present && sacl && sacl->AceCount > 0)
    {
        void* ace = nullptr;
        if (GetAce(sacl, 0, &ace) && static_cast<ACE_HEADER*>(ace)->AceType == SYSTEM_MANDATORY_LABEL_ACE_TYPE)
        {
            info.hasLabel = true;
            info.labelMask = static_cast<SYSTEM_MANDATORY_LABEL_ACE*>(ace)->Mask;
        }
    }

    LocalFree(sd);
    return info;
}

void Acls()
{
    const std::wstring sid = L"S-1-5-21-1-2-3-1001";
    const std::wstring elevated = WorkDirSddl(true, sid);
    CHECK(!Has(elevated, sid.c_str()));                      // no ACE for the user
    CHECK(elevated == L"D:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)S:(ML;OICI;NWNRNX;;;HI)");
    const AclInfo e = Inspect(elevated);
    CHECK(e.parsed && e.daclProtected && e.daclAces == 2);   // SYSTEM and Administrators only, nothing inherited
    CHECK(e.hasLabel && e.labelMask == (SYSTEM_MANDATORY_LABEL_NO_WRITE_UP | SYSTEM_MANDATORY_LABEL_NO_READ_UP | SYSTEM_MANDATORY_LABEL_NO_EXECUTE_UP));
    const std::wstring normal = WorkDirSddl(false, sid);
    CHECK(Has(normal, sid.c_str()));
    const AclInfo n = Inspect(normal);
    CHECK(n.parsed && n.daclProtected && n.daclAces == 3 && !n.hasLabel);
    const AclInfo l = Inspect(LogDirSddl());
    CHECK(l.parsed && l.daclProtected && l.daclAces == 3 && l.hasLabel && l.labelMask == SYSTEM_MANDATORY_LABEL_NO_WRITE_UP); // the parent must still read
    CHECK(Has(LogDirSddl(), L";IU)"));                       // interactive user: read and delete only (no FA, no write bits)
    CHECK(!Has(LogDirSddl(), L"FA;;;IU"));
}

void Tokens()
{
    CHECK(IsHexToken(L"0123456789abcdefABCDEF0123456789", 16, 64));
    CHECK(!IsHexToken(L"0123456789abcde", 16, 64));          // too short
    CHECK(!IsHexToken(L"..\\..\\evil0123456789abcdef", 16, 64));
    CHECK(!IsHexToken(L"0123456789abcdeg", 16, 64));
    CHECK(!IsHexToken(L"", 1, 4));
    const std::wstring dir = ElevatedLogDir(L"00ff00ff00ff00ff");
    CHECK(!dir.empty() && Has(dir, L"\\Temp\\Installo-log-00ff00ff00ff00ff"));
    CHECK(DerivedMsiLogPath(L"C:\\t\\setup.log") == L"C:\\t\\setup-msi.log");
    CHECK(DerivedMsiLogPath(L"C:\\t.d\\setup") == L"C:\\t.d\\setup-msi.log");
}

void LayoutMarker()
{
    const std::wstring manifest = L"aa11";
    const std::string marker = BuildLayoutMarker(manifest, {{L"a.exe", L"0102"}, {L"b.exe", L"0304"}});
    std::wstring hash;
    CHECK(LookupLayoutMarker(marker, L"aa11", L"a.exe", hash) && hash == L"0102");
    CHECK(LookupLayoutMarker(marker, L"AA11", L"b.exe", hash) && hash == L"0304");
    hash = L"keep";
    CHECK(!LookupLayoutMarker(marker, L"bb22", L"a.exe", hash) && hash == L"keep");   // another bundle's layout
    CHECK(!LookupLayoutMarker(marker, L"aa11", L"c.exe", hash));                       // file not listed
    CHECK(!LookupLayoutMarker(marker, L"", L"a.exe", hash));                           // no manifest hash
    CHECK(!LookupLayoutMarker("a.exe=0102\n", L"aa11", L"a.exe", hash));               // no header
    CHECK(!LookupLayoutMarker("", L"aa11", L"a.exe", hash));
    CHECK(!LookupLayoutMarker("installo-layout 1\r\nmanifest=aa11\r\n", L"aa11", L"a.exe", hash));
    CHECK(LookupLayoutMarker("installo-layout 1\r\nmanifest=aa11\r\na.exe=ff\r\n", L"aa11", L"a.exe", hash) && hash == L"ff"); // CRLF tolerated
}

void DownloadLimits()
{
    uint64_t limit = 0;
    CHECK(DownloadLimit(0, 0, limit) && limit == kMaxDownloadBytes);                    // nothing known: the hard cap
    CHECK(DownloadLimit(1000, 0, limit) && limit == 1000);                              // the manifest size
    CHECK(DownloadLimit(0, 500, limit) && limit == 500);                                // Content-Length
    CHECK(DownloadLimit(1000, 800, limit) && limit == 800);                             // the server announces less: it may not send more
    CHECK(!DownloadLimit(1000, 1001, limit));                                           // announces more than the manifest allows
    CHECK(!DownloadLimit(0, kMaxDownloadBytes + 1, limit));                             // announces more than the hard cap
    CHECK(DownloadLimit(0, kMaxDownloadBytes, limit) && limit == kMaxDownloadBytes);
    CHECK(DownloadLimit(kMaxDownloadBytes * 2, 0, limit) && limit == kMaxDownloadBytes); // a huge manifest size is still capped
}

void SignersAndProducts()
{
    const std::vector<std::wstring> ms = {L"Microsoft Corporation"};
    CHECK(SignerNameAccepted(L"Microsoft Corporation", ms));
    CHECK(SignerNameAccepted(L"microsoft corporation", ms));
    CHECK(!SignerNameAccepted(L"Microsoft Corporation Ltd", ms));   // exact, never a substring
    CHECK(!SignerNameAccepted(L"Not Microsoft Corporation", ms));
    CHECK(!SignerNameAccepted(L"", ms));
    CHECK(!SignerNameAccepted(L"Microsoft Corporation", {}));
    const std::vector<std::wstring> texts = {L"Microsoft Visual C++ 2015-2022 Redistributable (x64) - 14.38", L"vc_redist.x64.exe"};
    CHECK(ProductMatches(L"Visual C++", texts));
    CHECK(ProductMatches(L"visual c++", texts));
    CHECK(ProductMatches(L".NET|Visual C++", texts));              // alternatives
    CHECK(ProductMatches(L"vc_redist", texts));
    CHECK(!ProductMatches(L".NET|WebView2", texts));
    CHECK(!ProductMatches(L"", texts));                            // nothing expected means nothing is accepted
    CHECK(!ProductMatches(L"||", texts));
    CHECK(!ProductMatches(L"Visual C++", {}));
    CHECK(RevocationUnreachable(static_cast<long>(0x800B010E)));
    CHECK(RevocationUnreachable(static_cast<long>(0x80092013)));
    CHECK(RevocationUnreachable(static_cast<long>(0x80092012)));
    CHECK(!RevocationUnreachable(0));
    CHECK(!RevocationUnreachable(static_cast<long>(0x800B0101)));  // expired
    CHECK(!RevocationUnreachable(static_cast<long>(0x80096010)));  // TRUST_E_BAD_DIGEST
    CHECK(!RevocationUnreachable(static_cast<long>(0x800B010C)));  // CERT_E_REVOKED
}

std::wstring TempFolder()
{
    wchar_t temp[MAX_PATH];
    const DWORD n = GetTempPathW(_countof(temp), temp);
    const std::wstring dir = std::wstring(temp, n) + L"installo-selftest-" + std::to_wstring(GetCurrentProcessId()) + L"-" + std::to_wstring(GetTickCount64());
    CreateDirectoryW(dir.c_str(), nullptr);
    return dir;
}

void Touch(const std::wstring& path, const char* text)
{
    HANDLE h = CreateFileW(path.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
    DWORD written = 0;
    if (h != INVALID_HANDLE_VALUE)
    {
        WriteFile(h, text, static_cast<DWORD>(std::strlen(text)), &written, nullptr);
        CloseHandle(h);
    }
}

void FilesAndLog()
{
    const std::wstring dir = TempFolder();
    const std::wstring a = dir + L"\\a.txt", b = dir + L"\\b.txt", link = dir + L"\\link.txt";
    Touch(a, "one");
    Touch(b, "one");
    CHECK(SameFile(a, a));
    CHECK(!SameFile(a, b));                                  // same content, different file
    CHECK(!SameFile(a, dir + L"\\missing.txt"));
    if (CreateHardLinkW(link.c_str(), a.c_str(), nullptr))
    {
        CHECK(SameFile(a, link));                            // the identity is the file, not the name
    }

    HANDLE h = CreateFileW(a.c_str(), FILE_READ_ATTRIBUTES, FILE_SHARE_READ, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
    CHECK(!FileIdText(h).empty());
    CloseHandle(h);
    CHECK(FileIdText(INVALID_HANDLE_VALUE).empty());

    // The log: no path means no log; an existing file is appended to (not elevated), a new one is created.
    LogOpen(L"");
    CHECK(LogPath().empty());
    const std::wstring log = dir + L"\\x.log";
    LogOpen(log);
    CHECK(LogPath() == log && GetFileAttributesW(log.c_str()) != INVALID_FILE_ATTRIBUTES);
    Log(L"first %s", L"entry");
    LogOpen(log);
    // Elevated (a CI runner is): an existing file is never reused, the second run writes to a new name next to it.
    const std::wstring secondLog = LogPath();
    CHECK(IsElevated() ? secondLog != log && !secondLog.empty() : secondLog == log);
    Log(L"second");
    LogOpen(L"");
    const auto readLog = [](const std::wstring& path) {
        HANDLE r = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
        char buffer[512] = {};
        DWORD read = 0;
        if (r != INVALID_HANDLE_VALUE)
        {
            ReadFile(r, buffer, sizeof(buffer) - 1, &read, nullptr);
            CloseHandle(r);
        }

        return std::string(buffer, read);
    };
    CHECK(readLog(log).find("first entry") != std::string::npos && readLog(secondLog).find("second") != std::string::npos);

    CreateDirectoryW((dir + L"\\sub").c_str(), nullptr);
    Touch(dir + L"\\sub\\c.txt", "x");
    DeleteTree(dir);
    CHECK(GetFileAttributesW(dir.c_str()) == INVALID_FILE_ATTRIBUTES);
}

void Junction(const std::wstring& link, const std::wstring& target)
{
    _wsystem((L"mklink /J \"" + link + L"\" \"" + target + L"\" >nul").c_str());
    CHECK(GetFileAttributesW(link.c_str()) != INVALID_FILE_ATTRIBUTES && (GetFileAttributesW(link.c_str()) & FILE_ATTRIBUTE_REPARSE_POINT));
}

// A junction in place of a cache folder, or inside it: what it points to is never emptied.
void DeleteTreeAndLinks()
{
    const std::wstring dir = TempFolder();
    const std::wstring target = dir + L"\\target", cache = dir + L"\\cache";
    CreateDirectoryW(target.c_str(), nullptr);
    Touch(target + L"\\keep.txt", "x");
    Junction(cache, target);
    DeleteTree(cache);
    CHECK(GetFileAttributesW(cache.c_str()) == INVALID_FILE_ATTRIBUTES && GetFileAttributesW((target + L"\\keep.txt").c_str()) != INVALID_FILE_ATTRIBUTES);
    CreateDirectoryW(cache.c_str(), nullptr);
    Junction(cache + L"\\inner", target);
    DeleteTree(cache);
    CHECK(GetFileAttributesW(cache.c_str()) == INVALID_FILE_ATTRIBUTES && GetFileAttributesW((target + L"\\keep.txt").c_str()) != INVALID_FILE_ATTRIBUTES);
    DeleteTree(dir);
}

// Elevated or not, the thread can write the user's own folders and HKCU but nothing that needs an administrator, also not through a junction.
void PlainUser()
{
    const std::wstring dir = TempFolder();
    wchar_t windows[MAX_PATH];
    GetWindowsDirectoryW(windows, _countof(windows));
    const std::wstring link = dir + L"\\link", name = L"\\installo-selftest.txt";
    Junction(link, windows);
    auto create = [](const std::wstring& path)
    {
        HANDLE h = CreateFileW(path.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL | FILE_FLAG_DELETE_ON_CLOSE, nullptr);
        if (h == INVALID_HANDLE_VALUE) return false;
        CloseHandle(h);
        return true;
    };
    {
        const AsPlainUser plain(true);
        CHECK(plain.Ok());
        CHECK(create(dir + L"\\own.txt"));
        CHECK(!create(windows + name) && !create(link + name));
        HKEY key = nullptr;
        CHECK(RegOpenKeyExW(HKEY_CURRENT_USER, L"Software", 0, KEY_CREATE_SUB_KEY, &key) == ERROR_SUCCESS);
        if (key) RegCloseKey(key);
        CHECK(RegOpenKeyExW(HKEY_LOCAL_MACHINE, L"SOFTWARE", 0, KEY_CREATE_SUB_KEY, &key) != ERROR_SUCCESS);
    }

    HANDLE token = nullptr;
    CHECK(!OpenThreadToken(GetCurrentThread(), TOKEN_QUERY, TRUE, &token) && GetLastError() == ERROR_NO_TOKEN); // the rights are back
    CHECK(AsPlainUser(false).Ok());
    DeleteTree(dir);
}

// The identity check that Container::Open applies to the exe it reads: the mapped image of this very process.
void RunningImage()
{
    std::wstring error;
    HANDLE self = CreateFileW(SelfPath().c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
    CHECK(self != INVALID_HANDLE_VALUE);
    CHECK(IsRunningImage(self, error));
    CloseHandle(self);
    const std::wstring dir = TempFolder();
    const std::wstring other = dir + L"\\other.exe";
    Touch(other, "not the running image");
    HANDLE h = CreateFileW(other.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
    error.clear();
    CHECK(!IsRunningImage(h, error) && !error.empty());   // another file (a planted copy at the old path) is refused
    CloseHandle(h);
    CHECK(!IsRunningImage(INVALID_HANDLE_VALUE, error));
    // The identity lookup fails (no such device path): open in a normal run, refused in the elevated child.
    HANDLE again = CreateFileW(SelfPath().c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
    error.clear();
    CHECK(IsRunningImage(again, error, false, L"\\Device\\NoSuchVolume\\x.exe"));
    CHECK(!IsRunningImage(again, error, true, L"\\Device\\NoSuchVolume\\x.exe") && !error.empty());
    error.clear();
    CHECK(!IsRunningImage(again, error, true, L"") && !error.empty());
    CloseHandle(again);
    DeleteTree(dir);
}

// Parses into a fresh object (ParseJson appends to what it is given).
bool JsonOk(const char* text, Json& out)
{
    out = Json();
    std::wstring error;
    return ParseJson(text, out, error);
}

void JsonStrings()
{
    Json j;
    CHECK(JsonOk("{\"a\":\"\\u00e9\\u0041\"}", j) && j.Str(L"a") == L"\u00e9A");
    CHECK(JsonOk("{\"a\":\"\\ud83d\\ude00\"}", j) && j.Str(L"a").size() == 2 && j.Str(L"a")[0] == 0xD83D && j.Str(L"a")[1] == 0xDE00); // a valid pair
    CHECK(!JsonOk("{\"a\":\"\\ude00\"}", j));               // a low surrogate alone (used to underflow when paired later)
    CHECK(!JsonOk("{\"a\":\"\\ud83d\"}", j));               // a high surrogate at the end
    CHECK(!JsonOk("{\"a\":\"\\ud83dx\"}", j));              // a high surrogate followed by text
    CHECK(!JsonOk("{\"a\":\"\\ud83d\\u0041\"}", j));        // a high surrogate followed by an ordinary escape
    CHECK(!JsonOk("{\"a\":\"\\ud83d\\ud83d\"}", j));        // two high surrogates
    CHECK(!JsonOk("{\"a\":\"\\u12G4\"}", j));               // not hex
    CHECK(!JsonOk("{\"a\":\"\\u12\"}", j));                 // too short
    CHECK(JsonOk("{\"a\":\"\\ud800\\udc00\"}", j));         // the lowest pair
    CHECK(JsonOk("{\"a\":\"\\udbff\\udfff\"}", j));         // the highest pair
}

bool LoadTest(const char* prerequisite, Manifest& m, std::wstring& error)
{
    m = bs::Manifest();
    const std::string text = std::string("{\"format\":1,\"product\":{\"name\":\"P\",\"version\":\"1.0\"},\"msi\":{\"payload\":\"msi/p.msi\",\"fileName\":\"p.msi\",\"size\":1,\"sha256\":\"00\"},\"prerequisites\":[")
        + prerequisite + "]}";
    Json root;
    return ParseJson(text, root, error) && LoadManifest(root, m, error);
}

void ManifestRules()
{
    Manifest m;
    std::wstring error;
    // a download with neither a pinned hash nor signers would run anything from the network elevated
    CHECK(!LoadTest("{\"id\":\"x\",\"fileName\":\"x.exe\",\"url\":\"https://e.example/x.exe\"}", m, error));
    CHECK(LoadTest("{\"id\":\"x\",\"fileName\":\"x.exe\",\"url\":\"https://e.example/x.exe\",\"sha256\":\"00\"}", m, error));
    CHECK(LoadTest("{\"id\":\"x\",\"fileName\":\"x.exe\",\"url\":\"https://e.example/x.exe\",\"signers\":[\"Microsoft Corporation\"],\"expectedProduct\":\"Visual C++|vc_redist\"}", m, error));
    CHECK(m.prereqs.size() == 1 && m.prereqs[0].expectedProduct == L"Visual C++|vc_redist" && m.prereqs[0].signers.size() == 1);
    CHECK(LoadTest("{\"id\":\"x\",\"fileName\":\"x.exe\",\"payload\":\"prereq/x/x.exe\"}", m, error)); // embedded: pinned by the container
    CHECK(!LoadTest("{\"id\":\"x\",\"fileName\":\"x.exe\"}", m, error));                                // neither url nor payload
}

bool LoadChainTest(const char* chain, Manifest& m, std::wstring& error)
{
    m = bs::Manifest();
    const std::string sha(64, 'a');
    const std::string text = std::string("{\"format\":2,\"product\":{\"name\":\"P\",\"version\":\"1.0\"},\"msi\":{\"payload\":\"msi/p.msi\",\"fileName\":\"p.msi\",\"size\":1,\"sha256\":\"")
        + sha + "\"},\"prerequisites\":[],\"registration\":{\"bundleId\":\"{11111111-1111-1111-1111-111111111111}\",\"upgradeCode\":\"{22222222-2222-2222-2222-222222222222}\",\"version\":\"1.0\",\"displayName\":\"P\",\"publisher\":\"Acme\",\"perUser\":false},\"chain\":["
        + chain + "]}";
    Json root;
    return ParseJson(text, root, error) && LoadManifest(root, m, error);
}

void ChainManifest()
{
    Manifest m;
    std::wstring error;
    const std::string sha(64, 'b');
    const std::string product = "{\"id\":\"product\",\"kind\":\"product\",\"productCode\":\"{33333333-3333-3333-3333-333333333333}\",\"successExitCodes\":[0,3010]}";
    const std::string agent = "{\"id\":\"agent\",\"displayName\":\"Agent\",\"kind\":\"msi\",\"payload\":\"chain/agent/a.msi\",\"fileName\":\"a.msi\",\"sha256\":\"" + sha
        + "\",\"productCode\":\"{44444444-4444-4444-4444-444444444444}\",\"vital\":false,\"visible\":true,\"properties\":[{\"name\":\"MODE\",\"value\":\"x\\\"y\"}],"
          "\"when\":{\"arch\":[\"x64\",\"arm64\"],\"minOsBuild\":19041,\"property\":\"AGENT=1\"}}";
    const std::string tool = "{\"id\":\"tool\",\"kind\":\"exe\",\"url\":\"https://e.example/t.exe\",\"fileName\":\"t.exe\",\"sha256\":\"" + sha
        + "\",\"args\":\"/S\",\"uninstallArgs\":\"/S /uninstall\"}";
    CHECK(LoadChainTest((agent + "," + product + "," + tool).c_str(), m, error));
    CHECK(m.chain.size() == 3 && m.bundleId == L"{11111111-1111-1111-1111-111111111111}" && m.publisher == L"Acme" && !m.perUser);
    if (m.chain.size() == 3)
    {
        const Prereq& a = m.chain[0];
        CHECK(!a.vital && a.visible && a.properties.size() == 1 && a.whenArch.size() == 2 && a.whenMinBuild == 19041 && a.whenProperty == L"AGENT=1");
        CHECK(m.chain[1].payload == L"msi/p.msi" && m.chain[1].fileName == L"p.msi"); // the product is the MSI of the manifest
        CHECK(m.chain[2].uninstallArgs == L"/S /uninstall" && m.chain[2].vital);
    }

    CHECK(!LoadChainTest(agent.c_str(), m, error));                                  // no product
    CHECK(!LoadChainTest((product + "," + product).c_str(), m, error));              // the product twice
    const std::string unpinned = "{\"id\":\"t\",\"kind\":\"exe\",\"url\":\"https://e.example/t.exe\",\"fileName\":\"t.exe\"}";
    CHECK(!LoadChainTest((product + "," + unpinned).c_str(), m, error));             // every chain package is pinned
    const std::string noCode = "{\"id\":\"a\",\"kind\":\"msi\",\"payload\":\"chain/a/a.msi\",\"fileName\":\"a.msi\",\"sha256\":\"" + sha + "\"}";
    CHECK(!LoadChainTest((product + "," + noCode).c_str(), m, error));               // an msi without its ProductCode cannot be removed
    const std::string patch = "{\"id\":\"p\",\"kind\":\"msp\",\"payload\":\"chain/p/p.msp\",\"fileName\":\"p.msp\",\"sha256\":\"" + sha + "\"}";
    CHECK(!LoadChainTest((product + "," + patch).c_str(), m, error));                // an msp without its patch code
}

void ChainHelpers()
{
    CHECK(!MayRunCachedSetup(true, TokenElevationTypeFull));    // per user cache, elevated through UAC: the user could have replaced it
    CHECK(MayRunCachedSetup(true, TokenElevationTypeLimited) && MayRunCachedSetup(true, TokenElevationTypeDefault));
    CHECK(MayRunCachedSetup(false, TokenElevationTypeFull));    // per machine cache: administrators only
    const std::wstring id = L"{11111111-1111-1111-1111-11111111111a}";
    CHECK(IsBundleEntry(id, L"1") && IsBundleEntry(id, L"1.2.3.4"));
    CHECK(!IsBundleEntry(id, L"") && !IsBundleEntry(id, L"1..2") && !IsBundleEntry(id, L"1.2.3.4.5") && !IsBundleEntry(id, L"9999999999") && !IsBundleEntry(id, L"1.x"));
    CHECK(!IsBundleEntry(L"Acme", L"1.0") && !IsBundleEntry(L"{11111111-1111-1111-1111-11111111111g}", L"1.0") && !IsBundleEntry(L"{11111111x1111-1111-1111-111111111111}", L"1.0"));
    CHECK(CompareVersions(L"1.2.3", L"1.2.3.0") == 0);
    CHECK(CompareVersions(L"1.10", L"1.9") == 1);
    CHECK(CompareVersions(L"2.0", L"10.0") == -1);

    Prereq p;
    const std::vector<std::pair<std::wstring, std::wstring>> none, agent{{L"AGENT", L"1"}}, other{{L"AGENT", L"0"}}, lower{{L"agent", L"1"}};
    CHECK(WhenHolds(p, L"x86", 1, none)); // no condition
    p.whenArch = {L"x64", L"arm64"};
    CHECK(WhenHolds(p, L"ARM64", 22000, none) && !WhenHolds(p, L"x86", 22000, none));
    p.whenMinBuild = 19041;
    CHECK(WhenHolds(p, L"x64", 19041, none) && !WhenHolds(p, L"x64", 19040, none));
    p.whenProperty = L"AGENT=1";
    CHECK(WhenHolds(p, L"x64", 22631, agent) && !WhenHolds(p, L"x64", 22631, other) && !WhenHolds(p, L"x64", 22631, none));
    CHECK(!WhenHolds(p, L"x64", 22631, lower)); // property names are case sensitive
    p.whenProperty = L"AGENT";
    CHECK(WhenHolds(p, L"x64", 22631, other) && !WhenHolds(p, L"x64", 22631, {{L"AGENT", L""}}));

    Prereq msi;
    msi.kind = L"msi";
    msi.productCode = L"{44444444-4444-4444-4444-444444444444}";
    msi.properties = {{L"MODE", L"a\"b"}};
    msi.args = L"REBOOT=ReallySuppress";
    CHECK(MsiexecArgs(msi, ChainAction::Install, L"C:\\w\\a.msi", L"", L"C:\\l.log")
          == L"/i \"C:\\w\\a.msi\" /qn /norestart /l*v \"C:\\l.log\" ARPSYSTEMCOMPONENT=\"1\" MODE=\"a\"\"b\" REBOOT=ReallySuppress");
    CHECK(MsiexecArgs(msi, ChainAction::Uninstall, L"", L"", L"") == L"/x {44444444-4444-4444-4444-444444444444} /qn /norestart");
    msi.visible = true;
    CHECK(MsiexecArgs(msi, ChainAction::Repair, L"a.msi", L"", L"").find(L"/i \"a.msi\" REINSTALL=ALL REINSTALLMODE=vomus /qn /norestart MODE=") == 0);

    Prereq msp;
    msp.kind = L"msp";
    msp.patchCode = L"{55555555-5555-5555-5555-555555555555}";
    CHECK(MsiexecArgs(msp, ChainAction::Install, L"p.msp", L"", L"") == L"/update \"p.msp\" /qn /norestart");
    CHECK(MsiexecArgs(msp, ChainAction::Uninstall, L"", L"{T}", L"") == L"/package {T} MSIPATCHREMOVE=\"{55555555-5555-5555-5555-555555555555}\" /qn /norestart");
    CHECK(MsiexecArgs(msp, ChainAction::Repair, L"p.msp", L"", L"").empty());

    Prereq exe;
    exe.kind = L"exe";
    exe.args = L"/S";
    exe.uninstallArgs = L"/S /remove";
    CHECK(MsiexecArgs(exe, ChainAction::Install, L"t.exe", L"", L"").empty());
    CHECK(ExeArgs(exe, ChainAction::Install) == L"/S" && ExeArgs(exe, ChainAction::Uninstall) == L"/S /remove" && ExeArgs(exe, ChainAction::Repair).empty());
    CHECK(IdListed({L"agent", L"product"}, L"PRODUCT") && !IdListed({L"agent"}, L"tool"));
}

} // namespace

int main()
{
    Versions();
    RegistryRules();
    FileMsiServiceDriverRules();
    DotnetAppxAndUnknownRules();
    MatchAllAnyAndEmpty();
    LogMasking();
    Acls();
    Tokens();
    LayoutMarker();
    DownloadLimits();
    SignersAndProducts();
    FilesAndLog();
    DeleteTreeAndLinks();
    PlainUser();
    RunningImage();
    JsonStrings();
    ManifestRules();
    ChainManifest();
    ChainHelpers();
    std::printf("%d checks, %d failed\n", g_checks, g_failures);
    return g_failures == 0 ? 0 : 1;
}
