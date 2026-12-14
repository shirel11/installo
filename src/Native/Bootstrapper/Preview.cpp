// Installo bootstrapper: developer preview. Compiled only by build-native.ps1 -Preview (INSTALLO_BS_PREVIEW); a normal build has none of this.
//
//   InstalloSetup.exe /preview page=welcome|prereqs|progress|finish|error|denied [lang=he] [dark=0|1] [rows=N] [scroll=DIPs|-1]
//                     [focus=ROW] [pct=42] [dpi=96|144|192] [kind=verify|download|hash|signer|product|root|large|install|msi|cancelled] [reboot=1] [shot=C:\x.png]
//
// It renders a fake manifest, never reads the container, never detects, installs or downloads, and with shot= writes a PNG and exits.
#ifdef INSTALLO_BS_PREVIEW
#include "Common.h"

#include <algorithm>

namespace bs
{
namespace
{

struct Sample
{
    const wchar_t* name;
    bool installed, optional, selected;
};

// Mixed on purpose: installed, required, optional ticked and unticked, names that start or end with punctuation or digits.
const Sample kSamples[] = {
    {L".NET Desktop Runtime 8.0 (x64)", true, false, true},
    {L"Visual C++ 2015-2022 Redistributable (x64)", false, false, true},
    {L"SQL Server 2022 Express LocalDB", false, true, true},
    {L"Microsoft Edge WebView2 Runtime", true, false, true},
    {L"Windows App SDK 1.5 Runtime", false, false, true},
    {L"ODBC Driver 18 for SQL Server", false, true, false},
    {L"Contoso Barcode Scanner Driver", false, false, true},
    {L".NET Framework 4.8.1", true, false, true},
    {L"Java 17 Runtime (Temurin)", false, true, true},
    {L"Python 3.12 Runtime", false, true, false},
    {L"Redis 7 for Windows Service", false, false, true},
    {L"Node.js 20 LTS (x64)", true, false, true},
};

std::wstring Arg(const Options& o, const wchar_t* key)
{
    for (const auto& kv : o.previewArgs)
    {
        if (kv.first == key) return kv.second;
    }

    return L"";
}

int IntArg(const Options& o, const wchar_t* key, int def)
{
    const std::wstring v = Arg(o, key);
    return v.empty() ? def : _wtoi(v.c_str());
}

} // namespace

int RunPreview(const Options& options)
{
    PreviewSpec spec;
    spec.page = Lower(Arg(options, L"page"));
    if (spec.page.empty()) spec.page = L"welcome";
    spec.kind = Lower(Arg(options, L"kind"));
    spec.shot = Arg(options, L"shot");
    spec.dark = Arg(options, L"dark").empty() ? -1 : IntArg(options, L"dark", 0);
    spec.pct = IntArg(options, L"pct", 42);
    spec.dpi = IntArg(options, L"dpi", 0);
    spec.scroll = IntArg(options, L"scroll", 0);
    spec.focus = IntArg(options, L"focus", -1);
    spec.reboot = IntArg(options, L"reboot", 0) != 0;
    const bool hebrew = Lower(Arg(options, L"lang")) == L"he";
    const int rows = std::clamp(IntArg(options, L"rows", 4), 0, 60);

    SetLanguage(hebrew);
    Engine engine;
    Manifest& m = engine.manifest;
    m.productName = L"Contoso Sample";
    m.productVersion = L"2.4.1";
    m.manufacturer = L"Contoso Ltd";
    m.platform = L"x64";
    m.hebrew = hebrew;
    m.rtl = hebrew;
    m.language = hebrew ? 1037 : 1033;
    for (int i = 0; i < rows; i++)
    {
        Prereq p;
        const size_t n = _countof(kSamples);
        const Sample& s = kSamples[static_cast<size_t>(i) % n];
        p.id = L"sample" + std::to_wstring(i);
        p.name = static_cast<size_t>(i) < n ? s.name : std::wstring(s.name) + L" " + std::to_wstring(i / static_cast<int>(n) + 1);
        if (hebrew && i == 6) p.name = L"מנהל התקן לסורק ברקוד Contoso (v2.1)"; // right to left name with a Latin part
        p.installed = s.installed;
        p.optional = s.optional;
        p.selected = s.selected;
        p.requiresAdmin = true;
        m.prereqs.push_back(std::move(p));
    }

    Progress& pr = engine.progress;
    const std::wstring step = rows > 1 ? m.prereqs[1].name : L"Prerequisite";
    pr.steps = 5;
    pr.step = 2;
    pr.phase = Phase::Downloading;
    pr.title = Trf(Str::StepDownload, {step});
    pr.download.total = 80ull * 1024 * 1024;
    pr.download.done = pr.download.total.load() * static_cast<uint64_t>(std::clamp(spec.pct, 0, 100)) / 100;
    pr.download.bytesPerSecond = 3ull * 1024 * 1024 + 400 * 1024;
    if (spec.page == L"finish" || spec.page == L"error")
    {
        pr.phase = Phase::Done;
        pr.finished = true;
        pr.exitCode = spec.reboot ? kExitRebootRequired : 0;
        pr.rebootPending = spec.reboot;
    }

    if (spec.page == L"error")
    {
        const std::wstring name = L"SQL Server 2022 Express LocalDB";
        pr.failed = true;
        pr.exitCode = kExitFailure;
        pr.rebootPending = false;
        if (spec.kind == L"download") pr.failText = Trf(Str::HttpStatus, {L"404"});
        else if (spec.kind == L"hash") pr.failText = Trf(Str::HashMismatch, {name});
        else if (spec.kind == L"signer") pr.failText = Trf(Str::NamedError, {name, Trf(Str::SignerNotAccepted, {L"Unknown Publisher Ltd"})});
        else if (spec.kind == L"product") pr.failText = Trf(Str::NamedError, {name, Trf(Str::ProductNotAccepted, {L"Microsoft Edge Update"})});
        else if (spec.kind == L"root") pr.failText = Trf(Str::NamedError, {name, Trf(Str::NotMicrosoftRoot)});
        else if (spec.kind == L"large") pr.failText = Trf(Str::DownloadTooLarge, {L"2.4 GB"});
        else if (spec.kind == L"install") pr.failText = Trf(Str::PrereqFailed, {name, L"1603"});
        else if (spec.kind == L"msi") pr.failText = Trf(Str::MsiFailed, {L"1603"});
        else if (spec.kind == L"cancelled")
        {
            pr.exitCode = kExitUserCancel;
            pr.failText = Trf(Str::CancelledText);
        }
        else
        {
            pr.exitCode = kExitVerifyFailed;
            pr.failText = Trf(Str::VerifyFailed, {name, L"0", L"HKLM\\SOFTWARE\\Microsoft\\Microsoft SQL Server Local DB\\Installed Versions\\16.0 >= 16.0"});
        }
    }

    return RunUiPreview(engine, spec);
}

} // namespace bs
#endif
