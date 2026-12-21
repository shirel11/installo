// Installo Embedded UI: the window. Everything here runs on the dedicated UI thread.
//
// Rendering: Direct2D (ID2D1DCRenderTarget over a back buffer DIB, so child windows and DWM Mica both work) and
// DirectWrite. Focusable elements are real Win32 controls (owner drawn buttons, EDIT, checkbox, RichEdit) so keyboard
// navigation and screen readers work. RTL: the top level window uses WS_EX_LAYOUTRTL, child positions are authored in
// left to right coordinates and mirrored by Windows, and Direct2D drawing is mirrored by hand (see Mir).
#include "Common.h"

#include <d2d1.h>
#include <dwmapi.h>
#include <dwrite.h>
#include <exdisp.h>
#include <richedit.h>
#include <servprov.h>
#include <shellapi.h>
#include <shldisp.h>
#include <shlobj.h>
#include <shobjidl.h>
#include <uxtheme.h>
#include <wincodec.h>
#include <windowsx.h>
#include <wrl/client.h>

#include <algorithm>
#include <array>
#include <cmath>
#include <cstdio>
#include <cwchar>
#include <map>
#include <memory>
#include <thread>

#pragma comment(lib, "d2d1.lib")
#pragma comment(lib, "dwrite.lib")
#pragma comment(lib, "dwmapi.lib")
#pragma comment(lib, "uxtheme.lib")
#pragma comment(lib, "windowscodecs.lib")
#pragma comment(lib, "ole32.lib")
#pragma comment(lib, "oleaut32.lib")
#pragma comment(lib, "shell32.lib")
#pragma comment(lib, "user32.lib")
#pragma comment(lib, "gdi32.lib")
#pragma comment(lib, "advapi32.lib")
#pragma comment(lib, "shlwapi.lib")

using Microsoft::WRL::ComPtr;

extern "C" IMAGE_DOS_HEADER __ImageBase;

#ifndef DWMWA_USE_IMMERSIVE_DARK_MODE
#define DWMWA_USE_IMMERSIVE_DARK_MODE 20
#endif
#ifndef DWMWA_SYSTEMBACKDROP_TYPE
#define DWMWA_SYSTEMBACKDROP_TYPE 38
#endif
#ifndef DWMWA_WINDOW_CORNER_PREFERENCE
#define DWMWA_WINDOW_CORNER_PREFERENCE 33
#endif

namespace eui
{
namespace
{
/// Text for a standard Win32 control (check box, radio button, combo box, window title) of a right to left window, where the system reads the
/// whole text right to left: the left to right parts get their own order. Text that is only Latin becomes one left to right run.
std::wstring BidiText(bool rtl, const std::wstring& text)
{
    if (!rtl)
    {
        return text;
    }

    if (!pages::HasRtl(text) && pages::HasLtr(text))
    {
        return L"\x202A" + text + L"\x202C";
    }

    return pages::IsolateLtr(text);
}

/// Reading direction and alignment of a text in a right to left window. Text with a Hebrew or Arabic letter (or no letters at all) reads right to
/// left and starts at the right edge. Text that is only Latin (an English label, a path, a product name such as "3-Axis Mill Controller")
/// reads left to right, so its digits, hyphens and full stops stay where they are, and is aligned to the right edge like the rest of the page.
void SetTextDirection(IDWriteTextFormat* fmt, bool rtl, const std::wstring& text, bool center)
{
    const bool latinOnly = rtl && !pages::HasRtl(text) && pages::HasLtr(text);
    fmt->SetReadingDirection(rtl && !latinOnly ? DWRITE_READING_DIRECTION_RIGHT_TO_LEFT : DWRITE_READING_DIRECTION_LEFT_TO_RIGHT);
    fmt->SetTextAlignment(center ? DWRITE_TEXT_ALIGNMENT_CENTER : latinOnly ? DWRITE_TEXT_ALIGNMENT_TRAILING : DWRITE_TEXT_ALIGNMENT_LEADING);
}


constexpr float kW = 640.0f;      // client size in DIPs
constexpr float kH = 480.0f;
constexpr float kFooterH = 64.0f;
constexpr float kMargin = 32.0f;
constexpr float kGlassH = 96.0f;   // height of the Mica (glass) band below the title bar
constexpr wchar_t kClass[] = L"InstalloEmbeddedUiWindow";

constexpr UINT WM_EUI_UPDATE = WM_APP + 1;
constexpr UINT WM_EUI_FINISH = WM_APP + 2;
constexpr UINT WM_EUI_CLOSE = WM_APP + 3;
constexpr UINT WM_EUI_MODAL = WM_APP + 4;
constexpr UINT_PTR kAnimTimer = 1;
constexpr UINT_PTR kCopiedTimer = 2;
constexpr UINT_PTR kShotTimer = 3;
constexpr UINT_PTR kSpinTimer = 4;
constexpr UINT_PTR kTrialTimer = 6; // trial: the simulated progress
constexpr UINT_PTR kShotCaptureTimer = 5;
constexpr UINT WM_EUI_TEST = WM_APP + 5;
constexpr UINT WM_EUI_FOOTERDONE = WM_APP + 6;
constexpr UINT WM_EUI_CHECKDONE = WM_APP + 8; // the validations of the checks section finished
constexpr UINT WM_EUI_TRIALQUIT = WM_APP + 7; // trial: a newer trial window asks this one to close (one trial window at a time)
constexpr int kFieldIdBase = 10000;  // custom page controls: 16 ids per field (main, browse, reveal, radios)
constexpr int kActionIdBase = 20000; // custom page test buttons
constexpr int kBlockIdBase = 30000;  // text, link and part controls of block layouts
constexpr int kFooterIdBase = 40000; // custom footer buttons (pages.json "buttons")
constexpr float kHostX = 26.0f;      // the page host (scrolling area of a custom page) inside the card, in DIPs
constexpr float kHostY = 98.0f;

enum ControlId
{
    ID_BACK = 1001, ID_NEXT, ID_BROWSE, ID_PATH, ID_ACCEPT, ID_LICENSE, ID_REPAIR, ID_REMOVE, ID_COPY, ID_FEATURES, ID_LAUNCH, ID_PAGEHOST = 1100,
};

enum class Page { Welcome, License, Folder, Ready, Maint, Progress, Finish, Custom, Features };

enum class ActionState { Idle, Running, Ok, Failed };

struct ModalRequest
{
    ModalKind kind;
    UINT flags;
    const std::wstring* text;
    int result;
};

// ---------------------------------------------------------------- palette

struct Palette
{
    D2D1_COLOR_F bg, card, cardBorder, text, textDim, accent, accentText, ctrl, ctrlBorder, ctrlHover, ctrlPress, footer,
        footerLine, disabled, error, success, field;
    COLORREF cText = 0, cCard = 0, cField = 0, cDim = 0;
    bool dark = false;
    bool highContrast = false;
};

D2D1_COLOR_F Rgb(unsigned rgb, float a = 1.0f)
{
    return D2D1::ColorF(((rgb >> 16) & 0xFF) / 255.0f, ((rgb >> 8) & 0xFF) / 255.0f, (rgb & 0xFF) / 255.0f, a);
}

/// a toward b by t (0..1).
D2D1_COLOR_F Blend(const D2D1_COLOR_F& a, const D2D1_COLOR_F& b, float t)
{
    return D2D1::ColorF(a.r + (b.r - a.r) * t, a.g + (b.g - a.g) * t, a.b + (b.b - a.b) * t, 1.0f);
}

D2D1_COLOR_F FromColorRef(COLORREF c)
{
    return D2D1::ColorF(GetRValue(c) / 255.0f, GetGValue(c) / 255.0f, GetBValue(c) / 255.0f, 1.0f);
}

COLORREF ToColorRef(const D2D1_COLOR_F& c)
{
    return RGB(static_cast<int>(c.r * 255.0f + 0.5f), static_cast<int>(c.g * 255.0f + 0.5f), static_cast<int>(c.b * 255.0f + 0.5f));
}

float Luminance(const D2D1_COLOR_F& c)
{
    auto lin = [](float v) { return v <= 0.03928f ? v / 12.92f : std::pow((v + 0.055f) / 1.055f, 2.4f); };
    return 0.2126f * lin(c.r) + 0.7152f * lin(c.g) + 0.0722f * lin(c.b);
}

float Contrast(const D2D1_COLOR_F& a, const D2D1_COLOR_F& b)
{
    const float la = Luminance(a), lb = Luminance(b);
    return (std::max(la, lb) + 0.05f) / (std::min(la, lb) + 0.05f);
}

bool AppsUseLightTheme()
{
    DWORD value = 1, size = sizeof(value);
    if (RegGetValueW(HKEY_CURRENT_USER, L"Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize", L"AppsUseLightTheme",
                     RRF_RT_REG_DWORD, nullptr, &value, &size) != ERROR_SUCCESS)
    {
        return true;
    }

    return value != 0;
}

D2D1_COLOR_F SystemAccent()
{
    DWORD value = 0, size = sizeof(value);
    if (RegGetValueW(HKEY_CURRENT_USER, L"Software\\Microsoft\\Windows\\DWM", L"AccentColor", RRF_RT_REG_DWORD, nullptr, &value, &size)
        == ERROR_SUCCESS)
    {
        return D2D1::ColorF((value & 0xFF) / 255.0f, ((value >> 8) & 0xFF) / 255.0f, ((value >> 16) & 0xFF) / 255.0f, 1.0f);
    }

    DWORD argb = 0;
    BOOL opaque = FALSE;
    if (SUCCEEDED(DwmGetColorizationColor(&argb, &opaque)))
    {
        return D2D1::ColorF(((argb >> 16) & 0xFF) / 255.0f, ((argb >> 8) & 0xFF) / 255.0f, (argb & 0xFF) / 255.0f, 1.0f);
    }

    return Rgb(0x0067C0);
}

std::wstring g_layoutPath; // preview only: layout=<file> writes the rectangles of the page (see Wnd::DumpLayout)
bool g_pictureMode = false; // preview only: the window exists to be captured as a PNG, so nothing may depend on activation, focus or the desktop behind it
int g_forceDark = -1; // preview only: -1 follow the system, 0 light, 1 dark

Palette MakePalette(int accentOverride)
{
    Palette p{};
    HIGHCONTRASTW hc{sizeof(hc)};
    if (SystemParametersInfoW(SPI_GETHIGHCONTRAST, sizeof(hc), &hc, 0) && (hc.dwFlags & HCF_HIGHCONTRASTON))
    {
        p.highContrast = true;
        p.bg = p.card = p.field = p.footer = FromColorRef(GetSysColor(COLOR_WINDOW));
        p.text = p.textDim = FromColorRef(GetSysColor(COLOR_WINDOWTEXT));
        p.accent = FromColorRef(GetSysColor(COLOR_HIGHLIGHT));
        p.accentText = FromColorRef(GetSysColor(COLOR_HIGHLIGHTTEXT));
        p.ctrl = p.ctrlHover = p.ctrlPress = FromColorRef(GetSysColor(COLOR_BTNFACE));
        p.ctrlBorder = p.cardBorder = p.footerLine = FromColorRef(GetSysColor(COLOR_WINDOWTEXT));
        p.disabled = FromColorRef(GetSysColor(COLOR_GRAYTEXT));
        p.error = p.success = FromColorRef(GetSysColor(COLOR_WINDOWTEXT));
        p.dark = Luminance(p.bg) < 0.3f;
    }
    else
    {
        p.dark = g_forceDark >= 0 ? g_forceDark == 1 : !AppsUseLightTheme();
        // ui.accent replaces the Windows accent color and gets the same contrast adjustment below
        D2D1_COLOR_F accent = accentOverride >= 0 ? Rgb(static_cast<unsigned>(accentOverride)) : SystemAccent();
        if (p.dark)
        {
            p.bg = Rgb(0x202020);
            p.card = Rgb(0x2B2B2B);
            p.cardBorder = Rgb(0x3D3D3D);
            p.text = Rgb(0xFFFFFF);
            p.textDim = Rgb(0xC8C8C8);
            p.ctrl = Rgb(0x343434);
            p.ctrlBorder = Rgb(0x4B4B4B);
            p.ctrlHover = Rgb(0x3D3D3D);
            p.ctrlPress = Rgb(0x2A2A2A);
            p.footer = Rgb(0x1C1C1C);
            p.footerLine = Rgb(0x303030);
            p.disabled = Rgb(0x7C7C7C);
            p.error = Rgb(0xFF99A4);
            p.success = Rgb(0x6CCB5F);
            p.field = Rgb(0x333333);
            // lighten dark accents so that they stay visible on the dark surface
            while (Luminance(accent) < 0.12f && accent.r + accent.g + accent.b < 2.7f)
            {
                accent = D2D1::ColorF(std::min(1.0f, accent.r + 0.08f), std::min(1.0f, accent.g + 0.08f), std::min(1.0f, accent.b + 0.08f));
            }
        }
        else
        {
            p.bg = Rgb(0xF3F3F3);
            p.card = Rgb(0xFBFBFB);
            p.cardBorder = Rgb(0xE0E0E0);
            p.text = Rgb(0x1A1A1A);
            p.textDim = Rgb(0x5A5A5A);
            p.ctrl = Rgb(0xFDFDFD);
            p.ctrlBorder = Rgb(0xD1D1D1);
            p.ctrlHover = Rgb(0xF4F4F4);
            p.ctrlPress = Rgb(0xEBEBEB);
            p.footer = Rgb(0xF0F0F0);
            p.footerLine = Rgb(0xDCDCDC);
            p.disabled = Rgb(0xA0A0A0);
            p.error = Rgb(0xC42B1C);
            p.success = Rgb(0x107C10);
            p.field = Rgb(0xFFFFFF);
            while (Luminance(accent) > 0.35f)
            {
                accent = D2D1::ColorF(accent.r * 0.9f, accent.g * 0.9f, accent.b * 0.9f);
            }
        }

        p.accent = accent;
        p.accentText = Contrast(accent, Rgb(0xFFFFFF)) >= Contrast(accent, Rgb(0x101010)) ? Rgb(0xFFFFFF) : Rgb(0x101010);
    }

    p.cText = ToColorRef(p.text);
    p.cCard = ToColorRef(p.card);
    p.cField = ToColorRef(p.field);
    p.cDim = ToColorRef(p.textDim);
    return p;
}

// ---------------------------------------------------------------- dynamic Win32 helpers

template <typename T>
T Proc(const wchar_t* module, const char* name)
{
    HMODULE m = GetModuleHandleW(module);
    if (!m)
    {
        m = LoadLibraryW(module);
    }

    return m ? reinterpret_cast<T>(GetProcAddress(m, name)) : nullptr;
}

UINT g_previewDpi = 0; // preview only: scale=<factor> draws at 96 * factor dpi (0 follows the monitor)

UINT DpiOf(HWND hwnd)
{
    if (g_previewDpi != 0)
    {
        return g_previewDpi;
    }

    using Fn = UINT(WINAPI*)(HWND);
    static const Fn fn = Proc<Fn>(L"user32.dll", "GetDpiForWindow");
    if (fn && hwnd)
    {
        const UINT d = fn(hwnd);
        if (d)
        {
            return d;
        }
    }

    HDC dc = GetDC(nullptr);
    const int d = GetDeviceCaps(dc, LOGPIXELSX);
    ReleaseDC(nullptr, dc);
    return d > 0 ? static_cast<UINT>(d) : 96u;
}

bool ReducedMotion()
{
    BOOL animations = TRUE;
    if (SystemParametersInfoW(SPI_GETCLIENTAREAANIMATION, 0, &animations, 0))
    {
        return !animations;
    }

    return false;
}

enum class PathCheck { Ok, Empty, Relative, Invalid, TooLong };

PathCheck CheckInstallDir(const std::wstring& path)
{
    if (path.empty())
    {
        return PathCheck::Empty;
    }

    if (path.size() > 240)
    {
        return PathCheck::TooLong;
    }

    const bool drive = path.size() >= 3 && iswalpha(path[0]) && path[1] == L':' && (path[2] == L'\\' || path[2] == L'/');
    const bool unc = path.size() >= 3 && path[0] == L'\\' && path[1] == L'\\';
    if (!drive && !unc)
    {
        return PathCheck::Relative;
    }

    for (size_t i = 0; i < path.size(); i++)
    {
        const wchar_t c = path[i];
        if (c < 32 || c == L'<' || c == L'>' || c == L'"' || c == L'|' || c == L'?' || c == L'*' || (c == L':' && i != 1))
        {
            return PathCheck::Invalid;
        }
    }

    return PathCheck::Ok;
}

// ---------------------------------------------------------------- globals shared with the MSI thread

Config g_cfg;
std::atomic<HWND> g_hwnd{nullptr};
HANDLE g_thread = nullptr;
HANDLE g_ready = nullptr;     // window created (or failed)
HANDLE g_preDone = nullptr;   // pre-install pages finished
std::atomic<bool> g_started{false};
std::atomic<bool> g_alive{false};
std::atomic<bool> g_finishShown{false};
Choice g_choice;
std::atomic<int> g_activeTests{0}; // test button workers that have not finished

LRESULT CALLBACK WndProcThunk(HWND, UINT, WPARAM, LPARAM);
LRESULT CALLBACK ButtonProc(HWND, UINT, WPARAM, LPARAM);
WNDPROC g_buttonOrig = nullptr;
HWND g_hoverButton = nullptr;

// ---------------------------------------------------------------- the window

class Wnd
{
public:
    explicit Wnd(const Config& cfg) : cfg_(cfg)
    {
        // every place that shows the folder (the folder page, the summary) must show a full path, never "[ProgramFiles64Folder]Name"
        cfg_.installDir = ResolveFolderTemplate(cfg_.installDir, 0);
    }

    bool Create();
    void Destroy();
    LRESULT Handle(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp);
    HWND Hwnd() const { return hwnd_; }
    bool HandleEnter(HWND focus);
    void ShowPage(Page page);
    void Capture(const wchar_t* path);
    void PreviewSetup(Page page, int pct, Result result);
    void Begin();
    void ScheduleShot(const std::wstring& path);
    void DumpLayout(const std::wstring& path) const;
    void PaintHost(HWND hostWnd);
    LRESULT FeatureTreeProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp);
    void OnHostScroll(int code);
    void OnHostWheel(int delta);
    void PreviewCustom(const std::wstring& pageId);

private:
    // layout and resources
    float S(float dip) const { return dip * scale_; }
    D2D1_RECT_F Mir(float x, float y, float w, float h) const;
    void CreateDeviceIndependent();
    bool CreateDevice();
    void ReleaseDevice();
    void CreateFonts();
    void CreateControls();
    void Layout();
    void ApplyTheme();
    void MoveCtl(int id, float x, float y, float w, float h);
    HWND Ctl(int id) const
    {
        HWND c = GetDlgItem(hwnd_, id);
        return !c && host_ ? GetDlgItem(host_, id) : c; // a part that a block layout moved into the page host
    }
    void Show(int id, bool visible);
    void LoadLicense();
    void LoadLogo();
    ComPtr<IWICBitmapSource> LoadPng(const std::wstring& path) const;
    void TryMica();
    void PlaceStandardControls();
    // footer buttons (docs/ui-blocks.md, "Buttons")
    struct FooterCtl
    {
        int id = 0;
        HWND hwnd = nullptr;
        const pages::FooterButton* def = nullptr;
    };
    const std::vector<pages::FooterButton>* FooterButtonsOfCurrent() const;
    const pages::FooterButton* FooterDef(int id) const;
    void LayoutFooter();
    void OnFooterCommand(int id);
    bool FooterGoto(const std::wstring& target);
    // actions: the one place that runs what a footer button or a screen action rule does (docs/ui-blocks.md, "Actions")
    bool PerformAction(const pages::ActionDef& a, bool blocking, bool* moved);
    bool FireRules(pages::Trigger on, const std::wstring& target, bool blocking = false);
    const std::vector<pages::Rule>* RulesOfCurrent() const;
    void RunProgram(const pages::ActionDef& a, bool blocking);
    void OpenInstalledFile(const std::wstring& relative);
    void OpenBundledFile(const std::wstring& resource, const std::wstring& displayName);
    void ShowRuleMessage(const pages::ActionDef& a);
    void SetOverlay(const std::wstring& name, const std::wstring& value);
    void CommitPendingChanges();
    float MeasureWidth(const std::wstring& text, float size) const;

    // painting
    void OnPaint();
    void Draw(int pw, int ph);
    float Text(const std::wstring& t, float x, float y, float w, float h, float size, DWRITE_FONT_WEIGHT weight, const D2D1_COLOR_F& c,
               bool center = false, bool wrap = true, bool vcenter = false, bool underlineMnemonic = false, bool display = false);
    void FillR(float x, float y, float w, float h, const D2D1_COLOR_F& c, float radius = 0.0f);
    void StrokeR(float x, float y, float w, float h, const D2D1_COLOR_F& c, float radius, float width = 1.0f);
    void DrawHeader(const std::wstring& title, const std::wstring& sub, float x);
    void DrawButton(const DRAWITEMSTRUCT& dis);
    void DrawStatusIcon(float x, float y, float size, bool ok);

    // behaviour
    void OnCommand(int id, int code);
    void OnNext();
    void OnBack();
    void RequestCancel();
    void FinishPreflow(bool cancelled);
    void TrialTick();
    void TrialNotice(const std::wstring& what);
    int trialPct_ = 0;
    void UpdateNextEnabled();
    void OnProgressUpdate();
    void ShowFinish();
    void UpdateTitle();
    void Browse();
    void CopyDetails();
    std::wstring ProductTitle() const;
    std::wstring BuildDetails() const;
    std::wstring PathText() const;
    void SetTaskbar(int pct, bool error, bool none);
    int DefaultId() const;
    int Modal(const ModalRequest& r);
    void BrowseInto(HWND edit);

    // custom pages (pages.json)
    struct FieldView
    {
        const pages::Field* def = nullptr;
        int baseId = 0;
        HWND main = nullptr;               // edit, combo box, check box or the first radio button
        std::vector<HWND> radios;
        HWND side = nullptr;               // browse or show/hide button
        std::wstring value;
        std::wstring committed;            // the value the last "change" rule run saw (a change fires when value differs from it)
        std::wstring checkText;            // message of the failed check of the "checks" section, shown like a validation problem
        bool touched = false;              // show inline problems (after the field lost focus or Next was pressed)
        bool visible = true;
        bool revealed = false;
        pages::Problem problem = pages::Problem::None;
        PathCheck pathCheck = PathCheck::Ok;
        float y = 0.0f, h = 0.0f;          // host local DIPs, in content coordinates
        float gx = 0.0f, gy = 0.0f, gw = 0.0f; // block layout: the field's place (host local DIPs), see LayoutBlockView
        float labelH = 20.0f;              // block layout: height of the label above the control (grows with a larger appearance size)
        const pages::Appearance* app = nullptr; // block layout: what the block writes in "appearance"
    };

    struct ActionView
    {
        const pages::Action* def = nullptr;
        HWND button = nullptr;
        ActionState state = ActionState::Idle;
        std::wstring text;
        unsigned gen = 0;
        float y = 0.0f;
        float bx = 0.0f, by = 0.0f, bw = 0.0f; // block layout: the button's place (host local DIPs)
    };

    struct PageView
    {
        std::vector<FieldView> fields;
        std::vector<ActionView> actions;
        // block layouts (a custom page with blocks, or a standard screen with its own blocks)
        const std::vector<pages::Block>* blocks = nullptr;
        int screen = -1;                                    // ScreenId of a standard screen, -1 for a custom page
        std::vector<pages::Placed> placed;                  // result of the last layout
        std::map<const pages::Field*, size_t> fieldOf;      // block field -> index in fields
        std::map<const pages::Action*, size_t> actionOf;    // block action -> index in actions
        std::vector<HWND> ctls;                             // every control created for the blocks
    };

    // block layouts
    struct CtlInfo
    {
        float size = 14.0f;
        DWRITE_FONT_WEIGHT weight = DWRITE_FONT_WEIGHT_NORMAL;
        int color = 0;                  // 0 text, 1 dim, 2 link
        bool link = false;
        bool button = false;            // a button block (drawn by DrawButton, clicks run its rules)
        const pages::Appearance* app = nullptr; // version 4: what the block writes in "appearance" (null: none)
    };

    /// The look of one piece of text once the appearance of its block is applied over the default of its kind.
    struct TextLook
    {
        float size = 14.0f;             // DIPs
        DWRITE_FONT_WEIGHT weight = DWRITE_FONT_WEIGHT_NORMAL;
        bool italic = false;
        bool underline = false;
        D2D1_COLOR_F color{};
        int align = 0;                  // 0 start, 1 center, 2 end (start and end follow the reading direction)
        bool display = false;           // the display font of the hero title
    };

    D2D1_COLOR_F ResolveColor(const pages::ColorSpec& c, const D2D1_COLOR_F& fallback) const;
    D2D1_COLOR_F WarningColor() const;
    TextLook LookOf(const pages::Appearance& a, float defSize, DWRITE_FONT_WEIGHT defWeight, const D2D1_COLOR_F& defColor) const;
    TextLook BlockLook(const pages::Block& b) const;
    ComPtr<IDWriteTextLayout> MakeLayout(const std::wstring& text, const TextLook& look, float widthPx, float heightPx, bool wrap) const;
    float MeasureLook(const std::wstring& text, const TextLook& look, float width) const;
    float MeasureWidth(const std::wstring& text, const TextLook& look) const;
    float StyledText(const std::wstring& text, float x, float y, float w, float h, const TextLook& look, bool wrap = true);
    D2D1_COLOR_F SurfaceBehind(const pages::Block& b) const;
    D2D1_COLOR_F SurfaceOf(const pages::Block& b) const;
    D2D1_COLOR_F ToneColor(pages::CalloutTone tone) const;
    void DrawToneIcon(float x, float y, float size, pages::CalloutTone tone);
    void DrawBox(const pages::Block& b, const pages::Placed& p);
    void DrawCallout(const pages::Block& b, const pages::Placed& p);
    void DrawList(const pages::Block& b, const pages::Placed& p);
    float CalloutHeight(const pages::Block& b, float width) const;
    float ListHeight(const pages::Block& b, float width) const;
    float ListMarkerWidth(const pages::Block& b, const TextLook& look) const;
    float ButtonHeight(const pages::Block& b) const;
    float ButtonWidth(const pages::Block& b, float avail) const;
    float FieldLabelHeight(const pages::Block& b, float width) const;
    void EnableBlockButtons(bool on);

    struct BlockCtl
    {
        HWND hwnd = nullptr;
        std::wstring text;              // what the control shows now
    };

    struct ImageEntry
    {
        ComPtr<IWICBitmapSource> source;
        ComPtr<ID2D1Bitmap> bitmap;
        float w = 0.0f, h = 0.0f;       // natural size in pixels
        bool tried = false;
    };

    // feature list (the features screen, see the section "feature list" below)
    void CreateFeatureTree();
    void PaintFeatureTree(HWND wnd);
    void DrawFeatureRows(float width, float height);
    float FeatureRowHeight(const pages::Feature& f) const;
    float FeatureContentHeight() const;
    float FeatureViewHeight() const;
    void FeatureUpdateScroll();
    void FeatureEnsureVisible();
    void FeatureScrollTo(float dip);
    void FeatureToggle(size_t pos);
    void OnFeaturesChanged();
    bool FeatureHasChoice() const;

    bool CurrentScreen(pages::ScreenId& id) const;
    int ViewForPage() const;
    bool BlockScreenActive() const;
    bool LaunchOffered() const;
    std::wstring ButtonName(pages::ButtonRole role, pages::ScreenId screen) const;
    std::wstring ButtonTokens(const std::wstring& text, pages::ScreenId screen) const;
    void LaunchInstalledApp();
    void CloseFinish();
    bool BuiltInHidden(Page page) const;
    bool HasVisiblePageBefore() const;
    bool HasVisiblePageAfter() const;
    std::wstring ExpandText(const std::wstring& text) const;
    std::wstring TitleFor(pages::ScreenId id, const std::wstring& builtin) const;
    std::wstring SubFor(pages::ScreenId id, const std::wstring& builtin) const;
    void AddBlockControls(PageView& view, int viewIdx, const std::vector<pages::Block>& blocks, bool inputs, int& globalField, int& globalAction);
    void AddField(PageView& view, int viewIdx, const pages::Field& field, int& globalField);
    void AddAction(PageView& view, int viewIdx, const pages::Action& action, int& globalAction);
    void UpdateScroll();
    void DrawSpinner(float x, float y);
    HWND MakeStatic(const pages::Block& b, const CtlInfo& info);
    float MeasureText(const std::wstring& text, float size, DWRITE_FONT_WEIGHT weight, float width, bool italic = false) const;
    float LeafHeight(PageView& view, const pages::Block& b, float width);
    bool ShownBlock(const pages::Block& b) const;
    std::wstring PartText(pages::PartKind part) const;
    float PartHeight(const pages::Block& b, float width) const;
    ImageEntry* ImageFor(const std::wstring& name);
    void LayoutBlockView(PageView& view);
    void PlaceCtl(HWND c, float x, float y, float w, float h);
    void PlacePart(const pages::Block& b, const pages::Placed& p);
    void Adopt(int id);
    void ReleaseAdopted();
    void ApplyTabOrder(PageView& view);
    void DrawBlocks(const PageView& view);
    void DrawBlockField(const FieldView& fv);
    void DrawBlockPart(const pages::Block& b, const pages::Placed& p);
    void DrawBlockText(const DRAWITEMSTRUCT& dis);
    void DrawBlockScreen();
    void OnBlockCommand(int id, int code);
    void InvalidateAll();
    bool ViewShown(size_t viewIdx) const;

    const wchar_t* PT(int id) const;
    void BuildInstallSeq();
    void CreateCustom();
    HWND MakeOwnerButton(HWND parent, int id, const wchar_t* text);
    void LayoutCustom();
    void ShowCustom();
    void RefreshCustom(bool force);
    void ScrollTo(float dip);
    void EnsureVisible(HWND ctl);
    void DrawCustom();
    void OnCustomCommand(int id, int code);
    void OnFieldChanged(int pageIdx, int fieldIdx, bool blur);
    void UpdateProblem(FieldView& fv);
    std::wstring FieldValue(const FieldView& fv) const;
    std::wstring LiveProp(const std::wstring& name) const;
    std::wstring ProblemText(const FieldView& fv) const;
    std::wstring CheckText(const std::wstring& run, const pages::CheckResult& r) const;
    bool HasProblem(const FieldView& fv) const;
    bool When(const std::wstring& condition) const;
    bool PageVisible(int page) const;
    bool SeqVisible(size_t index) const;
    bool FlowAllows(pages::ScreenFlow flow) const;
    bool ValidateCurrent();
    void CollectProperties();
    void RunAction(int pageIdx, int actionIdx);
    void OnTestDone(LPARAM lp);
    bool StartChecks();
    void OnChecksDone(LPARAM lp);
    std::wstring CheckWord(int which) const;
    bool checksCleared_ = false;       // the checks of the current screen passed (or the user continued anyway): Next goes on
    bool checking_ = false;
    unsigned checkGen_ = 0;
    std::wstring checkNextText_;
    HWND FirstCustomFocus() const;

    Config cfg_;
    HWND hwnd_ = nullptr;
    UINT dpi_ = 96;
    float scale_ = 1.0f;
    bool mica_ = false;
    Palette pal_{};
    bool rtl_ = false;

    Page page_ = Page::Welcome;
    std::vector<Page> seq_;
    std::vector<int> seqCustom_;       // parallel to seq_: index of the custom page, -1 for the built in pages
    size_t idx_ = 0;
    HWND host_ = nullptr;
    std::vector<PageView> pageViews_;
    std::array<int, pages::kScreenCount> screenView_{};  // index in pageViews_ of a standard screen with its own blocks, or -1
    // feature list state
    pages::FeatureTree featureTree_;
    pages::ScreenDef featuresDefault_;       // the layout of the features screen when the YAML does not give one
    HWND featureWnd_ = nullptr;
    bool featuresShown_ = false;             // the wizard has a features screen (something can be chosen)
    size_t featureFocus_ = 0;                // position in featureTree_.Rows()
    float featureScroll_ = 0.0f;             // DIPs
    bool featureScrollBusy_ = false;
    float mirrorW_ = 0.0f;                   // width in DIPs used by Mir for right to left, 0 = the window
    std::map<int, CtlInfo> ctlInfo_;
    std::map<const pages::Block*, BlockCtl> blockCtl_;   // text, link, heading and text part controls
    std::map<HWND, const pages::Block*> fieldBlock_;     // check box and radio button -> the block of their field (their background follows its surface)
    std::map<COLORREF, HBRUSH> surfaceBrushes_;          // brushes of the backgrounds that blocks paint, for the controls on them
    std::map<const pages::Block*, const pages::Block*> surface_; // block -> the group around it that paints a background (see SurfaceBehind)
    std::map<int, const pages::Block*> blockById_;       // control id -> block (links need their address)
    std::map<HWND, std::array<int, 5>> placeCache_;      // last SetWindowPos of a block control: x, y, w, h, shown
    std::map<std::wstring, ImageEntry> images_;
    std::vector<int> adopted_;                           // ids of standard controls that live in the page host now
    int nextBlockId_ = kBlockIdBase;
    // frame of the block host: where the flowing blocks start on the current screen (docs/ui-blocks.md, "A screen with blocks looks like the built-in screen")
    float hostX_ = 26.0f, hostY_ = 98.0f, hostW_ = 588.0f, hostH_ = 300.0f, padX_ = 14.0f, blockTop_ = 12.0f, blockW_ = 540.0f;
    bool frameCard_ = true;
    float sbW_ = 0.0f;       // width of the host scroll bar while it shows (left side in right to left)
    bool inLayoutCustom_ = false;
    void LayoutCustomPass();
    COLORREF cHostBg_ = 0;
    void ApplyFrame();
    void DrawWelcomeHero(bool full = true);
    void DrawLogoTile(float x, float y);
    std::wstring HeroText(pages::PartKind part) const;
    std::vector<pages::Block> heroBlocks_; // logo, title, subtitle, hint: the welcome hero that a block list without hero parts starts with
    std::wstring BuiltinSub(pages::ScreenId id) const;
    bool ScreenHasPart(pages::ScreenId id, pages::PartKind part) const;
    const D2D1_COLOR_F& HostBg() const { return frameCard_ ? pal_.card : pal_.bg; }
    std::vector<FooterCtl> footerCtls_;                  // one control per custom button of every page and screen
    bool footBack_ = false, footNext_ = true, footCancel_ = true, footCopy_ = false, footerReady_ = false;
    bool footerBusy_ = false;                            // a "run" button with wait is running
    std::map<std::wstring, std::wstring> overlay_;       // properties written by "set" rules: read by LiveProp before the snapshot, exported with the field values
    int enterDepth_ = 0;                                 // nesting of "enter" rules that jumped to another screen (capped at pages::kMaxGotoChain)
    bool closing_ = false;                               // the result screen is being left: its rules run once, then the window closes
    bool finalPage_ = false;                             // the Next button starts the installation
    std::vector<std::pair<int, int>> fieldIndex_;   // global field number -> (page, field)
    std::vector<std::pair<int, int>> actionIndex_;  // global action number -> (page, action)
    int curCustom_ = -1;
    float scrollY_ = 0.0f;             // DIPs
    float contentH_ = 0.0f;
    unsigned spin_ = 0;
    Action action_ = Action::Install;
    bool licenseAccepted_ = false;
    bool hasLicense_ = false;
    std::wstring dir_;
    PathCheck dirCheck_ = PathCheck::Ok;
    bool preflowActive_ = false;
    bool cancelling_ = false;

    // progress page
    double target_ = 0.0, shown_ = 0.0;
    float marquee_ = 0.0f;
    bool indeterminate_ = true;
    bool copied_ = false;
    Result finishResult_ = Result::Pending;

    // fonts and brushes
    HFONT font_ = nullptr;
    HFONT fontBold_ = nullptr;
    HBRUSH brushCard_ = nullptr;
    HBRUSH brushField_ = nullptr;
    std::wstring family_, familyDisplay_;

    // Direct2D
    ComPtr<ID2D1Factory> d2d_;
    ComPtr<IDWriteFactory> dw_;
    ComPtr<IWICImagingFactory> wic_;
    ComPtr<ID2D1DCRenderTarget> rt_;
    ComPtr<ID2D1SolidColorBrush> brush_;
    ComPtr<ID2D1Bitmap> logo_;
    ComPtr<IWICBitmapSource> logoSource_;
    ComPtr<ITaskbarList3> taskbar_;
    HDC memDc_ = nullptr;
    HBITMAP memBmp_ = nullptr;
    HBITMAP memOld_ = nullptr;
    int memW_ = 0, memH_ = 0;
    HICON shield_ = nullptr;
    HMODULE richEdit_ = nullptr;
    std::wstring shotPath_;
    float headerBottom_ = 0.0f; // bottom of the title and subtitle drawn last (DIPs), for the preview layout dump
};

D2D1_RECT_F Wnd::Mir(float x, float y, float w, float h) const
{
    float l = S(x), t = S(y), r = S(x + w), b = S(y + h);
    if (rtl_)
    {
        const float width = S(mirrorW_ > 0.0f ? mirrorW_ : kW); // the feature list draws in its own window, see PaintFeatureTree
        const float nl = width - r, nr = width - l;
        l = nl;
        r = nr;
    }

    return D2D1::RectF(l, t, r, b);
}

void Wnd::CreateDeviceIndependent()
{
    D2D1_FACTORY_OPTIONS opts{};
    D2D1CreateFactory(D2D1_FACTORY_TYPE_SINGLE_THREADED, __uuidof(ID2D1Factory), &opts, reinterpret_cast<void**>(d2d_.GetAddressOf()));
    DWriteCreateFactory(DWRITE_FACTORY_TYPE_SHARED, __uuidof(IDWriteFactory), reinterpret_cast<IUnknown**>(dw_.GetAddressOf()));
    CoCreateInstance(CLSID_WICImagingFactory, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&wic_));

    family_ = L"Segoe UI";
    familyDisplay_ = L"Segoe UI";
    if (dw_)
    {
        ComPtr<IDWriteFontCollection> fonts;
        if (SUCCEEDED(dw_->GetSystemFontCollection(&fonts, FALSE)) && fonts)
        {
            UINT32 index = 0;
            BOOL exists = FALSE;
            if (SUCCEEDED(fonts->FindFamilyName(L"Segoe UI Variable Text", &index, &exists)) && exists)
            {
                family_ = L"Segoe UI Variable Text";
            }

            exists = FALSE;
            if (SUCCEEDED(fonts->FindFamilyName(L"Segoe UI Variable Display", &index, &exists)) && exists)
            {
                familyDisplay_ = L"Segoe UI Variable Display";
            }
            else
            {
                familyDisplay_ = family_;
            }
        }
    }
}

bool Wnd::CreateDevice()
{
    if (rt_)
    {
        return true;
    }

    if (!d2d_)
    {
        return false;
    }

    const D2D1_RENDER_TARGET_PROPERTIES props = D2D1::RenderTargetProperties(
        D2D1_RENDER_TARGET_TYPE_DEFAULT, D2D1::PixelFormat(DXGI_FORMAT_B8G8R8A8_UNORM, D2D1_ALPHA_MODE_PREMULTIPLIED), 96.0f, 96.0f);
    if (FAILED(d2d_->CreateDCRenderTarget(&props, &rt_)))
    {
        return false;
    }

    rt_->SetTextAntialiasMode(D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE);
    rt_->CreateSolidColorBrush(D2D1::ColorF(0, 0, 0), &brush_);
    if (logoSource_)
    {
        rt_->CreateBitmapFromWicBitmap(logoSource_.Get(), nullptr, &logo_);
    }

    return brush_ != nullptr;
}

void Wnd::ReleaseDevice()
{
    for (auto& image : images_)
    {
        image.second.bitmap.Reset();
    }

    logo_.Reset();
    brush_.Reset();
    rt_.Reset();
}

ComPtr<IWICBitmapSource> Wnd::LoadPng(const std::wstring& path) const
{
    ComPtr<IWICBitmapSource> source;
    ComPtr<IWICBitmapDecoder> decoder;
    if (path.empty() || !wic_ || FAILED(wic_->CreateDecoderFromFilename(path.c_str(), nullptr, GENERIC_READ, WICDecodeMetadataCacheOnLoad, &decoder)))
    {
        return source;
    }

    ComPtr<IWICBitmapFrameDecode> frame;
    ComPtr<IWICFormatConverter> converter;
    if (FAILED(decoder->GetFrame(0, &frame)) || FAILED(wic_->CreateFormatConverter(&converter)))
    {
        return source;
    }

    if (SUCCEEDED(converter->Initialize(frame.Get(), GUID_WICPixelFormat32bppPBGRA, WICBitmapDitherTypeNone, nullptr, 0.0,
                                        WICBitmapPaletteTypeMedianCut)))
    {
        source = converter;
    }

    return source;
}

void Wnd::LoadLogo()
{
    logoSource_ = LoadPng(cfg_.logoPath);
}

void Wnd::LoadLicense()
{
    hasLicense_ = !cfg_.licenseRtf.empty();
}

void Wnd::TryMica()
{
    mica_ = false;
    if (pal_.highContrast)
    {
        return;
    }

    const BOOL dark = pal_.dark ? TRUE : FALSE;
    DwmSetWindowAttribute(hwnd_, DWMWA_USE_IMMERSIVE_DARK_MODE, &dark, sizeof(dark));
    const int backdropMainWindow = 2; // DWMSBT_MAINWINDOW (Mica)
    if (SUCCEEDED(DwmSetWindowAttribute(hwnd_, DWMWA_SYSTEMBACKDROP_TYPE, &backdropMainWindow, sizeof(backdropMainWindow))))
    {
        // Only the header band is glass. GDI controls (EDIT, RichEdit, checkbox) write alpha 0 and would turn see-through
        // on glass, so everything below the band is painted opaque.
        const MARGINS margins{0, 0, static_cast<int>(std::lround(S(kGlassH))), 0};
        mica_ = SUCCEEDED(DwmExtendFrameIntoClientArea(hwnd_, &margins));
    }
}

void Wnd::CreateFonts()
{
    if (font_)
    {
        DeleteObject(font_);
        DeleteObject(fontBold_);
    }

    const int px = -static_cast<int>(std::lround(S(14.0f)));
    font_ = CreateFontW(px, 0, 0, 0, FW_NORMAL, FALSE, FALSE, FALSE, DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS,
                        CLEARTYPE_QUALITY, DEFAULT_PITCH, family_.c_str());
    fontBold_ = CreateFontW(px, 0, 0, 0, FW_SEMIBOLD, FALSE, FALSE, FALSE, DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS,
                            CLEARTYPE_QUALITY, DEFAULT_PITCH, family_.c_str());
}

bool Wnd::Create()
{
    SetLanguage(cfg_.hebrew);
    rtl_ = cfg_.rtl;
    pal_ = MakePalette(cfg_.accent);
    CreateDeviceIndependent();
    LoadLogo();
    LoadLicense();

    static const bool registered = []
    {
        WNDCLASSEXW wc{sizeof(wc)};
        wc.lpfnWndProc = WndProcThunk;
        wc.hInstance = reinterpret_cast<HINSTANCE>(&__ImageBase);
        wc.hCursor = LoadCursorW(nullptr, IDC_ARROW);
        wc.lpszClassName = kClass;
        wc.hbrBackground = nullptr;
        wc.hIcon = LoadIconW(nullptr, IDI_APPLICATION);
        return RegisterClassExW(&wc) != 0;
    }();
    if (!registered)
    {
        return false;
    }

    DWORD exStyle = WS_EX_CONTROLPARENT | WS_EX_APPWINDOW;
    if (rtl_)
    {
        exStyle |= WS_EX_LAYOUTRTL | WS_EX_NOINHERITLAYOUT;
    }

    const DWORD style = WS_OVERLAPPED | WS_CAPTION | WS_SYSMENU | WS_MINIMIZEBOX | WS_CLIPCHILDREN;
    const std::wstring title = ProductTitle();
    hwnd_ = CreateWindowExW(exStyle, kClass, title.c_str(), style, CW_USEDEFAULT, CW_USEDEFAULT, 640, 520, nullptr, nullptr,
                            reinterpret_cast<HINSTANCE>(&__ImageBase), this);
    if (!hwnd_)
    {
        return false;
    }

    // The window and taskbar icon: the product icon when the package carries one, else the built-in installer icon.
    for (const bool big : {true, false})
    {
        const int size = GetSystemMetrics(big ? SM_CXICON : SM_CXSMICON);
        HANDLE icon = cfg_.iconPath.empty() ? nullptr : LoadImageW(nullptr, cfg_.iconPath.c_str(), IMAGE_ICON, size, size, LR_LOADFROMFILE);
        if (!icon)
        {
            icon = LoadImageW(reinterpret_cast<HINSTANCE>(&__ImageBase), MAKEINTRESOURCEW(1), IMAGE_ICON, size, size, LR_DEFAULTCOLOR);
        }

        if (icon)
        {
            SendMessageW(hwnd_, WM_SETICON, big ? ICON_BIG : ICON_SMALL, reinterpret_cast<LPARAM>(icon)); // lives as long as the window
        }
    }

    return true;
}

void Wnd::Destroy()
{
    for (int waited = 0; g_activeTests.load() > 0 && waited < 100; waited++)
    {
        Sleep(20); // let a running test button check finish before the window (and later the DLL) goes away
    }

    ReleaseDevice();
    if (memDc_)
    {
        SelectObject(memDc_, memOld_);
        DeleteObject(memBmp_);
        DeleteDC(memDc_);
        memDc_ = nullptr;
        memBmp_ = nullptr;
    }

    if (font_)
    {
        DeleteObject(font_);
        DeleteObject(fontBold_);
        font_ = fontBold_ = nullptr;
    }

    if (brushCard_)
    {
        DeleteObject(brushCard_);
    }

    for (const auto& entry : surfaceBrushes_)
    {
        DeleteObject(entry.second);
    }

    if (brushField_)
    {
        DeleteObject(brushField_);
    }

    if (shield_)
    {
        DestroyIcon(shield_);
        shield_ = nullptr;
    }

    taskbar_.Reset();
}

std::wstring Wnd::ProductTitle() const
{
    if (cfg_.trial && !cfg_.trialSuffix.empty())
    {
        return BidiText(rtl_, cfg_.productName + L" " + Tr(Str::SetupSuffix) + L" (" + cfg_.trialSuffix + L")");
    }

    return BidiText(rtl_, cfg_.productName + L" " + Tr(Str::SetupSuffix));
}

void Wnd::MoveCtl(int id, float x, float y, float w, float h)
{
    HWND c = Ctl(id);
    if (c)
    {
        SetWindowPos(c, nullptr, static_cast<int>(std::lround(S(x))), static_cast<int>(std::lround(S(y))),
                     static_cast<int>(std::lround(S(w))), static_cast<int>(std::lround(S(h))), SWP_NOZORDER | SWP_NOACTIVATE);
    }
}

void Wnd::Show(int id, bool visible)
{
    HWND c = Ctl(id);
    if (c)
    {
        ShowWindow(c, visible ? SW_SHOWNA : SW_HIDE);
    }
}

void Wnd::CreateControls()
{
    const HINSTANCE inst = reinterpret_cast<HINSTANCE>(&__ImageBase);
    const DWORD rtlEx = rtl_ ? WS_EX_LAYOUTRTL : 0;
    auto button = [&](int id, const wchar_t* text, DWORD extra)
    {
        HWND b = CreateWindowExW(0, L"BUTTON", text, WS_CHILD | WS_TABSTOP | BS_OWNERDRAW | extra, 0, 0, 10, 10, hwnd_,
                                 reinterpret_cast<HMENU>(static_cast<INT_PTR>(id)), inst, nullptr);
        if (b)
        {
            const WNDPROC prev = reinterpret_cast<WNDPROC>(SetWindowLongPtrW(b, GWLP_WNDPROC, reinterpret_cast<LONG_PTR>(ButtonProc)));
            if (!g_buttonOrig)
            {
                g_buttonOrig = prev;
            }
        }

        return b;
    };

    // content controls first so Tab visits them before the footer buttons
    richEdit_ = LoadLibraryW(L"Msftedit.dll");
    HWND rich = CreateWindowExW(0, richEdit_ ? L"RICHEDIT50W" : L"EDIT", L"", WS_CHILD | WS_TABSTOP | WS_VSCROLL | ES_MULTILINE | ES_READONLY | ES_AUTOVSCROLL | ES_NOHIDESEL,
                                0, 0, 10, 10, hwnd_, reinterpret_cast<HMENU>(static_cast<INT_PTR>(ID_LICENSE)), inst, nullptr);
    HWND accept = CreateWindowExW(rtlEx, L"BUTTON", BidiText(rtl_, Tr(Str::LicenseAccept)).c_str(), WS_CHILD | WS_TABSTOP | BS_AUTOCHECKBOX | BS_MULTILINE, 0, 0, 10, 10, hwnd_,
                                  reinterpret_cast<HMENU>(static_cast<INT_PTR>(ID_ACCEPT)), inst, nullptr);
    // "Launch the program" on the success screen (ui.launchAfterInstall); checked by default
    const pages::LaunchDef& launchDef = cfg_.pageModel.launch;
    const std::wstring launchText = launchDef.text.empty() ? Expand(Tr(Str::Launch), cfg_.productName, cfg_.productVersion) : ExpandText(launchDef.text);
    HWND launch = CreateWindowExW(rtlEx, L"BUTTON", BidiText(rtl_, launchText).c_str(), WS_CHILD | WS_TABSTOP | BS_AUTOCHECKBOX | BS_MULTILINE, 0, 0, 10, 10, hwnd_,
                                  reinterpret_cast<HMENU>(static_cast<INT_PTR>(ID_LAUNCH)), inst, nullptr);
    if (launch)
    {
        SendMessageW(launch, BM_SETCHECK, launchDef.checked ? BST_CHECKED : BST_UNCHECKED, 0); // ui.launchAfterInstall.checked
    }

    // the folder stays a left to right path; in a right to left window it starts at the right edge like the custom page fields
    HWND path = CreateWindowExW(0, L"EDIT", L"", WS_CHILD | WS_TABSTOP | ES_AUTOHSCROLL | (rtl_ ? ES_RIGHT : 0), 0, 0, 10, 10, hwnd_,
                                reinterpret_cast<HMENU>(static_cast<INT_PTR>(ID_PATH)), inst, nullptr);
    CreateFeatureTree();
    CreateCustom();
    button(ID_BROWSE, Tr(Str::Browse), 0);
    button(ID_REPAIR, Tr(Str::MaintRepair), 0);
    button(ID_REMOVE, Tr(Str::MaintRemove), 0);
    button(ID_COPY, Tr(Str::CopyDetails), 0);
    button(ID_BACK, Tr(Str::Back), 0);
    button(ID_NEXT, Tr(Str::Next), 0);
    button(IDCANCEL, Tr(Str::Cancel), 0);
    {
        // one control for each custom footer button of the pages and the screens; ShowPage places the ones of the current screen
        int footerId = kFooterIdBase;
        const auto make = [&](const std::vector<pages::FooterButton>& list)
        {
            for (const pages::FooterButton& b : list)
            {
                if (!b.standard && footerId < kFooterIdBase + 100)
                {
                    FooterCtl fc;
                    fc.id = footerId++;
                    fc.def = &b;
                    fc.hwnd = button(fc.id, b.text.c_str(), 0);
                    footerCtls_.push_back(fc);
                }
            }
        };
        for (const pages::PageDef& page : cfg_.pageModel.pages)
        {
            make(page.buttons);
        }

        for (const pages::ScreenDef& screen : cfg_.pageModel.screens)
        {
            make(screen.buttons);
        }
    }

    // accessible names for the big maintenance buttons
    const std::wstring repairName = std::wstring(Tr(Str::MaintRepair)) + L"\n" + Expand(Tr(Str::MaintRepairDesc), cfg_.productName, cfg_.productVersion);
    const std::wstring removeName = std::wstring(Tr(Str::MaintRemove)) + L"\n" + Expand(Tr(Str::MaintRemoveDesc), cfg_.productName, cfg_.productVersion);
    SetWindowTextW(Ctl(ID_REPAIR), repairName.c_str());
    SetWindowTextW(Ctl(ID_REMOVE), removeName.c_str());

    if (path)
    {
        SendMessageW(path, EM_SETLIMITTEXT, 260, 0);
    }

    if (rich && hasLicense_)
    {
        struct Src
        {
            const char* p;
            size_t left;
        } src{cfg_.licenseRtf.data(), cfg_.licenseRtf.size()};
        EDITSTREAM es{};
        es.dwCookie = reinterpret_cast<DWORD_PTR>(&src);
        es.pfnCallback = [](DWORD_PTR cookie, LPBYTE buf, LONG cb, LONG* pcb) -> DWORD
        {
            auto* s = reinterpret_cast<Src*>(cookie);
            const size_t n = std::min(static_cast<size_t>(cb), s->left);
            memcpy(buf, s->p, n);
            s->p += n;
            s->left -= n;
            *pcb = static_cast<LONG>(n);
            return 0;
        };
        SendMessageW(rich, EM_STREAMIN, SF_RTF, reinterpret_cast<LPARAM>(&es));
        if (GetWindowTextLengthW(rich) == 0)
        {
            SetWindowTextW(rich, Tr(Str::LicenseMissing));
        }

        SendMessageW(rich, EM_SETMARGINS, EC_LEFTMARGIN | EC_RIGHTMARGIN, MAKELONG(8, 8));
    }

    UNREFERENCED_PARAMETER(accept);
    UNREFERENCED_PARAMETER(launch);
}

void Wnd::ApplyTheme()
{
    if (brushCard_)
    {
        DeleteObject(brushCard_);
    }

    if (brushField_)
    {
        DeleteObject(brushField_);
    }

    cHostBg_ = frameCard_ ? pal_.cCard : ToColorRef(pal_.bg);
    brushCard_ = CreateSolidBrush(cHostBg_);
    brushField_ = CreateSolidBrush(pal_.cField);
    const wchar_t* theme = pal_.dark && !pal_.highContrast ? L"DarkMode_Explorer" : nullptr;
    for (int id : std::initializer_list<int>{ID_LICENSE, ID_ACCEPT, ID_LAUNCH, ID_PATH})
    {
        HWND c = Ctl(id);
        if (c)
        {
            SetWindowTheme(c, theme, nullptr);
        }
    }

    if (host_)
    {
        SetWindowTheme(host_, theme, nullptr); // the scroll bar of the page host follows the dark theme
        EnumChildWindows(host_, [](HWND child, LPARAM lp) -> BOOL
        {
            wchar_t cls[32] = {};
            GetClassNameW(child, cls, 32);
            const bool dark = lp != 0;
            const bool combo = _wcsicmp(cls, L"ComboBox") == 0;
            SetWindowTheme(child, dark ? (combo ? L"DarkMode_CFD" : L"DarkMode_Explorer") : nullptr, nullptr);
            return TRUE;
        }, pal_.dark && !pal_.highContrast ? 1 : 0);
    }

    HWND rich = Ctl(ID_LICENSE);
    if (rich && richEdit_ && hasLicense_)
    {
        SendMessageW(rich, EM_SETBKGNDCOLOR, 0, pal_.cField);
        if (pal_.dark)
        {
            CHARFORMAT2W cf{};
            cf.cbSize = sizeof(cf);
            cf.dwMask = CFM_COLOR;
            cf.crTextColor = pal_.cText;
            SendMessageW(rich, EM_SETCHARFORMAT, SCF_ALL, reinterpret_cast<LPARAM>(&cf));
        }
    }
}

void Wnd::Layout()
{
    for (int id : std::initializer_list<int>{ID_LICENSE, ID_ACCEPT, ID_LAUNCH, ID_PATH, ID_BROWSE, ID_REPAIR, ID_REMOVE, ID_COPY, ID_BACK, ID_NEXT, IDCANCEL})
    {
        HWND c = Ctl(id);
        if (c)
        {
            SendMessageW(c, WM_SETFONT, reinterpret_cast<WPARAM>(font_), FALSE);
        }
    }

    for (const FooterCtl& fc : footerCtls_)
    {
        SendMessageW(fc.hwnd, WM_SETFONT, reinterpret_cast<WPARAM>(font_), FALSE);
    }

    placeCache_.clear(); // the scale may have changed: every control of a block layout is placed again
    PlaceStandardControls();
    LayoutCustom();
}

void Wnd::PlaceStandardControls()
{
    LayoutFooter();

    MoveCtl(ID_LICENSE, 36.0f, 108.0f, 568.0f, 236.0f);
    MoveCtl(ID_ACCEPT, 36.0f, 356.0f, 568.0f, 32.0f);
    {
        bool reboot;
        {
            std::lock_guard<std::mutex> g(State().lock);
            reboot = State().rebootNeeded;
        }

        MoveCtl(ID_LAUNCH, kMargin, reboot ? 168.0f : 124.0f, kW - 2 * kMargin, 32.0f); // below the result text of the success screen
    }


    MoveCtl(ID_BROWSE, 500.0f, 150.0f, 100.0f, 36.0f);
    MoveCtl(ID_PATH, 50.0f, 158.0f, 424.0f, 20.0f);
    MoveCtl(ID_REPAIR, kMargin, 120.0f, kW - 2 * kMargin, 84.0f);
    MoveCtl(ID_REMOVE, kMargin, 216.0f, kW - 2 * kMargin, 84.0f);
}

// ---------------------------------------------------------------- footer buttons
//
// The footer is one row: the standard buttons Back, Next and Cancel (what the flow shows), the copy button of the failed screen,
// and the custom buttons of "buttons" in pages.json. EffectiveButtons gives the visual order, LayoutFooterRow places it from the
// end edge (and the start edge for "side: start"); the window mirrors the authored left to right x for right to left.

const std::vector<pages::FooterButton>* Wnd::FooterButtonsOfCurrent() const
{
    if (page_ == Page::Custom)
    {
        const int view = idx_ < seqCustom_.size() ? seqCustom_[idx_] : -1;
        if (view >= 0 && static_cast<size_t>(view) < cfg_.pageModel.pages.size() && !cfg_.pageModel.pages[static_cast<size_t>(view)].buttons.empty())
        {
            return &cfg_.pageModel.pages[static_cast<size_t>(view)].buttons;
        }

        return nullptr;
    }

    pages::ScreenId id;
    if (CurrentScreen(id))
    {
        const pages::ScreenDef* def = cfg_.pageModel.Screen(id);
        if (def && !def->buttons.empty())
        {
            return &def->buttons;
        }
    }

    return nullptr;
}

const pages::FooterButton* Wnd::FooterDef(int id) const
{
    for (const FooterCtl& fc : footerCtls_)
    {
        if (fc.id == id)
        {
            return fc.def;
        }
    }

    return nullptr;
}

float Wnd::MeasureWidth(const std::wstring& text, float size) const
{
    if (!dw_)
    {
        return pages::kFooterBtnW;
    }

    ComPtr<IDWriteTextFormat> fmt;
    ComPtr<IDWriteTextLayout> layout;
    if (FAILED(dw_->CreateTextFormat(family_.c_str(), nullptr, DWRITE_FONT_WEIGHT_NORMAL, DWRITE_FONT_STYLE_NORMAL, DWRITE_FONT_STRETCH_NORMAL, size, L"", &fmt)))
    {
        return pages::kFooterBtnW;
    }

    fmt->SetWordWrapping(DWRITE_WORD_WRAPPING_NO_WRAP);
    if (FAILED(dw_->CreateTextLayout(text.c_str(), static_cast<UINT32>(text.size()), fmt.Get(), 4000.0f, 40.0f, &layout)))
    {
        return pages::kFooterBtnW;
    }

    DWRITE_TEXT_METRICS m{};
    layout->GetMetrics(&m);
    return m.widthIncludingTrailingWhitespace;
}

void Wnd::LayoutFooter()
{
    if (!footerReady_)
    {
        return;
    }

    const std::vector<pages::FooterButton>* list = FooterButtonsOfCurrent();
    std::vector<pages::ButtonRole> available;
    if (footBack_) available.push_back(pages::ButtonRole::Back);
    if (footNext_) available.push_back(pages::ButtonRole::Next);
    if (footCancel_) available.push_back(pages::ButtonRole::Cancel);
    const std::vector<pages::FooterButton> effective = pages::EffectiveButtons(list ? *list : std::vector<pages::FooterButton>(), available);

    struct Entry
    {
        int id;
        const pages::FooterButton* def;
        std::wstring text;
    };
    std::vector<Entry> entries;
    std::vector<pages::FooterItem> items;
    const auto textWidth = [&](const std::wstring& text, bool shield) { return MeasureWidth(text, S(14.0f)) / scale_ + 32.0f + (shield ? 24.0f : 0.0f); };

    // the copy button of the failed screen comes first at the start edge (it only exists when the screen's blocks still ask for it)
    bool copyWanted = footCopy_;
    pages::ScreenId screen;
    if (copyWanted && CurrentScreen(screen))
    {
        const pages::ScreenDef* def = cfg_.pageModel.Screen(screen);
        if (def && !def->blocks.empty() && pages::ScreenLayoutUsable(screen, *def))
        {
            copyWanted = false;
            for (const pages::Block* b : pages::VisibleBlocks(def->blocks, [this](const pages::Block& blk) { return ShownBlock(blk); }))
            {
                if (b->kind == pages::BlockKind::Part && b->part == pages::PartKind::LogLink)
                {
                    copyWanted = true;
                }
            }
        }
    }

    if (copyWanted)
    {
        pages::FooterItem item;
        item.key = ID_COPY;
        item.end = false;
        item.want = item.minWidth = 148.0f;
        items.push_back(item);
        entries.push_back({ID_COPY, nullptr, std::wstring()});
    }

    for (const pages::FooterButton& b : effective)
    {
        pages::FooterItem item;
        Entry entry{0, &b, std::wstring()};
        if (b.standard)
        {
            entry.id = b.role == pages::ButtonRole::Back ? ID_BACK : b.role == pages::ButtonRole::Next ? ID_NEXT : IDCANCEL;
            if (b.hidden)
            {
                continue;
            }

            if (!b.text.empty())
            {
                entry.text = ExpandText(b.text);
            }

            item.end = true;
            const bool shield = entry.id == ID_NEXT && cfg_.needsElevation && finalPage_;
            if (list)
            {
                wchar_t cur[128] = {};
                GetWindowTextW(Ctl(entry.id), cur, 128);
                item.want = std::max(pages::kFooterBtnW, textWidth(entry.text.empty() ? std::wstring(cur) : entry.text, shield));
            }
        }
        else
        {
            const auto found = std::find_if(footerCtls_.begin(), footerCtls_.end(), [&](const FooterCtl& fc)
            {
                return list && fc.def >= list->data() && fc.def < list->data() + list->size() && fc.def->id == b.id;
            });
            if (found == footerCtls_.end() || !When(b.when))
            {
                continue;
            }

            entry.id = found->id;
            entry.text = ExpandText(b.text);
            item.custom = true;
            item.end = !b.startSide;
            item.want = std::max(pages::kFooterBtnW, textWidth(entry.text, false));
            item.minWidth = pages::kFooterMinBtnW;
        }

        item.key = entry.id;
        items.push_back(item);
        entries.push_back(entry);
    }

    pages::LayoutFooterRow(items, kW);

    const float by = kH - kFooterH + 16.0f;
    for (const FooterCtl& fc : footerCtls_)
    {
        ShowWindow(fc.hwnd, SW_HIDE);
    }

    for (const int id : std::initializer_list<int>{ID_BACK, ID_NEXT, IDCANCEL})
    {
        const bool listed = std::any_of(items.begin(), items.end(), [&](const pages::FooterItem& it) { return it.key == id && it.shown; });
        if (!listed)
        {
            ShowWindow(Ctl(id), SW_HIDE);
        }
    }

    if (!copyWanted)
    {
        ShowWindow(Ctl(ID_COPY), SW_HIDE);
    }

    std::vector<HWND> order;
    for (int pass = 0; pass < 2; pass++)
    {
        // Tab goes through the start group first and then the end group, each in list order (the leading side first, also right to left)
        for (size_t i = 0; i < items.size(); i++)
        {
            const pages::FooterItem& it = items[i];
            if (!it.shown || it.end != (pass == 1))
            {
                continue;
            }

            HWND c = Ctl(it.key);
            if (!c)
            {
                for (const FooterCtl& fc : footerCtls_)
                {
                    if (fc.id == it.key)
                    {
                        c = fc.hwnd;
                    }
                }
            }

            if (!c)
            {
                continue;
            }

            if (!entries[i].text.empty())
            {
                SetWindowTextW(c, entries[i].text.c_str());
            }

            MoveCtl(it.key, it.x, by, it.w, pages::kFooterBtnH);
            ShowWindow(c, SW_SHOWNA);
            order.push_back(c);
        }
    }

    for (HWND c : order)
    {
        SetWindowPos(c, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    for (const FooterCtl& fc : footerCtls_)
    {
        EnableWindow(fc.hwnd, footerBusy_ ? FALSE : TRUE);
    }

    InvalidateRect(hwnd_, nullptr, FALSE);
}

bool Wnd::FooterGoto(const std::wstring& target)
{
    if (!preflowActive_ || footerBusy_)
    {
        return false;
    }

    size_t found = seq_.size();
    for (size_t i = 0; i < seq_.size() && found == seq_.size(); i++)
    {
        if (seq_[i] == Page::Custom)
        {
            const int view = i < seqCustom_.size() ? seqCustom_[i] : -1;
            if (view >= 0 && _wcsicmp(cfg_.pageModel.pages[static_cast<size_t>(view)].id.c_str(), target.c_str()) == 0)
            {
                found = i;
            }
        }
        else
        {
            const wchar_t* name = seq_[i] == Page::Welcome ? L"welcome" : seq_[i] == Page::License ? L"license" : seq_[i] == Page::Folder ? L"folder"
                : seq_[i] == Page::Features ? L"features" : seq_[i] == Page::Ready ? L"ready" : L"";
            if (target == name)
            {
                found = i;
            }
        }
    }

    if (found == seq_.size() || found == idx_ || !SeqVisible(found))
    {
        return false; // a target that is hidden or not in the flow does nothing
    }

    if (found > idx_)
    {
        // moving forward is validated like Next
        if (page_ == Page::License && !licenseAccepted_)
        {
            return false;
        }

        if (page_ == Page::Folder)
        {
            dir_ = PathText();
            dirCheck_ = CheckInstallDir(dir_);
            if (dirCheck_ != PathCheck::Ok)
            {
                UpdateNextEnabled();
                InvalidateAll();
                return false;
            }
        }

        if ((page_ == Page::Custom || BlockScreenActive()) && !ValidateCurrent())
        {
            return false;
        }
    }
    else if (page_ == Page::Folder)
    {
        dir_ = PathText();
    }

    idx_ = found;
    ShowPage(seq_[idx_]);
    return true;
}

// ---- actions (docs/ui-blocks.md, "Actions"): footer buttons and screen action rules both end here

static bool ProcessElevated();
static void StartUnelevated(const std::wstring& exe, const std::wstring& folder, const std::wstring& args);

/// Starts a program of an action: no shell (the command is quoted as the program, the arguments follow as written), in the installer UI's user
/// context, never elevated by Installo. With wait, the footer is disabled until it ends: a footer button returns at once and a thread reports
/// the end; a rule (blocking) waits here while the window keeps painting, so the rules after it and a window that closes after it wait too.
void Wnd::RunProgram(const pages::ActionDef& a, bool blocking)
{
    std::wstring command = ExpandText(a.value);
    const std::wstring args = ExpandText(a.args);
    if (command.empty() || command.find(L'"') != std::wstring::npos || command.find_first_of(L"\r\n") != std::wstring::npos)
    {
        return;
    }

    if (cfg_.trial)
    {
        // the trial never starts a program: it only says what the real installer would start
        TrialNotice(command + (args.empty() ? std::wstring() : L" " + args));
        return;
    }

    if (page_ == Page::Finish && finishResult_ == Result::Success && pages::IsRelativeInstalledPath(command))
    {
        // On the finish screen after a successful install a relative program name is a file of the install folder (the build checks that it is installed):
        // resolved against the folder (links cannot lead out of it) and started as the signed-in user, not elevated. Without wait it does not wait.
        std::wstring full;
        if (cfg_.preview || !pages::ResolveInstalledFile(dir_, command, full))
        {
            return;
        }

        if (a.wait && !ProcessElevated())
        {
            command = full; // started below with this process's own (not elevated) rights, and waited for
        }
        else
        {
            const size_t slash = full.find_last_of(L'\\');
            StartUnelevated(full, slash == std::wstring::npos ? std::wstring() : full.substr(0, slash + 1), args);
            return;
        }
    }

    std::wstring line = L"\"" + command + L"\"" + (args.empty() ? L"" : L" " + args);
    STARTUPINFOW si{sizeof(si)};
    PROCESS_INFORMATION pi{};
    if (!CreateProcessW(nullptr, line.data(), nullptr, nullptr, FALSE, 0, nullptr, nullptr, &si, &pi))
    {
        return;
    }

    CloseHandle(pi.hThread);
    if (!a.wait)
    {
        CloseHandle(pi.hProcess);
        return;
    }

    footerBusy_ = true;
    EnableBlockButtons(false);
    EnableWindow(Ctl(ID_NEXT), FALSE);
    EnableWindow(Ctl(ID_BACK), FALSE);
    EnableWindow(Ctl(IDCANCEL), FALSE);
    LayoutFooter();
    SetTimer(hwnd_, kSpinTimer, 100, nullptr);
    if (!blocking)
    {
        const HWND window = hwnd_;
        const HANDLE process = pi.hProcess;
        std::thread([window, process]
        {
            WaitForSingleObject(process, INFINITE);
            CloseHandle(process);
            PostMessageW(window, WM_EUI_FOOTERDONE, 0, 0);
        }).detach();
        return;
    }

    for (;;)
    {
        const DWORD r = MsgWaitForMultipleObjects(1, &pi.hProcess, FALSE, INFINITE, QS_ALLINPUT);
        if (r != WAIT_OBJECT_0 + 1)
        {
            break; // the program ended (or the wait failed)
        }

        MSG msg;
        bool quit = false;
        while (PeekMessageW(&msg, nullptr, 0, 0, PM_REMOVE))
        {
            if (msg.message == WM_QUIT)
            {
                PostQuitMessage(static_cast<int>(msg.wParam));
                quit = true;
                break;
            }

            if (!IsDialogMessageW(hwnd_, &msg))
            {
                TranslateMessage(&msg);
                DispatchMessageW(&msg);
            }
        }

        if (quit)
        {
            break;
        }
    }

    CloseHandle(pi.hProcess);
    footerBusy_ = false;
    EnableBlockButtons(true);
    KillTimer(hwnd_, kSpinTimer);
    UpdateNextEnabled();
    LayoutFooter();
}

void Wnd::ShowRuleMessage(const pages::ActionDef& a)
{
    const std::wstring text = ExpandText(a.value);
    const std::wstring title = a.title.empty() ? ProductTitle() : ExpandText(a.title);
    UINT flags = MB_OK | MB_SETFOREGROUND | (a.messageKind == pages::MessageKind::Error ? MB_ICONERROR
                 : a.messageKind == pages::MessageKind::Warning ? MB_ICONWARNING : MB_ICONINFORMATION);
    if (rtl_)
    {
        flags |= MB_RTLREADING | MB_RIGHT;
    }

    MessageBoxW(hwnd_, text.c_str(), title.c_str(), flags);
}

/// "set": writes the UI side overlay that LiveProp reads (so every "when" and [PROPERTY] text sees it), then lays the screen and the footer out again.
/// The overlay is exported with the field values when the pre-install screens end (CollectProperties). It never fires a "change" rule.
void Wnd::SetOverlay(const std::wstring& name, const std::wstring& value)
{
    overlay_[name] = value;
    RefreshCustom(false);
    LayoutFooter();
    InvalidateAll();
}

/// Runs one action. Returns true when it ends the rule chain of its trigger (a goto); moved (optional) tells whether a goto really changed the screen.
/// The editor preview never acts.
bool Wnd::PerformAction(const pages::ActionDef& a, bool blocking, bool* moved)
{
    if (moved)
    {
        *moved = false;
    }

    if (cfg_.preview)
    {
        return false;
    }

    switch (a.kind)
    {
    case pages::ActionKind::Open:
    {
        if (!a.bundle.empty())
        {
            OpenBundledFile(a.bundle, a.value); // a file the installer carries; a.value is its name
            break;
        }

        const std::wstring target = ExpandText(a.value);
        if (target.rfind(L"https://", 0) == 0 && target.size() > 8 && target.find_first_of(L" \r\n\"") == std::wstring::npos)
        {
            ShellExecuteW(hwnd_, L"open", target.c_str(), nullptr, nullptr, SW_SHOWNORMAL);
        }
        else
        {
            OpenInstalledFile(target);
        }

        break;
    }
    case pages::ActionKind::Run:
        RunProgram(a, blocking);
        break;
    case pages::ActionKind::Goto:
    {
        const bool ok = FooterGoto(a.value);
        if (moved)
        {
            *moved = ok;
        }

        return true;
    }
    case pages::ActionKind::Copy:
    {
        const std::wstring text = ExpandText(a.value);
        if (OpenClipboard(hwnd_))
        {
            EmptyClipboard();
            const size_t bytes = (text.size() + 1) * sizeof(wchar_t);
            if (HGLOBAL mem = GlobalAlloc(GMEM_MOVEABLE, bytes))
            {
                if (void* p = GlobalLock(mem))
                {
                    memcpy(p, text.c_str(), bytes);
                    GlobalUnlock(mem);
                    if (!SetClipboardData(CF_UNICODETEXT, mem))
                    {
                        GlobalFree(mem);
                    }
                }
                else
                {
                    GlobalFree(mem);
                }
            }

            CloseClipboard();
        }

        break;
    }
    case pages::ActionKind::Set:
        SetOverlay(a.value, ExpandText(a.setValue));
        break;
    case pages::ActionKind::Message:
        ShowRuleMessage(a);
        break;
    default:
        break;
    }

    return false;
}

/// The rules of the screen that is shown now (a custom page, or a standard screen; Finish, Fail and Cancel are three screens).
const std::vector<pages::Rule>* Wnd::RulesOfCurrent() const
{
    if (page_ == Page::Custom)
    {
        const int view = idx_ < seqCustom_.size() ? seqCustom_[idx_] : -1;
        return view >= 0 && static_cast<size_t>(view) < cfg_.pageModel.pages.size() ? &cfg_.pageModel.pages[static_cast<size_t>(view)].rules : nullptr;
    }

    pages::ScreenId id;
    if (!CurrentScreen(id))
    {
        return nullptr;
    }

    const pages::ScreenDef* def = cfg_.pageModel.Screen(id);
    return def ? &def->rules : nullptr;
}

/// Runs the rules of the current screen for one trigger, in list order (the condition of each is read right before it runs). Returns true when a
/// goto moved to another screen. Nothing runs in the editor preview, while a program with wait is running, or on a result screen that nobody sees
/// (the window closes by itself when the UI level is not full).
bool Wnd::FireRules(pages::Trigger on, const std::wstring& target, bool blocking)
{
    if (cfg_.preview || footerBusy_ || (page_ == Page::Finish && !cfg_.interactiveFinish))
    {
        return false;
    }

    const std::vector<pages::Rule>* rules = RulesOfCurrent();
    if (!rules || rules->empty())
    {
        return false;
    }

    pages::CondEnv env;
    env.prop = [this](const std::wstring& name) { return LiveProp(name); };
    env.atoms = &cfg_.pageModel.atoms;
    bool moved = false;
    pages::RunRules(*rules, on, target, env, [&](const pages::ActionDef& a)
    {
        bool jumped = false;
        const bool end = PerformAction(a, blocking, &jumped);
        moved = moved || jumped;
        return end;
    });
    return moved;
}

/// An edit box changes its value on every key stroke, but a "change" rule must see the finished value: it fires when the box loses focus or the
/// user presses Enter (which leaves through Next). This catches the Enter: it runs the change rules of every field whose value differs from the
/// last one the rules saw.
void Wnd::CommitPendingChanges()
{
    if (cfg_.preview || curCustom_ < 0 || static_cast<size_t>(curCustom_) >= pageViews_.size())
    {
        return;
    }

    const size_t view = static_cast<size_t>(curCustom_);
    for (size_t i = 0; i < pageViews_[view].fields.size(); i++)
    {
        FieldView& fv = pageViews_[view].fields[i];
        const std::wstring value = FieldValue(fv);
        if (value == fv.committed)
        {
            continue;
        }

        fv.value = value;
        fv.committed = value;
        if (FireRules(pages::Trigger::Change, fv.def->id))
        {
            return; // a rule moved to another screen: the fields of this one are no longer current
        }
    }
}

void Wnd::OnFooterCommand(int id)
{
    const pages::FooterButton* b = FooterDef(id);
    if (!b || footerBusy_)
    {
        return;
    }

    PerformAction(pages::ActionOf(*b), false, nullptr); // the editor preview draws the button but never acts (PerformAction checks)
}

void Wnd::UpdateTitle()
{
    std::wstring title = ProductTitle();
    if (page_ == Page::Progress && !indeterminate_)
    {
        title += L" - " + std::to_wstring(static_cast<int>(shown_)) + L"%";
    }

    SetWindowTextW(hwnd_, title.c_str());
}

void Wnd::ShowPage(Page page)
{
    ReleaseAdopted(); // controls a block layout of the previous screen moved into the page host go back to the window
    page_ = page;
    const bool pre = preflowActive_ && page != Page::Progress && page != Page::Finish;
    finalPage_ = page == Page::Ready || (pre && !HasVisiblePageAfter());

    Show(ID_LICENSE, page == Page::License);
    Show(ID_ACCEPT, page == Page::License);
    Show(ID_LAUNCH, LaunchOffered() && !BlockScreenActive());
    Show(ID_PATH, page == Page::Folder);
    Show(ID_BROWSE, page == Page::Folder);
    ShowCustom();
    Show(ID_REPAIR, page == Page::Maint);
    Show(ID_REMOVE, page == Page::Maint);
    footCopy_ = page == Page::Finish && finishResult_ == Result::Failed;
    footBack_ = pre && HasVisiblePageBefore();
    footNext_ = page != Page::Maint && page != Page::Progress;
    footCancel_ = page != Page::Finish && !(page == Page::Progress && !State().cancelVisible);
    Show(ID_COPY, footCopy_);
    Show(ID_BACK, footBack_);
    Show(ID_NEXT, footNext_);
    Show(IDCANCEL, footCancel_);

    const wchar_t* nextText = Tr(Str::Next);
    if (finalPage_)
    {
        nextText = action_ == Action::Repair ? Tr(Str::Repair) : action_ == Action::Remove ? Tr(Str::Remove) : Tr(Str::Install);
    }
    else if (page == Page::Finish)
    {
        nextText = Tr(Str::Finish);
    }

    SetWindowTextW(Ctl(ID_NEXT), nextText);
    SetWindowTextW(Ctl(IDCANCEL), Tr(Str::Cancel));
    SetWindowTextW(Ctl(ID_COPY), Tr(Str::CopyDetails));
    SetWindowTextW(Ctl(ID_BACK), Tr(Str::Back));
    footerReady_ = true;
    LayoutFooter();
    if (page == Page::Folder)
    {
        SetWindowTextW(Ctl(ID_PATH), dir_.c_str());
    }

    UpdateNextEnabled();
    UpdateTitle();

    HWND focus = nullptr;
    switch (page)
    {
    case Page::License:
        focus = Ctl(ID_ACCEPT);
        break;
    case Page::Folder:
        focus = Ctl(ID_PATH);
        break;
    case Page::Custom:
        focus = FirstCustomFocus();
        break;
    case Page::Features:
        focus = Ctl(ID_FEATURES);
        break;
    case Page::Maint:
        focus = Ctl(ID_REPAIR);
        break;
    case Page::Progress:
        focus = Ctl(IDCANCEL);
        break;
    default:
        focus = Ctl(ID_NEXT);
        break;
    }

    if (focus && IsWindowEnabled(focus) && IsWindowVisible(focus))
    {
        SetFocus(focus);
    }

    if (page == Page::Folder)
    {
        SendMessageW(Ctl(ID_PATH), EM_SETSEL, 0, -1);
    }

    if (page == Page::Progress)
    {
        SetTimer(hwnd_, kAnimTimer, 33, nullptr);
    }
    else
    {
        KillTimer(hwnd_, kAnimTimer);
    }

    InvalidateRect(hwnd_, nullptr, FALSE);
    NotifyWinEvent(EVENT_OBJECT_NAMECHANGE, hwnd_, OBJID_WINDOW, CHILDID_SELF);

    // "enter" rules: the screen is shown, also when the user comes back with Back. A goto of such a rule shows another screen from inside this call;
    // the nesting is the length of the chain, cut at pages::kMaxGotoChain so that two screens that send each other away cannot loop.
    if (page != Page::Progress && enterDepth_ < pages::kMaxGotoChain)
    {
        enterDepth_++;
        FireRules(pages::Trigger::Enter, std::wstring());
        enterDepth_--;
    }
}

void Wnd::UpdateNextEnabled()
{
    bool enable = true;
    if (page_ == Page::License)
    {
        enable = licenseAccepted_;
    }
    else if (page_ == Page::Folder)
    {
        enable = dirCheck_ == PathCheck::Ok;
    }

    EnableWindow(Ctl(ID_NEXT), enable && !footerBusy_ ? TRUE : FALSE);
    EnableWindow(Ctl(IDCANCEL), cancelling_ || footerBusy_ ? FALSE : TRUE);
    EnableWindow(Ctl(ID_BACK), footerBusy_ ? FALSE : TRUE);
}

int Wnd::DefaultId() const
{
    switch (page_)
    {
    case Page::Maint:
        return ID_REPAIR;
    case Page::Progress:
        return IDCANCEL;
    default:
        return ID_NEXT;
    }
}

// ---------------------------------------------------------------- painting

void Wnd::FillR(float x, float y, float w, float h, const D2D1_COLOR_F& c, float radius)
{
    brush_->SetColor(c);
    const D2D1_RECT_F r = Mir(x, y, w, h);
    if (radius > 0.0f)
    {
        rt_->FillRoundedRectangle(D2D1::RoundedRect(r, S(radius), S(radius)), brush_.Get());
    }
    else
    {
        rt_->FillRectangle(r, brush_.Get());
    }
}

void Wnd::StrokeR(float x, float y, float w, float h, const D2D1_COLOR_F& c, float radius, float width)
{
    brush_->SetColor(c);
    D2D1_RECT_F r = Mir(x, y, w, h);
    const float half = width * scale_ * 0.5f;
    r.left += half;
    r.top += half;
    r.right -= half;
    r.bottom -= half;
    rt_->DrawRoundedRectangle(D2D1::RoundedRect(r, S(radius), S(radius)), brush_.Get(), width * scale_);
}

float Wnd::Text(const std::wstring& t, float x, float y, float w, float h, float size, DWRITE_FONT_WEIGHT weight, const D2D1_COLOR_F& c,
                bool center, bool wrap, bool vcenter, bool underlineMnemonic, bool display)
{
    if (!dw_ || !brush_ || t.empty())
    {
        return 0.0f;
    }

    // strip the '&' mnemonic marker and remember the mnemonic position
    std::wstring clean;
    clean.reserve(t.size());
    int mnemonic = -1;
    for (size_t i = 0; i < t.size(); i++)
    {
        if (t[i] == L'&' && underlineMnemonic)
        {
            if (i + 1 < t.size() && t[i + 1] == L'&')
            {
                clean.push_back(L'&');
                i++;
            }
            else if (i + 1 < t.size() && mnemonic < 0)
            {
                mnemonic = static_cast<int>(clean.size());
            }

            continue;
        }

        clean.push_back(t[i]);
    }

    if (rtl_ && mnemonic < 0)
    {
        clean = pages::IsolateLtr(clean); // paths, addresses and versions keep their own order inside right to left text
    }

    ComPtr<IDWriteTextFormat> fmt;
    if (FAILED(dw_->CreateTextFormat(display ? familyDisplay_.c_str() : family_.c_str(), nullptr, weight, DWRITE_FONT_STYLE_NORMAL,
                                     DWRITE_FONT_STRETCH_NORMAL, S(size), L"", &fmt)))
    {
        return 0.0f;
    }

    SetTextDirection(fmt.Get(), rtl_, clean, center);
    fmt->SetParagraphAlignment(vcenter ? DWRITE_PARAGRAPH_ALIGNMENT_CENTER : DWRITE_PARAGRAPH_ALIGNMENT_NEAR);
    fmt->SetWordWrapping(wrap ? DWRITE_WORD_WRAPPING_WRAP : DWRITE_WORD_WRAPPING_NO_WRAP);

    const D2D1_RECT_F r = Mir(x, y, w, h);
    ComPtr<IDWriteTextLayout> layout;
    if (FAILED(dw_->CreateTextLayout(clean.c_str(), static_cast<UINT32>(clean.size()), fmt.Get(), r.right - r.left, r.bottom - r.top, &layout)))
    {
        return 0.0f;
    }

    if (!wrap)
    {
        ComPtr<IDWriteInlineObject> ellipsis;
        if (SUCCEEDED(dw_->CreateEllipsisTrimmingSign(fmt.Get(), &ellipsis)))
        {
            const DWRITE_TRIMMING trimming{DWRITE_TRIMMING_GRANULARITY_CHARACTER, 0, 0};
            layout->SetTrimming(&trimming, ellipsis.Get());
        }
    }

    if (mnemonic >= 0 && static_cast<size_t>(mnemonic) < clean.size())
    {
        layout->SetUnderline(TRUE, DWRITE_TEXT_RANGE{static_cast<UINT32>(mnemonic), 1});
    }

    brush_->SetColor(c);
    rt_->DrawTextLayout(D2D1::Point2F(r.left, r.top), layout.Get(), brush_.Get(), D2D1_DRAW_TEXT_OPTIONS_CLIP);
    DWRITE_TEXT_METRICS m{};
    layout->GetMetrics(&m);
    return m.height / scale_;
}

void Wnd::DrawHeader(const std::wstring& title, const std::wstring& sub, float x)
{
    const float w = kW - x - kMargin;
    const float h = Text(title, x, 24.0f, w, 40.0f, 22.0f, DWRITE_FONT_WEIGHT_SEMI_BOLD, pal_.text, false, true, false, false, true);
    const float top = 24.0f + std::max(h, 30.0f) + 4.0f;
    headerBottom_ = top + Text(sub, x, top, w, 40.0f, 13.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.textDim);
}

void Wnd::DrawStatusIcon(float x, float y, float size, bool ok)
{
    const D2D1_RECT_F r = Mir(x, y, size, size);
    const float cx = (r.left + r.right) / 2.0f, cy = (r.top + r.bottom) / 2.0f, rad = (r.right - r.left) / 2.0f;
    brush_->SetColor(ok ? pal_.success : pal_.error);
    rt_->FillEllipse(D2D1::Ellipse(D2D1::Point2F(cx, cy), rad, rad), brush_.Get());
    brush_->SetColor(pal_.dark && !pal_.highContrast ? Rgb(0x101010) : Rgb(0xFFFFFF));
    const float sw = S(3.0f);
    auto pt = [&](float fx, float fy) { return D2D1::Point2F(r.left + (r.right - r.left) * fx, r.top + (r.bottom - r.top) * fy); };
    if (ok)
    {
        rt_->DrawLine(pt(0.28f, 0.52f), pt(0.44f, 0.68f), brush_.Get(), sw);
        rt_->DrawLine(pt(0.44f, 0.68f), pt(0.74f, 0.34f), brush_.Get(), sw);
    }
    else
    {
        rt_->DrawLine(pt(0.32f, 0.32f), pt(0.68f, 0.68f), brush_.Get(), sw);
        rt_->DrawLine(pt(0.68f, 0.32f), pt(0.32f, 0.68f), brush_.Get(), sw);
    }
}

void Wnd::Draw(int pw, int ph)
{
    UNREFERENCED_PARAMETER(pw);
    UNREFERENCED_PARAMETER(ph);
    rt_->Clear(pal_.bg);
    if (mica_)
    {
        rt_->PushAxisAlignedClip(D2D1::RectF(0.0f, 0.0f, S(kW), S(kGlassH)), D2D1_ANTIALIAS_MODE_ALIASED);
        rt_->Clear(D2D1::ColorF(0, 0, 0, 0));
        rt_->PopAxisAlignedClip();
    }

    const std::wstring product = cfg_.productName;
    const std::wstring version = cfg_.productVersion;
    pages::ScreenId current = pages::ScreenId::Welcome;
    CurrentScreen(current);
    // %NEXT%, %BACK% and %CANCEL% in a built in text are the labels the buttons of this screen really show (a renamed button too)
    auto ex = [&](Str s) { return ButtonTokens(Expand(Tr(s), product, version, cfg_.oldVersion, dir_), current); };

    // footer
    FillR(0, kH - kFooterH, kW, kFooterH, pal_.footer);
    FillR(0, kH - kFooterH, kW, 1.0f, pal_.footerLine);
    if (footerBusy_)
    {
        DrawSpinner(kW / 2.0f - 9.0f, kH - kFooterH + 23.0f); // a "run" button with wait is running
    }

    // a standard screen with its own blocks: header and card here, the blocks are in the page host
    pages::ScreenId screen = pages::ScreenId::Welcome;
    const bool known = CurrentScreen(screen);
    if (known && BlockScreenActive())
    {
        DrawBlockScreen();
        return;
    }

    // title and description the YAML gives to a standard screen replace the built in texts
    const auto screenTitle = [&](pages::ScreenId id, Str builtin) { return TitleFor(id, ex(builtin)); };
    const auto screenSub = [&](pages::ScreenId id, Str builtin) { return SubFor(id, ex(builtin)); };

    switch (page_)
    {
    case Page::Welcome:
        DrawWelcomeHero();
        break;
    case Page::License:
        DrawHeader(screenTitle(pages::ScreenId::License, Str::LicenseTitle), screenSub(pages::ScreenId::License, Str::LicenseSub), kMargin);
        FillR(24.0f, 96.0f, 592.0f, 304.0f, pal_.card, 8.0f);
        StrokeR(24.0f, 96.0f, 592.0f, 304.0f, pal_.cardBorder, 8.0f);
        break;
    case Page::Folder:
    {
        DrawHeader(screenTitle(pages::ScreenId::Folder, Str::FolderTitle), screenSub(pages::ScreenId::Folder, Str::FolderSub), kMargin);
        Text(Tr(Str::FolderLabel), 40.0f, 118.0f, 560.0f, 24.0f, 13.0f, DWRITE_FONT_WEIGHT_SEMI_BOLD, pal_.text);
        FillR(40.0f, 150.0f, 448.0f, 36.0f, pal_.field, 6.0f);
        StrokeR(40.0f, 150.0f, 448.0f, 36.0f, GetFocus() == Ctl(ID_PATH) ? pal_.accent : pal_.ctrlBorder, 6.0f, GetFocus() == Ctl(ID_PATH) ? 2.0f : 1.0f);
        const wchar_t* problem = nullptr;
        switch (dirCheck_)
        {
        case PathCheck::Empty: problem = Tr(Str::FolderEmpty); break;
        case PathCheck::Relative: problem = Tr(Str::FolderRelative); break;
        case PathCheck::Invalid: problem = Tr(Str::FolderInvalid); break;
        case PathCheck::TooLong: problem = Tr(Str::FolderLong); break;
        default: break;
        }

        if (problem)
        {
            Text(problem, 40.0f, 196.0f, 560.0f, 40.0f, 12.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.error);
        }

        break;
    }
    case Page::Custom:
    {
        if (curCustom_ >= 0 && static_cast<size_t>(curCustom_) < cfg_.pageModel.pages.size())
        {
            const pages::PageDef& def = cfg_.pageModel.pages[static_cast<size_t>(curCustom_)];
            DrawHeader(def.title, def.description, kMargin);
        }

        FillR(24.0f, 96.0f, 592.0f, 304.0f, pal_.card, 8.0f);
        StrokeR(24.0f, 96.0f, 592.0f, 304.0f, pal_.cardBorder, 8.0f);
        break;
    }
    case Page::Ready:
    {
        const bool repair = action_ == Action::Repair, remove = action_ == Action::Remove;
        DrawHeader(screenTitle(pages::ScreenId::Ready, repair ? Str::ReadyRepairTitle : remove ? Str::ReadyRemoveTitle : Str::ReadyTitle),
                   screenSub(pages::ScreenId::Ready, repair ? Str::ReadyRepairSub : remove ? Str::ReadyRemoveSub : Str::ReadySub), kMargin);
        float y = 130.0f;
        Text(Tr(Str::ReadyProduct), kMargin, y, 560.0f, 20.0f, 12.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.textDim);
        y += 20.0f;
        y += Text(product + L" " + version, kMargin, y, 576.0f, 24.0f, 15.0f, DWRITE_FONT_WEIGHT_SEMI_BOLD, pal_.text) + 16.0f;
        if (action_ == Action::Install)
        {
            Text(Tr(Str::ReadyFolder), kMargin, y, 560.0f, 20.0f, 12.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.textDim);
            y += 20.0f;
            y += Text(dir_, kMargin, y, 576.0f, 64.0f, 15.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.text) + 16.0f;
        }

        if (cfg_.needsElevation)
        {
            Text(Tr(Str::ReadyAdmin), kMargin, y, 576.0f, 40.0f, 13.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.textDim);
        }

        break;
    }
    case Page::Maint:
        DrawHeader(screenTitle(pages::ScreenId::Maint, Str::MaintTitle), screenSub(pages::ScreenId::Maint, Str::MaintSub), kMargin);
        break;
    case Page::Progress:
    {
        const Result unused = Result::Pending;
        UNREFERENCED_PARAMETER(unused);
        std::wstring title, detail;
        bool rolling = false;
        {
            std::lock_guard<std::mutex> g(State().lock);
            title = State().actionTitle;
            detail = State().actionDetail;
            rolling = State().rollingBack;
        }

        const Str head = action_ == Action::Repair ? Str::ProgressRepair : action_ == Action::Remove ? Str::ProgressRemove : Str::ProgressInstall;
        DrawHeader(screenTitle(pages::ScreenId::Progress, head), screenSub(pages::ScreenId::Progress, Str::ProgressSub), kMargin);
        if (cancelling_ || rolling)
        {
            title = Tr(Str::ProgressCancelling);
            detail.clear();
        }
        else if (title.empty())
        {
            title = Tr(Str::ProgressPrepare);
        }

        Text(title, kMargin, 150.0f, kW - 2 * kMargin, 30.0f, 16.0f, DWRITE_FONT_WEIGHT_SEMI_BOLD, pal_.text, false, false);
        Text(detail, kMargin, 182.0f, kW - 2 * kMargin, 22.0f, 12.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.textDim, false, false);

        const float bx = kMargin, by = 236.0f, bw = kW - 2 * kMargin, bh = 8.0f;
        FillR(bx, by, bw, bh, pal_.ctrlBorder, bh / 2);
        if (indeterminate_)
        {
            const float seg = bw * 0.3f;
            const float pos = (bw + seg) * marquee_ - seg;
            const float l = std::max(0.0f, pos), r = std::min(bw, pos + seg);
            if (r > l)
            {
                FillR(bx + l, by, r - l, bh, pal_.accent, bh / 2);
            }
        }
        else
        {
            const float fw = bw * static_cast<float>(shown_) / 100.0f;
            if (fw > 0.5f)
            {
                FillR(bx, by, std::max(fw, bh), bh, pal_.accent, bh / 2);
            }

            Text(std::to_wstring(static_cast<int>(shown_)) + L"%", kMargin, 256.0f, 200.0f, 24.0f, 13.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.textDim);
        }

        break;
    }
    case Page::Finish:
    {
        const bool ok = finishResult_ == Result::Success;
        const bool cancelled = finishResult_ == Result::Cancelled;
        std::wstring failText;
        int code = 0;
        bool reboot = false;
        {
            std::lock_guard<std::mutex> g(State().lock);
            failText = State().failText;
            code = State().resultCode;
            reboot = State().rebootNeeded;
        }

        const Str okTitle = action_ == Action::Repair ? Str::DoneRepair : action_ == Action::Remove ? Str::DoneRemove : Str::DoneInstall;
        const pages::ScreenId result = ok ? pages::ScreenId::Finish : cancelled ? pages::ScreenId::Cancel : pages::ScreenId::Fail;
        const std::wstring headline = screenTitle(result, ok ? okTitle : cancelled ? Str::CancelledTitle : Str::FailTitle);
        const std::wstring subline = screenSub(result, ok ? Str::DoneSub : cancelled ? Str::CancelledSub : Str::FailSub);
        DrawStatusIcon(kMargin, 28.0f, 40.0f, ok || cancelled);
        DrawHeader(headline, subline, kMargin + 56.0f);
        float y = 120.0f;
        if (ok && reboot)
        {
            Text(Tr(Str::DoneReboot), kMargin, y, kW - 2 * kMargin, 40.0f, 14.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.text);
        }

        if (finishResult_ == Result::Failed)
        {
            y += Text(Expand(Tr(Str::FailCode), product, version, L"", L"", std::to_wstring(code)), kMargin, y, kW - 2 * kMargin, 24.0f, 13.0f, DWRITE_FONT_WEIGHT_SEMI_BOLD, pal_.error) + 8.0f;
            FillR(kMargin, y, kW - 2 * kMargin, kH - kFooterH - 16.0f - y, pal_.card, 8.0f);
            StrokeR(kMargin, y, kW - 2 * kMargin, kH - kFooterH - 16.0f - y, pal_.cardBorder, 8.0f);
            Text(failText.empty() ? std::wstring(Tr(Str::FailNoDetail)) : failText, kMargin + 12.0f, y + 10.0f, kW - 2 * kMargin - 24.0f,
                 kH - kFooterH - 16.0f - y - 20.0f, 13.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.text);
        }

        break;
    }
    }
}

void Wnd::DrawButton(const DRAWITEMSTRUCT& dis)
{
    if (!CreateDevice())
    {
        return;
    }

    const int id = static_cast<int>(dis.CtlID);
    const pages::Block* blockButton = nullptr;
    if (id >= kBlockIdBase && id < kFooterIdBase)
    {
        const auto info = ctlInfo_.find(id);
        const auto block = blockById_.find(id);
        if (info == ctlInfo_.end() || !info->second.button || block == blockById_.end())
        {
            DrawBlockText(dis); // text, link and part texts of a block layout
            return;
        }

        blockButton = block->second; // a button block: drawn like the footer buttons, with its appearance on top
    }

    const pages::Appearance* look = blockButton && blockButton->appearance.present ? &blockButton->appearance : nullptr;
    const pages::FooterButton* custom = id >= kFooterIdBase ? FooterDef(id) : nullptr;
    const bool primary = id == ID_NEXT || (custom && custom->style == pages::ButtonStyle::Primary) || (blockButton && blockButton->buttonStyle == pages::ButtonStyle::Primary);
    const bool linkStyle = (custom && custom->style == pages::ButtonStyle::Link) || (blockButton && blockButton->buttonStyle == pages::ButtonStyle::Link);
    const bool big = id == ID_REPAIR || id == ID_REMOVE;
    const bool disabled = (dis.itemState & ODS_DISABLED) != 0;
    const bool pressed = (dis.itemState & ODS_SELECTED) != 0;
    const bool focus = (dis.itemState & ODS_FOCUS) != 0 && !g_pictureMode;
    const bool hover = g_hoverButton == dis.hwndItem;

    RECT rc = dis.rcItem;
    const int w = rc.right - rc.left, h = rc.bottom - rc.top;
    if (w <= 0 || h <= 0)
    {
        return;
    }

    wchar_t buf[512] = {};
    GetWindowTextW(dis.hwndItem, buf, 512);
    std::wstring text = buf;

    const bool inFooter = id == ID_NEXT || id == ID_BACK || id == IDCANCEL || id == ID_COPY || id >= kFooterIdBase;
    const bool inHost = (id >= kFieldIdBase && id < kFooterIdBase) || std::find(adopted_.begin(), adopted_.end(), id) != adopted_.end();
    const D2D1_COLOR_F parentBg = blockButton ? SurfaceBehind(*blockButton) : inFooter && !inHost ? pal_.footer : inHost ? HostBg() : pal_.bg;
    D2D1_COLOR_F fill = pal_.ctrl, border = pal_.ctrlBorder, fg = pal_.text;
    if (primary)
    {
        fill = pal_.accent;
        border = pal_.accent;
        fg = pal_.accentText;
        if (pressed)
        {
            fill = D2D1::ColorF(fill.r * 0.8f, fill.g * 0.8f, fill.b * 0.8f);
        }
        else if (hover)
        {
            fill = D2D1::ColorF(fill.r * 0.9f, fill.g * 0.9f, fill.b * 0.9f);
        }
    }
    else
    {
        fill = pressed ? pal_.ctrlPress : hover ? pal_.ctrlHover : pal_.ctrl;
    }

    if (disabled)
    {
        fill = pal_.ctrl;
        border = pal_.ctrlBorder;
        fg = pal_.disabled;
    }

    if (linkStyle)
    {
        fill = parentBg;
        border = parentBg;
        fg = disabled ? pal_.disabled : pal_.highContrast ? pal_.text : pal_.accent;
    }

    TextLook buttonLook;
    buttonLook.color = fg;
    float borderW = 1.0f, buttonRad = -1.0f;
    if (blockButton)
    {
        buttonLook = BlockLook(*blockButton);
        buttonLook.underline = linkStyle || (look && look->underline == 1);
        if (look && !disabled)
        {
            const D2D1_COLOR_F auto_ = fill;
            fill = ResolveColor(look->background, auto_);
            if (look->background.Set() && !pal_.highContrast)
            {
                fill = pressed ? Blend(fill, Rgb(0x000000), 0.2f) : hover ? Blend(fill, Rgb(0x000000), 0.1f) : fill;
            }

            border = look->border.Set() ? ResolveColor(look->border, border) : look->background.Set() && !primary && !linkStyle ? fill : border;
            fg = ResolveColor(look->color, look->background.Set() && !look->color.Set() ? (Luminance(fill) > 0.4f ? Rgb(0x1A1A1A) : Rgb(0xFFFFFF)) : fg);
            if (look->borderWidth >= 0)
            {
                borderW = static_cast<float>(look->borderWidth);
            }

            if (look->radius >= 0)
            {
                buttonRad = static_cast<float>(look->radius);
            }
        }
        else if (disabled)
        {
            fg = pal_.disabled;
        }

        buttonLook.color = fg;
    }

    rt_->BindDC(dis.hDC, &rc);
    rt_->BeginDraw();
    rt_->Clear(parentBg);
    const float rad = S(buttonRad >= 0.0f ? buttonRad : big ? 8.0f : 6.0f);
    brush_->SetColor(fill);
    rt_->FillRoundedRectangle(D2D1::RoundedRect(D2D1::RectF(0.5f, 0.5f, static_cast<float>(w) - 0.5f, static_cast<float>(h) - 0.5f), rad, rad), brush_.Get());
    if (borderW > 0.0f)
    {
        brush_->SetColor(border);
        rt_->DrawRoundedRectangle(D2D1::RoundedRect(D2D1::RectF(0.5f, 0.5f, static_cast<float>(w) - 0.5f, static_cast<float>(h) - 0.5f), rad, rad), brush_.Get(), borderW * scale_);
    }

    auto layoutFor = [&](const std::wstring& s, float sizeDip, DWRITE_FONT_WEIGHT weight, float maxW, float maxH, bool center, bool vcenter, bool mnem) -> ComPtr<IDWriteTextLayout>
    {
        std::wstring clean;
        int mn = -1;
        for (size_t i = 0; i < s.size(); i++)
        {
            if (s[i] == L'&' && mnem && i + 1 < s.size())
            {
                if (s[i + 1] == L'&')
                {
                    clean.push_back(L'&');
                    i++;
                }
                else if (mn < 0)
                {
                    mn = static_cast<int>(clean.size());
                }

                continue;
            }

            clean.push_back(s[i]);
        }

        if (rtl_ && mn < 0)
        {
            clean = pages::IsolateLtr(clean); // "3-Axis" in a Hebrew caption keeps its order
        }

        ComPtr<IDWriteTextFormat> fmt;
        ComPtr<IDWriteTextLayout> layout;
        if (FAILED(dw_->CreateTextFormat(family_.c_str(), nullptr, weight, buttonLook.italic && blockButton ? DWRITE_FONT_STYLE_ITALIC : DWRITE_FONT_STYLE_NORMAL, DWRITE_FONT_STRETCH_NORMAL, S(sizeDip), L"", &fmt)))
        {
            return layout;
        }

        SetTextDirection(fmt.Get(), rtl_, clean, center);
        fmt->SetParagraphAlignment(vcenter ? DWRITE_PARAGRAPH_ALIGNMENT_CENTER : DWRITE_PARAGRAPH_ALIGNMENT_NEAR);
        fmt->SetWordWrapping(DWRITE_WORD_WRAPPING_NO_WRAP);
        DWRITE_TRIMMING trim{DWRITE_TRIMMING_GRANULARITY_CHARACTER, 0, 0};
        ComPtr<IDWriteInlineObject> ellipsis;
        if (SUCCEEDED(dw_->CreateEllipsisTrimmingSign(fmt.Get(), &ellipsis)))
        {
            fmt->SetTrimming(&trim, ellipsis.Get()); // a long button text ends with an ellipsis instead of being cut
        }

        if (SUCCEEDED(dw_->CreateTextLayout(clean.c_str(), static_cast<UINT32>(clean.size()), fmt.Get(), maxW, maxH, &layout)) && mn >= 0 && static_cast<size_t>(mn) < clean.size())
        {
            layout->SetUnderline(TRUE, DWRITE_TEXT_RANGE{static_cast<UINT32>(mn), 1});
        }

        return layout;
    };

    float iconX = -1.0f;
    if (big)
    {
        const size_t nl = text.find(L'\n');
        const std::wstring head = nl == std::wstring::npos ? text : text.substr(0, nl);
        const std::wstring desc = nl == std::wstring::npos ? L"" : text.substr(nl + 1);
        const float pad = S(20.0f);
        const float tw = static_cast<float>(w) - 2 * pad;
        auto l1 = layoutFor(head, 17.0f, DWRITE_FONT_WEIGHT_SEMI_BOLD, tw, S(28.0f), false, false, true);
        auto l2 = layoutFor(desc, 13.0f, DWRITE_FONT_WEIGHT_NORMAL, tw, S(40.0f), false, false, false);
        brush_->SetColor(fg);
        if (l1)
        {
            rt_->DrawTextLayout(D2D1::Point2F(pad, S(16.0f)), l1.Get(), brush_.Get());
        }

        brush_->SetColor(disabled ? pal_.disabled : pal_.textDim);
        if (l2)
        {
            rt_->DrawTextLayout(D2D1::Point2F(pad, S(46.0f)), l2.Get(), brush_.Get());
        }
    }
    else
    {
        const bool shield = primary && cfg_.needsElevation && finalPage_ && !disabled;
        const float iconW = shield ? S(16.0f) + S(8.0f) : 0.0f;
        auto l = layoutFor(text, blockButton ? buttonLook.size : 14.0f, blockButton ? buttonLook.weight : DWRITE_FONT_WEIGHT_NORMAL, static_cast<float>(w) - S(12.0f) - iconW, static_cast<float>(h), true, true, true);
        if (l)
        {
            DWRITE_TEXT_METRICS m{};
            l->GetMetrics(&m);
            const float total = m.widthIncludingTrailingWhitespace + iconW;
            float left = (static_cast<float>(w) - total) / 2.0f;
            if (shield)
            {
                iconX = rtl_ ? (static_cast<float>(w) - left - S(16.0f)) : left;
                left += iconW;
            }

            // lay the text out in a box that starts after (or before, in RTL) the icon
            const float boxLeft = rtl_ ? (static_cast<float>(w) - left - m.widthIncludingTrailingWhitespace) : left;
            if (m.widthIncludingTrailingWhitespace + 1.0f < static_cast<float>(w) - S(12.0f) - iconW)
            {
                l->SetMaxWidth(m.widthIncludingTrailingWhitespace + 1.0f);
            }

            if (linkStyle || (blockButton && buttonLook.underline))
            {
                l->SetUnderline(TRUE, DWRITE_TEXT_RANGE{0, static_cast<UINT32>(l->GetMaxWidth() > 0 ? text.size() : 0)});
            }

            brush_->SetColor(fg);
            rt_->DrawTextLayout(D2D1::Point2F(boxLeft, 0.0f), l.Get(), brush_.Get());
        }
    }

    if (focus && !disabled)
    {
        brush_->SetColor(pal_.highContrast ? pal_.text : (primary ? pal_.accentText : pal_.accent));
        const float inset = S(3.0f);
        rt_->DrawRoundedRectangle(D2D1::RoundedRect(D2D1::RectF(inset, inset, static_cast<float>(w) - inset, static_cast<float>(h) - inset), rad - 2, rad - 2), brush_.Get(), 1.5f * scale_);
    }

    const HRESULT hr = rt_->EndDraw();
    if (hr == D2DERR_RECREATE_TARGET)
    {
        ReleaseDevice();
    }

    if (iconX >= 0.0f)
    {
        if (!shield_)
        {
            SHSTOCKICONINFO sii{sizeof(sii)};
            if (SUCCEEDED(SHGetStockIconInfo(SIID_SHIELD, SHGSI_ICON | SHGSI_SMALLICON, &sii)))
            {
                shield_ = sii.hIcon;
            }
        }

        if (shield_)
        {
            DrawIconEx(dis.hDC, rc.left + static_cast<int>(iconX), rc.top + (h - static_cast<int>(S(16.0f))) / 2, shield_, static_cast<int>(S(16.0f)),
                       static_cast<int>(S(16.0f)), 0, nullptr, DI_NORMAL);
        }
    }
}

void Wnd::OnPaint()
{
    PAINTSTRUCT ps;
    HDC hdc = BeginPaint(hwnd_, &ps);
    RECT rc;
    GetClientRect(hwnd_, &rc);
    const int w = rc.right - rc.left, h = rc.bottom - rc.top;
    if (w > 0 && h > 0 && CreateDevice())
    {
        if (!memDc_ || memW_ != w || memH_ != h)
        {
            if (memDc_)
            {
                SelectObject(memDc_, memOld_);
                DeleteObject(memBmp_);
                DeleteDC(memDc_);
            }

            memDc_ = CreateCompatibleDC(hdc);
            BITMAPINFO bi{};
            bi.bmiHeader.biSize = sizeof(bi.bmiHeader);
            bi.bmiHeader.biWidth = w;
            bi.bmiHeader.biHeight = -h;
            bi.bmiHeader.biPlanes = 1;
            bi.bmiHeader.biBitCount = 32;
            bi.bmiHeader.biCompression = BI_RGB;
            void* bits = nullptr;
            memBmp_ = CreateDIBSection(memDc_, &bi, DIB_RGB_COLORS, &bits, nullptr, 0);
            memOld_ = static_cast<HBITMAP>(SelectObject(memDc_, memBmp_));
            memW_ = w;
            memH_ = h;
        }

        if (memBmp_)
        {
            rt_->BindDC(memDc_, &rc);
            rt_->BeginDraw();
            rt_->SetTransform(D2D1::Matrix3x2F::Identity());
            Draw(w, h);
            const HRESULT hr = rt_->EndDraw();
            if (hr == D2DERR_RECREATE_TARGET)
            {
                ReleaseDevice();
            }

            SetLayout(hdc, 0);
            BitBlt(hdc, 0, 0, w, h, memDc_, 0, 0, SRCCOPY);
        }
    }

    EndPaint(hwnd_, &ps);
}

// ---------------------------------------------------------------- behaviour

std::wstring Wnd::PathText() const
{
    HWND e = Ctl(ID_PATH);
    const int len = GetWindowTextLengthW(e);
    std::wstring s(static_cast<size_t>(len) + 1, L'\0');
    GetWindowTextW(e, s.data(), len + 1);
    s.resize(static_cast<size_t>(len));
    return s;
}

/// Trial only: says what the real installer would have started, instead of starting it.
void Wnd::TrialNotice(const std::wstring& what)
{
    std::wstring text = cfg_.trialRunNotice.empty() ? L"Trial: would start {0}" : cfg_.trialRunNotice;
    if (const size_t at = text.find(L"{0}"); at != std::wstring::npos)
    {
        text.replace(at, 3, what);
    }

    UINT flags = MB_OK | MB_SETFOREGROUND | MB_ICONINFORMATION;
    if (rtl_)
    {
        flags |= MB_RTLREADING | MB_RIGHT;
    }

    MessageBoxW(hwnd_, text.c_str(), ProductTitle().c_str(), flags);
}

/// Trial only: one step of the simulated installation (about two seconds), then the finish screen.
void Wnd::TrialTick()
{
    trialPct_ = std::min(100, trialPct_ + 3);
    {
        std::lock_guard<std::mutex> g(State().lock);
        State().tracker.OnProgress(2, trialPct_ * 10, 0, 0);
        if (!cfg_.trialSteps.empty())
        {
            // the steps of the YAML, one after the other, evenly spread over the simulated progress
            const size_t n = cfg_.trialSteps.size();
            const size_t index = std::min(n - 1, static_cast<size_t>(trialPct_) * n / 100);
            State().actionTitle = cfg_.trialSteps[index];
        }
    }

    OnProgressUpdate();
    shown_ = target_;
    if (trialPct_ >= 100)
    {
        KillTimer(hwnd_, kTrialTimer);
        {
            std::lock_guard<std::mutex> g(State().lock);
            State().result = Result::Success;
        }

        ShowFinish();
    }
}

void Wnd::FinishPreflow(bool cancelled)
{
    if (cfg_.trial)
    {
        // no installer behind the window: cancelling closes it, Install runs a simulated progress
        preflowActive_ = false;
        if (cancelled)
        {
            DestroyWindow(hwnd_);
            return;
        }

        CollectProperties();
        {
            std::lock_guard<std::mutex> g(State().lock);
            State().cancelVisible = false;
            State().actionTitle.clear();
            State().tracker.OnProgress(0, 1000, 0, 0);
        }

        ShowPage(Page::Progress);
        trialPct_ = 0;
        SetTimer(hwnd_, kTrialTimer, 60, nullptr);
        return;
    }

    g_choice.cancelled = cancelled;
    g_choice.action = action_;
    g_choice.installDir = dir_;
    g_choice.dirChanged = _wcsicmp(dir_.c_str(), cfg_.installDir.c_str()) != 0;
    g_choice.featuresChosen = false;
    if (!cancelled && featuresShown_ && !BuiltInHidden(Page::Features))
    {
        g_choice.featuresChosen = true;
        g_choice.addLocal = featureTree_.AddLocal();
        g_choice.removeFeatures = featureTree_.Remove();
    }

    preflowActive_ = false;
    if (!cancelled)
    {
        CollectProperties();
        ShowPage(Page::Progress);
    }

    SetEvent(g_preDone);
}

bool Wnd::LaunchOffered() const
{
    // the checkbox needs a person to untick it, so it is offered only when the window stays open on the result (or in the preview)
    return page_ == Page::Finish && finishResult_ == Result::Success && action_ == Action::Install && !cfg_.launchPath.empty()
           && (cfg_.interactiveFinish || cfg_.preview) && When(cfg_.pageModel.launch.when);
}

/// True when this process runs elevated (its token is the full administrator token).
static bool ProcessElevated()
{
    bool elevated = false;
    HANDLE token = nullptr;
    if (OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &token))
    {
        TOKEN_ELEVATION e{};
        DWORD size = 0;
        elevated = GetTokenInformation(token, TokenElevation, &e, sizeof(e), &size) && e.TokenIsElevated != 0;
        CloseHandle(token);
    }

    return elevated;
}

/// ShellExecute through the desktop's shell (Explorer), which runs with the user's normal token: the way to start something unelevated, with
/// arguments, from an elevated process. False when the desktop shell cannot be reached.
static bool ShellExecuteViaDesktop(const std::wstring& file, const std::wstring& args, const std::wstring& folder)
{
    Microsoft::WRL::ComPtr<IShellWindows> windows;
    if (FAILED(CoCreateInstance(CLSID_ShellWindows, nullptr, CLSCTX_LOCAL_SERVER, IID_PPV_ARGS(&windows))))
    {
        return false;
    }

    VARIANT location{};
    location.vt = VT_I4;
    location.lVal = CSIDL_DESKTOP;
    VARIANT empty{};
    long hwnd = 0;
    Microsoft::WRL::ComPtr<IDispatch> dispatch;
    if (FAILED(windows->FindWindowSW(&location, &empty, SWC_DESKTOP, &hwnd, SWFO_NEEDDISPATCH, &dispatch)) || !dispatch)
    {
        return false;
    }

    Microsoft::WRL::ComPtr<IServiceProvider> provider;
    Microsoft::WRL::ComPtr<IShellBrowser> browser;
    Microsoft::WRL::ComPtr<IShellView> view;
    Microsoft::WRL::ComPtr<IDispatch> backgroundDispatch;
    Microsoft::WRL::ComPtr<IShellFolderViewDual> folderView;
    Microsoft::WRL::ComPtr<IDispatch> applicationDispatch;
    Microsoft::WRL::ComPtr<IShellDispatch2> shell;
    if (FAILED(dispatch.As(&provider)) || FAILED(provider->QueryService(SID_STopLevelBrowser, IID_PPV_ARGS(&browser))) || FAILED(browser->QueryActiveShellView(&view))
        || FAILED(view->GetItemObject(SVGIO_BACKGROUND, IID_PPV_ARGS(&backgroundDispatch))) || FAILED(backgroundDispatch.As(&folderView))
        || FAILED(folderView->get_Application(&applicationDispatch)) || FAILED(applicationDispatch.As(&shell)))
    {
        return false;
    }

    BSTR bFile = SysAllocString(file.c_str());
    VARIANT vArgs{}, vDir{}, vOp{}, vShow{};
    vArgs.vt = VT_BSTR;
    vArgs.bstrVal = SysAllocString(args.c_str());
    vDir.vt = VT_BSTR;
    vDir.bstrVal = SysAllocString(folder.c_str());
    vOp.vt = VT_BSTR;
    vOp.bstrVal = SysAllocString(L"open");
    vShow.vt = VT_I4;
    vShow.lVal = SW_SHOWNORMAL;
    const HRESULT hr = shell->ShellExecuteW(bFile, vArgs, vDir, vOp, vShow);
    SysFreeString(bFile);
    VariantClear(&vArgs);
    VariantClear(&vDir);
    VariantClear(&vOp);
    return SUCCEEDED(hr);
}

/// Opens an installed file or program (or a document) as the signed-in user, not elevated: when this process is elevated, the desktop's shell
/// starts it with the normal token. Used by the launch checkbox, by the screen rules that open or run an installed file, and for carried files.
static void StartUnelevated(const std::wstring& exe, const std::wstring& folder, const std::wstring& args)
{
    if (ProcessElevated())
    {
        if (ShellExecuteViaDesktop(exe, args, folder))
        {
            return;
        }

        if (args.empty())
        {
            const std::wstring arg = L"\"" + exe + L"\"";
            ShellExecuteW(nullptr, L"open", L"explorer.exe", arg.c_str(), nullptr, SW_SHOWNORMAL);
        }

        return; // with arguments and no way to drop the elevation: better not to start it than to start it elevated
    }

    ShellExecuteW(nullptr, L"open", exe.c_str(), args.empty() ? nullptr : args.c_str(), folder.empty() ? nullptr : folder.c_str(), SW_SHOWNORMAL);
}

/// Starts the program of ui.launchAfterInstall when the checkbox is ticked.
void Wnd::LaunchInstalledApp()
{
    if (cfg_.trial)
    {
        if (LaunchOffered() && SendMessageW(Ctl(ID_LAUNCH), BM_GETCHECK, 0, 0) == BST_CHECKED)
        {
            TrialNotice(cfg_.launchPath);
        }

        return;
    }

    if (cfg_.preview || !LaunchOffered() || SendMessageW(Ctl(ID_LAUNCH), BM_GETCHECK, 0, 0) != BST_CHECKED)
    {
        return;
    }

    std::wstring folder = dir_;
    if (!folder.empty() && folder.back() != L'\\')
    {
        folder.push_back(L'\\');
    }

    const std::wstring exe = folder + cfg_.launchPath;
    if (GetFileAttributesW(exe.c_str()) == INVALID_FILE_ATTRIBUTES)
    {
        return;
    }

    StartUnelevated(exe, folder, std::wstring());
}

/// A rule's "open" of an installed file (docs/security.md): only on the finish screen after a successful install, resolved against the install
/// folder, canonicalized (links followed), and refused unless it is an existing file that stays inside that folder. Then it is opened with the
/// default program for its type, not elevated.
void Wnd::OpenInstalledFile(const std::wstring& relative)
{
    if (cfg_.trial)
    {
        // nothing is installed in a trial: the file of the same path in the project (the build machine) is opened instead
        std::wstring key = relative;
        for (auto& c : key)
        {
            c = c == L'/' ? L'\\' : static_cast<wchar_t>(towlower(c));
        }

        const auto found = cfg_.trialFiles.find(key);
        if (found != cfg_.trialFiles.end() && GetFileAttributesW(found->second.c_str()) != INVALID_FILE_ATTRIBUTES)
        {
            const size_t slash = found->second.find_last_of(L'\\');
            StartUnelevated(found->second, slash == std::wstring::npos ? std::wstring() : found->second.substr(0, slash + 1), std::wstring());
        }

        return;
    }

    if (cfg_.preview || page_ != Page::Finish || finishResult_ != Result::Success)
    {
        return;
    }

    std::wstring full;
    if (!pages::ResolveInstalledFile(dir_, relative, full))
    {
        return;
    }

    const size_t slash = full.find_last_of(L'\\');
    StartUnelevated(full, slash == std::wstring::npos ? std::wstring() : full.substr(0, slash + 1), std::wstring());
}

/// "open" of a file the installer carries (docs/ui-blocks.md, "Open a bundled file"): the resource was extracted next to the DLL; it is copied under
/// its own name to a temp folder that stays after the installer window closes (the viewer may still be reading it) and opened with the default
/// program for its type, not elevated. Programs, scripts and installers are refused (IsBundleResourceName).
void Wnd::OpenBundledFile(const std::wstring& resource, const std::wstring& displayName)
{
    if (cfg_.trial)
    {
        // the bundled file is not extracted anywhere in a trial: the source file of the project is opened directly (the preview map holds it)
        const auto found = cfg_.imageFiles.find(resource);
        if (found != cfg_.imageFiles.end() && pages::IsBundleResourceName(resource) && GetFileAttributesW(found->second.c_str()) != INVALID_FILE_ATTRIBUTES)
        {
            const size_t slash = found->second.find_last_of(L'\\');
            StartUnelevated(found->second, slash == std::wstring::npos ? std::wstring() : found->second.substr(0, slash + 1), std::wstring());
        }

        return;
    }

    if (cfg_.preview || cfg_.resourcePath.empty() || !pages::IsBundleResourceName(resource))
    {
        return;
    }

    const std::wstring source = cfg_.resourcePath + resource;
    const DWORD attributes = GetFileAttributesW(source.c_str());
    if (attributes == INVALID_FILE_ATTRIBUTES || (attributes & FILE_ATTRIBUTE_DIRECTORY))
    {
        return;
    }

    std::wstring name = displayName;
    for (auto& c : name)
    {
        if (c < 0x20 || wcschr(L"<>:\"/\\|?*", c))
        {
            c = L'_';
        }
    }

    if (name.empty() || name == L"." || name == L"..")
    {
        name = resource;
    }

    wchar_t temp[MAX_PATH + 2] = {};
    const DWORD n = GetTempPathW(MAX_PATH, temp);
    std::wstring target = source; // fall back to the extracted copy when no temp folder can be made
    if (n > 0 && n < MAX_PATH)
    {
        std::wstring folder = std::wstring(temp) + L"Installo-docs\\";
        CreateDirectoryW(folder.c_str(), nullptr);
        std::wstring product = cfg_.productName;
        for (auto& c : product)
        {
            if (c < 0x20 || wcschr(L"<>:\"/\\|?*", c))
            {
                c = L'_';
            }
        }

        folder += product.empty() ? L"setup" : product;
        folder += L"\\";
        CreateDirectoryW(folder.c_str(), nullptr);
        const std::wstring copy = folder + name;
        if (CopyFileW(source.c_str(), copy.c_str(), FALSE) || GetFileAttributesW(copy.c_str()) != INVALID_FILE_ATTRIBUTES)
        {
            target = copy; // an existing copy is used when the viewer still has the old one open
        }
    }

    const size_t slash = target.find_last_of(L'\\');
    StartUnelevated(target, slash == std::wstring::npos ? std::wstring() : target.substr(0, slash + 1), std::wstring());
}

void Wnd::CloseFinish()
{
    if (closing_)
    {
        return;
    }

    // "next" rules of the finish, fail and cancel screens: they run now, the window closes after them (a program with wait finishes first)
    closing_ = true;
    FireRules(pages::Trigger::Next, std::wstring(), true);
    LaunchInstalledApp();
    DestroyWindow(hwnd_);
}

void Wnd::RequestCancel()
{
    if (page_ == Page::Finish)
    {
        CloseFinish();
        return;
    }

    if (cancelling_ || footerBusy_)
    {
        return;
    }

    const std::wstring text = Expand(Tr(Str::CancelConfirm), cfg_.productName, cfg_.productVersion);
    UINT flags = MB_YESNO | MB_ICONQUESTION | MB_DEFBUTTON2 | MB_SETFOREGROUND;
    if (rtl_)
    {
        flags |= MB_RTLREADING | MB_RIGHT;
    }

    if (MessageBoxW(hwnd_, text.c_str(), Tr(Str::CancelConfirmTitle), flags) != IDYES)
    {
        return;
    }

    if (preflowActive_)
    {
        FinishPreflow(true);
        return;
    }

    cancelling_ = true;
    State().cancelRequested = true;
    EnableWindow(Ctl(IDCANCEL), FALSE);
    InvalidateRect(hwnd_, nullptr, FALSE);
}

void Wnd::OnNext()
{
    const bool cleared = checksCleared_;
    checksCleared_ = false;
    if (page_ == Page::Finish)
    {
        CloseFinish();
        return;
    }

    if (footerBusy_ || checking_)
    {
        return;
    }

    // an edit box that still has the focus (Enter was pressed in it) has not told the "change" rules about its value yet
    const Page startPage = page_;
    const size_t startIdx = idx_;
    CommitPendingChanges();
    if (page_ != startPage || idx_ != startIdx)
    {
        return; // a change rule moved to another screen
    }

    if (page_ == Page::Folder)
    {
        dir_ = PathText();
        dirCheck_ = CheckInstallDir(dir_);
        if (dirCheck_ != PathCheck::Ok)
        {
            UpdateNextEnabled();
            InvalidateAll();
            return;
        }
    }

    if ((page_ == Page::Custom || BlockScreenActive()) && !ValidateCurrent())
    {
        return;
    }

    // the "checks" section: validations that need the machine (folders, files, ports, scripts); they run off the window thread and Next goes on when done
    if (!cleared && StartChecks())
    {
        return;
    }

    // "next" rules: the screen is valid and about to be left. A goto among them leaves for its own target instead of the next screen.
    if (FireRules(pages::Trigger::Next, std::wstring(), true))
    {
        return;
    }

    if (page_ != startPage || idx_ != startIdx)
    {
        return;
    }

    if (page_ == Page::Ready)
    {
        FinishPreflow(false);
        return;
    }

    size_t next = idx_ + 1;
    while (next < seq_.size() && !SeqVisible(next))
    {
        next++; // a custom page whose condition does not hold, or a screen the project hides
    }

    if (next >= seq_.size())
    {
        FinishPreflow(false); // every screen that is left is hidden: Next starts the installation
        return;
    }

    idx_ = next;
    ShowPage(seq_[idx_]);
}

void Wnd::OnBack()
{
    if (page_ == Page::Folder)
    {
        dir_ = PathText();
    }

    if (HasVisiblePageBefore())
    {
        idx_--;
        while (idx_ > 0 && !SeqVisible(idx_))
        {
            idx_--;
        }

        if (seq_[idx_] == Page::Maint)
        {
            action_ = Action::Repair;
        }

        ShowPage(seq_[idx_]);
    }
}

bool Wnd::HandleEnter(HWND focus)
{
    if (!focus)
    {
        return false;
    }

    wchar_t cls[32] = {};
    GetClassNameW(focus, cls, 32);
    if (_wcsicmp(cls, L"ComboBox") == 0 && SendMessageW(focus, CB_GETDROPPEDSTATE, 0, 0))
    {
        return false; // Enter confirms the open list
    }

    if (_wcsicmp(cls, L"Edit") == 0 && (GetWindowLongW(focus, GWL_STYLE) & ES_MULTILINE) != 0)
    {
        return false; // Enter adds a line to a multiline field and does not press Next
    }

    if (_wcsicmp(cls, L"Button") == 0)
    {
        const LONG style = GetWindowLongW(focus, GWL_STYLE);
        if ((style & BS_TYPEMASK) == BS_OWNERDRAW)
        {
            SendMessageW(focus, BM_CLICK, 0, 0);
            return true;
        }

        if ((style & BS_TYPEMASK) == BS_AUTOCHECKBOX)
        {
            // Enter on the license checkbox advances like the default button
            HWND next = Ctl(DefaultId());
            if (next && IsWindowEnabled(next))
            {
                SendMessageW(next, BM_CLICK, 0, 0);
            }

            return true;
        }
    }

    HWND def = Ctl(DefaultId());
    if (def && IsWindowVisible(def) && IsWindowEnabled(def))
    {
        SendMessageW(def, BM_CLICK, 0, 0);
        return true;
    }

    return false;
}

void Wnd::Browse()
{
    BrowseInto(Ctl(ID_PATH));
}

void Wnd::BrowseInto(HWND edit)
{
    ComPtr<IFileOpenDialog> dlg;
    if (FAILED(CoCreateInstance(CLSID_FileOpenDialog, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&dlg))))
    {
        return;
    }

    DWORD opts = 0;
    dlg->GetOptions(&opts);
    dlg->SetOptions(opts | FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM | FOS_PATHMUSTEXIST);
    dlg->SetTitle(Tr(Str::BrowseTitle));
    // start at the deepest existing ancestor of the current path
    std::wstring probe;
    {
        const int len = GetWindowTextLengthW(edit);
        probe.assign(static_cast<size_t>(len) + 1, L'\0');
        GetWindowTextW(edit, probe.data(), len + 1);
        probe.resize(static_cast<size_t>(len));
    }

    while (probe.size() > 3 && GetFileAttributesW(probe.c_str()) == INVALID_FILE_ATTRIBUTES)
    {
        const size_t cut = probe.find_last_of(L"\\/");
        if (cut == std::wstring::npos)
        {
            break;
        }

        probe.resize(cut);
    }

    ComPtr<IShellItem> start;
    if (!probe.empty() && SUCCEEDED(SHCreateItemFromParsingName(probe.c_str(), nullptr, IID_PPV_ARGS(&start))))
    {
        dlg->SetFolder(start.Get());
    }

    if (FAILED(dlg->Show(hwnd_)))
    {
        return;
    }

    ComPtr<IShellItem> item;
    if (SUCCEEDED(dlg->GetResult(&item)))
    {
        PWSTR path = nullptr;
        if (SUCCEEDED(item->GetDisplayName(SIGDN_FILESYSPATH, &path)) && path)
        {
            SetWindowTextW(edit, path);
            CoTaskMemFree(path);
        }
    }
}

std::wstring Wnd::BuildDetails() const
{
    std::wstring s;
    s += cfg_.productName + L" " + cfg_.productVersion + L"\r\n";
    std::lock_guard<std::mutex> g(State().lock);
    s += L"Result code: " + std::to_wstring(State().resultCode) + L"\r\n";
    for (const auto& m : State().messages)
    {
        s += L"- " + m + L"\r\n";
    }

    if (State().messages.empty() && !State().failText.empty())
    {
        s += State().failText + L"\r\n";
    }

    return s;
}

void Wnd::CopyDetails()
{
    const std::wstring text = BuildDetails();
    if (!OpenClipboard(hwnd_))
    {
        return;
    }

    EmptyClipboard();
    const size_t bytes = (text.size() + 1) * sizeof(wchar_t);
    HGLOBAL mem = GlobalAlloc(GMEM_MOVEABLE, bytes);
    if (mem)
    {
        void* p = GlobalLock(mem);
        if (p)
        {
            memcpy(p, text.c_str(), bytes);
            GlobalUnlock(mem);
            if (!SetClipboardData(CF_UNICODETEXT, mem))
            {
                GlobalFree(mem);
            }
        }
        else
        {
            GlobalFree(mem);
        }
    }

    CloseClipboard();
    SetWindowTextW(Ctl(ID_COPY), Tr(Str::Copied));
    SetTimer(hwnd_, kCopiedTimer, 2000, nullptr);
}

void Wnd::SetTaskbar(int pct, bool error, bool none)
{
    if (!taskbar_)
    {
        if (FAILED(CoCreateInstance(CLSID_TaskbarList, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&taskbar_))) || FAILED(taskbar_->HrInit()))
        {
            taskbar_.Reset();
            return;
        }
    }

    if (none)
    {
        taskbar_->SetProgressState(hwnd_, TBPF_NOPROGRESS);
    }
    else if (error)
    {
        taskbar_->SetProgressState(hwnd_, TBPF_ERROR);
    }
    else if (indeterminate_)
    {
        taskbar_->SetProgressState(hwnd_, TBPF_INDETERMINATE);
    }
    else
    {
        taskbar_->SetProgressState(hwnd_, TBPF_NORMAL);
        taskbar_->SetProgressValue(hwnd_, static_cast<ULONGLONG>(pct), 100);
    }
}

void Wnd::OnProgressUpdate()
{
    if (page_ != Page::Progress)
    {
        return;
    }

    bool hasTotal;
    bool scriptRunning;
    double stepPercent;
    {
        std::lock_guard<std::mutex> g(State().lock);
        target_ = State().tracker.Percent();
        hasTotal = State().tracker.HasTotal();
        scriptRunning = State().tracker.ScriptRunning();
        stepPercent = State().stepPercent;
    }

    indeterminate_ = !hasTotal || scriptRunning;
    if (stepPercent >= 0.0)
    {
        // a step that counts its files owns the bar while it runs
        target_ = static_cast<decltype(target_)>(stepPercent);
        indeterminate_ = false;
    }

    if (ReducedMotion() || target_ < shown_)
    {
        shown_ = target_;
    }

    SetTaskbar(static_cast<int>(shown_), false, false);
    UpdateTitle();
    const bool cancelVisible = State().cancelVisible && !cancelling_;
    ShowWindow(Ctl(IDCANCEL), State().cancelVisible ? SW_SHOWNA : SW_HIDE);
    EnableWindow(Ctl(IDCANCEL), cancelVisible ? TRUE : FALSE);
    if (BlockScreenActive())
    {
        LayoutCustom(); // the status texts of the progress blocks
    }

    InvalidateAll();
}

void Wnd::ShowFinish()
{
    Result r;
    {
        std::lock_guard<std::mutex> g(State().lock);
        r = State().result;
    }

    finishResult_ = r == Result::Pending ? Result::Success : r;
    preflowActive_ = false;
    KillTimer(hwnd_, kAnimTimer);
    ShowPage(Page::Finish);
    SetTaskbar(100, finishResult_ == Result::Failed, finishResult_ != Result::Failed);
    g_finishShown = true;
    // bring the result to the user's attention
    FlashWindow(hwnd_, FALSE);
    SetForegroundWindow(hwnd_);
}

int Wnd::Modal(const ModalRequest& r)
{
    if (r.kind == ModalKind::MessageBox)
    {
        UINT flags = r.flags | MB_SETFOREGROUND;
        if (rtl_)
        {
            flags |= MB_RTLREADING | MB_RIGHT;
        }

        return MessageBoxW(hwnd_, r.text->c_str(), ProductTitle().c_str(), flags);
    }

    UINT flags = MB_ICONWARNING | MB_SETFOREGROUND | (r.kind == ModalKind::FilesInUse ? MB_ABORTRETRYIGNORE : MB_YESNOCANCEL);
    if (rtl_)
    {
        flags |= MB_RTLREADING | MB_RIGHT;
    }

    const std::wstring text = Expand(Tr(r.kind == ModalKind::FilesInUse ? Str::FilesInUseText : Str::RmFilesInUseText), cfg_.productName,
                                     cfg_.productVersion, L"", *r.text);
    const int answer = MessageBoxW(hwnd_, text.c_str(), ProductTitle().c_str(), flags);
    if (r.kind == ModalKind::FilesInUse)
    {
        return answer == IDABORT ? IDCANCEL : answer;
    }

    // Restart Manager contract: IDOK close and restart, IDIGNORE continue (restart needed), IDCANCEL stop.
    return answer == IDYES ? IDOK : answer == IDNO ? IDIGNORE : IDCANCEL;
}

void Wnd::OnCommand(int id, int code)
{
    switch (id)
    {
    case ID_NEXT:
        if (code == BN_CLICKED)
        {
            OnNext();
        }
        break;
    case ID_BACK:
        if (code == BN_CLICKED)
        {
            OnBack();
        }
        break;
    case IDCANCEL:
        if (footerBusy_ || !IsWindowVisible(Ctl(IDCANCEL)))
        {
            break; // Esc with the Cancel button hidden does nothing
        }

        RequestCancel();
        break;
    case ID_BROWSE:
        Browse();
        break;
    case ID_PATH:
        if (code == EN_CHANGE)
        {
            dir_ = PathText();
            dirCheck_ = CheckInstallDir(dir_);
            UpdateNextEnabled();
            if (BlockScreenActive())
            {
                LayoutCustom(); // the free space text depends on the folder
            }

            InvalidateAll();
        }
        else if (code == EN_SETFOCUS || code == EN_KILLFOCUS)
        {
            InvalidateAll();
        }
        break;
    case ID_ACCEPT:
        if (code == BN_CLICKED)
        {
            licenseAccepted_ = SendMessageW(Ctl(ID_ACCEPT), BM_GETCHECK, 0, 0) == BST_CHECKED;
            UpdateNextEnabled();
        }
        break;
    case ID_REPAIR:
    case ID_REMOVE:
        if (code == BN_CLICKED)
        {
            if (BlockScreenActive() && !ValidateCurrent())
            {
                break; // an input added to the maintenance screen that is not valid keeps the user here
            }

            action_ = id == ID_REPAIR ? Action::Repair : Action::Remove;
            idx_ = 1;
            ShowPage(Page::Ready);
        }
        break;
    case ID_COPY:
        CopyDetails();
        break;
    default:
        if (id >= kFooterIdBase)
        {
            if (code == BN_CLICKED)
            {
                OnFooterCommand(id);
            }
        }
        else if (id >= kFieldIdBase)
        {
            OnCustomCommand(id, code);
        }

        break;
    }
}

LRESULT Wnd::Handle(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp)
{
    switch (msg)
    {
    case WM_CREATE:
    {
        hwnd_ = hwnd;
        dpi_ = DpiOf(hwnd);
        scale_ = static_cast<float>(dpi_) / 96.0f;
        CreateFonts();
        CreateControls();
        ApplyTheme();
        TryMica();
        // flow
        switch (cfg_.flow)
        {
        case Flow::Install:
            BuildInstallSeq();
            break;
        case Flow::Maintenance:
            seq_ = {Page::Maint, Page::Ready};
            seqCustom_ = {-1, -1};
            break;
        case Flow::RepairReady:
        case Flow::RemoveReady:
            seq_ = {Page::Ready};
            seqCustom_ = {-1};
            break;
        case Flow::None:
            break;
        }

        action_ = cfg_.initialAction;
        dir_ = cfg_.installDir;
        dirCheck_ = CheckInstallDir(dir_);
        Layout();
        return 0;
    }
    case WM_ERASEBKGND:
    {
        // Controls with a theme background ask their parent to paint behind them. Everything else is painted in WM_PAINT.
        HDC dc = reinterpret_cast<HDC>(wp);
        HWND child = WindowFromDC(dc);
        if (child && child != hwnd)
        {
            RECT r;
            GetClipBox(dc, &r);
            FillRect(dc, &r, page_ == Page::License ? brushCard_ : brushCard_);
        }

        return 1;
    }
    case WM_PAINT:
        OnPaint();
        return 0;
    case WM_PRINTCLIENT:
        return 0;
    case WM_CTLCOLOREDIT:
    {
        HDC dc = reinterpret_cast<HDC>(wp);
        SetTextColor(dc, pal_.cText);
        SetBkColor(dc, pal_.cField);
        return reinterpret_cast<LRESULT>(brushField_);
    }
    case WM_CTLCOLORSTATIC:
    case WM_CTLCOLORBTN:
    {
        HDC dc = reinterpret_cast<HDC>(wp);
        SetTextColor(dc, pal_.cText);
        const auto field = fieldBlock_.find(reinterpret_cast<HWND>(lp));
        if (field != fieldBlock_.end() && surface_.count(field->second))
        {
            // a check box or radio button inside a group that paints a background sits on that background
            const COLORREF c = ToColorRef(SurfaceBehind(*field->second));
            HBRUSH& brush = surfaceBrushes_[c];
            if (!brush)
            {
                brush = CreateSolidBrush(c);
            }

            SetBkColor(dc, c);
            return reinterpret_cast<LRESULT>(brush);
        }

        SetBkColor(dc, cHostBg_);
        return reinterpret_cast<LRESULT>(brushCard_);
    }
    case WM_DRAWITEM:
        if (wp != 0)
        {
            DrawButton(*reinterpret_cast<const DRAWITEMSTRUCT*>(lp));
            return TRUE;
        }
        break;
    case WM_COMMAND:
        OnCommand(LOWORD(wp), HIWORD(wp));
        return 0;
    case DM_GETDEFID:
        return MAKELONG(DefaultId(), DC_HASDEFID);
    case WM_SETTINGCHANGE:
        if (lp && wcscmp(reinterpret_cast<const wchar_t*>(lp), L"ImmersiveColorSet") == 0)
        {
            pal_ = MakePalette(cfg_.accent);
            ApplyTheme();
            TryMica();
            InvalidateRect(hwnd, nullptr, TRUE);
            for (int id : std::initializer_list<int>{ID_NEXT, ID_BACK, IDCANCEL, ID_BROWSE, ID_REPAIR, ID_REMOVE, ID_COPY})
            {
                InvalidateRect(Ctl(id), nullptr, FALSE);
            }

            if (host_)
            {
                InvalidateRect(host_, nullptr, TRUE);
            }
        }
        break;
    case WM_DPICHANGED:
    {
        dpi_ = HIWORD(wp);
        scale_ = static_cast<float>(dpi_) / 96.0f;
        const RECT* r = reinterpret_cast<const RECT*>(lp);
        SetWindowPos(hwnd, nullptr, r->left, r->top, r->right - r->left, r->bottom - r->top, SWP_NOZORDER | SWP_NOACTIVATE);
        CreateFonts();
        Layout();
        if (mica_)
        {
            const MARGINS margins{0, 0, static_cast<int>(std::lround(S(kGlassH))), 0};
            DwmExtendFrameIntoClientArea(hwnd, &margins);
        }

        InvalidateRect(hwnd, nullptr, TRUE);
        return 0;
    }
    case WM_EUI_TRIALQUIT:
        if (cfg_.trial)
        {
            preflowActive_ = false;
            DestroyWindow(hwnd);
        }

        return 0;
    case WM_EUI_FOOTERDONE:
        footerBusy_ = false;
        EnableBlockButtons(true);
        KillTimer(hwnd, kSpinTimer);
        UpdateNextEnabled();
        LayoutFooter();
        return 0;
    case WM_TIMER:
        if (wp == kAnimTimer)
        {
            marquee_ += 0.012f;
            if (marquee_ > 1.0f)
            {
                marquee_ = 0.0f;
            }

            if (std::fabs(target_ - shown_) > 0.05)
            {
                shown_ += (target_ - shown_) * 0.3;
                if (std::fabs(target_ - shown_) < 0.2)
                {
                    shown_ = target_;
                }
            }

            RECT r{0, static_cast<LONG>(S(130.0f)), static_cast<LONG>(S(kW)), static_cast<LONG>(S(290.0f))};
            InvalidateRect(hwnd, &r, FALSE);
            if (host_ && page_ == Page::Progress && BlockScreenActive())
            {
                InvalidateRect(host_, nullptr, FALSE);
            }
        }
        else if (wp == kTrialTimer)
        {
            TrialTick();
        }
        else if (wp == kShotTimer)
        {
            // A picture must not depend on whether Windows happened to activate the off screen window in the meantime (active title bar and
            // backdrop tint, focus rectangle on the default button): draw it as an inactive window without focus cues, then capture.
            KillTimer(hwnd, kShotTimer);
            DefWindowProcW(hwnd, WM_NCACTIVATE, FALSE, 0);
            SendMessageW(hwnd, WM_UPDATEUISTATE, MAKEWPARAM(UIS_SET, UISF_HIDEFOCUS), 0);
            RedrawWindow(hwnd, nullptr, nullptr, RDW_INVALIDATE | RDW_ALLCHILDREN | RDW_FRAME | RDW_UPDATENOW);
            SetTimer(hwnd, kShotCaptureTimer, 150, nullptr);
        }
        else if (wp == kShotCaptureTimer)
        {
            KillTimer(hwnd, kShotCaptureTimer);
            Capture(shotPath_.c_str());
#ifdef INSTALLO_EUI_PREVIEW
            if (!g_layoutPath.empty())
            {
                DumpLayout(g_layoutPath);
            }
#endif
            DestroyWindow(hwnd);
        }
        else if (wp == kSpinTimer)
        {
            spin_++;
            if (footerBusy_)
            {
                RECT fr{0, static_cast<LONG>(S(kH - kFooterH)), static_cast<LONG>(S(kW)), static_cast<LONG>(S(kH))};
                InvalidateRect(hwnd, &fr, FALSE);
            }

            if (host_)
            {
                InvalidateRect(host_, nullptr, FALSE);
            }
        }
        else if (wp == kCopiedTimer)
        {
            KillTimer(hwnd, kCopiedTimer);
            SetWindowTextW(Ctl(ID_COPY), Tr(Str::CopyDetails));
        }
        return 0;
    case WM_NCACTIVATE:
        if (g_pictureMode && wp != FALSE)
        {
            return DefWindowProcW(hwnd, msg, FALSE, lp); // picture mode: always drawn inactive (see kShotTimer)
        }

        break;
    case WM_EUI_UPDATE:
        State().updatePending = false;
        OnProgressUpdate();
        return 0;
    case WM_EUI_FINISH:
        ShowFinish();
        return 0;
    case WM_EUI_CLOSE:
        DestroyWindow(hwnd);
        return 0;
    case WM_EUI_TEST:
        OnTestDone(lp);
        return 0;
    case WM_EUI_CHECKDONE:
        OnChecksDone(lp);
        return 0;
    case WM_EUI_MODAL:
    {
        auto* req = reinterpret_cast<ModalRequest*>(lp);
        req->result = Modal(*req);
        return 1;
    }
    case WM_CLOSE:
        if (page_ == Page::Finish)
        {
            CloseFinish();
        }
        else
        {
            RequestCancel();
        }
        return 0;
    case WM_GETMINMAXINFO:
        break;
    case WM_DESTROY:
        KillTimer(hwnd, kAnimTimer);
        if (preflowActive_)
        {
            g_choice.cancelled = true;
            SetEvent(g_preDone);
        }

        PostQuitMessage(0);
        return 0;
    default:
        break;
    }

    return DefWindowProcW(hwnd, msg, wp, lp);
}

void Wnd::Begin()
{
    if (!seq_.empty())
    {
        preflowActive_ = true;
        idx_ = 0;
        while (idx_ < seq_.size() && !SeqVisible(idx_))
        {
            idx_++; // the project hides the first screens
        }

        if (idx_ >= seq_.size())
        {
            FinishPreflow(false); // nothing is left to ask
            return;
        }

        ShowPage(seq_[idx_]);
    }
    else
    {
        ShowPage(Page::Progress);
        OnProgressUpdate();
    }
}

#ifdef INSTALLO_EUI_PREVIEW
/// Preview only (layout=<file>): writes the places of the page as JSON, in DIPs of the 640x480 client area, so a test can check that nothing overlaps.
/// "placed" are the leaf blocks of the flow (a group frame is "group" and contains the blocks inside it), "controls" the visible child windows
/// of the page host as they really sit on screen (right to left mirrored), "hostRect" the page host and "headerBottom" the bottom of the title and subtitle.
void Wnd::DumpLayout(const std::wstring& path) const
{
    std::string json = "{";
    const auto f = [](float v)
    {
        char buf[32];
        sprintf_s(buf, "%.1f", v);
        return std::string(buf);
    };
    const auto utf8 = [](const std::wstring& w)
    {
        std::string out;
        const int n = WideCharToMultiByte(CP_UTF8, 0, w.c_str(), static_cast<int>(w.size()), nullptr, 0, nullptr, nullptr);
        out.resize(static_cast<size_t>(std::max(n, 0)));
        if (n > 0)
        {
            WideCharToMultiByte(CP_UTF8, 0, w.c_str(), static_cast<int>(w.size()), out.data(), n, nullptr, nullptr);
        }

        std::string esc;
        for (const char c : out)
        {
            if (c == '"' || c == '\\')
            {
                esc.push_back('\\');
            }

            esc.push_back(static_cast<unsigned char>(c) < 0x20 ? ' ' : c);
        }

        return esc;
    };

    json += "\"headerBottom\":" + f(headerBottom_) + ",\"hostRect\":[" + f(hostX_) + "," + f(hostY_) + "," + f(hostW_) + "," + f(hostH_) + "],\"rtl\":" + (rtl_ ? "true" : "false");
    json += ",\"scroll\":" + f(scrollY_) + ",\"contentH\":" + f(contentH_) + ",\"placed\":[";
    const int viewIdx = ViewForPage();
    bool first = true;
    if (viewIdx >= 0 && static_cast<size_t>(viewIdx) < pageViews_.size())
    {
        for (const pages::Placed& p : pageViews_[static_cast<size_t>(viewIdx)].placed)
        {
            static const char* const kinds[] = {"text", "field", "image", "link", "action", "group", "columns", "spacer", "part", "button", "divider", "callout", "list"};
            static const wchar_t* const partNames[] = {L"upgradeNotice", L"licenseText", L"licenseAccept", L"folderPicker", L"diskSpace", L"summary", L"progressBar", L"progressStatus",
                                                       L"resultMessage", L"launchApp", L"maintenanceOptions", L"errorDetails", L"logLink", L"featureList", L"logo", L"title", L"subtitle", L"hint"};
            const pages::Block& b = *p.block;
            json += std::string(first ? "" : ",") + "{\"kind\":\"" + kinds[static_cast<int>(b.kind)] + "\"";
            if (b.kind == pages::BlockKind::Part)
            {
                json += std::string(",\"part\":\"") + utf8(partNames[static_cast<int>(b.part)]) + "\"";
            }

            json += ",\"x\":" + f(hostX_ + padX_ + p.x) + ",\"y\":" + f(hostY_ + blockTop_ + p.y - scrollY_) + ",\"w\":" + f(p.w) + ",\"h\":" + f(p.h) +
                    ",\"box\":[" + f(hostX_ + padX_ + p.bx) + "," + f(hostY_ + blockTop_ + p.by - scrollY_) + "," + f(p.bw) + "," + f(p.bh) + "]}";
            first = false;
        }
    }

    json += "],\"controls\":[";
    first = true;
    if (host_)
    {
        for (HWND c = GetWindow(host_, GW_CHILD); c; c = GetWindow(c, GW_HWNDNEXT))
        {
            RECT r{};
            if (!IsWindowVisible(c) || !GetWindowRect(c, &r))
            {
                continue;
            }

            MapWindowPoints(nullptr, hwnd_, reinterpret_cast<POINT*>(&r), 2);
            wchar_t text[64] = {};
            GetWindowTextW(c, text, 64);
            // a right to left top level window counts x from its right edge: turn it into the x the user sees (from the left edge)
            const float lo = static_cast<float>(std::min(r.left, r.right)) / scale_, hi = static_cast<float>(std::max(r.left, r.right)) / scale_;
            json += std::string(first ? "" : ",") + "{\"x\":" + f(rtl_ ? kW - hi : lo) + ",\"y\":" + f(static_cast<float>(r.top) / scale_) + ",\"w\":" +
                    f(hi - lo) + ",\"h\":" + f(static_cast<float>(r.bottom - r.top) / scale_) + ",\"text\":\"" + utf8(text) + "\"" +
                    ((GetWindowLongW(c, GWL_STYLE) & BS_TYPEMASK) == BS_AUTOCHECKBOX ? std::string(",\"checked\":") + (SendMessageW(c, BM_GETCHECK, 0, 0) == BST_CHECKED ? "true" : "false") : std::string()) + "}";
            first = false;
        }
    }

    json += "]}";
    HANDLE file = CreateFileW(path.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file != INVALID_HANDLE_VALUE)
    {
        DWORD written = 0;
        WriteFile(file, json.data(), static_cast<DWORD>(json.size()), &written, nullptr);
        CloseHandle(file);
    }
}
#endif

void Wnd::ScheduleShot(const std::wstring& path)
{
    shotPath_ = path;
    SetTimer(hwnd_, kShotTimer, 900, nullptr);
}

void Wnd::PreviewSetup(Page page, int pct, Result result)
{
    preflowActive_ = page != Page::Progress && page != Page::Finish;
    action_ = cfg_.initialAction;
    if (page == Page::Maint)
    {
        seq_ = {Page::Maint, Page::Ready};
        idx_ = 0;
    }
    else
    {
        seq_ = {Page::Welcome, Page::License, Page::Folder, Page::Ready};
        if (page == Page::Features)
        {
            seq_ = {Page::Welcome, Page::License, Page::Folder, Page::Features, Page::Ready};
            seqCustom_.assign(seq_.size(), -1);
        }

        for (size_t i = 0; i < seq_.size(); i++)
        {
            if (seq_[i] == page)
            {
                idx_ = i;
            }
        }
    }

    if (page == Page::Progress)
    {
        std::lock_guard<std::mutex> g(State().lock);
        State().actionTitle = L"Copying new files";
        State().actionDetail = L"C:\\Program Files\\Sample\\bin\\sample.exe";
        State().tracker.OnProgress(0, 1000, 0, 0);
        State().tracker.OnProgress(2, pct * 10, 0, 0);
    }

    if (page == Page::Finish)
    {
        std::lock_guard<std::mutex> g(State().lock);
        State().result = result;
        State().resultCode = 1603;
        State().failText = L"Error 1920. Service 'Sample' (Sample) failed to start. Verify that you have sufficient privileges to start system services.";
    }

    if (page == Page::Finish)
    {
        ShowFinish();
    }
    else
    {
        ShowPage(page);
        if (page == Page::Progress)
        {
            OnProgressUpdate();
            shown_ = target_;
        }
    }
}

void Wnd::PreviewCustom(const std::wstring& pageId)
{
    preflowActive_ = true;
    action_ = cfg_.initialAction;
    BuildInstallSeq();
    idx_ = seq_.size() - 1;
    for (size_t i = 0; i < seq_.size(); i++)
    {
        if (seqCustom_[i] >= 0 && (idx_ == seq_.size() - 1 || cfg_.pageModel.pages[static_cast<size_t>(seqCustom_[i])].id == pageId))
        {
            idx_ = i;
            if (cfg_.pageModel.pages[static_cast<size_t>(seqCustom_[i])].id == pageId)
            {
                break;
            }
        }
    }

    ShowPage(seq_[idx_]);
}

void Wnd::Capture(const wchar_t* path)
{
    if (!wic_ || !hwnd_)
    {
        return;
    }

    RECT r;
    GetWindowRect(hwnd_, &r);
    const int w = r.right - r.left, h = r.bottom - r.top;
    HDC screen = GetDC(nullptr);
    HDC mem = CreateCompatibleDC(screen);
    BITMAPINFO bi{};
    bi.bmiHeader.biSize = sizeof(bi.bmiHeader);
    bi.bmiHeader.biWidth = w;
    bi.bmiHeader.biHeight = -h;
    bi.bmiHeader.biPlanes = 1;
    bi.bmiHeader.biBitCount = 32;
    bi.bmiHeader.biCompression = BI_RGB;
    void* bits = nullptr;
    HBITMAP bmp = CreateDIBSection(mem, &bi, DIB_RGB_COLORS, &bits, nullptr, 0);
    HGDIOBJ old = SelectObject(mem, bmp);
    // The preview window sits off screen, so it is drawn into the bitmap instead of copied from the screen.
    if (!PrintWindow(hwnd_, mem, PW_RENDERFULLCONTENT))
    {
        BitBlt(mem, 0, 0, w, h, screen, r.left, r.top, SRCCOPY | CAPTUREBLT);
    }
    else if (bits && (GetWindowLongPtrW(hwnd_, GWL_EXSTYLE) & WS_EX_LAYOUTRTL) != 0)
    {
        // PrintWindow gives a right-to-left window mirrored: flip each row back.
        GdiFlush();
        auto* px = static_cast<DWORD*>(bits);
        for (int y = 0; y < h; y++)
        {
            std::reverse(px + static_cast<size_t>(y) * w, px + static_cast<size_t>(y) * w + w);
        }
    }
    SelectObject(mem, old);
    ComPtr<IWICBitmap> wicBmp;
    if (bits && SUCCEEDED(wic_->CreateBitmapFromHBITMAP(bmp, nullptr, WICBitmapIgnoreAlpha, &wicBmp)))
    {
        ComPtr<IWICStream> stream;
        ComPtr<IWICBitmapEncoder> enc;
        ComPtr<IWICBitmapFrameEncode> frame;
        if (SUCCEEDED(wic_->CreateStream(&stream)) && SUCCEEDED(stream->InitializeFromFilename(path, GENERIC_WRITE))
            && SUCCEEDED(wic_->CreateEncoder(GUID_ContainerFormatPng, nullptr, &enc)) && SUCCEEDED(enc->Initialize(stream.Get(), WICBitmapEncoderNoCache))
            && SUCCEEDED(enc->CreateNewFrame(&frame, nullptr)) && SUCCEEDED(frame->Initialize(nullptr)))
        {
            frame->SetSize(static_cast<UINT>(w), static_cast<UINT>(h));
            WICPixelFormatGUID fmt = GUID_WICPixelFormat24bppBGR;
            frame->SetPixelFormat(&fmt);
            frame->WriteSource(wicBmp.Get(), nullptr);
            frame->Commit();
            enc->Commit();
        }
    }

    DeleteObject(bmp);
    DeleteDC(mem);
    ReleaseDC(nullptr, screen);
}

// ---------------------------------------------------------------- custom pages (pages.json)
//
// The fields of a custom page are real child controls of a scrolling host window (class InstalloEuiPageHost) that sits
// on the card area. The host paints labels, field frames, inline messages and the test results with Direct2D; the
// controls (EDIT, COMBOBOX, BUTTON) are children of the host and move with the scroll position. Layout is authored in
// host local DIPs for left to right and mirrored by hand for right to left (the host does not inherit WS_EX_LAYOUTRTL).

constexpr float kHostW = 588.0f; // host size in DIPs (kHostX and kHostY are declared with the other constants)
constexpr float kHostH = 300.0f;
constexpr float kPadX = 14.0f;
constexpr float kLabelW = 164.0f;
constexpr float kInputX = 186.0f;
constexpr float kInputW = 372.0f;
constexpr float kCtlH = 32.0f;
constexpr float kMultilineLineH = 20.0f; // one visible line of a multiline field

/// Height of the frame of an edit field: one line, or the lines of a multiline field (20 DIPs each, 8 above and below).
inline float FieldEditH(const pages::Field& field)
{
    return field.type == pages::FieldType::Multiline ? kMultilineLineH * static_cast<float>(field.rows) + 16.0f : kCtlH;
}
constexpr float kRadioH = 28.0f;
constexpr float kMsgH = 16.0f;
constexpr float kRowGap = 8.0f;
constexpr float kSideBtnW = 88.0f;
constexpr float kRevealW = 64.0f;

enum PageStr
{
    PS_Required, PS_Pattern, PS_NotNumber, PS_RangeBoth, PS_RangeMin, PS_RangeMax, PS_Port, PS_Email, PS_Url,
    PS_Show, PS_Hide, PS_Testing, PS_OkPort, PS_OkHttp, PS_OkPath, PS_OkSql,
    PS_FailGeneric, PS_FailArgs, PS_FailTimeout, PS_FailNoDriver, PS_FailHttp, PS_FailLogin, PS_FailNotFound, PS_FailNotWritable, PS_FailInsecure,
    PS_DiskFree, PS_FeaturesTitle, PS_FeaturesSub, PS_FeatureSpace,
    PS_Count
};

struct PageText
{
    const wchar_t* en;
    const wchar_t* he;
};

const PageText kPageText[PS_Count] = {
    {L"This field is required.", L"שדה חובה."},
    {L"The value is not in the expected format.", L"הערך אינו בפורמט הצפוי."},
    {L"Enter a whole number.", L"הזן מספר שלם."},
    {L"Enter a number from %1 to %2.", L"הזן מספר בין %1 ל-%2."},
    {L"Enter a number that is at least %1.", L"הזן מספר שאינו קטן מ-%1."},
    {L"Enter a number that is at most %1.", L"הזן מספר שאינו גדול מ-%1."},
    {L"Enter a port number from 1 to 65535.", L"הזן מספר פורט בין 1 ל-65535."},
    {L"Enter a valid email address.", L"הזן כתובת דואר אלקטרוני תקינה."},
    {L"Enter a valid URL, for example https://example.com.", L"הזן כתובת URL תקינה, למשל https://example.com."},
    {L"Show", L"הצג"},
    {L"Hide", L"הסתר"},
    {L"Testing...", L"בודק..."},
    {L"Connection succeeded.", L"החיבור הצליח."},
    {L"The server answered (HTTP %1).", L"השרת ענה (HTTP %1)."},
    {L"The folder exists and can be written to.", L"התיקייה קיימת וניתן לכתוב אליה."},
    {L"Connected to SQL Server.", L"ההתחברות ל-SQL Server הצליחה."},
    {L"The check failed: %1", L"הבדיקה נכשלה: %1"},
    {L"Fill in the fields of this page first.", L"מלא קודם את השדות בעמוד זה."},
    {L"The check timed out.", L"הבדיקה חרגה מהזמן."},
    {L"No SQL Server ODBC driver is installed on this computer.", L"לא מותקן במחשב דרייבר ODBC של SQL Server."},
    {L"The server answered with HTTP %1.", L"השרת החזיר HTTP %1."},
    {L"Login failed: %1", L"ההתחברות נכשלה: %1"},
    {L"Not found: %1", L"לא נמצא: %1"},
    {L"Not writable: %1", L"אין הרשאת כתיבה: %1"},
    {L"The only SQL Server driver on this computer (%1) cannot encrypt the login. Install \"ODBC Driver 18 for SQL Server\" to test with a password.",
     L"דרייבר SQL Server היחיד במחשב (%1) אינו מצפין את ההתחברות. התקן את \"ODBC Driver 18 for SQL Server\" כדי לבדוק עם סיסמה."},
    {L"Free space on the destination drive: %1", L"מקום פנוי בכונן היעד: %1"},
    {L"Choose features", L"בחירת רכיבים"},
    {L"Choose what to install. Required features are always installed.", L"בחר מה להתקין. רכיבי חובה מותקנים תמיד."},
    {L"Space required: %1", L"מקום נדרש: %1"},
};

std::wstring Subst(const wchar_t* tpl, const std::wstring& a = L"", const std::wstring& b = L"")
{
    std::wstring out;
    for (const wchar_t* p = tpl; *p; p++)
    {
        if (p[0] == L'%' && p[1] == L'1')
        {
            out += a;
            p++;
        }
        else if (p[0] == L'%' && p[1] == L'2')
        {
            out += b;
            p++;
        }
        else
        {
            out.push_back(*p);
        }
    }

    return out;
}

const wchar_t* Wnd::PT(int id) const
{
    if (const wchar_t* own = PageTextOverride(id))
    {
        return own; // strings resource of the language (field validation messages)
    }

    return cfg_.hebrew ? kPageText[id].he : kPageText[id].en;
}

LRESULT CALLBACK HostProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp)
{
    if (msg == WM_NCCREATE)
    {
        const auto* cs = reinterpret_cast<const CREATESTRUCTW*>(lp);
        SetWindowLongPtrW(hwnd, GWLP_USERDATA, reinterpret_cast<LONG_PTR>(cs->lpCreateParams));
    }

    auto* self = reinterpret_cast<Wnd*>(GetWindowLongPtrW(hwnd, GWLP_USERDATA));
    switch (msg)
    {
    case WM_ERASEBKGND:
        return 1;
    case WM_PAINT:
        if (self)
        {
            self->PaintHost(hwnd);
            return 0;
        }

        break;
    case WM_VSCROLL:
        if (self)
        {
            self->OnHostScroll(LOWORD(wp));
            return 0;
        }

        break;
    case WM_MOUSEWHEEL:
        if (self)
        {
            self->OnHostWheel(GET_WHEEL_DELTA_WPARAM(wp));
            return 0;
        }

        break;
    case WM_COMMAND:
    case WM_CTLCOLOREDIT:
    case WM_CTLCOLORSTATIC:
    case WM_CTLCOLORBTN:
    case WM_DRAWITEM:
        return SendMessageW(GetParent(hwnd), msg, wp, lp);
    default:
        break;
    }

    return DefWindowProcW(hwnd, msg, wp, lp);
}

void Wnd::BuildInstallSeq()
{
    seq_ = {Page::Welcome};
    seqCustom_ = {-1};
    if (hasLicense_)
    {
        seq_.push_back(Page::License);
        seqCustom_.push_back(-1);
    }

    seq_.push_back(Page::Folder);
    seqCustom_.push_back(-1);
    if (featuresShown_)
    {
        seq_.push_back(Page::Features);
        seqCustom_.push_back(-1);
    }

    for (size_t i = 0; i < cfg_.pageModel.pages.size(); i++)
    {
        seq_.push_back(Page::Custom);
        seqCustom_.push_back(static_cast<int>(i));
    }

    seq_.push_back(Page::Ready);
    seqCustom_.push_back(-1);
}

HWND Wnd::MakeOwnerButton(HWND parent, int id, const wchar_t* text)
{
    HWND b = CreateWindowExW(0, L"BUTTON", text, WS_CHILD | WS_TABSTOP | BS_OWNERDRAW, 0, 0, 10, 10, parent,
                             reinterpret_cast<HMENU>(static_cast<INT_PTR>(id)), reinterpret_cast<HINSTANCE>(&__ImageBase), nullptr);
    if (b)
    {
        const WNDPROC prev = reinterpret_cast<WNDPROC>(SetWindowLongPtrW(b, GWLP_WNDPROC, reinterpret_cast<LONG_PTR>(ButtonProc)));
        if (!g_buttonOrig)
        {
            g_buttonOrig = prev;
        }
    }

    return b;
}

void Wnd::AddField(PageView& view, int viewIdx, const pages::Field& field, int& globalField)
{
    const HINSTANCE inst = reinterpret_cast<HINSTANCE>(&__ImageBase);
    const DWORD rtlEx = rtl_ ? WS_EX_LAYOUTRTL : 0;
    FieldView fv;
    fv.def = &field;
    fv.baseId = kFieldIdBase + globalField * 16;
    const auto it = cfg_.pageModel.props.find(field.id);
    fv.value = it != cfg_.pageModel.props.end() ? it->second : field.def;
    fv.committed = fv.value;
    fieldIndex_.push_back({viewIdx, static_cast<int>(view.fields.size())});
    view.fieldOf[&field] = view.fields.size();
    globalField++;

    const auto idOf = [&](int slot) { return reinterpret_cast<HMENU>(static_cast<INT_PTR>(fv.baseId + slot)); };
    switch (field.type)
    {
    case pages::FieldType::Checkbox:
        fv.main = CreateWindowExW(rtlEx, L"BUTTON", BidiText(rtl_, ExpandText(field.label)).c_str(), WS_CHILD | WS_TABSTOP | WS_GROUP | BS_AUTOCHECKBOX | BS_MULTILINE | BS_NOTIFY,
                                  0, 0, 10, 10, host_, idOf(0), inst, nullptr);
        SendMessageW(fv.main, BM_SETCHECK, fv.value == L"1" ? BST_CHECKED : BST_UNCHECKED, 0);
        break;
    case pages::FieldType::Choice:
        if (field.options.size() <= 4)
        {
            for (size_t i = 0; i < field.options.size(); i++)
            {
                DWORD style = WS_CHILD | BS_AUTORADIOBUTTON | BS_MULTILINE | BS_NOTIFY;
                if (i == 0)
                {
                    style |= WS_GROUP | WS_TABSTOP;
                }

                HWND r = CreateWindowExW(rtlEx, L"BUTTON", BidiText(rtl_, field.options[i]).c_str(), style, 0, 0, 10, 10, host_, idOf(3 + static_cast<int>(i)), inst, nullptr);
                SendMessageW(r, BM_SETCHECK, field.options[i] == fv.value ? BST_CHECKED : BST_UNCHECKED, 0);
                fv.radios.push_back(r);
            }

            fv.main = fv.radios.empty() ? nullptr : fv.radios[0];
        }
        else
        {
            fv.main = CreateWindowExW(rtl_ ? WS_EX_RIGHT : 0, L"COMBOBOX", L"", WS_CHILD | WS_TABSTOP | WS_GROUP | WS_VSCROLL | CBS_DROPDOWNLIST | CBS_HASSTRINGS,
                                      0, 0, 10, 10, host_, idOf(0), inst, nullptr);
            for (size_t i = 0; i < field.options.size(); i++)
            {
                const std::wstring shown = BidiText(rtl_, field.options[i]);
                SendMessageW(fv.main, CB_ADDSTRING, 0, reinterpret_cast<LPARAM>(shown.c_str()));
                if (field.options[i] == fv.value)
                {
                    SendMessageW(fv.main, CB_SETCURSEL, i, 0);
                }
            }
        }

        break;
    default:
    {
        DWORD style = WS_CHILD | WS_TABSTOP | WS_GROUP | ES_AUTOHSCROLL;
        const bool multiline = field.type == pages::FieldType::Multiline;
        if (multiline)
        {
            // Enter adds a line (ES_WANTRETURN), a long text scrolls vertically and wraps instead of scrolling sideways
            style = WS_CHILD | WS_TABSTOP | WS_GROUP | WS_VSCROLL | ES_MULTILINE | ES_AUTOVSCROLL | ES_WANTRETURN;
        }

        if (field.type == pages::FieldType::Password)
        {
            style |= ES_PASSWORD;
        }

        if (rtl_)
        {
            style |= ES_RIGHT;
        }

        fv.main = CreateWindowExW(0, L"EDIT", fv.value.c_str(), style, 0, 0, 10, 10, host_, idOf(0), inst, nullptr);
        if (fv.main)
        {
            SendMessageW(fv.main, EM_SETLIMITTEXT, multiline ? 4096 : 1024, 0);
        }

        if (field.type == pages::FieldType::Path)
        {
            fv.side = MakeOwnerButton(host_, fv.baseId + 1, Tr(Str::Browse));
        }
        else if (field.type == pages::FieldType::Password)
        {
            fv.side = MakeOwnerButton(host_, fv.baseId + 2, PT(PS_Show));
        }

        break;
    }
    }

    for (HWND c : fv.radios)
    {
        view.ctls.push_back(c);
    }

    if (fv.radios.empty() && fv.main)
    {
        view.ctls.push_back(fv.main);
    }

    if (fv.side)
    {
        view.ctls.push_back(fv.side);
    }

    view.fields.push_back(std::move(fv));
}

void Wnd::AddAction(PageView& view, int viewIdx, const pages::Action& action, int& globalAction)
{
    ActionView av;
    av.def = &action;
    av.button = MakeOwnerButton(host_, kActionIdBase + globalAction, action.label.c_str());
    actionIndex_.push_back({viewIdx, static_cast<int>(view.actions.size())});
    view.actionOf[&action] = view.actions.size();
    globalAction++;
    view.ctls.push_back(av.button);
    view.actions.push_back(std::move(av));
}

HWND Wnd::MakeStatic(const pages::Block& b, const CtlInfo& info)
{
    const int id = nextBlockId_++;
    HWND c = nullptr;
    if (info.link || info.button)
    {
        c = MakeOwnerButton(host_, id, L"");
        if (c)
        {
            SetWindowLongPtrW(c, GWL_STYLE, GetWindowLongPtrW(c, GWL_STYLE) | BS_NOTIFY); // BN_SETFOCUS scrolls the link or button into view
        }
    }
    else
    {
        c = CreateWindowExW(0, L"STATIC", L"", WS_CHILD | SS_OWNERDRAW, 0, 0, 10, 10, host_, reinterpret_cast<HMENU>(static_cast<INT_PTR>(id)),
                            reinterpret_cast<HINSTANCE>(&__ImageBase), nullptr);
    }

    if (c)
    {
        ctlInfo_[id] = info;
        blockById_[id] = &b;
        blockCtl_[&b] = BlockCtl{c, L""};
    }

    return c;
}

namespace
{

/// Which text style a text part uses.
bool IsTextPart(pages::PartKind part)
{
    switch (part)
    {
    case pages::PartKind::UpgradeNotice:
    case pages::PartKind::DiskSpace:
    case pages::PartKind::ResultMessage:
        return true; // the other texts (summary, progress status, error details) are drawn by DrawBlockPart like the built in screens
    default:
        return false;
    }
}

/// Ids of the standard controls that a part moves into the page host.
std::vector<int> PartControls(pages::PartKind part)
{
    switch (part)
    {
    case pages::PartKind::LicenseText: return {ID_LICENSE};
    case pages::PartKind::LicenseAccept: return {ID_ACCEPT};
    case pages::PartKind::LaunchApp: return {ID_LAUNCH};
    case pages::PartKind::FolderPicker: return {ID_PATH, ID_BROWSE};
    case pages::PartKind::MaintenanceOptions: return {ID_REPAIR, ID_REMOVE};
    case pages::PartKind::FeatureList: return {ID_FEATURES};
    default: return {};
    }
}

} // namespace

void Wnd::AddBlockControls(PageView& view, int viewIdx, const std::vector<pages::Block>& blocks, bool inputs, int& globalField, int& globalAction)
{
    for (const pages::Block& b : blocks)
    {
        switch (b.kind)
        {
        case pages::BlockKind::Text:
        {
            CtlInfo info;
            info.size = b.style == pages::TextStyle::Heading ? 18.0f : b.style == pages::TextStyle::Note ? 12.0f : 14.0f;
            info.weight = b.style == pages::TextStyle::Heading ? DWRITE_FONT_WEIGHT_SEMI_BOLD : DWRITE_FONT_WEIGHT_NORMAL;
            info.color = b.style == pages::TextStyle::Note ? 1 : 0;
            info.app = b.appearance.present ? &b.appearance : nullptr;
            view.ctls.push_back(MakeStatic(b, info));
            break;
        }
        case pages::BlockKind::Button:
            if (inputs)
            {
                CtlInfo info;
                info.button = true;
                info.app = b.appearance.present ? &b.appearance : nullptr;
                view.ctls.push_back(MakeStatic(b, info));
            }

            break;
        case pages::BlockKind::Link:
        {
            CtlInfo info;
            info.color = 2;
            info.link = true;
            info.app = b.appearance.present ? &b.appearance : nullptr;
            view.ctls.push_back(MakeStatic(b, info));
            break;
        }
        case pages::BlockKind::Group:
            if (!b.text.empty())
            {
                CtlInfo info;
                info.size = 14.0f;
                info.weight = DWRITE_FONT_WEIGHT_SEMI_BOLD;
                info.app = b.appearance.present ? &b.appearance : nullptr;
                view.ctls.push_back(MakeStatic(b, info));
            }

            AddBlockControls(view, viewIdx, b.blocks, inputs, globalField, globalAction);
            break;
        case pages::BlockKind::Columns:
            for (const auto& column : b.columns)
            {
                AddBlockControls(view, viewIdx, column, inputs, globalField, globalAction);
            }

            break;
        case pages::BlockKind::Field:
            if (inputs)
            {
                AddField(view, viewIdx, b.field, globalField);
            }

            break;
        case pages::BlockKind::Action:
            if (inputs)
            {
                AddAction(view, viewIdx, b.action, globalAction);
            }

            break;
        case pages::BlockKind::Part:
            if (IsTextPart(b.part))
            {
                CtlInfo info;
                info.size = b.part == pages::PartKind::DiskSpace ? 12.0f : 14.0f;
                info.color = b.part == pages::PartKind::DiskSpace ? 1 : 0;
                info.app = b.appearance.present ? &b.appearance : nullptr;
                view.ctls.push_back(MakeStatic(b, info));
            }

            break;
        default:
            break;
        }
    }
}

void Wnd::CreateCustom()
{
    screenView_.fill(-1);
    heroBlocks_.clear();
    for (const pages::PartKind kind : {pages::PartKind::Logo, pages::PartKind::Title, pages::PartKind::Subtitle, pages::PartKind::Hint})
    {
        pages::Block hero;
        hero.kind = pages::BlockKind::Part;
        hero.part = kind;
        heroBlocks_.push_back(std::move(hero));
    }

    if (cfg_.pageModel.Empty())
    {
        return;
    }

    static const bool registered = []
    {
        WNDCLASSEXW wc{sizeof(wc)};
        wc.lpfnWndProc = HostProc;
        wc.hInstance = reinterpret_cast<HINSTANCE>(&__ImageBase);
        wc.hCursor = LoadCursorW(nullptr, IDC_ARROW);
        wc.lpszClassName = L"InstalloEuiPageHost";
        wc.hbrBackground = nullptr;
        return RegisterClassExW(&wc) != 0;
    }();
    if (!registered)
    {
        return;
    }

    const HINSTANCE inst = reinterpret_cast<HINSTANCE>(&__ImageBase);
    DWORD hostEx = WS_EX_CONTROLPARENT;
    if (rtl_)
    {
        hostEx |= WS_EX_LEFTSCROLLBAR;
    }

    host_ = CreateWindowExW(hostEx, L"InstalloEuiPageHost", L"", WS_CHILD | WS_CLIPCHILDREN | WS_CLIPSIBLINGS | WS_VSCROLL, 0, 0, 10, 10, hwnd_,
                            reinterpret_cast<HMENU>(static_cast<INT_PTR>(ID_PAGEHOST)), inst, this);
    if (!host_)
    {
        return;
    }

    int globalField = 0, globalAction = 0;
    for (size_t pi = 0; pi < cfg_.pageModel.pages.size(); pi++)
    {
        const pages::PageDef& page = cfg_.pageModel.pages[pi];
        PageView view;
        if (page.UsesBlocks())
        {
            view.blocks = &page.blocks;
            AddBlockControls(view, static_cast<int>(pi), page.blocks, true, globalField, globalAction);
        }
        else
        {
            for (const pages::Field& field : page.fields)
            {
                AddField(view, static_cast<int>(pi), field, globalField);
            }

            for (const pages::Action& action : page.actions)
            {
                AddAction(view, static_cast<int>(pi), action, globalAction);
            }
        }

        pageViews_.push_back(std::move(view));
    }

    // standard screens the YAML gives its own blocks (a layout that is not usable keeps the built in screen)
    for (size_t k = 0; k < pages::kScreenCount; k++)
    {
        const pages::ScreenId id = static_cast<pages::ScreenId>(k);
        const pages::ScreenDef* def = cfg_.pageModel.Screen(id);
        if (id == pages::ScreenId::Features && featureWnd_ && (!def || !pages::ScreenLayoutUsable(id, *def)))
        {
            def = &featuresDefault_; // the features screen always uses blocks: the YAML's or the default list and disk space
        }
        else if (!def || !pages::ScreenLayoutUsable(id, *def))
        {
            continue;
        }

        PageView view;
        view.blocks = &def->blocks;
        view.screen = static_cast<int>(k);
        // every screen but progress (nobody can type while setup runs) and features (a list, no inputs) takes field blocks; the parser rejects the others
        const bool inputs = id != pages::ScreenId::Progress && id != pages::ScreenId::Features;
        AddBlockControls(view, static_cast<int>(pageViews_.size()), def->blocks, inputs, globalField, globalAction);
        screenView_[k] = static_cast<int>(pageViews_.size());
        pageViews_.push_back(std::move(view));
    }
}

std::wstring Wnd::FieldValue(const FieldView& fv) const
{
    const pages::Field& field = *fv.def;
    if (!fv.main)
    {
        return fv.value;
    }

    switch (field.type)
    {
    case pages::FieldType::Checkbox:
        return SendMessageW(fv.main, BM_GETCHECK, 0, 0) == BST_CHECKED ? L"1" : L"";
    case pages::FieldType::Choice:
        if (field.options.size() <= 4)
        {
            for (size_t i = 0; i < fv.radios.size(); i++)
            {
                if (SendMessageW(fv.radios[i], BM_GETCHECK, 0, 0) == BST_CHECKED)
                {
                    return field.options[i];
                }
            }

            return L"";
        }
        else
        {
            const LRESULT sel = SendMessageW(fv.main, CB_GETCURSEL, 0, 0);
            return sel >= 0 && static_cast<size_t>(sel) < field.options.size() ? field.options[static_cast<size_t>(sel)] : L"";
        }
    default:
    {
        const int len = GetWindowTextLengthW(fv.main);
        std::wstring s(static_cast<size_t>(len) + 1, L'\0');
        GetWindowTextW(fv.main, s.data(), len + 1);
        s.resize(static_cast<size_t>(len));
        return s;
    }
    }
}

std::wstring Wnd::LiveProp(const std::wstring& name) const
{
    // Precedence (pages::PickProperty): a field that is shown, then what a "set" rule wrote, then a field that is not shown, then the snapshot.
    const std::wstring* shown = nullptr;
    const std::wstring* hidden = nullptr;
    for (const PageView& view : pageViews_)
    {
        for (const FieldView& fv : view.fields)
        {
            if (fv.def->id == name)
            {
                if (fv.visible)
                {
                    shown = &fv.value;
                }
                else if (!hidden)
                {
                    hidden = &fv.value;
                }
            }
        }
    }

    const auto over = overlay_.find(name);
    const auto snap = cfg_.pageModel.props.find(name);
    const std::wstring* found = pages::PickProperty(shown, over == overlay_.end() ? nullptr : &over->second, hidden,
                                                    snap == cfg_.pageModel.props.end() ? nullptr : &snap->second);
    return found ? *found : std::wstring();
}

bool Wnd::When(const std::wstring& condition) const
{
    pages::CondEnv env;
    env.prop = [this](const std::wstring& name) { return LiveProp(name); };
    env.atoms = &cfg_.pageModel.atoms;
    return pages::EvalCondition(condition, env);
}

/// "flow" of a page or a screen: a screen limited to a new install is skipped in an upgrade (an older version was found) and the other way round.
/// Same meaning as a condition on INSTALLO_OLDER_FOUND, which holds in an upgrade only.
bool Wnd::FlowAllows(pages::ScreenFlow flow) const
{
    return flow == pages::ScreenFlow::Both || (flow == pages::ScreenFlow::Upgrade) == cfg_.oldVersionKnown;
}

bool Wnd::PageVisible(int page) const
{
    if (page < 0 || static_cast<size_t>(page) >= cfg_.pageModel.pages.size())
    {
        return true;
    }

    const pages::PageDef& def = cfg_.pageModel.pages[static_cast<size_t>(page)];
    return FlowAllows(def.flow) && When(def.when);
}

bool Wnd::SeqVisible(size_t index) const
{
    if (index >= seqCustom_.size())
    {
        return true;
    }

    if (seqCustom_[index] >= 0)
    {
        return PageVisible(seqCustom_[index]);
    }

    return index >= seq_.size() || !BuiltInHidden(seq_[index]);
}

bool Wnd::BuiltInHidden(Page page) const
{
    pages::ScreenId id;
    switch (page)
    {
    case Page::Welcome: id = pages::ScreenId::Welcome; break;
    case Page::License: id = pages::ScreenId::License; break;
    case Page::Folder: id = pages::ScreenId::Folder; break;
    case Page::Features: id = pages::ScreenId::Features; break;
    case Page::Ready:
        if (action_ != Action::Install)
        {
            return false; // a repair or removal is always confirmed
        }

        id = pages::ScreenId::Ready;
        break;
    default:
        return false;
    }

    const pages::ScreenDef* def = cfg_.pageModel.Screen(id);
    return def && (def->hidden || !FlowAllows(def->flow)); // hidden by the project, or limited to the other kind of setup (flow)
}

bool Wnd::HasVisiblePageBefore() const
{
    for (size_t i = idx_; i > 0; i--)
    {
        if (SeqVisible(i - 1))
        {
            return true;
        }
    }

    return false;
}

bool Wnd::HasVisiblePageAfter() const
{
    for (size_t i = idx_ + 1; i < seq_.size(); i++)
    {
        if (SeqVisible(i))
        {
            return true;
        }
    }

    return false;
}

void Wnd::UpdateProblem(FieldView& fv)
{
    const pages::Field& field = *fv.def;
    fv.checkText.clear();
    fv.pathCheck = PathCheck::Ok;
    fv.problem = pages::Validate(field, fv.value);
    if (field.type == pages::FieldType::Path && !fv.value.empty())
    {
        fv.pathCheck = CheckInstallDir(fv.value);
    }
}

std::wstring Wnd::ProblemText(const FieldView& fv) const
{
    const pages::Field& field = *fv.def;
    if (fv.pathCheck != PathCheck::Ok)
    {
        return fv.pathCheck == PathCheck::Relative ? Tr(Str::FolderRelative) : fv.pathCheck == PathCheck::TooLong ? Tr(Str::FolderLong) : Tr(Str::FolderInvalid);
    }

    switch (fv.problem)
    {
    case pages::Problem::None:
        return fv.checkText;
    case pages::Problem::Required:
        return PT(PS_Required);
    case pages::Problem::Pattern:
        return PT(PS_Pattern);
    case pages::Problem::NotNumber:
        return PT(PS_NotNumber);
    case pages::Problem::NumberRange:
        if (field.hasMin && field.hasMax)
        {
            return Subst(PT(PS_RangeBoth), std::to_wstring(field.min), std::to_wstring(field.max));
        }

        return field.hasMin ? Subst(PT(PS_RangeMin), std::to_wstring(field.min)) : Subst(PT(PS_RangeMax), std::to_wstring(field.max));
    case pages::Problem::Port:
        return PT(PS_Port);
    case pages::Problem::Email:
        return PT(PS_Email);
    case pages::Problem::Url:
        return PT(PS_Url);
    default:
        return L"";
    }
}

bool Wnd::HasProblem(const FieldView& fv) const
{
    return fv.problem != pages::Problem::None || fv.pathCheck != PathCheck::Ok || !fv.checkText.empty();
}

void Wnd::RefreshCustom(bool force)
{
    if (!host_ || curCustom_ < 0 || static_cast<size_t>(curCustom_) >= pageViews_.size())
    {
        return;
    }

    PageView& view = pageViews_[static_cast<size_t>(curCustom_)];
    if (view.blocks)
    {
        if (force)
        {
            for (PageView& other : pageViews_)
            {
                for (HWND c : other.ctls)
                {
                    ShowWindow(c, SW_HIDE);
                    placeCache_.erase(c);
                }
            }
        }

        LayoutCustom(); // a block layout is cheap: every change of a field is a new layout
        return;
    }

    bool changed = force;
    for (FieldView& fv : view.fields)
    {
        const bool shown = When(fv.def->when);
        changed = changed || shown != fv.visible;
        fv.visible = shown;
    }

    if (!changed)
    {
        InvalidateRect(host_, nullptr, FALSE);
        return;
    }

    if (force)
    {
        // another page was shown before: its controls must not stay visible
        for (PageView& other : pageViews_)
        {
            for (FieldView& fv : other.fields)
            {
                for (HWND c : fv.radios)
                {
                    ShowWindow(c, SW_HIDE);
                }

                for (HWND c : {fv.main, fv.side})
                {
                    if (c)
                    {
                        ShowWindow(c, SW_HIDE);
                    }
                }
            }

            for (ActionView& av : other.actions)
            {
                ShowWindow(av.button, SW_HIDE);
            }
        }
    }

    LayoutCustom();
}

void Wnd::LayoutCustom()
{
    if (inLayoutCustom_)
    {
        return;
    }

    inLayoutCustom_ = true;
    const float before = sbW_;
    LayoutCustomPass();
    if (sbW_ != before)
    {
        placeCache_.clear(); // the scroll bar appeared or went away: the content width changed, place everything again
        LayoutCustomPass();
    }

    inLayoutCustom_ = false;
}

void Wnd::LayoutCustomPass()
{
    if (!host_)
    {
        return;
    }

    ApplyFrame();
    MoveCtl(ID_PAGEHOST, hostX_, hostY_, hostW_, hostH_);
    if (curCustom_ < 0 || static_cast<size_t>(curCustom_) >= pageViews_.size())
    {
        return;
    }

    PageView& view = pageViews_[static_cast<size_t>(curCustom_)];
    if (view.blocks)
    {
        LayoutBlockView(view);
        UpdateScroll();
        return;
    }

    const auto px = [&](float v) { return static_cast<int>(std::lround(S(v))); };
    const auto mx = [&](float x, float w) { return rtl_ ? hostW_ - sbW_ - x - w : x; };
    const auto place = [&](HWND c, float x, float y, float w, float h, bool show)
    {
        if (!c)
        {
            return;
        }

        SendMessageW(c, WM_SETFONT, reinterpret_cast<WPARAM>(font_), FALSE);
        if (show)
        {
            SetWindowPos(c, nullptr, px(mx(x, w)), px(y - scrollY_), px(w), px(h), SWP_NOZORDER | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        }
        else
        {
            ShowWindow(c, SW_HIDE);
        }
    };

    float y = 12.0f;
    for (FieldView& fv : view.fields)
    {
        const pages::Field& field = *fv.def;
        const bool radios = field.type == pages::FieldType::Choice && field.options.size() <= 4;
        const float ctlH = radios ? kRadioH * static_cast<float>(field.options.size()) : field.type == pages::FieldType::Checkbox ? kRadioH : FieldEditH(field);
        fv.y = y;
        fv.h = ctlH;
        const bool show = fv.visible;
        switch (field.type)
        {
        case pages::FieldType::Checkbox:
            place(fv.main, kPadX, y, kInputX + kInputW - kPadX, ctlH, show);
            break;
        case pages::FieldType::Choice:
            if (radios)
            {
                for (size_t i = 0; i < fv.radios.size(); i++)
                {
                    place(fv.radios[i], kInputX, y + kRadioH * static_cast<float>(i), kInputW, kRadioH, show);
                }
            }
            else
            {
                place(fv.main, kInputX, y + 1.0f, kInputW, kCtlH, show);
            }

            break;
        default:
        {
            float editW = kInputW;
            if (field.type == pages::FieldType::Path)
            {
                editW = kInputW - kSideBtnW - 8.0f;
                place(fv.side, kInputX + editW + 8.0f, y, kSideBtnW, kCtlH, show);
            }
            else if (field.type == pages::FieldType::Password)
            {
                editW = kInputW - kRevealW - 8.0f;
                place(fv.side, kInputX + editW + 8.0f, y, kRevealW, kCtlH, show);
            }

            if (field.type == pages::FieldType::Multiline)
            {
                place(fv.main, kInputX + 10.0f, y + 8.0f, editW - 20.0f, kMultilineLineH * static_cast<float>(field.rows), show);
            }
            else
            {
                place(fv.main, kInputX + 10.0f, y + 6.0f, editW - 20.0f, 20.0f, show);
            }

            break;
        }
        }

        if (show)
        {
            y += ctlH + 2.0f + kMsgH + kRowGap;
        }
    }

    for (ActionView& av : view.actions)
    {
        av.y = y;
        place(av.button, kInputX, y, 172.0f, kCtlH, true);
        y += kCtlH + 12.0f;
    }

    contentH_ = y + 4.0f;
    UpdateScroll();
}

void Wnd::UpdateScroll()
{
    const float maxScroll = std::max(0.0f, contentH_ - hostH_);
    scrollY_ = std::min(scrollY_, maxScroll);
    SCROLLINFO si{sizeof(si)};
    si.fMask = SIF_RANGE | SIF_PAGE | SIF_POS;
    si.nMin = 0;
    si.nMax = static_cast<int>(std::lround(S(contentH_)));
    si.nPage = static_cast<UINT>(std::lround(S(hostH_)));
    si.nPos = static_cast<int>(std::lround(S(scrollY_)));
    SetScrollInfo(host_, SB_VERT, &si, TRUE);
    ShowScrollBar(host_, SB_VERT, maxScroll > 0.0f);
    sbW_ = maxScroll > 0.0f ? static_cast<float>(GetSystemMetricsForDpi(SM_CXVSCROLL, dpi_)) / scale_ : 0.0f;
    InvalidateRect(host_, nullptr, FALSE);
}

void Wnd::ScrollTo(float dip)
{
    const float maxScroll = std::max(0.0f, contentH_ - hostH_);
    dip = std::max(0.0f, std::min(dip, maxScroll));
    if (dip == scrollY_)
    {
        return;
    }

    scrollY_ = dip;
    LayoutCustom();
}

void Wnd::OnHostScroll(int code)
{
    SCROLLINFO si{sizeof(si)};
    si.fMask = SIF_ALL;
    GetScrollInfo(host_, SB_VERT, &si);
    float target = scrollY_;
    const float line = 24.0f;
    switch (code)
    {
    case SB_LINEUP: target -= line; break;
    case SB_LINEDOWN: target += line; break;
    case SB_PAGEUP: target -= hostH_ * 0.9f; break;
    case SB_PAGEDOWN: target += hostH_ * 0.9f; break;
    case SB_THUMBTRACK:
    case SB_THUMBPOSITION: target = static_cast<float>(si.nTrackPos) / scale_; break;
    case SB_TOP: target = 0.0f; break;
    case SB_BOTTOM: target = contentH_; break;
    default: break;
    }

    ScrollTo(target);
}

void Wnd::OnHostWheel(int delta)
{
    ScrollTo(scrollY_ - static_cast<float>(delta) / 120.0f * 48.0f);
}

void Wnd::EnsureVisible(HWND ctl)
{
    if (!host_ || !ctl)
    {
        return;
    }

    RECT r{};
    GetWindowRect(ctl, &r);
    MapWindowPoints(nullptr, host_, reinterpret_cast<POINT*>(&r), 2);
    const float top = static_cast<float>(r.top) / scale_ + scrollY_;
    const float bottom = static_cast<float>(r.bottom) / scale_ + scrollY_;
    if (top - 4.0f < scrollY_)
    {
        ScrollTo(top - 8.0f);
    }
    else if (bottom + 4.0f > scrollY_ + hostH_)
    {
        ScrollTo(bottom - hostH_ + 8.0f);
    }
}

void Wnd::ShowCustom()
{
    const int view = ViewForPage();
    const bool on = host_ != nullptr && view >= 0 && static_cast<size_t>(view) < pageViews_.size();
    if (host_)
    {
        ShowWindow(host_, on ? SW_SHOWNA : SW_HIDE);
    }

    if (!on)
    {
        return;
    }

    curCustom_ = view;
    scrollY_ = 0.0f;
    for (FieldView& fv : pageViews_[static_cast<size_t>(curCustom_)].fields)
    {
        fv.value = FieldValue(fv);
        fv.committed = fv.value; // what "change" rules compare against: showing the screen is not a change
        UpdateProblem(fv);
    }

    RefreshCustom(true);
    if (pageViews_[static_cast<size_t>(curCustom_)].blocks)
    {
        ApplyTabOrder(pageViews_[static_cast<size_t>(curCustom_)]);
    }
}

HWND Wnd::FirstCustomFocus() const
{
    if (curCustom_ < 0)
    {
        return nullptr;
    }

    for (const FieldView& fv : pageViews_[static_cast<size_t>(curCustom_)].fields)
    {
        if (fv.visible && fv.main)
        {
            return fv.main;
        }
    }

    return nullptr;
}

void Wnd::OnFieldChanged(int pageIdx, int fieldIdx, bool blur)
{
    FieldView& fv = pageViews_[static_cast<size_t>(pageIdx)].fields[static_cast<size_t>(fieldIdx)];
    const std::wstring value = FieldValue(fv);
    const bool changed = value != fv.value;
    fv.value = value;
    if (blur)
    {
        fv.touched = true;
    }

    UpdateProblem(fv);
    if (changed)
    {
        // old test results no longer describe the entered values
        for (ActionView& av : pageViews_[static_cast<size_t>(pageIdx)].actions)
        {
            av.gen++;
            av.state = ActionState::Idle;
            av.text.clear();
        }
    }

    RefreshCustom(false);

    // "change" rules: a checkbox, a radio button or a list fires when the choice is made; an edit box when it loses focus (blur), not on every key
    // stroke. A value that is back to what the rules saw last is not a change.
    if (blur && fv.value != fv.committed)
    {
        fv.committed = fv.value;
        FireRules(pages::Trigger::Change, fv.def->id);
    }
}

bool Wnd::ValidateCurrent()
{
    if (curCustom_ < 0)
    {
        return true;
    }

    FieldView* first = nullptr;
    for (FieldView& fv : pageViews_[static_cast<size_t>(curCustom_)].fields)
    {
        fv.value = FieldValue(fv);
        UpdateProblem(fv);
        if (!fv.visible)
        {
            continue;
        }

        fv.touched = true;
        if (HasProblem(fv) && !first)
        {
            first = &fv;
        }
    }

    InvalidateRect(host_, nullptr, FALSE);
    if (first)
    {
        if (first->main)
        {
            SetFocus(first->main);
        }

        EnsureVisible(first->main);
        return false;
    }

    return true;
}

void Wnd::CollectProperties()
{
    g_choice.properties.clear();
    for (size_t i = 0; i < pageViews_.size(); i++)
    {
        if (!ViewShown(i))
        {
            continue;
        }

        if (pageViews_[i].blocks)
        {
            // the fields whose blocks are shown now (their own condition and the conditions of the groups around them)
            PageView& view = pageViews_[i];
            for (const pages::Block* b : pages::VisibleBlocks(*view.blocks, [this](const pages::Block& blk) { return ShownBlock(blk); }))
            {
                const auto found = b->kind == pages::BlockKind::Field ? view.fieldOf.find(&b->field) : view.fieldOf.end();
                if (found != view.fieldOf.end())
                {
                    FieldView& fv = view.fields[found->second];
                    fv.value = FieldValue(fv);
                    g_choice.properties.emplace_back(fv.def->id, fv.value);
                }
            }

            continue;
        }

        for (FieldView& fv : pageViews_[i].fields)
        {
            if (!When(fv.def->when))
            {
                continue;
            }

            fv.value = FieldValue(fv);
            g_choice.properties.emplace_back(fv.def->id, fv.value);
        }
    }

    // what "set" rules wrote goes with them; a field that is shown has already written its own value under the same name and wins
    for (const auto& entry : overlay_)
    {
        const bool taken = std::any_of(g_choice.properties.begin(), g_choice.properties.end(), [&](const auto& p) { return p.first == entry.first; });
        if (!taken)
        {
            g_choice.properties.emplace_back(entry.first, entry.second);
        }
    }
}

void Wnd::OnCustomCommand(int id, int code)
{
    if (id >= kBlockIdBase)
    {
        OnBlockCommand(id, code);
        return;
    }

    if (id >= kActionIdBase)
    {
        const size_t ga = static_cast<size_t>(id - kActionIdBase);
        if (ga < actionIndex_.size() && code == BN_CLICKED)
        {
            RunAction(actionIndex_[ga].first, actionIndex_[ga].second);
        }

        return;
    }

    const size_t gf = static_cast<size_t>(id - kFieldIdBase) / 16;
    const int slot = (id - kFieldIdBase) % 16;
    if (gf >= fieldIndex_.size())
    {
        return;
    }

    const int pageIdx = fieldIndex_[gf].first, fieldIdx = fieldIndex_[gf].second;
    FieldView& fv = pageViews_[static_cast<size_t>(pageIdx)].fields[static_cast<size_t>(fieldIdx)];
    HWND source = GetDlgItem(host_, id);
    if (code == EN_SETFOCUS || code == CBN_SETFOCUS || code == BN_SETFOCUS)
    {
        EnsureVisible(source);
        InvalidateRect(host_, nullptr, FALSE);
        return;
    }

    if (code == EN_KILLFOCUS || code == CBN_KILLFOCUS)
    {
        OnFieldChanged(pageIdx, fieldIdx, true);
        return;
    }

    if (slot == 1 && code == BN_CLICKED)
    {
        BrowseInto(fv.main);
        return;
    }

    if (slot == 2 && code == BN_CLICKED)
    {
        fv.revealed = !fv.revealed;
        SendMessageW(fv.main, EM_SETPASSWORDCHAR, fv.revealed ? 0 : 0x25CF, 0);
        SetWindowTextW(fv.side, PT(fv.revealed ? PS_Hide : PS_Show));
        InvalidateRect(fv.main, nullptr, TRUE);
        InvalidateRect(fv.side, nullptr, FALSE);
        return;
    }

    if (code == EN_CHANGE || code == CBN_SELCHANGE || code == BN_CLICKED)
    {
        OnFieldChanged(pageIdx, fieldIdx, code != EN_CHANGE);
    }
}

// ---- test buttons

struct TestJob
{
    HWND hwnd;
    int page, action;
    unsigned gen;
    std::wstring run;
    std::vector<pages::NamedValue> args;
    bool trustServerCertificate = false;
};

struct TestDone
{
    int page, action;
    unsigned gen;
    std::wstring run;
    pages::CheckResult result;
};

DWORD WINAPI TestThread(LPVOID param)
{
    std::unique_ptr<TestJob> job(static_cast<TestJob*>(param));
    auto* done = new TestDone{job->page, job->action, job->gen, job->run, pages::RunCheck(job->run, job->args, job->trustServerCertificate)};
    for (auto& a : job->args)
    {
        SecureZeroMemory(a.value.data(), a.value.size() * sizeof(wchar_t));
    }

    if (!PostMessageW(job->hwnd, WM_EUI_TEST, 0, reinterpret_cast<LPARAM>(done)))
    {
        delete done;
    }

    g_activeTests--;
    return 0;
}

void Wnd::RunAction(int pageIdx, int actionIdx)
{
    // validate the visible fields first: a check with an empty server name only produces a confusing error
    bool valid = true;
    for (FieldView& fv : pageViews_[static_cast<size_t>(pageIdx)].fields)
    {
        fv.value = FieldValue(fv);
        UpdateProblem(fv);
        if (fv.visible && HasProblem(fv))
        {
            fv.touched = true;
            valid = false;
        }
    }

    ActionView& av = pageViews_[static_cast<size_t>(pageIdx)].actions[static_cast<size_t>(actionIdx)];
    if (!valid)
    {
        av.state = ActionState::Failed;
        av.text = PT(PS_FailArgs);
        InvalidateRect(host_, nullptr, FALSE);
        return;
    }

    auto job = std::make_unique<TestJob>();
    job->hwnd = hwnd_;
    job->page = pageIdx;
    job->action = actionIdx;
    job->gen = ++av.gen;
    job->run = av.def->run;
    job->trustServerCertificate = av.def->trustServerCertificate;
    for (const pages::NamedValue& part : pages::SplitArguments(av.def->arguments))
    {
        job->args.push_back({part.name, pages::ExpandReferences(part.value, [this](const std::wstring& n) { return LiveProp(n); })});
    }

    av.state = ActionState::Running;
    av.text = PT(PS_Testing);
    g_activeTests++;
    HANDLE thread = CreateThread(nullptr, 0, TestThread, job.get(), 0, nullptr);
    if (!thread)
    {
        g_activeTests--;
        av.state = ActionState::Failed;
        av.text = Subst(PT(PS_FailGeneric), L"");
        InvalidateRect(host_, nullptr, FALSE);
        return;
    }

    job.release(); // owned by the thread now
    CloseHandle(thread);
    SetTimer(hwnd_, kSpinTimer, 70, nullptr);
    InvalidateRect(host_, nullptr, FALSE);
}

std::wstring Wnd::CheckText(const std::wstring& run, const pages::CheckResult& r) const
{
    using pages::CheckCode;
    if (r.ok)
    {
        if (run == L"test-http")
        {
            return Subst(PT(PS_OkHttp), std::to_wstring(r.status));
        }

        return PT(run == L"test-path" ? PS_OkPath : run == L"test-sql" ? PS_OkSql : PS_OkPort);
    }

    switch (r.code)
    {
    case CheckCode::BadArguments:
        return PT(PS_FailArgs);
    case CheckCode::Timeout:
        return PT(PS_FailTimeout);
    case CheckCode::NoDriver:
        return PT(PS_FailNoDriver);
    case CheckCode::HttpStatus:
        return Subst(PT(PS_FailHttp), std::to_wstring(r.status));
    case CheckCode::LoginFailed:
        return Subst(PT(PS_FailLogin), r.detail);
    case CheckCode::NotFound:
        return Subst(PT(PS_FailNotFound), r.detail);
    case CheckCode::NotWritable:
        return Subst(PT(PS_FailNotWritable), r.detail);
    case CheckCode::InsecureDriver:
        return Subst(PT(PS_FailInsecure), r.detail);
    default:
        return Subst(PT(PS_FailGeneric), r.detail);
    }
}


// ---- checks (the "checks" section of the YAML)

namespace
{

struct CheckItem
{
    installo_checks::Check check;
    int field = -1;                    // index in the fields of the page, -1 for a top-level check
    bool warning = false;
    std::wstring message;
};

struct CheckJob
{
    HWND hwnd = nullptr;
    unsigned gen = 0;
    std::vector<CheckItem> items;
};

struct CheckDone
{
    unsigned gen = 0;
    bool error = false;
    bool warning = false;
    int field = -1;
    std::wstring message;              // of the first failed error, or of the first warning when there is no error
    int warningField = -1;
};

DWORD WINAPI CheckThread(LPVOID param)
{
    std::unique_ptr<CheckJob> job(static_cast<CheckJob*>(param));
    auto* done = new CheckDone();
    done->gen = job->gen;
    for (const CheckItem& item : job->items)
    {
        const installo_checks::Outcome o = installo_checks::Evaluate(item.check);
        if (o.passed)
        {
            continue;
        }

        const std::wstring message = o.detail.empty() || item.check.kind != installo_checks::Kind::Script ? item.message : o.detail;
        if (!item.warning)
        {
            done->error = true;
            done->warning = false;
            done->field = item.field;
            done->message = message;
            break;
        }

        if (!done->warning)
        {
            done->warning = true;
            done->warningField = item.field;
            done->message = message;
        }
    }

    for (const CheckItem& item : job->items)
    {
        SecureZeroMemory(const_cast<wchar_t*>(item.check.value.data()), item.check.value.size() * sizeof(wchar_t));
    }

    if (!PostMessageW(job->hwnd, WM_EUI_CHECKDONE, 0, reinterpret_cast<LPARAM>(done)))
    {
        delete done;
    }

    g_activeTests--;
    return 0;
}

} // namespace

std::wstring Wnd::CheckWord(int which) const
{
    // 0: busy text of Next, 1: title of the warning, 2: continue anyway (the question)
    static const wchar_t* const en[] = {L"Checking...", L"Check", L"This check found a problem:\n\n%1\n\nContinue anyway?"};
    static const wchar_t* const he[] = {L"בודק...", L"בדיקה", L"הבדיקה מצאה בעיה:\n\n%1\n\nלהמשיך בכל זאת?"};
    return cfg_.hebrew ? he[which] : en[which];
}

bool Wnd::StartChecks()
{
    const bool custom = page_ == Page::Custom && curCustom_ >= 0 && static_cast<size_t>(curCustom_) < pageViews_.size();
    std::wstring screen;
    switch (page_)
    {
    case Page::Welcome: screen = L"welcome"; break;
    case Page::License: screen = L"license"; break;
    case Page::Folder: screen = L"folder"; break;
    case Page::Features: screen = L"features"; break;
    case Page::Ready: screen = L"ready"; break;
    case Page::Custom:
        if (custom)
        {
            screen = cfg_.pageModel.pages[static_cast<size_t>(curCustom_)].id;
        }
        break;
    default: break;
    }

    auto job = std::make_unique<CheckJob>();
    auto prepare = [this](const pages::CheckDef& def, CheckItem& item)
    {
        item.check.kind = def.kind;
        item.check.expect = def.expect;
        item.check.number = def.number;
        item.check.paths = def.paths;
        item.check.text = pages::ExpandReferences(def.text, [this](const std::wstring& n) { return LiveProp(n); });
        item.warning = def.warning;
        item.message = pages::ExpandReferences(def.message, [this](const std::wstring& n) { return LiveProp(n); });
        if (!def.script.empty())
        {
            const auto file = cfg_.imageFiles.find(def.script);
            item.check.script = file != cfg_.imageFiles.end() ? file->second : cfg_.resourcePath + def.script;
            size_t pos = 0;
            while (pos < def.arguments.size())
            {
                while (pos < def.arguments.size() && iswspace(def.arguments[pos])) pos++;
                size_t end = pos;
                while (end < def.arguments.size() && !iswspace(def.arguments[end])) end++;
                if (end > pos)
                {
                    item.check.arguments.push_back(pages::ExpandReferences(def.arguments.substr(pos, end - pos), [this](const std::wstring& n) { return LiveProp(n); }));
                }

                pos = end;
            }
        }
    };

    if (custom)
    {
        PageView& view = pageViews_[static_cast<size_t>(curCustom_)];
        for (size_t i = 0; i < view.fields.size(); i++)
        {
            FieldView& fv = view.fields[i];
            if (!fv.visible || HasProblem(fv))
            {
                continue;
            }

            for (const pages::CheckDef& def : fv.def->checks)
            {
                if (!def.when.empty() && !When(def.when))
                {
                    continue;
                }

                CheckItem item;
                item.field = static_cast<int>(i);
                prepare(def, item);
                item.check.value = fv.value;
                job->items.push_back(std::move(item));
            }
        }
    }

    for (const pages::CheckDef& def : cfg_.pageModel.checks)
    {
        if (def.on != screen || (!def.when.empty() && !When(def.when)))
        {
            continue;
        }

        CheckItem item;
        prepare(def, item);
        item.check.value = pages::ExpandReferences(def.value, [this](const std::wstring& n) { return LiveProp(n); });
        job->items.push_back(std::move(item));
    }

    if (job->items.empty())
    {
        return false;
    }

    job->hwnd = hwnd_;
    job->gen = ++checkGen_;
    g_activeTests++;
    HANDLE thread = CreateThread(nullptr, 0, CheckThread, job.get(), 0, nullptr);
    if (!thread)
    {
        g_activeTests--;
        return false; // cannot check: the install start checks again
    }

    job.release();
    CloseHandle(thread);
    checking_ = true;
    wchar_t old[64] = {};
    GetWindowTextW(Ctl(ID_NEXT), old, 64);
    checkNextText_ = old;
    SetWindowTextW(Ctl(ID_NEXT), CheckWord(0).c_str());
    EnableWindow(Ctl(ID_NEXT), FALSE);
    EnableWindow(Ctl(ID_BACK), FALSE);
    InvalidateRect(hwnd_, nullptr, FALSE);
    return true;
}

void Wnd::OnChecksDone(LPARAM lp)
{
    std::unique_ptr<CheckDone> done(reinterpret_cast<CheckDone*>(lp));
    if (!checking_ || done->gen != checkGen_)
    {
        return;
    }

    checking_ = false;
    SetWindowTextW(Ctl(ID_NEXT), checkNextText_.c_str());
    EnableWindow(Ctl(ID_BACK), footBack_ ? TRUE : FALSE);
    UpdateNextEnabled();
    InvalidateRect(hwnd_, nullptr, FALSE);
    const bool custom = page_ == Page::Custom && curCustom_ >= 0 && static_cast<size_t>(curCustom_) < pageViews_.size();
    if (done->error)
    {
        if (done->field >= 0 && custom)
        {
            FieldView& fv = pageViews_[static_cast<size_t>(curCustom_)].fields[static_cast<size_t>(done->field)];
            fv.checkText = done->message;
            fv.touched = true;
            InvalidateRect(host_, nullptr, FALSE);
            if (fv.main)
            {
                SetFocus(fv.main);
                EnsureVisible(fv.main);
            }

            RefreshCustom(false);
        }
        else
        {
            MessageBoxW(hwnd_, done->message.c_str(), ProductTitle().c_str(), MB_OK | MB_ICONWARNING | MB_SETFOREGROUND | (rtl_ ? (MB_RTLREADING | MB_RIGHT) : 0));
        }

        return;
    }

    if (done->warning)
    {
        const std::wstring text = Subst(CheckWord(2).c_str(), done->message);
        const int answer = MessageBoxW(hwnd_, text.c_str(), ProductTitle().c_str(), MB_YESNO | MB_DEFBUTTON2 | MB_ICONWARNING | MB_SETFOREGROUND | (rtl_ ? (MB_RTLREADING | MB_RIGHT) : 0));
        if (answer != IDYES)
        {
            return;
        }
    }

    checksCleared_ = true;
    OnNext();
}

void Wnd::OnTestDone(LPARAM lp)
{
    std::unique_ptr<TestDone> done(reinterpret_cast<TestDone*>(lp));
    if (static_cast<size_t>(done->page) >= pageViews_.size() || static_cast<size_t>(done->action) >= pageViews_[static_cast<size_t>(done->page)].actions.size())
    {
        return;
    }

    ActionView& av = pageViews_[static_cast<size_t>(done->page)].actions[static_cast<size_t>(done->action)];
    if (av.gen == done->gen && av.state == ActionState::Running)
    {
        av.state = done->result.ok ? ActionState::Ok : ActionState::Failed;
        av.text = CheckText(done->run, done->result);
    }

    bool running = false;
    for (const PageView& v : pageViews_)
    {
        for (const ActionView& a : v.actions)
        {
            running = running || a.state == ActionState::Running;
        }
    }

    if (!running)
    {
        KillTimer(hwnd_, kSpinTimer);
    }

    InvalidateRect(host_, nullptr, FALSE);
}

// ---- painting

void Wnd::PaintHost(HWND hostWnd)
{
    PAINTSTRUCT ps;
    HDC hdc = BeginPaint(hostWnd, &ps);
    RECT rc;
    GetClientRect(hostWnd, &rc);
    const int w = rc.right - rc.left, h = rc.bottom - rc.top;
    if (w > 0 && h > 0 && CreateDevice())
    {
        HDC mem = CreateCompatibleDC(hdc);
        BITMAPINFO bi{};
        bi.bmiHeader.biSize = sizeof(bi.bmiHeader);
        bi.bmiHeader.biWidth = w;
        bi.bmiHeader.biHeight = -h;
        bi.bmiHeader.biPlanes = 1;
        bi.bmiHeader.biBitCount = 32;
        bi.bmiHeader.biCompression = BI_RGB;
        void* bits = nullptr;
        HBITMAP bmp = CreateDIBSection(mem, &bi, DIB_RGB_COLORS, &bits, nullptr, 0);
        if (bmp)
        {
            HGDIOBJ old = SelectObject(mem, bmp);
            rt_->BindDC(mem, &rc);
            rt_->BeginDraw();
            rt_->SetTransform(D2D1::Matrix3x2F::Identity());
            rt_->Clear(HostBg());
            rt_->SetTransform(D2D1::Matrix3x2F::Translation(-S(rtl_ ? kW - hostX_ - hostW_ + sbW_ : hostX_), -S(hostY_)));
            DrawCustom();
            rt_->SetTransform(D2D1::Matrix3x2F::Identity());
            if (rt_->EndDraw() == D2DERR_RECREATE_TARGET)
            {
                ReleaseDevice();
            }

            SetLayout(hdc, 0);
            BitBlt(hdc, 0, 0, w, h, mem, 0, 0, SRCCOPY);
            SelectObject(mem, old);
            DeleteObject(bmp);
        }

        DeleteDC(mem);
    }

    EndPaint(hostWnd, &ps);
}

void Wnd::DrawSpinner(float x, float y)
{
    const D2D1_RECT_F r = Mir(x, y, 18.0f, 18.0f);
    const float cx = (r.left + r.right) / 2.0f, cy = (r.top + r.bottom) / 2.0f, rad = S(7.0f);
    for (int i = 0; i < 8; i++)
    {
        const float angle = (static_cast<float>(i) + static_cast<float>(spin_ % 8)) * 0.785398f;
        D2D1_COLOR_F c = pal_.accent;
        c.a = 0.15f + 0.85f * static_cast<float>(i) / 7.0f;
        brush_->SetColor(c);
        rt_->FillEllipse(D2D1::Ellipse(D2D1::Point2F(cx + rad * std::cos(angle), cy + rad * std::sin(angle)), S(1.9f), S(1.9f)), brush_.Get());
    }
}

void Wnd::DrawCustom()
{
    if (curCustom_ < 0 || static_cast<size_t>(curCustom_) >= pageViews_.size())
    {
        return;
    }

    const PageView& view = pageViews_[static_cast<size_t>(curCustom_)];
    if (view.blocks)
    {
        DrawBlocks(view);
        return;
    }

    const float top = hostY_ - scrollY_; // main DIP of host local y = 0
    const float left = hostX_;
    for (const FieldView& fv : view.fields)
    {
        if (!fv.visible)
        {
            continue;
        }

        const pages::Field& field = *fv.def;
        const float y = top + fv.y;
        const bool radios = field.type == pages::FieldType::Choice && field.options.size() <= 4;
        if (field.type != pages::FieldType::Checkbox)
        {
            const std::wstring label = ExpandText(field.label) + (field.required ? L" *" : L"");
            Text(label, left + kPadX, y, kLabelW, radios ? kRadioH : kCtlH, 13.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.text, false, true, true);
        }

        const bool edit = field.type != pages::FieldType::Checkbox && field.type != pages::FieldType::Choice;
        const bool showError = fv.touched && HasProblem(fv);
        if (edit)
        {
            float frameW = kInputW;
            if (field.type == pages::FieldType::Path)
            {
                frameW -= kSideBtnW + 8.0f;
            }
            else if (field.type == pages::FieldType::Password)
            {
                frameW -= kRevealW + 8.0f;
            }

            const bool focus = GetFocus() == fv.main;
            FillR(left + kInputX, y, frameW, FieldEditH(field), pal_.field, 6.0f);
            StrokeR(left + kInputX, y, frameW, FieldEditH(field), showError ? pal_.error : focus ? pal_.accent : pal_.ctrlBorder, 6.0f, focus || showError ? 2.0f : 1.0f);
        }

        const float msgY = y + fv.h + 2.0f;
        if (showError)
        {
            Text(ProblemText(fv), left + kInputX, msgY, kInputW, kMsgH, 12.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.error, false, false);
        }
        else if (!field.hint.empty())
        {
            Text(ExpandText(field.hint), left + kInputX, msgY, kInputW, kMsgH, 12.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.textDim, false, false);
        }
    }

    for (const ActionView& av : view.actions)
    {
        const float y = top + av.y;
        const float sx = left + kInputX + 172.0f + 12.0f;
        if (av.state == ActionState::Running)
        {
            DrawSpinner(sx, y + 7.0f);
            Text(av.text, sx + 26.0f, y, kInputW - 172.0f - 12.0f - 26.0f, kCtlH, 12.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.textDim, false, true, true);
        }
        else if (av.state != ActionState::Idle)
        {
            DrawStatusIcon(sx, y + 7.0f, 18.0f, av.state == ActionState::Ok);
            Text(av.text, sx + 26.0f, y, kInputW - 172.0f - 12.0f - 26.0f, kCtlH, 12.0f, DWRITE_FONT_WEIGHT_NORMAL, av.state == ActionState::Ok ? pal_.text : pal_.error,
                 false, true, true);
        }
    }
}

// ---------------------------------------------------------------- block layouts
//
// A custom page with blocks and a standard screen with its own blocks share this code. The blocks are laid out top to
// bottom by pages::LayoutBlocks (PagesLogic.cpp) inside the page host; this part supplies the heights of the leaf blocks and
// then puts the controls where the layout says. Text and links are owner drawn child windows (so screen readers see their
// text and links can take the focus); frames, field labels, images and the folder and progress parts are painted by the host.

constexpr float kBlockTop = 12.0f;      // space above the first block (host local DIPs)
constexpr float kBlockW = 540.0f;       // width of the content (host width minus margins and the scroll bar)
constexpr float kBlockLabelH = 20.0f;   // label above a field
constexpr float kActionW = 172.0f;
constexpr float kLicenseBoxH = 240.0f;   // 236 box plus 4: the checkbox sits 12 below the box like the built in screen
constexpr float kFolderPickerH = 72.0f;
constexpr float kProgressBarH = 44.0f;
constexpr float kMaintBtnH = 84.0f;
constexpr float kFeatureListH = 236.0f;      // the checkbox tree of the features screen
constexpr float kFeatureRowH = 34.0f;        // a feature row without a description
constexpr float kFeatureRowDescH = 54.0f;    // a feature row with a description
constexpr float kFeatureIndent = 22.0f;      // indent of each nesting level
constexpr float kFeatureBox = 18.0f;         // checkbox size

bool Wnd::CurrentScreen(pages::ScreenId& id) const
{
    switch (page_)
    {
    case Page::Welcome: id = pages::ScreenId::Welcome; return true;
    case Page::License: id = pages::ScreenId::License; return true;
    case Page::Folder: id = pages::ScreenId::Folder; return true;
    case Page::Ready: id = pages::ScreenId::Ready; return true;
    case Page::Features: id = pages::ScreenId::Features; return true;
    case Page::Maint: id = pages::ScreenId::Maint; return true;
    case Page::Progress: id = pages::ScreenId::Progress; return true;
    case Page::Finish:
        id = finishResult_ == Result::Failed ? pages::ScreenId::Fail : finishResult_ == Result::Cancelled ? pages::ScreenId::Cancel : pages::ScreenId::Finish;
        return true;
    default:
        return false;
    }
}

int Wnd::ViewForPage() const
{
    if (page_ == Page::Custom)
    {
        return idx_ < seqCustom_.size() ? seqCustom_[idx_] : -1;
    }

    pages::ScreenId id;
    return CurrentScreen(id) ? screenView_[static_cast<size_t>(id)] : -1;
}

bool Wnd::BlockScreenActive() const
{
    return host_ != nullptr && page_ != Page::Custom && ViewForPage() >= 0;
}

bool Wnd::ViewShown(size_t viewIdx) const
{
    if (viewIdx < cfg_.pageModel.pages.size())
    {
        return PageVisible(static_cast<int>(viewIdx));
    }

    if (viewIdx >= pageViews_.size())
    {
        return false;
    }

    // a standard screen counts when the wizard goes through it and the project does not hide it
    Page page;
    switch (static_cast<pages::ScreenId>(pageViews_[viewIdx].screen))
    {
    case pages::ScreenId::Welcome: page = Page::Welcome; break;
    case pages::ScreenId::License: page = Page::License; break;
    case pages::ScreenId::Folder: page = Page::Folder; break;
    case pages::ScreenId::Ready: page = Page::Ready; break;
    case pages::ScreenId::Features: page = Page::Features; break;
    case pages::ScreenId::Maint: page = Page::Maint; break;
    default: return false;
    }

    for (size_t i = 0; i < seq_.size() && i < seqCustom_.size(); i++)
    {
        if (seq_[i] == page && seqCustom_[i] < 0)
        {
            return SeqVisible(i);
        }
    }

    return false;
}

std::wstring Wnd::ExpandText(const std::wstring& text) const
{
    return pages::ExpandReferences(text, [this](const std::wstring& name) -> std::wstring
    {
        if (name == L"ProductName")
        {
            return cfg_.productName;
        }

        if (name == L"ProductVersion")
        {
            return cfg_.productVersion;
        }

        if (name == L"INSTALLDIR" && !dir_.empty())
        {
            return dir_; // the folder as it is on the folder page (a resolved path), also after the user changed it
        }

        std::wstring value = LiveProp(name);
        if (value.empty() && FolderPropertyValue(name, value))
        {
            value.push_back(L'\\'); // a standard folder the session has not costed yet: the path, never the bracket text
        }

        return value;
    });
}

std::wstring Wnd::TitleFor(pages::ScreenId id, const std::wstring& builtin) const
{
    const pages::ScreenDef* def = cfg_.pageModel.Screen(id);
    return def && def->hasTitle ? ExpandText(def->title) : builtin;
}

std::wstring Wnd::SubFor(pages::ScreenId id, const std::wstring& builtin) const
{
    const pages::ScreenDef* def = cfg_.pageModel.Screen(id);
    return def && def->hasDescription ? ExpandText(def->description) : builtin;
}

void Wnd::InvalidateAll()
{
    InvalidateRect(hwnd_, nullptr, FALSE);
    if (host_)
    {
        InvalidateRect(host_, nullptr, FALSE);
    }
}

float Wnd::MeasureText(const std::wstring& text, float size, DWRITE_FONT_WEIGHT weight, float width, bool italic) const
{
    if (!dw_ || text.empty())
    {
        return 0.0f;
    }

    ComPtr<IDWriteTextFormat> fmt;
    if (FAILED(dw_->CreateTextFormat(family_.c_str(), nullptr, weight, italic ? DWRITE_FONT_STYLE_ITALIC : DWRITE_FONT_STYLE_NORMAL, DWRITE_FONT_STRETCH_NORMAL, S(size), L"", &fmt)))
    {
        return 0.0f;
    }

    fmt->SetWordWrapping(DWRITE_WORD_WRAPPING_WRAP);
    ComPtr<IDWriteTextLayout> layout;
    if (FAILED(dw_->CreateTextLayout(text.c_str(), static_cast<UINT32>(text.size()), fmt.Get(), S(std::max(width, 1.0f)), 10000.0f, &layout)))
    {
        return 0.0f;
    }

    DWRITE_TEXT_METRICS m{};
    layout->GetMetrics(&m);
    return std::ceil(m.height / scale_);
}

// ---- appearance (pages.json version 4)

D2D1_COLOR_F Wnd::WarningColor() const
{
    return pal_.highContrast ? pal_.text : pal_.dark ? Rgb(0xFFC83D) : Rgb(0x9D5D00);
}

D2D1_COLOR_F Wnd::ResolveColor(const pages::ColorSpec& c, const D2D1_COLOR_F& fallback) const
{
    if (pal_.highContrast)
    {
        return fallback; // a high contrast theme keeps its own colors
    }

    switch (c.kind)
    {
    case pages::ColorSpec::Kind::Rgb:
        return Rgb(c.rgb);
    case pages::ColorSpec::Kind::Theme:
        switch (c.theme)
        {
        case pages::ThemeColor::Accent: return pal_.accent;
        case pages::ThemeColor::Text: return pal_.text;
        case pages::ThemeColor::Dim: return pal_.textDim;
        case pages::ThemeColor::Success: return pal_.success;
        case pages::ThemeColor::Warning: return WarningColor();
        case pages::ThemeColor::Danger: return pal_.error;
        }

        return fallback;
    default:
        return fallback;
    }
}

Wnd::TextLook Wnd::LookOf(const pages::Appearance& a, float defSize, DWRITE_FONT_WEIGHT defWeight, const D2D1_COLOR_F& defColor) const
{
    TextLook look;
    look.size = pages::TextSizeDip(a, defSize);
    const int defW = defWeight >= DWRITE_FONT_WEIGHT_BOLD ? 2 : defWeight >= DWRITE_FONT_WEIGHT_SEMI_BOLD ? 1 : 0;
    const int w = pages::TextWeight(a, defW);
    look.weight = w == 0 ? DWRITE_FONT_WEIGHT_NORMAL : w == 1 ? DWRITE_FONT_WEIGHT_SEMI_BOLD : DWRITE_FONT_WEIGHT_BOLD;
    look.italic = a.italic == 1;
    look.underline = a.underline == 1;
    look.color = ResolveColor(a.color, defColor);
    look.align = a.align >= 0 ? a.align : 0;
    return look;
}

Wnd::TextLook Wnd::BlockLook(const pages::Block& b) const
{
    float size = 14.0f;
    DWRITE_FONT_WEIGHT weight = DWRITE_FONT_WEIGHT_NORMAL;
    D2D1_COLOR_F color = pal_.text;
    bool display = false, underline = false;
    switch (b.kind)
    {
    case pages::BlockKind::Text:
        size = b.style == pages::TextStyle::Heading ? 18.0f : b.style == pages::TextStyle::Note ? 12.0f : 14.0f;
        weight = b.style == pages::TextStyle::Heading ? DWRITE_FONT_WEIGHT_SEMI_BOLD : DWRITE_FONT_WEIGHT_NORMAL;
        color = b.style == pages::TextStyle::Note ? pal_.textDim : pal_.text;
        break;
    case pages::BlockKind::Link:
        color = pal_.highContrast ? pal_.text : pal_.accent;
        underline = true;
        break;
    case pages::BlockKind::Group:
        weight = DWRITE_FONT_WEIGHT_SEMI_BOLD;
        break;
    case pages::BlockKind::Field:
        size = 13.0f;
        break;
    case pages::BlockKind::Part:
        switch (b.part)
        {
        case pages::PartKind::Title: size = 28.0f; weight = DWRITE_FONT_WEIGHT_SEMI_BOLD; display = true; break;
        case pages::PartKind::Subtitle: size = 15.0f; break;
        case pages::PartKind::Hint: size = 13.0f; color = pal_.textDim; break;
        case pages::PartKind::ProgressStatus: size = 16.0f; weight = DWRITE_FONT_WEIGHT_SEMI_BOLD; break;
        default: break;
        }

        break;
    default:
        break;
    }

    TextLook look = LookOf(b.appearance, size, weight, color);
    look.display = display;
    if (underline)
    {
        look.underline = b.appearance.underline != 0;
    }

    return look;
}

ComPtr<IDWriteTextLayout> Wnd::MakeLayout(const std::wstring& text, const TextLook& look, float widthPx, float heightPx, bool wrap) const
{
    ComPtr<IDWriteTextLayout> layout;
    if (!dw_)
    {
        return layout;
    }

    const std::wstring clean = rtl_ ? pages::IsolateLtr(text) : text; // paths, addresses and versions keep their own order inside right to left text
    ComPtr<IDWriteTextFormat> fmt;
    if (FAILED(dw_->CreateTextFormat(look.display ? familyDisplay_.c_str() : family_.c_str(), nullptr, look.weight,
                                     look.italic ? DWRITE_FONT_STYLE_ITALIC : DWRITE_FONT_STYLE_NORMAL, DWRITE_FONT_STRETCH_NORMAL, S(look.size), L"", &fmt)))
    {
        return layout;
    }

    SetTextDirection(fmt.Get(), rtl_, clean, false);
    if (look.align == 1)
    {
        fmt->SetTextAlignment(DWRITE_TEXT_ALIGNMENT_CENTER);
    }
    else if (look.align == 2)
    {
        // "end" is the side away from where the reading starts
        fmt->SetTextAlignment(fmt->GetTextAlignment() == DWRITE_TEXT_ALIGNMENT_LEADING ? DWRITE_TEXT_ALIGNMENT_TRAILING : DWRITE_TEXT_ALIGNMENT_LEADING);
    }

    fmt->SetWordWrapping(wrap ? DWRITE_WORD_WRAPPING_WRAP : DWRITE_WORD_WRAPPING_NO_WRAP);
    if (FAILED(dw_->CreateTextLayout(clean.c_str(), static_cast<UINT32>(clean.size()), fmt.Get(), std::max(widthPx, 1.0f), std::max(heightPx, 1.0f), &layout)))
    {
        layout.Reset();
        return layout;
    }

    if (look.underline && !clean.empty())
    {
        layout->SetUnderline(TRUE, DWRITE_TEXT_RANGE{0, static_cast<UINT32>(clean.size())});
    }

    return layout;
}

float Wnd::MeasureLook(const std::wstring& text, const TextLook& look, float width) const
{
    if (text.empty())
    {
        return 0.0f;
    }

    const ComPtr<IDWriteTextLayout> layout = MakeLayout(text, look, S(std::max(width, 1.0f)), 10000.0f, true);
    if (!layout)
    {
        return 0.0f;
    }

    DWRITE_TEXT_METRICS m{};
    layout->GetMetrics(&m);
    return std::ceil(m.height / scale_);
}

float Wnd::MeasureWidth(const std::wstring& text, const TextLook& look) const
{
    if (text.empty())
    {
        return 0.0f;
    }

    const ComPtr<IDWriteTextLayout> layout = MakeLayout(text, look, 10000.0f, 10000.0f, false);
    if (!layout)
    {
        return 0.0f;
    }

    DWRITE_TEXT_METRICS m{};
    layout->GetMetrics(&m);
    return std::ceil(m.widthIncludingTrailingWhitespace / scale_);
}

float Wnd::StyledText(const std::wstring& text, float x, float y, float w, float h, const TextLook& look, bool wrap)
{
    if (!brush_ || text.empty())
    {
        return 0.0f;
    }

    const D2D1_RECT_F r = Mir(x, y, w, h);
    const ComPtr<IDWriteTextLayout> layout = MakeLayout(text, look, r.right - r.left, r.bottom - r.top, wrap);
    if (!layout)
    {
        return 0.0f;
    }

    brush_->SetColor(look.color);
    rt_->DrawTextLayout(D2D1::Point2F(r.left, r.top), layout.Get(), brush_.Get(), D2D1_DRAW_TEXT_OPTIONS_CLIP);
    DWRITE_TEXT_METRICS m{};
    layout->GetMetrics(&m);
    return m.height / scale_;
}

/// The color a block sits on: the nearest group around it that paints a background, else the host.
D2D1_COLOR_F Wnd::SurfaceBehind(const pages::Block& b) const
{
    const auto it = surface_.find(&b);
    return it == surface_.end() ? HostBg() : ResolveColor(it->second->appearance.background, HostBg());
}

D2D1_COLOR_F Wnd::SurfaceOf(const pages::Block& b) const
{
    const bool paints = b.kind == pages::BlockKind::Text || b.kind == pages::BlockKind::Link || b.kind == pages::BlockKind::Group;
    return paints && b.appearance.background.Set() ? ResolveColor(b.appearance.background, SurfaceBehind(b)) : SurfaceBehind(b);
}

D2D1_COLOR_F Wnd::ToneColor(pages::CalloutTone tone) const
{
    switch (tone)
    {
    case pages::CalloutTone::Success: return pal_.success;
    case pages::CalloutTone::Warning: return WarningColor();
    case pages::CalloutTone::Error: return pal_.error;
    default: return pal_.accent;
    }
}

/// A filled circle with a check (success), a cross (error), an exclamation mark (warning) or an "i" (info): the status icon of the
/// finish screen for the first two, the same drawing for the others.
void Wnd::DrawToneIcon(float x, float y, float size, pages::CalloutTone tone)
{
    if (tone == pages::CalloutTone::Success || tone == pages::CalloutTone::Error)
    {
        DrawStatusIcon(x, y, size, tone == pages::CalloutTone::Success);
        return;
    }

    const D2D1_RECT_F r = Mir(x, y, size, size);
    const float cx = (r.left + r.right) / 2.0f, cy = (r.top + r.bottom) / 2.0f, rad = (r.right - r.left) / 2.0f;
    brush_->SetColor(ToneColor(tone));
    rt_->FillEllipse(D2D1::Ellipse(D2D1::Point2F(cx, cy), rad, rad), brush_.Get());
    brush_->SetColor(pal_.dark && !pal_.highContrast ? Rgb(0x101010) : Rgb(0xFFFFFF));
    const float sw = S(2.4f);
    const auto pt = [&](float fx, float fy) { return D2D1::Point2F(r.left + (r.right - r.left) * fx, r.top + (r.bottom - r.top) * fy); };
    const bool info = tone == pages::CalloutTone::Info;
    const float dotY = info ? 0.29f : 0.74f;
    rt_->FillEllipse(D2D1::Ellipse(pt(0.5f, dotY), sw * 0.62f, sw * 0.62f), brush_.Get());
    rt_->DrawLine(info ? pt(0.5f, 0.45f) : pt(0.5f, 0.26f), info ? pt(0.5f, 0.76f) : pt(0.5f, 0.56f), brush_.Get(), sw);
}

float Wnd::CalloutHeight(const pages::Block& b, float width) const
{
    const float textW = std::max(1.0f, width - pages::kCalloutIconW - pages::kCalloutIconGap);
    const TextLook body = LookOf(b.appearance, 14.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.text);
    float h = 0.0f;
    if (!b.title.empty())
    {
        TextLook title = body;
        title.weight = body.weight == DWRITE_FONT_WEIGHT_NORMAL ? DWRITE_FONT_WEIGHT_SEMI_BOLD : body.weight;
        h += MeasureLook(ExpandText(b.title), title, textW) + 2.0f;
    }

    h += MeasureLook(ExpandText(b.text), body, textW);
    return std::max(pages::kCalloutIconW, h);
}

namespace
{

std::wstring ListMarkerText(pages::ListMarker marker, size_t index)
{
    switch (marker)
    {
    case pages::ListMarker::Number: return std::to_wstring(index + 1) + L".";
    case pages::ListMarker::Check: return L"\x2713";
    default: return L"\x2022";
    }
}

} // namespace

float Wnd::ListMarkerWidth(const pages::Block& b, const TextLook& look) const
{
    return std::max(pages::kListMarkerW, b.marker == pages::ListMarker::Number ? MeasureWidth(ListMarkerText(b.marker, 99) + L"0", look) + 6.0f : 0.0f);
}

float Wnd::ListHeight(const pages::Block& b, float width) const
{
    const TextLook look = LookOf(b.appearance, 14.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.text);
    const float markerW = ListMarkerWidth(b, look);
    float h = 0.0f;
    for (size_t i = 0; i < b.items.size(); i++)
    {
        h += (i > 0 ? pages::kListItemGap : 0.0f) + std::max(MeasureLook(ExpandText(b.items[i]), look, std::max(1.0f, width - markerW)), MeasureLook(L"Ag", look, 1000.0f));
    }

    return h;
}

float Wnd::ButtonHeight(const pages::Block& b) const
{
    const TextLook look = BlockLook(b);
    const float padV = b.appearance.padding >= 0 ? static_cast<float>(b.appearance.padding) : 6.0f;
    return std::max(kCtlH, MeasureLook(L"Ag", look, 1000.0f) + 2.0f * padV);
}

float Wnd::ButtonWidth(const pages::Block& b, float avail) const
{
    if (b.appearance.width > 0)
    {
        return avail;
    }

    const float padH = b.appearance.padding >= 0 ? static_cast<float>(b.appearance.padding) + 8.0f : 20.0f;
    return std::min(avail, std::max(88.0f, MeasureWidth(ExpandText(b.text), BlockLook(b)) + 2.0f * padH));
}

float Wnd::FieldLabelHeight(const pages::Block& b, float width) const
{
    if (!b.appearance.present)
    {
        return kBlockLabelH;
    }

    return std::max(kBlockLabelH, MeasureLook(ExpandText(b.field.label) + (b.field.required ? L" *" : L""), BlockLook(b), width) + 4.0f);
}

void Wnd::EnableBlockButtons(bool on)
{
    for (const auto& entry : ctlInfo_)
    {
        if (entry.second.button && host_)
        {
            if (HWND c = GetDlgItem(host_, entry.first))
            {
                EnableWindow(c, on ? TRUE : FALSE);
            }
        }
    }
}

bool Wnd::ShownBlock(const pages::Block& b) const
{
    return When(b.when) && (b.kind != pages::BlockKind::Field || When(b.field.when));
}

std::wstring Wnd::PartText(pages::PartKind part) const
{
    const auto ex = [&](Str s) { return Expand(Tr(s), cfg_.productName, cfg_.productVersion, cfg_.oldVersion, dir_); };
    switch (part)
    {
    case pages::PartKind::UpgradeNotice:
        return cfg_.oldVersionKnown ? ex(Str::UpgradeText) : std::wstring();
    case pages::PartKind::DiskSpace:
    {
        // on the features screen: the space the selected features need (from the file sizes in pages.json), then the free space
        std::wstring need;
        if (page_ == Page::Features && featureTree_.SelectedSize() > 0)
        {
            need = Subst(PT(PS_FeatureSpace), pages::FormatSize(featureTree_.SelectedSize()));
        }

        // only a drive letter path is asked (a typed network path could block the window)
        ULARGE_INTEGER freeBytes{};
        if (dir_.size() < 3 || !iswalpha(dir_[0]) || dir_[1] != L':' || (dir_[2] != L'\\' && dir_[2] != L'/')
            || !GetDiskFreeSpaceExW(dir_.substr(0, 3).c_str(), &freeBytes, nullptr, nullptr))
        {
            return need;
        }

        const double mb = static_cast<double>(freeBytes.QuadPart) / (1024.0 * 1024.0);
        wchar_t amount[32] = {};
        if (mb >= 1024.0)
        {
            swprintf(amount, 32, L"%.1f GB", mb / 1024.0);
        }
        else
        {
            swprintf(amount, 32, L"%.0f MB", mb);
        }

        const std::wstring free = Subst(PT(PS_DiskFree), amount);
        return need.empty() ? free : need + L"    " + free;
    }
    case pages::PartKind::Summary:
    {
        std::wstring s = std::wstring(Tr(Str::ReadyProduct)) + L": " + cfg_.productName + L" " + cfg_.productVersion;
        if (action_ == Action::Install)
        {
            s += L"\n" + std::wstring(Tr(Str::ReadyFolder)) + L": " + dir_;
        }

        if (cfg_.needsElevation)
        {
            s += L"\n" + std::wstring(Tr(Str::ReadyAdmin));
        }

        return s;
    }
    case pages::PartKind::ProgressStatus:
    {
        std::wstring title, detail;
        bool rolling = false;
        {
            std::lock_guard<std::mutex> g(State().lock);
            title = State().actionTitle;
            detail = State().actionDetail;
            rolling = State().rollingBack;
        }

        if (cancelling_ || rolling)
        {
            title = Tr(Str::ProgressCancelling);
            detail.clear();
        }
        else if (title.empty())
        {
            title = Tr(Str::ProgressPrepare);
        }

        return detail.empty() ? title : title + L"\n" + detail;
    }
    case pages::PartKind::ResultMessage:
    {
        bool reboot = false;
        {
            std::lock_guard<std::mutex> g(State().lock);
            reboot = State().rebootNeeded;
        }

        // the subtitle already says what happened; this part adds only the restart note
        return finishResult_ == Result::Success && reboot ? std::wstring(Tr(Str::DoneReboot)) : std::wstring();
    }
    case pages::PartKind::ErrorDetails:
    {
        std::lock_guard<std::mutex> g(State().lock);
        return State().failText.empty() ? std::wstring(Tr(Str::FailNoDetail)) : State().failText;
    }
    default:
        return L"";
    }
}

float Wnd::PartHeight(const pages::Block& b, float width) const
{
    const pages::PartKind part = b.part;
    const pages::Appearance& app = b.appearance;
    switch (part)
    {
    case pages::PartKind::LicenseText: return kLicenseBoxH;
    case pages::PartKind::LicenseAccept: return kCtlH;
    case pages::PartKind::FolderPicker: return kFolderPickerH + (dirCheck_ == PathCheck::Ok ? 0.0f : 22.0f);
    case pages::PartKind::ProgressBar: return kProgressBarH;
    case pages::PartKind::ProgressStatus:
        // the title line grows with a larger appearance size (30 is its height at the default 16)
        return 78.0f + (app.size > 0.0f ? std::max(0.0f, MeasureLook(L"Ag", BlockLook(b), 1000.0f) + 6.0f - 30.0f) : 0.0f);
    case pages::PartKind::ErrorDetails: return 280.0f;
    case pages::PartKind::UpgradeNotice:
    {
        // the welcome hero already shows the upgrade text; the part adds it only when the project replaced that text
        const pages::ScreenDef* def = cfg_.pageModel.Screen(pages::ScreenId::Welcome);
        return cfg_.oldVersionKnown && def && def->hasDescription ? MeasureLook(PartText(part), BlockLook(b), width) : 0.0f;
    }
    case pages::PartKind::Summary:
    {
        float h = 20.0f + MeasureText(cfg_.productName + L" " + cfg_.productVersion, 15.0f, DWRITE_FONT_WEIGHT_SEMI_BOLD, width) + 16.0f;
        if (action_ == Action::Install)
        {
            h += 20.0f + MeasureText(dir_, 15.0f, DWRITE_FONT_WEIGHT_NORMAL, width) + 16.0f;
        }

        return cfg_.needsElevation ? h + MeasureText(Tr(Str::ReadyAdmin), 13.0f, DWRITE_FONT_WEIGHT_NORMAL, width) : h - 16.0f;
    }
    case pages::PartKind::ResultMessage:
        return PartText(part).empty() ? 0.0f : app.present ? std::max(32.0f, MeasureLook(PartText(part), BlockLook(b), width) + 4.0f) : 32.0f;
    case pages::PartKind::MaintenanceOptions: return 2.0f * kMaintBtnH + 12.0f;
    case pages::PartKind::LogLink: return 0.0f; // the copy button of the failed screen is in the footer
    case pages::PartKind::FeatureList: return kFeatureListH;
    // the welcome hero: each part carries the space the built in hero leaves under it on top of the 8 between blocks (logo 28, title 12, subtitle 12, hint 16)
    case pages::PartKind::Logo: return 72.0f + 20.0f;
    case pages::PartKind::Title:
    {
        const float h = MeasureLook(HeroText(part), BlockLook(b), width);
        return h > 0.0f ? h + 4.0f : 0.0f;
    }
    case pages::PartKind::Subtitle:
    {
        const float h = MeasureLook(HeroText(part), BlockLook(b), width);
        return h > 0.0f ? h + 4.0f : 0.0f;
    }
    case pages::PartKind::Hint:
    {
        const float h = MeasureLook(HeroText(part), BlockLook(b), width);
        return h > 0.0f ? h + 8.0f : 0.0f;
    }
    case pages::PartKind::LaunchApp: return LaunchOffered() ? kCtlH : 0.0f; // only when ui.launchAfterInstall is set and the install succeeded
    default:
        return MeasureText(PartText(part), part == pages::PartKind::DiskSpace ? 12.0f : 14.0f, DWRITE_FONT_WEIGHT_NORMAL, width);
    }
}

Wnd::ImageEntry* Wnd::ImageFor(const std::wstring& name)
{
    ImageEntry& e = images_[name];
    if (!e.tried)
    {
        e.tried = true;
        // a resource name is a plain file name inside the resource folder
        bool plain = !name.empty() && name.size() < 64;
        for (const wchar_t c : name)
        {
            plain = plain && (iswalnum(c) || c == L'_' || c == L'-' || c == L'.');
        }

        if (plain && name.find(L"..") == std::wstring::npos)
        {
            const auto file = cfg_.imageFiles.find(name);
            e.source = LoadPng(file != cfg_.imageFiles.end() ? file->second : cfg_.resourcePath + name);
            if (!e.source && name.find(L'.') == std::wstring::npos)
            {
                e.source = LoadPng(cfg_.resourcePath + name + L".png");
            }
        }

        UINT w = 0, h = 0;
        if (e.source && SUCCEEDED(e.source->GetSize(&w, &h)) && w > 0 && h > 0)
        {
            e.w = static_cast<float>(w);
            e.h = static_cast<float>(h);
        }
        else
        {
            e.source.Reset();
        }
    }

    if (!e.source)
    {
        return nullptr;
    }

    if (!e.bitmap && rt_)
    {
        rt_->CreateBitmapFromWicBitmap(e.source.Get(), nullptr, &e.bitmap);
    }

    return &e;
}

namespace
{

/// True when a field can show a line under it: its hint or a validation message (the line is reserved so that a message never moves the
/// blocks below). A field that can show neither (a plain checkbox, an optional text or choice) has no such line, so the gap under it is
/// the same 8 DIPs as under any other block.
bool FieldHasMessageLine(const pages::Field& field)
{
    switch (field.type)
    {
    case pages::FieldType::Number:
    case pages::FieldType::Port:
    case pages::FieldType::Path:
    case pages::FieldType::Url:
    case pages::FieldType::Email:
        return true;
    default:
        return !field.hint.empty() || field.required || !field.pattern.empty() || field.hasMin || field.hasMax;
    }
}

/// Size of an image block in DIPs inside a column that is maxW wide: the height of the block (or the natural height capped
/// at the default), narrowed to the column keeping the proportions.
D2D1_SIZE_F ImageSize(const pages::Block& b, float naturalW, float naturalH, float maxW)
{
    float h = b.height > 0 ? static_cast<float>(b.height) : std::min(naturalH, static_cast<float>(pages::kDefaultImageHeight));
    float w = h * naturalW / naturalH;
    if (w > maxW)
    {
        w = maxW;
        h = w * naturalH / naturalW;
    }

    return D2D1::SizeF(w, h);
}

} // namespace

float Wnd::LeafHeight(PageView& view, const pages::Block& b, float width)
{
    switch (b.kind)
    {
    case pages::BlockKind::Text:
        if (b.appearance.present)
        {
            return MeasureLook(ExpandText(b.text), BlockLook(b), width);
        }

        return MeasureText(ExpandText(b.text), b.style == pages::TextStyle::Heading ? 18.0f : b.style == pages::TextStyle::Note ? 12.0f : 14.0f,
                           b.style == pages::TextStyle::Heading ? DWRITE_FONT_WEIGHT_SEMI_BOLD : DWRITE_FONT_WEIGHT_NORMAL, width);
    case pages::BlockKind::Link:
        if (b.appearance.present)
        {
            return std::max(24.0f, MeasureLook(ExpandText(b.text), BlockLook(b), width));
        }

        return std::max(24.0f, MeasureText(ExpandText(b.text), 14.0f, DWRITE_FONT_WEIGHT_NORMAL, width));
    case pages::BlockKind::Button:
        return blockCtl_.find(&b) == blockCtl_.end() ? 0.0f : ButtonHeight(b); // a screen that takes no inputs has no button
    case pages::BlockKind::Divider:
        return 1.0f;
    case pages::BlockKind::Callout:
        return CalloutHeight(b, width);
    case pages::BlockKind::List:
        return ListHeight(b, width);
    case pages::BlockKind::Field:
    {
        const auto found = view.fieldOf.find(&b.field);
        if (found == view.fieldOf.end())
        {
            return 0.0f; // fields are not allowed on this screen
        }

        const pages::Field& field = b.field;
        const bool radios = field.type == pages::FieldType::Choice && field.options.size() <= 4;
        const bool checkbox = field.type == pages::FieldType::Checkbox;
        const float ctlH = radios ? kRadioH * static_cast<float>(field.options.size()) : checkbox ? kRadioH : FieldEditH(field);
        return (checkbox ? 0.0f : FieldLabelHeight(b, width)) + ctlH + (FieldHasMessageLine(field) ? 2.0f + kMsgH : 0.0f);
    }
    case pages::BlockKind::Action:
    {
        const auto found = view.actionOf.find(&b.action);
        if (found == view.actionOf.end())
        {
            return 0.0f;
        }

        const ActionView& av = view.actions[found->second];
        return kCtlH + (av.state == ActionState::Idle ? 0.0f : 6.0f + std::max(18.0f, MeasureText(av.text, 12.0f, DWRITE_FONT_WEIGHT_NORMAL, width - 26.0f)));
    }
    case pages::BlockKind::Image:
    {
        const ImageEntry* e = ImageFor(b.image);
        return e ? ImageSize(b, e->w, e->h, width).height : 0.0f;
    }
    case pages::BlockKind::Part:
        return view.screen >= 0 && pages::PartBelongsTo(b.part, static_cast<pages::ScreenId>(view.screen)) ? PartHeight(b, width) : 0.0f;
    default:
        return 0.0f;
    }
}

void Wnd::PlaceCtl(HWND c, float x, float y, float w, float h)
{
    if (!c)
    {
        return;
    }

    const auto px = [&](float v) { return static_cast<int>(std::lround(S(v))); };
    const std::array<int, 5> key{px(rtl_ ? hostW_ - sbW_ - x - w : x), px(y - scrollY_), px(w), px(h), 1};
    const auto it = placeCache_.find(c);
    if (it != placeCache_.end() && it->second == key && IsWindowVisible(c))
    {
        return;
    }

    SendMessageW(c, WM_SETFONT, reinterpret_cast<WPARAM>(font_), FALSE);
    SetWindowPos(c, nullptr, key[0], key[1], key[2], key[3], SWP_NOZORDER | SWP_NOACTIVATE | SWP_SHOWWINDOW);
    placeCache_[c] = key;
}

void Wnd::Adopt(int id)
{
    HWND c = Ctl(id);
    if (c && GetParent(c) != host_)
    {
        SetParent(c, host_);
        adopted_.push_back(id);
    }
}

void Wnd::ReleaseAdopted()
{
    if (adopted_.empty())
    {
        return;
    }

    for (const int id : adopted_)
    {
        HWND c = GetDlgItem(host_, id);
        if (c)
        {
            ShowWindow(c, SW_HIDE);
            SetParent(c, hwnd_);
            placeCache_.erase(c);
        }
    }

    adopted_.clear();
    PlaceStandardControls();
}

void Wnd::PlacePart(const pages::Block& b, const pages::Placed& p)
{
    const float x = padX_ + p.x, y = blockTop_ + p.y;
    switch (b.part)
    {
    case pages::PartKind::LicenseText:
        Adopt(ID_LICENSE);
        PlaceCtl(Ctl(ID_LICENSE), x, y, p.w, p.h - 4.0f); // the part is 4 taller: the built in screen puts the checkbox 12 below the box
        break;
    case pages::PartKind::LicenseAccept:
        Adopt(ID_ACCEPT);
        PlaceCtl(Ctl(ID_ACCEPT), x, y, p.w, p.h);
        break;
    case pages::PartKind::LaunchApp:
        if (LaunchOffered())
        {
            Adopt(ID_LAUNCH);
            PlaceCtl(Ctl(ID_LAUNCH), x, y, p.w, p.h);
        }

        break;
    case pages::PartKind::FolderPicker:
    {
        Adopt(ID_PATH);
        Adopt(ID_BROWSE);
        const float frameW = p.w - 112.0f;
        PlaceCtl(Ctl(ID_PATH), x + 6.0f, y + 32.0f + 8.0f, frameW - 16.0f, 20.0f);
        PlaceCtl(Ctl(ID_BROWSE), x + p.w - 100.0f, y + 32.0f, 100.0f, 36.0f);
        break;
    }
    case pages::PartKind::FeatureList:
        Adopt(ID_FEATURES);
        PlaceCtl(Ctl(ID_FEATURES), x + 3.0f, y + 3.0f, p.w - 6.0f, p.h - 6.0f);
        break;
    case pages::PartKind::MaintenanceOptions:
        Adopt(ID_REPAIR);
        Adopt(ID_REMOVE);
        PlaceCtl(Ctl(ID_REPAIR), x, y, p.w, kMaintBtnH);
        PlaceCtl(Ctl(ID_REMOVE), x, y + kMaintBtnH + 12.0f, p.w, kMaintBtnH);
        break;
    default:
        break;
    }
}

void Wnd::LayoutBlockView(PageView& view)
{
    pages::LayoutHooks hooks;
    hooks.visible = [this](const pages::Block& b) { return ShownBlock(b); };
    hooks.height = [this, &view](const pages::Block& b, float w) { return LeafHeight(view, b, w); };
    hooks.headingHeight = [this](const pages::Block& b, float w)
    {
        return b.appearance.present ? std::max(pages::kGroupHeadingH, MeasureLook(ExpandText(b.text), BlockLook(b), w) + 4.0f) : pages::kGroupHeadingH;
    };
    float total = 0.0f;
    view.placed = pages::LayoutBlocks(*view.blocks, blockW_ - sbW_, hooks, total);
    if (view.screen == static_cast<int>(pages::ScreenId::Welcome) && !pages::HasHeroPart(*view.blocks))
    {
        // a welcome list that names none of the hero parts starts with the whole hero (logo, title, subtitle, hint), then the list
        float heroTotal = 0.0f;
        std::vector<pages::Placed> all = pages::LayoutBlocks(heroBlocks_, blockW_ - sbW_, hooks, heroTotal);
        const float shift = heroTotal > 0.0f && total > 0.0f ? heroTotal + pages::kBlockGap : heroTotal;
        for (pages::Placed& p : view.placed)
        {
            p.y += shift;
        }

        all.insert(all.end(), view.placed.begin(), view.placed.end());
        view.placed = std::move(all);
        total += shift;
    }

    // GDI controls (edit boxes, checkboxes, radio buttons, buttons) write alpha 0 and would turn see-through on the glass header band, so no
    // field or action may sit in it: when the flow starts with one (a welcome list that opens with an input), the whole flow moves down.
    float glassShift = 0.0f;
    for (const pages::Placed& p : view.placed)
    {
        if (p.block->kind == pages::BlockKind::Field || p.block->kind == pages::BlockKind::Action || p.block->kind == pages::BlockKind::Button)
        {
            glassShift = std::max(glassShift, kGlassH - (hostY_ + blockTop_ + p.y));
        }
    }

    if (glassShift > 0.0f)
    {
        for (pages::Placed& p : view.placed)
        {
            p.y += glassShift;
        }

        total += glassShift;
    }

    contentH_ = blockTop_ + total + blockTop_;

    // the group with a background that each block sits on (text clears with it, check boxes and radio buttons paint with it)
    {
        std::vector<std::pair<int, const pages::Block*>> stack;
        for (const pages::Placed& p : view.placed)
        {
            while (!stack.empty() && stack.back().first >= p.depth)
            {
                stack.pop_back();
            }

            surface_.erase(p.block);
            if (!stack.empty())
            {
                surface_[p.block] = stack.back().second;
            }

            if (p.block->kind == pages::BlockKind::Group && p.block->appearance.background.Set())
            {
                stack.emplace_back(p.depth, p.block);
            }
        }
    }

    for (FieldView& fv : view.fields)
    {
        fv.visible = false;
    }

    std::set<HWND> used;
    const auto setText = [&](const pages::Block& b, const std::wstring& text) -> HWND
    {
        const auto it = blockCtl_.find(&b);
        if (it == blockCtl_.end())
        {
            return nullptr;
        }

        if (it->second.text != text)
        {
            it->second.text = text;
            SetWindowTextW(it->second.hwnd, text.c_str());
            InvalidateRect(it->second.hwnd, nullptr, FALSE);
        }

        used.insert(it->second.hwnd);
        return it->second.hwnd;
    };

    for (const pages::Placed& p : view.placed)
    {
        const pages::Block& b = *p.block;
        const float x = padX_ + p.x, y = blockTop_ + p.y;
        switch (b.kind)
        {
        case pages::BlockKind::Text:
        case pages::BlockKind::Link:
            PlaceCtl(setText(b, ExpandText(b.text)), x, y, p.w, p.h);
            break;
        case pages::BlockKind::Group:
            if (!b.text.empty())
            {
                const float inset = pages::GroupInset(b);
                const float headingH = hooks.headingHeight(b, p.w - 2 * inset);
                PlaceCtl(setText(b, ExpandText(b.text)), x + inset, y + inset, p.w - 2 * inset, headingH - 2.0f);
            }

            break;
        case pages::BlockKind::Field:
        {
            const auto found = view.fieldOf.find(&b.field);
            if (found == view.fieldOf.end())
            {
                break;
            }

            FieldView& fv = view.fields[found->second];
            const pages::Field& field = *fv.def;
            fv.visible = true;
            fv.gx = x;
            fv.gy = y;
            fv.gw = p.w;
            const bool radios = field.type == pages::FieldType::Choice && field.options.size() <= 4;
            const bool checkbox = field.type == pages::FieldType::Checkbox;
            const float ctlH = radios ? kRadioH * static_cast<float>(field.options.size()) : checkbox ? kRadioH : FieldEditH(field);
            fv.labelH = FieldLabelHeight(b, p.w);
            fv.app = b.appearance.present ? &b.appearance : nullptr;
            const float ctlY = y + (checkbox ? 0.0f : fv.labelH);
            fv.y = ctlY;
            fv.h = ctlH;
            for (HWND c : fv.radios)
            {
                fieldBlock_[c] = &b;
            }

            if (fv.main)
            {
                fieldBlock_[fv.main] = &b;
            }
            switch (field.type)
            {
            case pages::FieldType::Checkbox:
                PlaceCtl(fv.main, x, ctlY, p.w, ctlH);
                break;
            case pages::FieldType::Choice:
                if (radios)
                {
                    for (size_t i = 0; i < fv.radios.size(); i++)
                    {
                        PlaceCtl(fv.radios[i], x, ctlY + kRadioH * static_cast<float>(i), p.w, kRadioH);
                    }
                }
                else
                {
                    PlaceCtl(fv.main, x, ctlY + 1.0f, p.w, kCtlH);
                }

                break;
            default:
            {
                float editW = p.w;
                if (field.type == pages::FieldType::Path)
                {
                    editW = p.w - kSideBtnW - 8.0f;
                    PlaceCtl(fv.side, x + editW + 8.0f, ctlY, kSideBtnW, kCtlH);
                }
                else if (field.type == pages::FieldType::Password)
                {
                    editW = p.w - kRevealW - 8.0f;
                    PlaceCtl(fv.side, x + editW + 8.0f, ctlY, kRevealW, kCtlH);
                }

                if (field.type == pages::FieldType::Multiline)
                {
                    PlaceCtl(fv.main, x + 10.0f, ctlY + 8.0f, editW - 20.0f, kMultilineLineH * static_cast<float>(field.rows));
                }
                else
                {
                    PlaceCtl(fv.main, x + 10.0f, ctlY + 6.0f, editW - 20.0f, 20.0f);
                }

                break;
            }
            }

            for (HWND c : fv.radios)
            {
                used.insert(c);
            }

            for (HWND c : {fv.main, fv.side})
            {
                if (c)
                {
                    used.insert(c);
                }
            }

            break;
        }
        case pages::BlockKind::Button:
        {
            const float bw = ButtonWidth(b, p.w);
            const float off = b.appearance.align == 1 ? (p.w - bw) / 2.0f : b.appearance.align == 2 ? p.w - bw : 0.0f; // start is the left here; the placement mirrors it for right to left
            PlaceCtl(setText(b, ExpandText(b.text)), x + off, y, bw, p.h);
            break;
        }
        case pages::BlockKind::Action:
        {
            const auto found = view.actionOf.find(&b.action);
            if (found == view.actionOf.end())
            {
                break;
            }

            ActionView& av = view.actions[found->second];
            av.bx = x;
            av.by = y;
            av.bw = p.w;
            PlaceCtl(av.button, x, y, std::min(kActionW, p.w), kCtlH);
            used.insert(av.button);
            break;
        }
        case pages::BlockKind::Part:
        {
            for (const int id : PartControls(b.part))
            {
                used.insert(Ctl(id));
            }

            if (IsTextPart(b.part))
            {
                PlaceCtl(setText(b, PartText(b.part)), x, y, p.w, p.h);
            }
            else
            {
                PlacePart(b, p);
            }

            break;
        }
        default:
            break;
        }
    }

    // everything the layout did not place (a block whose condition is false, a part that is not in the layout) is hidden
    for (HWND c : view.ctls)
    {
        if (c && used.find(c) == used.end())
        {
            ShowWindow(c, SW_HIDE);
            placeCache_.erase(c);
        }
    }

    for (const int id : adopted_)
    {
        HWND c = Ctl(id);
        if (c && used.find(c) == used.end())
        {
            ShowWindow(c, SW_HIDE);
            placeCache_.erase(c);
        }
    }
}

void Wnd::ApplyTabOrder(PageView& view)
{
    // Tab follows the z order: put the controls at the bottom one after the other in the order of the blocks
    const auto toBottom = [](HWND c)
    {
        if (c)
        {
            SetWindowPos(c, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }
    };

    std::function<void(const std::vector<pages::Block>&)> walk = [&](const std::vector<pages::Block>& list)
    {
        for (const pages::Block& b : list)
        {
            const auto text = blockCtl_.find(&b);
            if (text != blockCtl_.end())
            {
                toBottom(text->second.hwnd);
            }

            if (b.kind == pages::BlockKind::Field)
            {
                const auto found = view.fieldOf.find(&b.field);
                if (found != view.fieldOf.end())
                {
                    const FieldView& fv = view.fields[found->second];
                    if (fv.radios.empty())
                    {
                        toBottom(fv.main);
                    }

                    for (HWND r : fv.radios)
                    {
                        toBottom(r);
                    }

                    toBottom(fv.side);
                }
            }
            else if (b.kind == pages::BlockKind::Action)
            {
                const auto found = view.actionOf.find(&b.action);
                if (found != view.actionOf.end())
                {
                    toBottom(view.actions[found->second].button);
                }
            }
            else if (b.kind == pages::BlockKind::Part)
            {
                for (const int id : PartControls(b.part))
                {
                    toBottom(Ctl(id));
                }
            }

            walk(b.blocks);
            for (const auto& column : b.columns)
            {
                walk(column);
            }
        }
    };
    walk(*view.blocks);
}

void Wnd::OnBlockCommand(int id, int code)
{
    const auto it = blockById_.find(id);
    if (it == blockById_.end())
    {
        return;
    }

    if (code == BN_SETFOCUS)
    {
        EnsureVisible(GetDlgItem(host_, id));
        InvalidateRect(GetDlgItem(host_, id), nullptr, FALSE);
        return;
    }

    if (code == BN_CLICKED && it->second->kind == pages::BlockKind::Button)
    {
        FireRules(pages::Trigger::Click, it->second->id); // the button runs its click rules; one that waits for a program disables it meanwhile
        return;
    }

    if (code == BN_CLICKED && it->second->kind == pages::BlockKind::Link)
    {
        if (it->second->url.rfind(L"https://", 0) == 0)
        {
            ShellExecuteW(hwnd_, L"open", it->second->url.c_str(), nullptr, nullptr, SW_SHOWNORMAL);
        }

        if (!it->second->id.empty())
        {
            FireRules(pages::Trigger::Click, it->second->id); // the link's own address opened first, then its click rules
        }
    }
}

// ---- painting

void Wnd::DrawBlockText(const DRAWITEMSTRUCT& dis)
{
    const auto it = ctlInfo_.find(static_cast<int>(dis.CtlID));
    if (it == ctlInfo_.end() || !dw_)
    {
        return;
    }

    const CtlInfo& info = it->second;
    RECT rc = dis.rcItem;
    const int w = rc.right - rc.left, h = rc.bottom - rc.top;
    if (w <= 0 || h <= 0)
    {
        return;
    }

    const int len = GetWindowTextLengthW(dis.hwndItem);
    std::wstring text(static_cast<size_t>(len) + 1, L'\0');
    GetWindowTextW(dis.hwndItem, text.data(), len + 1);
    text.resize(static_cast<size_t>(len));
    const std::wstring plain = text;
    if (rtl_)
    {
        text = pages::IsolateLtr(text); // paths, addresses and versions keep their own order inside right to left text
    }

    ComPtr<IDWriteTextFormat> fmt;
    ComPtr<IDWriteTextLayout> layout;
    if (FAILED(dw_->CreateTextFormat(family_.c_str(), nullptr, info.weight, DWRITE_FONT_STYLE_NORMAL, DWRITE_FONT_STRETCH_NORMAL, S(info.size), L"", &fmt)))
    {
        return;
    }

    D2D1_COLOR_F color = info.color == 1 ? pal_.textDim : info.color == 2 ? pal_.accent : pal_.text;
    if (info.link && pal_.highContrast)
    {
        color = pal_.text;
    }

    D2D1_COLOR_F clear = HostBg();
    if (info.app)
    {
        // the appearance of the block: size, weight, italic, underline, color and alignment over the default of its kind
        const auto block = blockById_.find(static_cast<int>(dis.CtlID));
        TextLook look = LookOf(*info.app, info.size, info.weight, color);
        look.underline = info.link ? info.app->underline != 0 : look.underline;
        layout = MakeLayout(plain, look, static_cast<float>(w), static_cast<float>(h), true);
        if (!layout)
        {
            return;
        }

        color = look.color;
        if (block != blockById_.end())
        {
            clear = SurfaceOf(*block->second);
        }
    }
    else
    {
        const auto block = blockById_.find(static_cast<int>(dis.CtlID));
        if (block != blockById_.end())
        {
            clear = SurfaceBehind(*block->second);
        }

        SetTextDirection(fmt.Get(), rtl_, text, false);
        fmt->SetWordWrapping(DWRITE_WORD_WRAPPING_WRAP);
        if (FAILED(dw_->CreateTextLayout(text.c_str(), static_cast<UINT32>(text.size()), fmt.Get(), static_cast<float>(w), static_cast<float>(h), &layout)))
        {
            return;
        }

        if (info.link)
        {
            layout->SetUnderline(TRUE, DWRITE_TEXT_RANGE{0, static_cast<UINT32>(text.size())});
        }
    }

    rt_->BindDC(dis.hDC, &rc);
    rt_->BeginDraw();
    rt_->Clear(clear);
    brush_->SetColor(color);
    rt_->DrawTextLayout(D2D1::Point2F(0.0f, 0.0f), layout.Get(), brush_.Get(), D2D1_DRAW_TEXT_OPTIONS_CLIP);
    if (info.link && (dis.itemState & ODS_FOCUS) != 0 && !g_pictureMode)
    {
        brush_->SetColor(pal_.highContrast ? pal_.text : pal_.accent);
        rt_->DrawRectangle(D2D1::RectF(1.0f, 1.0f, static_cast<float>(w) - 1.0f, static_cast<float>(h) - 1.0f), brush_.Get(), 1.5f * scale_);
    }

    if (rt_->EndDraw() == D2DERR_RECREATE_TARGET)
    {
        ReleaseDevice();
    }
}

/// The 72 square logo of the welcome hero (the project logo, or the accent tile with the first letter of the product name).
void Wnd::DrawLogoTile(float x, float y)
{
    const std::wstring product = cfg_.productName;
    if (logo_)
    {
        const D2D1_SIZE_F sz = logo_->GetSize();
        const float lh = 72.0f;
        const float lw = sz.height > 0 ? lh * sz.width / sz.height : lh;
        const D2D1_RECT_F dest = Mir(x, y, std::min(lw, 200.0f), lh);
        rt_->DrawBitmap(logo_.Get(), dest);
    }
    else
    {
        FillR(x, y, 72.0f, 72.0f, pal_.accent, 16.0f);
        const auto isMark = [](wchar_t c) { return c == 0x200E || c == 0x200F || (c >= 0x202A && c <= 0x202E) || (c >= 0x2066 && c <= 0x2069); };
        const size_t first = product.find_first_not_of(L" \t");
        size_t at = first;
        while (at != std::wstring::npos && at < product.size() && isMark(product[at]))
        {
            at++; // a direction mark is not a letter
        }

        const std::wstring letter = at == std::wstring::npos || at >= product.size() ? std::wstring(L"I") : std::wstring(1, product[at]);
        Text(letter, x, y, 72.0f, 72.0f, 36.0f, DWRITE_FONT_WEIGHT_SEMI_BOLD, pal_.accentText, true, false, true, false, true);
    }
}

/// Title, subtitle and hint of the welcome screen as the built in hero shows them (a project title or description replaces them).
std::wstring Wnd::HeroText(pages::PartKind part) const
{
    const auto ex = [&](Str s) { return Expand(Tr(s), cfg_.productName, cfg_.productVersion, cfg_.oldVersion, dir_); };
    switch (part)
    {
    case pages::PartKind::Title: return TitleFor(pages::ScreenId::Welcome, ex(Str::WelcomeTitle));
    case pages::PartKind::Subtitle: return SubFor(pages::ScreenId::Welcome, ex(cfg_.oldVersionKnown ? Str::UpgradeText : Str::WelcomeText));
    case pages::PartKind::Hint: return ButtonTokens(ex(Str::WelcomeHint), pages::ScreenId::Welcome);
    default: return std::wstring();
    }
}

void Wnd::DrawWelcomeHero(bool full)
{
    if (full)
    {
        // the built in screen (no block layout): the hero at fixed places. A block layout places the same four parts in its flow.
        float y = 48.0f;
        DrawLogoTile(kMargin, y);
        y += 72.0f + 28.0f;
        y += Text(HeroText(pages::PartKind::Title), kMargin, y, kW - 2 * kMargin, 80.0f, 28.0f, DWRITE_FONT_WEIGHT_SEMI_BOLD, pal_.text, false, true, false, false, true) + 12.0f;
        y += Text(HeroText(pages::PartKind::Subtitle), kMargin, y, kW - 2 * kMargin, 100.0f, 15.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.text) + 12.0f;
        Text(HeroText(pages::PartKind::Hint), kMargin, y, kW - 2 * kMargin, 30.0f, 13.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.textDim);
    }

    if (!cfg_.manufacturer.empty())
    {
        Text(cfg_.manufacturer, kMargin, kH - kFooterH - 36.0f, kW - 2 * kMargin, 24.0f, 12.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.textDim);
    }
}

void Wnd::ApplyFrame()
{
    // where the flowing blocks start on this screen: the same spot as the built in content (docs/ui-blocks.md)
    float x = 40.0f, y = 110.0f, w = 540.0f;
    bool card = true;
    int cardKey = -1;
    pages::ScreenId id = pages::ScreenId::Welcome;
    if (page_ == Page::Custom)
    {
        const int view = idx_ < seqCustom_.size() ? seqCustom_[idx_] : -1;
        if (view >= 0 && static_cast<size_t>(view) < cfg_.pageModel.pages.size())
        {
            cardKey = cfg_.pageModel.pages[static_cast<size_t>(view)].card;
            if (static_cast<size_t>(view) < pageViews_.size() && !pageViews_[static_cast<size_t>(view)].blocks)
            {
                // a "fields" page (no blocks) is laid out for a 588 wide host at the card's inner edge: input column 186 + 372 wide ends at 558.
                // The block frame (540 wide) is narrower and clipped the outer edge of the inputs.
                x = 30.0f;
                y = 102.0f;
                w = 580.0f;
            }
        }
    }
    else if (CurrentScreen(id))
    {
        switch (id)
        {
        case pages::ScreenId::Welcome: x = 32.0f; y = 48.0f; w = 576.0f; card = false; break; // the flow starts with the hero (logo, title, subtitle, hint)
        case pages::ScreenId::License: x = 36.0f; y = 108.0f; w = 568.0f; break;
        case pages::ScreenId::Folder: x = 40.0f; y = 118.0f; w = 560.0f; card = false; break;
        case pages::ScreenId::Ready: x = 32.0f; y = 130.0f; w = 576.0f; card = false; break;
        case pages::ScreenId::Maint: x = 32.0f; y = 120.0f; w = 576.0f; card = false; break;
        case pages::ScreenId::Progress: x = 32.0f; y = 150.0f; w = 576.0f; card = false; break;
        case pages::ScreenId::Finish:
        case pages::ScreenId::Fail:
        case pages::ScreenId::Cancel: x = 32.0f; y = 120.0f; w = 576.0f; card = false; break;
        default: break;
        }

        if (const pages::ScreenDef* def = cfg_.pageModel.Screen(id))
        {
            cardKey = def->card;
        }
    }

    frameCard_ = cardKey >= 0 ? cardKey != 0 : card;
    const float pad = 4.0f; // room for the focus ring of a field at the edge of the host
    hostX_ = x - pad;
    hostY_ = y - pad;
    hostW_ = w + 2 * pad;
    hostH_ = kH - kFooterH - 8.0f - hostY_;
    if (frameCard_)
    {
        hostH_ = 398.0f - hostY_; // stays inside the card
    }
    else if (id == pages::ScreenId::Welcome && page_ != Page::Custom)
    {
        hostH_ = kH - kFooterH - 44.0f - hostY_; // the manufacturer line below stays visible, 8 DIPs clear of the flow
    }
    padX_ = pad;
    blockTop_ = pad;
    blockW_ = w;
    cHostBg_ = frameCard_ ? pal_.cCard : ToColorRef(pal_.bg);
    if (brushCard_)
    {
        DeleteObject(brushCard_);
    }

    brushCard_ = CreateSolidBrush(cHostBg_);
}

void Wnd::DrawBlockScreen()
{
    pages::ScreenId id = pages::ScreenId::Welcome;
    CurrentScreen(id);
    const auto ex = [&](Str s) { return Expand(Tr(s), cfg_.productName, cfg_.productVersion, cfg_.oldVersion, dir_); };
    std::wstring title;
    switch (id)
    {
    case pages::ScreenId::Welcome: title = ex(Str::WelcomeTitle); break;
    case pages::ScreenId::License: title = ex(Str::LicenseTitle); break;
    case pages::ScreenId::Folder: title = ex(Str::FolderTitle); break;
    case pages::ScreenId::Features: title = PT(PS_FeaturesTitle); break;
    case pages::ScreenId::Ready: title = ex(action_ == Action::Repair ? Str::ReadyRepairTitle : action_ == Action::Remove ? Str::ReadyRemoveTitle : Str::ReadyTitle); break;
    case pages::ScreenId::Maint: title = ex(Str::MaintTitle); break;
    case pages::ScreenId::Progress: title = ex(action_ == Action::Repair ? Str::ProgressRepair : action_ == Action::Remove ? Str::ProgressRemove : Str::ProgressInstall); break;
    case pages::ScreenId::Finish: title = ex(action_ == Action::Repair ? Str::DoneRepair : action_ == Action::Remove ? Str::DoneRemove : Str::DoneInstall); break;
    case pages::ScreenId::Fail: title = ex(Str::FailTitle); break;
    case pages::ScreenId::Cancel: title = ex(Str::CancelledTitle); break;
    }

    if (id == pages::ScreenId::Welcome)
    {
        DrawWelcomeHero(false); // the hero is part of the block flow (the page host draws it); only the manufacturer line is fixed
        return;
    }

    float x = kMargin;
    if (id == pages::ScreenId::Finish || id == pages::ScreenId::Fail || id == pages::ScreenId::Cancel)
    {
        DrawStatusIcon(kMargin, 28.0f, 40.0f, id != pages::ScreenId::Fail);
        x = kMargin + 56.0f;
    }

    // the built in subtitle stays unless the project sets a description (an empty one removes it)
    DrawHeader(TitleFor(id, title), SubFor(id, BuiltinSub(id)), x);
    if (frameCard_)
    {
        FillR(24.0f, 96.0f, 592.0f, 304.0f, pal_.card, 8.0f);
        StrokeR(24.0f, 96.0f, 592.0f, 304.0f, pal_.cardBorder, 8.0f);
    }
}

/// The label a standard button of a screen shows: the new text of the screen's "buttons" entry when there is one, else the built in
/// one (the forward button reads Install, Repair or Remove on the ready screen and Finish on the result screens). Mnemonics are removed.
std::wstring Wnd::ButtonName(pages::ButtonRole role, pages::ScreenId screen) const
{
    std::wstring name;
    if (const pages::ScreenDef* def = cfg_.pageModel.Screen(screen))
    {
        for (const pages::FooterButton& b : def->buttons)
        {
            if (b.standard && b.role == role && !b.text.empty())
            {
                name = ExpandText(b.text);
            }
        }
    }

    if (name.empty())
    {
        switch (role)
        {
        case pages::ButtonRole::Back:
            name = Tr(Str::Back);
            break;
        case pages::ButtonRole::Cancel:
            name = Tr(Str::Cancel);
            break;
        default:
            if (screen == pages::ScreenId::Ready)
            {
                name = action_ == Action::Repair ? Tr(Str::Repair) : action_ == Action::Remove ? Tr(Str::Remove) : Tr(Str::Install);
            }
            else if (screen == pages::ScreenId::Finish || screen == pages::ScreenId::Fail || screen == pages::ScreenId::Cancel)
            {
                name = Tr(Str::Finish);
            }
            else
            {
                name = Tr(Str::Next);
            }

            break;
        }
    }

    std::wstring plain;
    for (size_t i = 0; i < name.size(); i++)
    {
        // "&&" is a literal ampersand, a single "&" marks the mnemonic; a "(&N)" suffix (East Asian languages) goes with it
        if (name[i] == L'(' && i + 3 < name.size() && name[i + 1] == L'&' && name[i + 3] == L')')
        {
            i += 3;
            continue;
        }

        if (name[i] == L'&')
        {
            if (i + 1 < name.size() && name[i + 1] == L'&')
            {
                plain.push_back(L'&');
                i++;
            }

            continue;
        }

        plain.push_back(name[i]);
    }

    return plain;
}

std::wstring Wnd::ButtonTokens(const std::wstring& text, pages::ScreenId screen) const
{
    std::wstring s = text;
    const struct
    {
        const wchar_t* token;
        pages::ButtonRole role;
    } map[] = {{L"%NEXT%", pages::ButtonRole::Next}, {L"%BACK%", pages::ButtonRole::Back}, {L"%CANCEL%", pages::ButtonRole::Cancel}};
    for (const auto& m : map)
    {
        const size_t len = wcslen(m.token);
        size_t at = s.find(m.token);
        if (at == std::wstring::npos)
        {
            continue;
        }

        const std::wstring name = ButtonName(m.role, screen);
        for (; at != std::wstring::npos; at = s.find(m.token, at + name.size()))
        {
            s.replace(at, len, name);
        }
    }

    return s;
}

std::wstring Wnd::BuiltinSub(pages::ScreenId id) const
{
    const auto ex = [&](Str s) { return ButtonTokens(Expand(Tr(s), cfg_.productName, cfg_.productVersion, cfg_.oldVersion, dir_), id); };
    const bool repair = action_ == Action::Repair, remove = action_ == Action::Remove;
    switch (id)
    {
    case pages::ScreenId::License: return ex(Str::LicenseSub);
    case pages::ScreenId::Folder: return ex(Str::FolderSub);
    case pages::ScreenId::Features: return std::wstring(PT(PS_FeaturesSub));
    case pages::ScreenId::Ready: return ex(repair ? Str::ReadyRepairSub : remove ? Str::ReadyRemoveSub : Str::ReadySub);
    case pages::ScreenId::Maint: return ex(Str::MaintSub);
    case pages::ScreenId::Progress: return ex(Str::ProgressSub);
    case pages::ScreenId::Finish: return ex(Str::DoneSub);
    case pages::ScreenId::Fail: return ex(Str::FailSub);
    case pages::ScreenId::Cancel: return ex(Str::CancelledSub);
    default: return std::wstring();
    }
}

void Wnd::DrawBlockField(const FieldView& fv)
{
    const pages::Field& field = *fv.def;
    const float left = hostX_ + fv.gx;
    const float top = hostY_ - scrollY_ + fv.gy;
    const bool checkbox = field.type == pages::FieldType::Checkbox;
    if (!checkbox)
    {
        if (fv.app)
        {
            TextLook look = LookOf(*fv.app, 13.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.text);
            StyledText(ExpandText(field.label) + (field.required ? L" *" : L""), left, top, fv.gw, fv.labelH, look);
        }
        else
        {
            Text(ExpandText(field.label) + (field.required ? L" *" : L""), left, top, fv.gw, kBlockLabelH, 13.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.text, false, true, true);
        }
    }

    const float ctlY = top + (checkbox ? 0.0f : fv.labelH);
    const bool showError = fv.touched && HasProblem(fv);
    if (!checkbox && field.type != pages::FieldType::Choice)
    {
        float frameW = fv.gw;
        if (field.type == pages::FieldType::Path)
        {
            frameW -= kSideBtnW + 8.0f;
        }
        else if (field.type == pages::FieldType::Password)
        {
            frameW -= kRevealW + 8.0f;
        }

        const bool focus = GetFocus() == fv.main;
        const float frameH = FieldEditH(field);
        FillR(left, ctlY, frameW, frameH, pal_.field, 6.0f);
        StrokeR(left, ctlY, frameW, frameH, showError ? pal_.error : focus ? pal_.accent : pal_.ctrlBorder, 6.0f, focus || showError ? 2.0f : 1.0f);
    }

    const float msgY = ctlY + fv.h + 2.0f;
    if (showError)
    {
        Text(ProblemText(fv), left, msgY, fv.gw, kMsgH, 12.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.error, false, false);
    }
    else if (!field.hint.empty())
    {
        Text(ExpandText(field.hint), left, msgY, fv.gw, kMsgH, 12.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.textDim, false, false);
    }
}

void Wnd::DrawBlockPart(const pages::Block& b, const pages::Placed& p)
{
    const float x = hostX_ + padX_ + p.x;
    const float y = hostY_ - scrollY_ + blockTop_ + p.y;
    if (b.part == pages::PartKind::Logo)
    {
        DrawLogoTile(x, y);
    }
    else if (b.appearance.present && (b.part == pages::PartKind::Title || b.part == pages::PartKind::Subtitle || b.part == pages::PartKind::Hint))
    {
        // the hero texts with the appearance of their block (the plain look below is the same with the default size, weight and color)
        StyledText(HeroText(b.part), x, y, p.w, p.h - (b.part == pages::PartKind::Hint ? 8.0f : 4.0f), BlockLook(b));
    }
    else if (b.part == pages::PartKind::Title)
    {
        Text(HeroText(b.part), x, y, p.w, p.h - 4.0f, 28.0f, DWRITE_FONT_WEIGHT_SEMI_BOLD, pal_.text, false, true, false, false, true);
    }
    else if (b.part == pages::PartKind::Subtitle)
    {
        Text(HeroText(b.part), x, y, p.w, p.h - 4.0f, 15.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.text);
    }
    else if (b.part == pages::PartKind::Hint)
    {
        Text(HeroText(b.part), x, y, p.w, p.h - 8.0f, 13.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.textDim);
    }
    else if (b.part == pages::PartKind::FolderPicker)
    {
        Text(Tr(Str::FolderLabel), x, y, p.w, 24.0f, 13.0f, DWRITE_FONT_WEIGHT_SEMI_BOLD, pal_.text);
        const float frameW = p.w - 112.0f;
        const bool focus = GetFocus() == Ctl(ID_PATH);
        FillR(x, y + 32.0f, frameW, 36.0f, pal_.field, 6.0f);
        StrokeR(x, y + 32.0f, frameW, 36.0f, focus ? pal_.accent : pal_.ctrlBorder, 6.0f, focus ? 2.0f : 1.0f);
        const wchar_t* problem = nullptr;
        switch (dirCheck_)
        {
        case PathCheck::Empty: problem = Tr(Str::FolderEmpty); break;
        case PathCheck::Relative: problem = Tr(Str::FolderRelative); break;
        case PathCheck::Invalid: problem = Tr(Str::FolderInvalid); break;
        case PathCheck::TooLong: problem = Tr(Str::FolderLong); break;
        default: break;
        }

        if (problem)
        {
            Text(problem, x, y + 78.0f, p.w, 40.0f, 12.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.error);
        }
    }
    else if (b.part == pages::PartKind::FeatureList)
    {
        const bool focus = GetFocus() == Ctl(ID_FEATURES);
        FillR(x, y, p.w, p.h, pal_.field, 6.0f);
        StrokeR(x, y, p.w, p.h, focus ? pal_.accent : pal_.ctrlBorder, 6.0f, focus ? 2.0f : 1.0f);
    }
    else if (b.part == pages::PartKind::ProgressBar)
    {
        const float by = y, bh = 8.0f, bw = p.w;
        FillR(x, by, bw, bh, pal_.ctrlBorder, bh / 2);
        if (indeterminate_)
        {
            const float seg = bw * 0.3f;
            const float pos = (bw + seg) * marquee_ - seg;
            const float l = std::max(0.0f, pos), r = std::min(bw, pos + seg);
            if (r > l)
            {
                FillR(x + l, by, r - l, bh, pal_.accent, bh / 2);
            }
        }
        else
        {
            const float fw = bw * static_cast<float>(shown_) / 100.0f;
            if (fw > 0.5f)
            {
                FillR(x, by, std::max(fw, bh), bh, pal_.accent, bh / 2);
            }

            Text(std::to_wstring(static_cast<int>(shown_)) + L"%", x, y + 20.0f, 200.0f, 24.0f, 13.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.textDim);
        }
    }
    else if (b.part == pages::PartKind::Summary)
    {
        // the same caption and value pairs as the built in ready screen
        float ty = y;
        Text(Tr(Str::ReadyProduct), x, ty, p.w, 20.0f, 12.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.textDim);
        ty += 20.0f;
        ty += Text(cfg_.productName + L" " + cfg_.productVersion, x, ty, p.w, 24.0f, 15.0f, DWRITE_FONT_WEIGHT_SEMI_BOLD, pal_.text) + 16.0f;
        if (action_ == Action::Install)
        {
            Text(Tr(Str::ReadyFolder), x, ty, p.w, 20.0f, 12.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.textDim);
            ty += 20.0f;
            ty += Text(dir_, x, ty, p.w, 64.0f, 15.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.text) + 16.0f;
        }

        if (cfg_.needsElevation)
        {
            Text(Tr(Str::ReadyAdmin), x, ty, p.w, 40.0f, 13.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.textDim);
        }
    }
    else if (b.part == pages::PartKind::ProgressStatus)
    {
        std::wstring title, detail;
        bool rolling = false;
        {
            std::lock_guard<std::mutex> g(State().lock);
            title = State().actionTitle;
            detail = State().actionDetail;
            rolling = State().rollingBack;
        }

        if (cancelling_ || rolling)
        {
            title = Tr(Str::ProgressCancelling);
            detail.clear();
        }
        else if (title.empty())
        {
            title = Tr(Str::ProgressPrepare);
        }

        if (b.appearance.present)
        {
            TextLook look = BlockLook(b);
            const float titleH = std::max(30.0f, MeasureLook(L"Ag", look, 1000.0f) + 6.0f);
            StyledText(title, x, y, p.w, titleH, look, false);
            Text(detail, x, y + titleH + 2.0f, p.w, 22.0f, 12.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.textDim, false, false);
        }
        else
        {
            Text(title, x, y, p.w, 30.0f, 16.0f, DWRITE_FONT_WEIGHT_SEMI_BOLD, pal_.text, false, false);
            Text(detail, x, y + 32.0f, p.w, 22.0f, 12.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.textDim, false, false);
        }
    }
    else if (b.part == pages::PartKind::ErrorDetails)
    {
        std::wstring failText;
        int code = 0;
        {
            std::lock_guard<std::mutex> g(State().lock);
            failText = State().failText;
            code = State().resultCode;
        }

        const float used = Text(Expand(Tr(Str::FailCode), cfg_.productName, cfg_.productVersion, L"", L"", std::to_wstring(code)), x, y, p.w, 24.0f, 13.0f, DWRITE_FONT_WEIGHT_SEMI_BOLD, pal_.error) + 8.0f;
        FillR(x, y + used, p.w, p.h - used, pal_.card, 8.0f);
        StrokeR(x, y + used, p.w, p.h - used, pal_.cardBorder, 8.0f);
        Text(failText.empty() ? std::wstring(Tr(Str::FailNoDetail)) : failText, x + 12.0f, y + used + 10.0f, p.w - 24.0f, p.h - used - 20.0f, 13.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.text);
    }
}

/// Background and border of the box of a text, link or group block (what its appearance writes; a group keeps its plain frame without).
void Wnd::DrawBox(const pages::Block& b, const pages::Placed& p)
{
    const pages::Appearance& a = b.appearance;
    const float x = hostX_ + padX_ + p.bx;
    const float y = hostY_ - scrollY_ + blockTop_ + p.by;
    const bool group = b.kind == pages::BlockKind::Group;
    const float radius = group ? (a.radius >= 0 ? static_cast<float>(a.radius) : 8.0f) : pages::BoxRadius(b);
    const float width = group ? (a.borderWidth >= 0 ? static_cast<float>(a.borderWidth) : 1.0f) : pages::BoxBorderWidth(b);
    if (a.background.Set())
    {
        FillR(x, y, p.bw, p.bh, ResolveColor(a.background, HostBg()), radius);
    }

    if (width > 0.0f && (group || a.border.Set() || a.borderWidth > 0))
    {
        StrokeR(x, y, p.bw, p.bh, ResolveColor(a.border, pal_.cardBorder), radius, width);
    }
}

/// A callout: a rounded box with a soft tint of its kind color, the kind icon at the start, an optional semi-bold title and the text.
void Wnd::DrawCallout(const pages::Block& b, const pages::Placed& p)
{
    const pages::Appearance& a = b.appearance;
    const float x = hostX_ + padX_ + p.bx;
    const float y = hostY_ - scrollY_ + blockTop_ + p.by;
    const D2D1_COLOR_F tone = ToneColor(b.tone), base = SurfaceBehind(b);
    const float radius = pages::BoxRadius(b), width = pages::BoxBorderWidth(b);
    FillR(x, y, p.bw, p.bh, a.background.Set() ? ResolveColor(a.background, base) : Blend(base, tone, pal_.dark ? 0.18f : 0.10f), radius);
    if (width > 0.0f)
    {
        StrokeR(x, y, p.bw, p.bh, a.border.Set() ? ResolveColor(a.border, tone) : Blend(base, tone, 0.55f), radius, width);
    }

    const float cx = hostX_ + padX_ + p.x;
    const float cy = hostY_ - scrollY_ + blockTop_ + p.y;
    DrawToneIcon(cx, cy, pages::kCalloutIconW, b.tone);
    const float textX = cx + pages::kCalloutIconW + pages::kCalloutIconGap;
    const float textW = std::max(1.0f, p.w - pages::kCalloutIconW - pages::kCalloutIconGap);
    const TextLook body = LookOf(a, 14.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.text);
    float at = cy;
    if (!b.title.empty())
    {
        TextLook title = body;
        title.weight = body.weight == DWRITE_FONT_WEIGHT_NORMAL ? DWRITE_FONT_WEIGHT_SEMI_BOLD : body.weight;
        const std::wstring shown = ExpandText(b.title);
        const float th = MeasureLook(shown, title, textW);
        StyledText(shown, textX, at, textW, th + 2.0f, title);
        at += th + 2.0f;
    }

    const std::wstring shown = ExpandText(b.text);
    StyledText(shown, textX, at, textW, cy + p.h - at, body);
}

/// A list: the marker (bullet, number or check) at the start of every item, the items wrapped next to it.
void Wnd::DrawList(const pages::Block& b, const pages::Placed& p)
{
    const float x = hostX_ + padX_ + p.x;
    float at = hostY_ - scrollY_ + blockTop_ + p.y;
    const TextLook look = LookOf(b.appearance, 14.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.text);
    TextLook marker = look;
    marker.align = 0;
    if (!b.appearance.color.Set())
    {
        marker.color = b.marker == pages::ListMarker::Check ? pal_.success : pal_.textDim;
    }

    const float markerW = ListMarkerWidth(b, look), textW = std::max(1.0f, p.w - markerW);
    const float lineH = MeasureLook(L"Ag", look, 1000.0f);
    for (size_t i = 0; i < b.items.size(); i++)
    {
        const std::wstring shown = ExpandText(b.items[i]);
        const float h = std::max(MeasureLook(shown, look, textW), lineH);
        StyledText(ListMarkerText(b.marker, i), x, at, markerW, h, marker, false);
        StyledText(shown, x + markerW, at, textW, h, look);
        at += h + pages::kListItemGap;
    }
}

void Wnd::DrawBlocks(const PageView& view)
{
    for (const pages::Placed& p : view.placed)
    {
        const pages::Block& b = *p.block;
        const float x = hostX_ + padX_ + p.x;
        const float y = hostY_ - scrollY_ + blockTop_ + p.y;
        switch (b.kind)
        {
        case pages::BlockKind::Group:
            if (b.appearance.present)
            {
                DrawBox(b, p);
            }
            else
            {
                StrokeR(x, y, p.w, p.h, pal_.cardBorder, 8.0f);
            }

            break;
        case pages::BlockKind::Text:
        case pages::BlockKind::Link:
            if (b.appearance.present)
            {
                DrawBox(b, p);
            }

            break;
        case pages::BlockKind::Divider:
            FillR(x, y, p.w, 1.0f, ResolveColor(b.appearance.color, pal_.ctrlBorder), 0.0f);
            break;
        case pages::BlockKind::Callout:
            DrawCallout(b, p);
            break;
        case pages::BlockKind::List:
            if (b.appearance.present)
            {
                DrawBox(b, p);
            }

            DrawList(b, p);
            break;
        case pages::BlockKind::Image:
        {
            ImageEntry* e = ImageFor(b.image);
            if (e && e->bitmap)
            {
                const D2D1_SIZE_F size = ImageSize(b, e->w, e->h, p.w);
                const float dx = b.align == pages::Align::Center ? (p.w - size.width) / 2.0f : b.align == pages::Align::End ? p.w - size.width : 0.0f;
                const float radius = b.appearance.radius > 0 ? static_cast<float>(b.appearance.radius) : 0.0f;
                ComPtr<ID2D1RoundedRectangleGeometry> clip;
                if (radius > 0.0f && d2d_ && SUCCEEDED(d2d_->CreateRoundedRectangleGeometry(D2D1::RoundedRect(Mir(x + dx, y, size.width, size.height), S(radius), S(radius)), &clip)))
                {
                    rt_->PushLayer(D2D1::LayerParameters(D2D1::InfiniteRect(), clip.Get()), nullptr); // rounded corners
                }
                else
                {
                    clip.Reset();
                }

                rt_->DrawBitmap(e->bitmap.Get(), Mir(x + dx, y, size.width, size.height), 1.0f, D2D1_BITMAP_INTERPOLATION_MODE_LINEAR);
                if (clip)
                {
                    rt_->PopLayer();
                }

                if (b.appearance.borderWidth != 0 && (b.appearance.border.Set() || b.appearance.borderWidth > 0))
                {
                    StrokeR(x + dx, y, size.width, size.height, ResolveColor(b.appearance.border, pal_.cardBorder), radius, b.appearance.borderWidth > 0 ? static_cast<float>(b.appearance.borderWidth) : 1.0f);
                }
            }

            break;
        }
        case pages::BlockKind::Field:
        {
            const auto found = view.fieldOf.find(&b.field);
            if (found != view.fieldOf.end())
            {
                DrawBlockField(view.fields[found->second]);
            }

            break;
        }
        case pages::BlockKind::Action:
        {
            const auto found = view.actionOf.find(&b.action);
            if (found == view.actionOf.end())
            {
                break;
            }

            const ActionView& av = view.actions[found->second];
            const float ry = y + kCtlH + 6.0f;
            const float tw = p.w - 26.0f;
            if (av.state == ActionState::Running)
            {
                DrawSpinner(x, ry);
                Text(av.text, x + 26.0f, ry, tw, p.h - kCtlH - 6.0f, 12.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.textDim, false, true, false);
            }
            else if (av.state != ActionState::Idle)
            {
                DrawStatusIcon(x, ry, 18.0f, av.state == ActionState::Ok);
                Text(av.text, x + 26.0f, ry, tw, p.h - kCtlH - 6.0f, 12.0f, DWRITE_FONT_WEIGHT_NORMAL, av.state == ActionState::Ok ? pal_.text : pal_.error, false, true, false);
            }

            break;
        }
        case pages::BlockKind::Part:
            DrawBlockPart(b, p);
            break;
        default:
            break;
        }
    }
}

// ---------------------------------------------------------------- feature list
//
// The features screen is a block screen (its default layout is the list and the disk space text). The list itself is one window
// of its own class that owns the keyboard and the mouse: Up, Down, Home, End, Page Up, Page Down move, Space (or a click) toggles.
// The state and the rules (parents, required, hidden) are pages::FeatureTree (PagesLogic.cpp, tested in selftest). Rows are painted
// with Direct2D into the window's own device context, like the page host does; Mir mirrors with the width of this window.

namespace
{

LRESULT CALLBACK FeatureTreeThunk(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp)
{
    if (msg == WM_NCCREATE)
    {
        const auto* cs = reinterpret_cast<const CREATESTRUCTW*>(lp);
        SetWindowLongPtrW(hwnd, GWLP_USERDATA, reinterpret_cast<LONG_PTR>(cs->lpCreateParams));
    }

    auto* self = reinterpret_cast<Wnd*>(GetWindowLongPtrW(hwnd, GWLP_USERDATA));
    return self ? self->FeatureTreeProc(hwnd, msg, wp, lp) : DefWindowProcW(hwnd, msg, wp, lp);
}

} // namespace

bool Wnd::FeatureHasChoice() const
{
    for (const auto& node : featureTree_.Nodes())
    {
        if (!node.def.hidden && !node.def.required)
        {
            return true;
        }
    }

    return false;
}

void Wnd::CreateFeatureTree()
{
    if (cfg_.pageModel.features.empty())
    {
        return;
    }

    const auto& props = cfg_.pageModel.props;
    const auto value = [&](const wchar_t* name) { const auto it = props.find(name); return it == props.end() ? std::wstring() : it->second; };
    featureTree_.Init(cfg_.pageModel.features, value(L"ADDLOCAL"), value(L"REMOVE"));
    if (!FeatureHasChoice())
    {
        return; // nothing to choose: no features screen
    }

    static const bool registered = []
    {
        WNDCLASSEXW wc{sizeof(wc)};
        wc.lpfnWndProc = FeatureTreeThunk;
        wc.hInstance = reinterpret_cast<HINSTANCE>(&__ImageBase);
        wc.hCursor = LoadCursorW(nullptr, IDC_ARROW);
        wc.lpszClassName = L"InstalloEuiFeatureTree";
        wc.hbrBackground = nullptr;
        return RegisterClassExW(&wc) != 0;
    }();
    if (!registered)
    {
        return;
    }

    DWORD ex = 0;
    if (rtl_)
    {
        ex |= WS_EX_LEFTSCROLLBAR;
    }

    featureWnd_ = CreateWindowExW(ex, L"InstalloEuiFeatureTree", PT(PS_FeaturesTitle), WS_CHILD | WS_TABSTOP | WS_VSCROLL, 0, 0, 10, 10, hwnd_,
                                  reinterpret_cast<HMENU>(static_cast<INT_PTR>(ID_FEATURES)), reinterpret_cast<HINSTANCE>(&__ImageBase), this);
    if (!featureWnd_)
    {
        return;
    }

    featuresShown_ = true;
    const std::vector<size_t> rows = featureTree_.Rows();
    for (size_t pos = 0; pos < rows.size(); pos++)
    {
        if (featureTree_.CanToggle(rows[pos]))
        {
            featureFocus_ = pos; // start on the first feature the user can change
            break;
        }
    }

    pages::Block list, disk;
    list.kind = disk.kind = pages::BlockKind::Part;
    list.part = pages::PartKind::FeatureList;
    disk.part = pages::PartKind::DiskSpace;
    featuresDefault_.present = true;
    featuresDefault_.blocks = {list, disk};
}

float Wnd::FeatureRowHeight(const pages::Feature& f) const
{
    return f.description.empty() ? kFeatureRowH : kFeatureRowDescH;
}

float Wnd::FeatureContentHeight() const
{
    float total = 0.0f;
    for (const size_t i : featureTree_.Rows())
    {
        total += FeatureRowHeight(featureTree_.Nodes()[i].def);
    }

    return total;
}

float Wnd::FeatureViewHeight() const
{
    RECT rc{};
    GetClientRect(featureWnd_, &rc);
    return static_cast<float>(rc.bottom - rc.top) / scale_;
}

void Wnd::FeatureUpdateScroll()
{
    if (!featureWnd_ || featureScrollBusy_)
    {
        return;
    }

    featureScrollBusy_ = true;
    const float content = FeatureContentHeight(), view = FeatureViewHeight();
    featureScroll_ = std::max(0.0f, std::min(featureScroll_, content - view));
    SCROLLINFO si{sizeof(si)};
    si.fMask = SIF_RANGE | SIF_PAGE | SIF_POS;
    si.nMin = 0;
    si.nMax = static_cast<int>(std::lround(S(content)));
    si.nPage = static_cast<UINT>(std::lround(S(view)));
    si.nPos = static_cast<int>(std::lround(S(featureScroll_)));
    SetScrollInfo(featureWnd_, SB_VERT, &si, TRUE);
    ShowScrollBar(featureWnd_, SB_VERT, content > view + 0.5f);
    featureScrollBusy_ = false;
}

void Wnd::FeatureScrollTo(float dip)
{
    const float maxScroll = std::max(0.0f, FeatureContentHeight() - FeatureViewHeight());
    dip = std::max(0.0f, std::min(dip, maxScroll));
    if (dip != featureScroll_)
    {
        featureScroll_ = dip;
        FeatureUpdateScroll();
        InvalidateRect(featureWnd_, nullptr, FALSE);
    }
}

void Wnd::FeatureEnsureVisible()
{
    const std::vector<size_t> rows = featureTree_.Rows();
    float top = 0.0f;
    for (size_t pos = 0; pos < rows.size(); pos++)
    {
        const float h = FeatureRowHeight(featureTree_.Nodes()[rows[pos]].def);
        if (pos == featureFocus_)
        {
            if (top < featureScroll_)
            {
                FeatureScrollTo(top);
            }
            else if (top + h > featureScroll_ + FeatureViewHeight())
            {
                FeatureScrollTo(top + h - FeatureViewHeight());
            }

            return;
        }

        top += h;
    }
}

void Wnd::OnFeaturesChanged()
{
    InvalidateRect(featureWnd_, nullptr, FALSE);
    if (BlockScreenActive())
    {
        LayoutCustom(); // the space the selection needs is a text of the layout
    }

    InvalidateAll();
    NotifyWinEvent(EVENT_OBJECT_STATECHANGE, featureWnd_, OBJID_CLIENT, CHILDID_SELF);
}

void Wnd::FeatureToggle(size_t pos)
{
    const std::vector<size_t> rows = featureTree_.Rows();
    if (pos < rows.size() && featureTree_.Toggle(rows[pos]))
    {
        OnFeaturesChanged();
    }
}

LRESULT Wnd::FeatureTreeProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp)
{
    switch (msg)
    {
    case WM_ERASEBKGND:
        return 1;
    case WM_PAINT:
        PaintFeatureTree(hwnd);
        return 0;
    case WM_SIZE:
        FeatureUpdateScroll();
        break;
    case WM_GETDLGCODE:
        return DLGC_WANTARROWS | DLGC_WANTCHARS;
    case WM_SETFOCUS:
    case WM_KILLFOCUS:
        InvalidateRect(hwnd, nullptr, FALSE);
        if (host_)
        {
            InvalidateRect(host_, nullptr, FALSE); // the frame around the list shows the focus
        }

        if (msg == WM_SETFOCUS)
        {
            FeatureEnsureVisible();
        }

        return 0;
    case WM_LBUTTONDOWN:
    {
        SetFocus(hwnd);
        const float y = static_cast<float>(GET_Y_LPARAM(lp)) / scale_ + featureScroll_;
        float top = 0.0f;
        const std::vector<size_t> rows = featureTree_.Rows();
        for (size_t pos = 0; pos < rows.size(); pos++)
        {
            const float h = FeatureRowHeight(featureTree_.Nodes()[rows[pos]].def);
            if (y >= top && y < top + h)
            {
                featureFocus_ = pos;
                FeatureToggle(pos);
                InvalidateRect(hwnd, nullptr, FALSE);
                break;
            }

            top += h;
        }

        return 0;
    }
    case WM_CHAR:
        return 0; // Space is handled in WM_KEYDOWN; this keeps the system from beeping
    case WM_KEYDOWN:
    {
        const std::vector<size_t> rows = featureTree_.Rows();
        if (rows.empty())
        {
            break;
        }

        const size_t last = rows.size() - 1;
        size_t pos = std::min(featureFocus_, last);
        switch (wp)
        {
        case VK_UP: pos = pos > 0 ? pos - 1 : 0; break;
        case VK_DOWN: pos = std::min(pos + 1, last); break;
        case VK_HOME: pos = 0; break;
        case VK_END: pos = last; break;
        case VK_PRIOR: pos = pos > 4 ? pos - 4 : 0; break;
        case VK_NEXT: pos = std::min(pos + 4, last); break;
        case VK_SPACE:
            featureFocus_ = pos;
            FeatureToggle(pos);
            return 0;
        default:
            return DefWindowProcW(hwnd, msg, wp, lp);
        }

        featureFocus_ = pos;
        FeatureEnsureVisible();
        InvalidateRect(hwnd, nullptr, FALSE);
        NotifyWinEvent(EVENT_OBJECT_FOCUS, hwnd, OBJID_CLIENT, CHILDID_SELF);
        return 0;
    }
    case WM_MOUSEWHEEL:
    {
        const float maxScroll = FeatureContentHeight() - FeatureViewHeight();
        if (maxScroll <= 0.0f)
        {
            return SendMessageW(host_ ? host_ : GetParent(hwnd), msg, wp, lp); // nothing to scroll here: scroll the page
        }

        FeatureScrollTo(featureScroll_ - static_cast<float>(GET_WHEEL_DELTA_WPARAM(wp)) / 120.0f * 48.0f);
        return 0;
    }
    case WM_VSCROLL:
    {
        SCROLLINFO si{sizeof(si)};
        si.fMask = SIF_ALL;
        GetScrollInfo(hwnd, SB_VERT, &si);
        float target = featureScroll_;
        switch (LOWORD(wp))
        {
        case SB_LINEUP: target -= 24.0f; break;
        case SB_LINEDOWN: target += 24.0f; break;
        case SB_PAGEUP: target -= FeatureViewHeight() * 0.9f; break;
        case SB_PAGEDOWN: target += FeatureViewHeight() * 0.9f; break;
        case SB_THUMBTRACK:
        case SB_THUMBPOSITION: target = static_cast<float>(si.nTrackPos) / scale_; break;
        case SB_TOP: target = 0.0f; break;
        case SB_BOTTOM: target = FeatureContentHeight(); break;
        default: break;
        }

        FeatureScrollTo(target);
        return 0;
    }
    default:
        break;
    }

    return DefWindowProcW(hwnd, msg, wp, lp);
}

void Wnd::PaintFeatureTree(HWND wnd)
{
    PAINTSTRUCT ps;
    HDC hdc = BeginPaint(wnd, &ps);
    RECT rc;
    GetClientRect(wnd, &rc);
    const int w = rc.right - rc.left, h = rc.bottom - rc.top;
    if (w > 0 && h > 0 && CreateDevice())
    {
        HDC mem = CreateCompatibleDC(hdc);
        BITMAPINFO bi{};
        bi.bmiHeader.biSize = sizeof(bi.bmiHeader);
        bi.bmiHeader.biWidth = w;
        bi.bmiHeader.biHeight = -h;
        bi.bmiHeader.biPlanes = 1;
        bi.bmiHeader.biBitCount = 32;
        bi.bmiHeader.biCompression = BI_RGB;
        void* bits = nullptr;
        HBITMAP bmp = CreateDIBSection(mem, &bi, DIB_RGB_COLORS, &bits, nullptr, 0);
        if (bmp)
        {
            HGDIOBJ old = SelectObject(mem, bmp);
            rt_->BindDC(mem, &rc);
            rt_->BeginDraw();
            rt_->SetTransform(D2D1::Matrix3x2F::Identity());
            rt_->Clear(pal_.field);
            mirrorW_ = static_cast<float>(w) / scale_;
            DrawFeatureRows(mirrorW_, static_cast<float>(h) / scale_);
            mirrorW_ = 0.0f;
            if (rt_->EndDraw() == D2DERR_RECREATE_TARGET)
            {
                ReleaseDevice();
            }

            SetLayout(hdc, 0);
            BitBlt(hdc, 0, 0, w, h, mem, 0, 0, SRCCOPY);
            SelectObject(mem, old);
            DeleteObject(bmp);
        }

        DeleteDC(mem);
    }

    EndPaint(wnd, &ps);
}

void Wnd::DrawFeatureRows(float width, float height)
{
    const std::vector<size_t> rows = featureTree_.Rows();
    const bool focused = GetFocus() == featureWnd_;
    float y = -featureScroll_;
    for (size_t pos = 0; pos < rows.size(); pos++)
    {
        const size_t index = rows[pos];
        const pages::FeatureTree::Node& node = featureTree_.Nodes()[index];
        const float rowH = FeatureRowHeight(node.def);
        if (y + rowH >= 0.0f && y <= height)
        {
            if (focused && pos == featureFocus_)
            {
                FillR(3.0f, y + 1.0f, width - 6.0f, rowH - 2.0f, pal_.ctrlHover, 6.0f);
                StrokeR(3.0f, y + 1.0f, width - 6.0f, rowH - 2.0f, pal_.accent, 6.0f, 1.5f);
            }

            const bool locked = !featureTree_.CanToggle(index);
            const pages::FeatureTree::Check state = featureTree_.StateOf(index);
            const float bx = 12.0f + static_cast<float>(node.depth) * kFeatureIndent, by = y + 8.0f;
            if (state == pages::FeatureTree::Check::Off)
            {
                StrokeR(bx, by, kFeatureBox, kFeatureBox, locked ? pal_.disabled : pal_.ctrlBorder, 4.0f, 1.5f);
            }
            else
            {
                D2D1_COLOR_F fill = pal_.accent;
                if (locked)
                {
                    fill.a = 0.5f; // a required feature: checked, and the box looks disabled
                }

                FillR(bx, by, kFeatureBox, kFeatureBox, fill, 4.0f);
                brush_->SetColor(pal_.accentText);
                const float line = 2.0f * scale_;
                const D2D1_RECT_F box = Mir(bx, by, kFeatureBox, kFeatureBox); // the mark is drawn from the box corner, never mirrored
                const auto point = [&](float dx, float dy) { return D2D1::Point2F(box.left + S(dx), box.top + S(dy)); };
                if (state == pages::FeatureTree::Check::On)
                {
                    rt_->DrawLine(point(4.5f, 9.5f), point(7.5f, 12.5f), brush_.Get(), line);
                    rt_->DrawLine(point(7.5f, 12.5f), point(13.5f, 5.5f), brush_.Get(), line);
                }
                else
                {
                    rt_->DrawLine(point(4.5f, 9.0f), point(13.5f, 9.0f), brush_.Get(), line);
                }
            }

            const float tx = bx + kFeatureBox + 10.0f, tw = std::max(20.0f, width - tx - 12.0f);
            Text(node.def.title, tx, y + 6.0f, tw, 22.0f, 14.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.text, false, false, false);
            if (!node.def.description.empty())
            {
                Text(node.def.description, tx, y + 28.0f, tw, 20.0f, 12.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.textDim, false, false, false);
            }
        }

        y += rowH;
    }
}

// ---------------------------------------------------------------- thread plumbing

Wnd* g_wnd = nullptr;

LRESULT CALLBACK WndProcThunk(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp)
{
    if (msg == WM_NCCREATE)
    {
        const auto* cs = reinterpret_cast<const CREATESTRUCTW*>(lp);
        SetWindowLongPtrW(hwnd, GWLP_USERDATA, reinterpret_cast<LONG_PTR>(cs->lpCreateParams));
    }

    auto* self = reinterpret_cast<Wnd*>(GetWindowLongPtrW(hwnd, GWLP_USERDATA));
    if (!self)
    {
        return DefWindowProcW(hwnd, msg, wp, lp);
    }

    __try
    {
        return self->Handle(hwnd, msg, wp, lp);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        return DefWindowProcW(hwnd, msg, wp, lp);
    }
}

LRESULT CALLBACK ButtonProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp)
{
    switch (msg)
    {
    case WM_MOUSEMOVE:
        if (g_hoverButton != hwnd)
        {
            g_hoverButton = hwnd;
            TRACKMOUSEEVENT t{sizeof(t), TME_LEAVE, hwnd, 0};
            TrackMouseEvent(&t);
            InvalidateRect(hwnd, nullptr, FALSE);
        }
        break;
    case WM_MOUSELEAVE:
        if (g_hoverButton == hwnd)
        {
            g_hoverButton = nullptr;
            InvalidateRect(hwnd, nullptr, FALSE);
        }
        break;
    case WM_GETDLGCODE:
        return DLGC_BUTTON | DLGC_UNDEFPUSHBUTTON;
    case BM_SETSTYLE:
        return 0; // the dialog manager marks the default button with BS_DEFPUSHBUTTON, which would replace BS_OWNERDRAW and leave a plain system button
    case WM_ERASEBKGND:
        return 1;
    default:
        break;
    }

    return CallWindowProcW(g_buttonOrig, hwnd, msg, wp, lp);
}

void RunLoop(Wnd& w)
{
    MSG msg;
    while (GetMessageW(&msg, nullptr, 0, 0) > 0)
    {
        if (msg.message == WM_KEYDOWN && msg.wParam == VK_RETURN)
        {
            if (w.HandleEnter(GetFocus()))
            {
                continue;
            }
        }

        if (!IsDialogMessageW(w.Hwnd(), &msg))
        {
            TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }
    }
}

void PlaceWindow(HWND hwnd, UINT dpi)
{
    using AdjustFn = BOOL(WINAPI*)(LPRECT, DWORD, BOOL, DWORD, UINT);
    static const AdjustFn adjust = Proc<AdjustFn>(L"user32.dll", "AdjustWindowRectExForDpi");
    const float scale = static_cast<float>(dpi) / 96.0f;
    RECT r{0, 0, static_cast<LONG>(std::lround(kW * scale)), static_cast<LONG>(std::lround(kH * scale))};
    const DWORD style = static_cast<DWORD>(GetWindowLongW(hwnd, GWL_STYLE));
    const DWORD ex = static_cast<DWORD>(GetWindowLongW(hwnd, GWL_EXSTYLE));
    if (adjust)
    {
        adjust(&r, style, FALSE, ex, dpi);
    }
    else
    {
        AdjustWindowRectEx(&r, style, FALSE, ex);
    }

    const int w = r.right - r.left, h = r.bottom - r.top;
    POINT cursor{};
    GetCursorPos(&cursor);
    MONITORINFO mi{sizeof(mi)};
    GetMonitorInfoW(MonitorFromPoint(cursor, MONITOR_DEFAULTTOPRIMARY), &mi);
    const int x = mi.rcWork.left + (mi.rcWork.right - mi.rcWork.left - w) / 2;
    const int y = mi.rcWork.top + (mi.rcWork.bottom - mi.rcWork.top - h) / 2;
    SetWindowPos(hwnd, nullptr, x, y, w, h, SWP_NOZORDER | SWP_NOACTIVATE);
}

bool SafeCreate(Wnd& wnd)
{
    __try
    {
        return wnd.Create();
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        return false;
    }
}

DWORD WINAPI UiThread(LPVOID)
{
    const HRESULT co = CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
    using SetCtx = DPI_AWARENESS_CONTEXT(WINAPI*)(DPI_AWARENESS_CONTEXT);
    static const SetCtx setCtx = Proc<SetCtx>(L"user32.dll", "SetThreadDpiAwarenessContext");
    if (setCtx)
    {
        setCtx(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
    }

    Wnd wnd(g_cfg);
    g_wnd = &wnd;
    const bool ok = SafeCreate(wnd);

    if (ok)
    {
        PlaceWindow(wnd.Hwnd(), DpiOf(wnd.Hwnd()));
        g_hwnd = wnd.Hwnd();
        g_alive = true;
        g_started = true;
        if (g_cfg.flow != Flow::None)
        {
            // pre-install pages: Init thread is waiting for g_preDone
        }

        ShowWindow(wnd.Hwnd(), SW_SHOW);
        wnd.Begin();
    }

    SetEvent(g_ready);
    if (ok)
    {
        RunLoop(wnd);
    }

    g_alive = false;
    g_hwnd = nullptr;
    wnd.Destroy();
    g_wnd = nullptr;
    SetEvent(g_preDone); // never leave the Init thread waiting
    if (SUCCEEDED(co))
    {
        CoUninitialize();
    }

    return 0;
}

} // namespace

Shared& State()
{
    static Shared s;
    return s;
}

bool UiStart(const Config& config)
{
    g_cfg = config;
    g_started = false;
    g_alive = false;
    g_finishShown = false;
    g_choice = Choice{};
    g_ready = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    g_preDone = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    if (!g_ready || !g_preDone)
    {
        return false;
    }

    g_thread = CreateThread(nullptr, 0, UiThread, nullptr, 0, nullptr);
    if (!g_thread)
    {
        return false;
    }

    if (WaitForSingleObject(g_ready, 15000) != WAIT_OBJECT_0 || !g_started)
    {
        if (WaitForSingleObject(g_thread, 3000) != WAIT_OBJECT_0)
        {
            // the window never came up and the thread is stuck; abandon it
        }

        CloseHandle(g_thread);
        g_thread = nullptr;
        return false;
    }

    return true;
}

bool UiPreflow(Choice& choice)
{
    if (!g_alive)
    {
        return false;
    }

    // Wait for the user, but also notice when the UI thread vanished.
    HANDLE handles[2] = {g_preDone, g_thread};
    const DWORD r = WaitForMultipleObjects(2, handles, FALSE, INFINITE);
    if (r != WAIT_OBJECT_0)
    {
        return false;
    }

    choice = g_choice;
    return true;
}

void UiPostUpdate()
{
    HWND h = g_hwnd;
    if (h && g_alive && !State().updatePending.exchange(true))
    {
        PostMessageW(h, WM_EUI_UPDATE, 0, 0);
    }
}

void UiPostFinish()
{
    HWND h = g_hwnd;
    if (h && g_alive)
    {
        PostMessageW(h, WM_EUI_FINISH, 0, 0);
    }
}

void UiPostClose()
{
    HWND h = g_hwnd;
    if (h && g_alive)
    {
        PostMessageW(h, WM_EUI_CLOSE, 0, 0);
    }
}

bool UiJoin(DWORD timeoutMs)
{
    if (!g_thread)
    {
        return true;
    }

    if (WaitForSingleObject(g_thread, timeoutMs) != WAIT_OBJECT_0)
    {
        return false;
    }

    CloseHandle(g_thread);
    g_thread = nullptr;
    if (g_ready)
    {
        CloseHandle(g_ready);
        g_ready = nullptr;
    }

    if (g_preDone)
    {
        CloseHandle(g_preDone);
        g_preDone = nullptr;
    }

    return true;
}

bool UiFinishShown() { return g_finishShown; }
bool UiAlive() { return g_alive; }

int UiModal(ModalKind kind, UINT mbFlags, const std::wstring& text)
{
    HWND h = g_hwnd;
    if (!h || !g_alive)
    {
        return 0;
    }

    ModalRequest req{kind, mbFlags, &text, 0};
    DWORD_PTR result = 0;
    // SendMessageTimeout keeps the MSI thread from hanging forever if the UI thread dies while the box is open.
    if (!SendMessageTimeoutW(h, WM_EUI_MODAL, 0, reinterpret_cast<LPARAM>(&req), SMTO_NORMAL, 0x7FFFFFFF, &result))
    {
        return 0;
    }

    return req.result;
}

#ifdef INSTALLO_EUI_PREVIEW
// Developer preview: rundll32 InstalloEmbeddedUi.dll,PreviewEmbeddedUIW page=folder lang=he dark=1 pct=40 shot=C:\x.png
// A custom page: page=custom:database (a built in sample), optionally pages=C:\path\pages.json to preview a real definition.
// The command line is split at spaces, so the real project comes in a file: config=C:\x\preview.cfg holds UTF-8 lines
// "key=value" (values may contain spaces) for product, version, vendor, dir, logo (png path), license (rtf path) and
// pages (pages.json path). A key in the file wins over the same key on the command line.
const char kSamplePages[] = u8R"JSON({"version":1,"pages":[
{"id":"database","title":"Database connection","description":"Where should Contoso Sample store its data?","when":"&Server=3","fields":[
 {"id":"DB_SERVER","label":"Server","type":"text","default":"localhost","required":true,"hint":"Host name or IP address"},
 {"id":"DB_AUTH","label":"Authentication","type":"choice","options":["Windows","SQL"],"default":"Windows"},
 {"id":"DB_USER","label":"User","type":"text","when":"DB_AUTH = \"SQL\""},
 {"id":"DB_PASS","label":"Password","type":"password","when":"DB_AUTH = \"SQL\""},
 {"id":"DB_PORT","label":"Port","type":"port","default":"1433"}],
 "actions":[{"label":"Test connection","run":"test-sql","arguments":"Server=[DB_SERVER],[DB_PORT];User=[DB_USER];Password=[DB_PASS];Auth=[DB_AUTH]"}]},
{"id":"options","title":"Options","description":"A few more settings.","fields":[
 {"id":"DATA_DIR","label":"Data folder","type":"path","default":"C:\\ProgramData\\Contoso"},
 {"id":"SITE_URL","label":"Site URL","type":"url","hint":"For example https://example.com"},
 {"id":"ADMIN_EMAIL","label":"Admin e-mail","type":"email"},
 {"id":"WORKERS","label":"Workers","type":"number","min":1,"max":32,"default":"4"},
 {"id":"MODE","label":"Mode","type":"choice","options":["A","B","C","D","E","F"],"default":"A"},
 {"id":"TELEMETRY","label":"Send diagnostics","type":"checkbox","default":"1"}],
 "actions":[{"label":"Check folder","run":"test-path","arguments":"Path=[DATA_DIR]"}]}]})JSON";

std::string ReadWholeFile(const std::wstring& path)
{
    // A file the caller has just written can be held for a moment by a virus scanner or the indexer: share with everybody and try again
    // for a short while instead of drawing the sample project because one open failed (the picture of a preview must not depend on timing).
    for (int attempt = 0; attempt < 40; attempt++)
    {
        HANDLE f = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
        if (f == INVALID_HANDLE_VALUE)
        {
            const DWORD error = GetLastError();
            if (error != ERROR_SHARING_VIOLATION && error != ERROR_ACCESS_DENIED && error != ERROR_LOCK_VIOLATION)
            {
                return std::string(); // missing file: nothing to wait for
            }

            Sleep(50);
            continue;
        }

        std::string data;
        LARGE_INTEGER size{};
        if (GetFileSizeEx(f, &size) && size.QuadPart > 0 && size.QuadPart < 4 * 1024 * 1024)
        {
            data.resize(static_cast<size_t>(size.QuadPart));
            DWORD read = 0;
            ReadFile(f, data.data(), static_cast<DWORD>(data.size()), &read, nullptr);
            data.resize(read);
        }

        CloseHandle(f);
        if (!data.empty() || (size.QuadPart == 0 && attempt >= 2))
        {
            return data;
        }

        Sleep(50);
    }

    return std::string();
}

std::wstring Utf8ToWide(const std::string& text)
{
    if (text.empty())
    {
        return L"";
    }

    const int n = MultiByteToWideChar(CP_UTF8, 0, text.data(), static_cast<int>(text.size()), nullptr, 0);
    std::wstring wide(static_cast<size_t>(n > 0 ? n : 0), L'\0');
    if (n > 0)
    {
        MultiByteToWideChar(CP_UTF8, 0, text.data(), static_cast<int>(text.size()), wide.data(), n);
    }

    return wide;
}

/// Three features with a nested one, for the preview of the features screen when the project has none to choose.
std::vector<pages::Feature> SampleFeatures(bool hebrew)
{
    const auto make = [](const wchar_t* id, const wchar_t* parent, const wchar_t* title, const wchar_t* description, bool isDefault, bool required, long long size)
    {
        pages::Feature f;
        f.id = id;
        f.parent = parent;
        f.title = title;
        f.description = description;
        f.isDefault = isDefault;
        f.required = required;
        f.size = size;
        return f;
    };

    if (hebrew)
    {
        return {make(L"App", L"", L"קבצי התוכנה", L"הקבצים הדרושים להפעלת התוכנה", true, true, 52428800),
                make(L"Tools", L"", L"כלי שורת פקודה", L"מוסיף את הפקודה sample ל-PATH", true, false, 4194304),
                make(L"Completion", L"Tools", L"השלמה אוטומטית", L"", false, false, 262144),
                make(L"Samples", L"", L"פרויקטים לדוגמה", L"דוגמאות שמראות איך מתחילים", false, false, 10485760)};
    }

    return {make(L"App", L"", L"Application files", L"The files the program needs to run.", true, true, 52428800),
            make(L"Tools", L"", L"Command line tools", L"Adds the sample command to the PATH.", true, false, 4194304),
            make(L"Completion", L"Tools", L"Shell completion", L"", false, false, 262144),
            make(L"Samples", L"", L"Sample projects", L"Examples that show how to get started.", false, false, 10485760)};
}

void UiPreviewRun(const wchar_t* commandLine)
{
    std::wstring cl = commandLine ? commandLine : L"";
    std::map<std::wstring, std::wstring> fromFile;
    {
        const size_t at = cl.find(L"config=");
        if (at != std::wstring::npos)
        {
            size_t end = cl.find(L' ', at);
            if (end == std::wstring::npos)
            {
                end = cl.size();
            }

            const std::string raw = ReadWholeFile(cl.substr(at + 7, end - at - 7));
            size_t pos = 0;
            while (pos < raw.size())
            {
                size_t eol = raw.find('\n', pos);
                if (eol == std::string::npos)
                {
                    eol = raw.size();
                }

                std::string line = raw.substr(pos, eol - pos);
                pos = eol + 1;
                if (!line.empty() && line.back() == '\r')
                {
                    line.pop_back();
                }

                const size_t eq = line.find('=');
                if (eq != std::string::npos && eq > 0)
                {
                    fromFile[Utf8ToWide(line.substr(0, eq))] = Utf8ToWide(line.substr(eq + 1));
                }
            }
        }
    }

    auto get = [&](const wchar_t* key) -> std::wstring
    {
        if (const auto found = fromFile.find(key); found != fromFile.end())
        {
            return found->second;
        }

        const std::wstring k = std::wstring(key) + L"=";
        const size_t at = cl.find(k);
        if (at == std::wstring::npos)
        {
            return L"";
        }

        size_t end = cl.find(L' ', at);
        if (end == std::wstring::npos)
        {
            end = cl.size();
        }

        return cl.substr(at + k.size(), end - at - k.size());
    };

    Config cfg;
    cfg.productName = L"Contoso Sample";
    cfg.productVersion = L"2.4.1";
    cfg.manufacturer = L"Contoso Ltd";
    cfg.installDir = L"C:\\Program Files\\Contoso\\Sample\\";
    if (const std::wstring v = get(L"product"); !v.empty()) cfg.productName = v;
    if (const std::wstring v = get(L"version"); !v.empty()) cfg.productVersion = v;
    if (const std::wstring v = get(L"vendor"); !v.empty()) cfg.manufacturer = v;
    if (const std::wstring v = get(L"dir"); !v.empty()) cfg.installDir = v;
    cfg.logoPath = get(L"logo");
    cfg.iconPath = get(L"icon");
    cfg.launchPath = get(L"launch"); // ui.launchAfterInstall: the program shown as a checkbox on the success screen
    if (const std::wstring v = get(L"accent"); !v.empty())
    {
        cfg.accent = ParseAccent(v);
    }

    if (const std::wstring v = get(L"resources"); !v.empty())
    {
        // folder with the resource files of the project (img0, img1, ... of the image blocks)
        cfg.resourcePath = v.back() == L'\\' ? v : v + L"\\";
    }

    for (int i = 0; i < 64; i++)
    {
        // img0=<full path>, img1=... : the PNG files of the image blocks
        const std::wstring name = L"img" + std::to_wstring(i);
        if (const std::wstring v = get(name.c_str()); !v.empty())
        {
            cfg.imageFiles[name] = v;
        }
    }

    cfg.flow = Flow::Install;
    cfg.preview = true;
    if (get(L"trial") == L"1")
    {
        // interactive trial (installo try): the real window and pages, a simulated install; programs are never started and nothing is installed
        cfg.preview = false;
        cfg.trial = true;
        cfg.interactiveFinish = true;
        cfg.trialSuffix = get(L"trialsuffix");
        cfg.trialRunNotice = get(L"trialnotice");
        for (const auto& [key, value] : fromFile)
        {
            if ((key.rfind(L"doc", 0) == 0 && key.size() > 3 && iswdigit(key[3])) || (key.rfind(L"chk", 0) == 0 && key.size() > 3 && iswdigit(key[3])))
            {
                cfg.imageFiles[key] = value; // bundled files: "doc0.html=<source file>"
            }
            else if (key.rfind(L"step", 0) == 0 && key.size() > 4 && iswdigit(key[4]))
            {
                // "step<N>=<text>": the progress text of a step (the build writes them in the order the steps run)
                cfg.trialSteps.push_back(value);
            }
            else if (key.rfind(L"file:", 0) == 0)
            {
                cfg.trialFiles[key.substr(5)] = value; // installed files: "file:app\\readme.txt=<source file>" (lower case, backslashes)
            }
        }
    }
    cfg.needsElevation = get(L"shield") == L"1";
    cfg.hebrew = get(L"lang") == L"he";
    cfg.rtl = cfg.hebrew || get(L"rtl") == L"1";
    if (const std::wstring v = get(L"strings"); !v.empty())
    {
        // strings=<file>: the strings resource of the language (any language; en and he are built in), as the build writes it
        LoadOverrides(ReadWholeFile(v));
        if (OverrideMeta().hasBase) cfg.hebrew = OverrideMeta().baseHebrew;
        if (OverrideMeta().hasRtl) cfg.rtl = OverrideMeta().rtl;
    }
    const std::string licenseFile = get(L"license").empty() ? std::string() : ReadWholeFile(get(L"license"));
    cfg.licenseRtf = cfg.trial ? licenseFile : !licenseFile.empty() ? licenseFile : "{\\rtf1\\ansi\\deff0 {\\fonttbl{\\f0 Segoe UI;}}\\f0\\fs20 \\b License terms\\b0\\par This is sample license text. You may use this software at your own risk.\\par\\par Second paragraph with more words to fill the box.\\par}";
    if (get(L"old") == L"1")
    {
        cfg.oldVersion = L"2.3.0";
        cfg.oldVersionKnown = true;
    }

    if (const std::wstring v = get(L"scale"); !v.empty())
    {
        // the factor of the request (1 = 100 percent); the server accepts 0.5 to 4
        const double factor = _wtof(v.c_str());
        g_previewDpi = factor >= 0.5 && factor <= 4.0 ? static_cast<UINT>(std::lround(96.0 * factor)) : 0;
    }

    const std::wstring dark = get(L"dark");
    g_pictureMode = !get(L"shot").empty();
    g_layoutPath = get(L"layout");
    g_forceDark = dark.empty() ? -1 : (dark == L"1" ? 1 : 0);
    const std::wstring page = get(L"page");
    Page p = Page::Welcome;
    std::wstring customId;
    if (page.rfind(L"custom:", 0) == 0)
    {
        p = Page::Custom;
        customId = page.substr(7);
        const std::wstring file = get(L"pages");
        const std::string json = file.empty() ? std::string(kSamplePages) : ReadWholeFile(file);
        if (!pages::ParseModel(json, cfg.pageModel, &ProjectText))
        {
            MessageBoxW(nullptr, L"pages.json could not be read.", L"Installo preview", MB_OK | MB_ICONERROR);
            return;
        }

        if (file.empty())
        {
            cfg.pageModel.atoms[L"&Server=3"] = true;
        }
    }
    else if (!get(L"pages").empty() && !pages::ParseModel(ReadWholeFile(get(L"pages")), cfg.pageModel, &ProjectText))
    {
        MessageBoxW(nullptr, L"pages.json could not be read.", L"Installo preview", MB_OK | MB_ICONERROR);
        return;
    }
    else if (page == L"license") p = Page::License;
    else if (page == L"folder") p = Page::Folder;
    else if (page == L"features") p = Page::Features;
    else if (page == L"ready") p = Page::Ready;
    else if (page == L"maint") p = Page::Maint;
    else if (page == L"progress") p = Page::Progress;
    else if (page == L"ok" || page == L"fail" || page == L"cancel") p = Page::Finish;
    if (p == Page::Features && cfg.pageModel.features.empty())
    {
        cfg.pageModel.features = SampleFeatures(cfg.hebrew); // the project has nothing to choose: show what the screen looks like
    }

    if (cfg.oldVersionKnown)
    {
        cfg.pageModel.props[L"INSTALLO_OLDER_FOUND"] = cfg.oldVersion; // an upgrade: the conditions and the flow of the screens see it
    }

    const Result result = page == L"fail" ? Result::Failed : page == L"cancel" ? Result::Cancelled : Result::Success;
    const std::wstring pct = get(L"pct");

    g_ready = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    g_preDone = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
    using SetCtx = DPI_AWARENESS_CONTEXT(WINAPI*)(DPI_AWARENESS_CONTEXT);
    const SetCtx setCtx = Proc<SetCtx>(L"user32.dll", "SetThreadDpiAwarenessContext");
    if (setCtx)
    {
        setCtx(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
    }

    Wnd wnd(cfg);
    g_wnd = &wnd;
    if (wnd.Create() && cfg.trial)
    {
        // one trial window at a time: the previous one (of any process) is asked to close; this window's handle is left for the next trial
        HANDLE map = CreateFileMappingW(INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE, 0, sizeof(unsigned long long), L"Local\\InstalloTrialWindow");
        if (map)
        {
            if (auto* slot = static_cast<volatile unsigned long long*>(MapViewOfFile(map, FILE_MAP_ALL_ACCESS, 0, 0, sizeof(unsigned long long))))
            {
                const HWND previous = reinterpret_cast<HWND>(static_cast<ULONG_PTR>(*slot));
                if (previous && IsWindow(previous))
                {
                    wchar_t cls[64] = {};
                    GetClassNameW(previous, cls, 64);
                    if (wcscmp(cls, kClass) == 0)
                    {
                        PostMessageW(previous, WM_EUI_TRIALQUIT, 0, 0);
                    }
                }

                *slot = static_cast<unsigned long long>(reinterpret_cast<ULONG_PTR>(wnd.Hwnd()));
                UnmapViewOfFile(const_cast<unsigned long long*>(slot));
            }
        }

        PlaceWindow(wnd.Hwnd(), DpiOf(wnd.Hwnd()));
        ShowWindow(wnd.Hwnd(), SW_SHOW);
        wnd.Begin();
        RunLoop(wnd);
        if (map)
        {
            CloseHandle(map);
        }
    }
    else if (!cfg.trial && wnd.Hwnd())
    {
        PlaceWindow(wnd.Hwnd(), DpiOf(wnd.Hwnd()));
        const bool shotOnly = !get(L"shot").empty();
        if (shotOnly)
        {
            // Studio asks for a picture only: keep the window off screen, out of the taskbar and never active.
            SetWindowLongPtrW(wnd.Hwnd(), GWL_EXSTYLE, (GetWindowLongPtrW(wnd.Hwnd(), GWL_EXSTYLE) | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE) & ~WS_EX_APPWINDOW);
            SetWindowPos(wnd.Hwnd(), nullptr, -32000, -32000, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
        }

        if (shotOnly)
        {
            EnableWindow(wnd.Hwnd(), FALSE); // the picture window takes no keys or clicks: a key typed in another program must not change the page
        }

        ShowWindow(wnd.Hwnd(), shotOnly ? SW_SHOWNOACTIVATE : SW_SHOW);
        if (!customId.empty())
        {
            wnd.PreviewCustom(customId);
        }
        else
        {
            wnd.PreviewSetup(p, pct.empty() ? 42 : _wtoi(pct.c_str()), result);
        }

        const std::wstring shot = get(L"shot");
        if (!shot.empty())
        {
            wnd.ScheduleShot(shot);
        }

        RunLoop(wnd);
    }
}
#endif

} // namespace eui
