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
#include <richedit.h>
#include <shellapi.h>
#include <shlobj.h>
#include <shobjidl.h>
#include <uxtheme.h>
#include <wincodec.h>
#include <windowsx.h>
#include <wrl/client.h>

#include <cmath>
#include <cstdio>
#include <cwchar>
#include <map>
#include <memory>

#pragma comment(lib, "d2d1.lib")
#pragma comment(lib, "dwrite.lib")
#pragma comment(lib, "dwmapi.lib")
#pragma comment(lib, "uxtheme.lib")
#pragma comment(lib, "windowscodecs.lib")
#pragma comment(lib, "ole32.lib")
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
constexpr UINT WM_EUI_TEST = WM_APP + 5;
constexpr int kFieldIdBase = 10000;  // custom page controls: 16 ids per field (main, browse, reveal, radios)
constexpr int kActionIdBase = 20000; // custom page test buttons
constexpr float kHostX = 26.0f;      // the page host (scrolling area of a custom page) inside the card, in DIPs
constexpr float kHostY = 98.0f;

enum ControlId
{
    ID_BACK = 1001, ID_NEXT, ID_BROWSE, ID_PATH, ID_ACCEPT, ID_LICENSE, ID_REPAIR, ID_REMOVE, ID_COPY, ID_PAGEHOST = 1100,
};

enum class Page { Welcome, License, Folder, Ready, Maint, Progress, Finish, Custom };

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

int g_forceDark = -1; // preview only: -1 follow the system, 0 light, 1 dark

Palette MakePalette()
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
        D2D1_COLOR_F accent = SystemAccent();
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

UINT DpiOf(HWND hwnd)
{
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
    explicit Wnd(const Config& cfg) : cfg_(cfg) {}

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
    void PaintHost(HWND hostWnd);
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
    HWND Ctl(int id) const { return GetDlgItem(hwnd_, id); }
    void Show(int id, bool visible);
    void LoadLicense();
    void LoadLogo();
    void TryMica();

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
        bool touched = false;              // show inline problems (after the field lost focus or Next was pressed)
        bool visible = true;
        bool revealed = false;
        pages::Problem problem = pages::Problem::None;
        PathCheck pathCheck = PathCheck::Ok;
        float y = 0.0f, h = 0.0f;          // host local DIPs, in content coordinates
    };

    struct ActionView
    {
        const pages::Action* def = nullptr;
        HWND button = nullptr;
        ActionState state = ActionState::Idle;
        std::wstring text;
        unsigned gen = 0;
        float y = 0.0f;
    };

    struct PageView
    {
        std::vector<FieldView> fields;
        std::vector<ActionView> actions;
    };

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
    bool ValidateCurrent();
    void CollectProperties();
    void RunAction(int pageIdx, int actionIdx);
    void OnTestDone(LPARAM lp);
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
};

D2D1_RECT_F Wnd::Mir(float x, float y, float w, float h) const
{
    float l = S(x), t = S(y), r = S(x + w), b = S(y + h);
    if (rtl_)
    {
        const float width = S(kW);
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
    logo_.Reset();
    brush_.Reset();
    rt_.Reset();
}

void Wnd::LoadLogo()
{
    if (cfg_.logoPath.empty() || !wic_)
    {
        return;
    }

    ComPtr<IWICBitmapDecoder> decoder;
    if (FAILED(wic_->CreateDecoderFromFilename(cfg_.logoPath.c_str(), nullptr, GENERIC_READ, WICDecodeMetadataCacheOnLoad, &decoder)))
    {
        return;
    }

    ComPtr<IWICBitmapFrameDecode> frame;
    ComPtr<IWICFormatConverter> converter;
    if (FAILED(decoder->GetFrame(0, &frame)) || FAILED(wic_->CreateFormatConverter(&converter)))
    {
        return;
    }

    if (SUCCEEDED(converter->Initialize(frame.Get(), GUID_WICPixelFormat32bppPBGRA, WICBitmapDitherTypeNone, nullptr, 0.0,
                                        WICBitmapPaletteTypeMedianCut)))
    {
        logoSource_ = converter;
    }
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
    pal_ = MakePalette();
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
    return cfg_.productName + L" " + Tr(Str::SetupSuffix);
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
    HWND accept = CreateWindowExW(rtlEx, L"BUTTON", Tr(Str::LicenseAccept), WS_CHILD | WS_TABSTOP | BS_AUTOCHECKBOX | BS_MULTILINE, 0, 0, 10, 10, hwnd_,
                                  reinterpret_cast<HMENU>(static_cast<INT_PTR>(ID_ACCEPT)), inst, nullptr);
    HWND path = CreateWindowExW(0, L"EDIT", L"", WS_CHILD | WS_TABSTOP | ES_AUTOHSCROLL, 0, 0, 10, 10, hwnd_,
                                reinterpret_cast<HMENU>(static_cast<INT_PTR>(ID_PATH)), inst, nullptr);
    CreateCustom();
    button(ID_BROWSE, Tr(Str::Browse), 0);
    button(ID_REPAIR, Tr(Str::MaintRepair), 0);
    button(ID_REMOVE, Tr(Str::MaintRemove), 0);
    button(ID_COPY, Tr(Str::CopyDetails), 0);
    button(ID_BACK, Tr(Str::Back), 0);
    button(ID_NEXT, Tr(Str::Next), 0);
    button(IDCANCEL, Tr(Str::Cancel), 0);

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

    brushCard_ = CreateSolidBrush(pal_.cCard);
    brushField_ = CreateSolidBrush(pal_.cField);
    const wchar_t* theme = pal_.dark && !pal_.highContrast ? L"DarkMode_Explorer" : nullptr;
    for (int id : std::initializer_list<int>{ID_LICENSE, ID_ACCEPT, ID_PATH})
    {
        HWND c = Ctl(id);
        if (c)
        {
            SetWindowTheme(c, theme, nullptr);
        }
    }

    if (host_)
    {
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
    for (int id : std::initializer_list<int>{ID_LICENSE, ID_ACCEPT, ID_PATH, ID_BROWSE, ID_REPAIR, ID_REMOVE, ID_COPY, ID_BACK, ID_NEXT, IDCANCEL})
    {
        HWND c = Ctl(id);
        if (c)
        {
            SendMessageW(c, WM_SETFONT, reinterpret_cast<WPARAM>(font_), FALSE);
        }
    }

    const float by = kH - kFooterH + 16.0f;
    const float bw = 104.0f, bh = 32.0f;
    MoveCtl(IDCANCEL, kW - 24.0f - bw, by, bw, bh);
    MoveCtl(ID_NEXT, kW - 24.0f - bw - 8.0f - bw, by, bw, bh);
    MoveCtl(ID_BACK, kW - 24.0f - 3 * bw - 16.0f, by, bw, bh);
    MoveCtl(ID_COPY, 24.0f, by, 148.0f, bh);

    MoveCtl(ID_LICENSE, 36.0f, 108.0f, 568.0f, 236.0f);
    MoveCtl(ID_ACCEPT, 36.0f, 356.0f, 568.0f, 32.0f);

    MoveCtl(ID_BROWSE, 500.0f, 150.0f, 100.0f, 36.0f);
    MoveCtl(ID_PATH, 50.0f, 158.0f, 424.0f, 20.0f);
    MoveCtl(ID_REPAIR, kMargin, 120.0f, kW - 2 * kMargin, 84.0f);
    MoveCtl(ID_REMOVE, kMargin, 216.0f, kW - 2 * kMargin, 84.0f);
    LayoutCustom();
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
    page_ = page;
    const bool pre = preflowActive_ && page != Page::Progress && page != Page::Finish;

    Show(ID_LICENSE, page == Page::License);
    Show(ID_ACCEPT, page == Page::License);
    Show(ID_PATH, page == Page::Folder);
    Show(ID_BROWSE, page == Page::Folder);
    ShowCustom();
    Show(ID_REPAIR, page == Page::Maint);
    Show(ID_REMOVE, page == Page::Maint);
    Show(ID_COPY, page == Page::Finish && finishResult_ == Result::Failed);
    Show(ID_BACK, pre && idx_ > 0);
    Show(ID_NEXT, page != Page::Maint && page != Page::Progress);
    Show(IDCANCEL, page != Page::Finish && !(page == Page::Progress && !State().cancelVisible));

    const wchar_t* nextText = Tr(Str::Next);
    if (page == Page::Ready)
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

    EnableWindow(Ctl(ID_NEXT), enable ? TRUE : FALSE);
    EnableWindow(Ctl(IDCANCEL), cancelling_ ? FALSE : TRUE);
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

    ComPtr<IDWriteTextFormat> fmt;
    if (FAILED(dw_->CreateTextFormat(display ? familyDisplay_.c_str() : family_.c_str(), nullptr, weight, DWRITE_FONT_STYLE_NORMAL,
                                     DWRITE_FONT_STRETCH_NORMAL, S(size), L"", &fmt)))
    {
        return 0.0f;
    }

    fmt->SetReadingDirection(rtl_ ? DWRITE_READING_DIRECTION_RIGHT_TO_LEFT : DWRITE_READING_DIRECTION_LEFT_TO_RIGHT);
    fmt->SetTextAlignment(center ? DWRITE_TEXT_ALIGNMENT_CENTER : DWRITE_TEXT_ALIGNMENT_LEADING);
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
    Text(sub, x, 24.0f + std::max(h, 30.0f) + 4.0f, w, 40.0f, 13.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.textDim);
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
    auto ex = [&](Str s) { return Expand(Tr(s), product, version, cfg_.oldVersion, dir_); };

    // footer
    FillR(0, kH - kFooterH, kW, kFooterH, pal_.footer);
    FillR(0, kH - kFooterH, kW, 1.0f, pal_.footerLine);

    switch (page_)
    {
    case Page::Welcome:
    {
        float y = 48.0f;
        if (logo_)
        {
            const D2D1_SIZE_F sz = logo_->GetSize();
            const float lh = 72.0f;
            const float lw = sz.height > 0 ? lh * sz.width / sz.height : lh;
            const D2D1_RECT_F dest = Mir(kMargin, y, std::min(lw, 200.0f), lh);
            rt_->DrawBitmap(logo_.Get(), dest);
        }
        else
        {
            FillR(kMargin, y, 72.0f, 72.0f, pal_.accent, 16.0f);
            const std::wstring letter = product.empty() ? L"I" : std::wstring(1, product[0]);
            Text(letter, kMargin, y, 72.0f, 72.0f, 36.0f, DWRITE_FONT_WEIGHT_SEMI_BOLD, pal_.accentText, true, false, true, false, true);
        }

        y += 72.0f + 28.0f;
        y += Text(ex(Str::WelcomeTitle), kMargin, y, kW - 2 * kMargin, 80.0f, 28.0f, DWRITE_FONT_WEIGHT_SEMI_BOLD, pal_.text, false, true, false, false, true) + 12.0f;
        y += Text(cfg_.oldVersionKnown ? ex(Str::UpgradeText) : ex(Str::WelcomeText), kMargin, y, kW - 2 * kMargin, 100.0f, 15.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.text) + 12.0f;
        Text(ex(Str::WelcomeHint), kMargin, y, kW - 2 * kMargin, 30.0f, 13.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.textDim);
        if (!cfg_.manufacturer.empty())
        {
            Text(cfg_.manufacturer, kMargin, kH - kFooterH - 36.0f, kW - 2 * kMargin, 24.0f, 12.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.textDim);
        }

        break;
    }
    case Page::License:
        DrawHeader(ex(Str::LicenseTitle), ex(Str::LicenseSub), kMargin);
        FillR(24.0f, 96.0f, 592.0f, 304.0f, pal_.card, 8.0f);
        StrokeR(24.0f, 96.0f, 592.0f, 304.0f, pal_.cardBorder, 8.0f);
        break;
    case Page::Folder:
    {
        DrawHeader(ex(Str::FolderTitle), ex(Str::FolderSub), kMargin);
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
        DrawHeader(ex(repair ? Str::ReadyRepairTitle : remove ? Str::ReadyRemoveTitle : Str::ReadyTitle),
                   ex(repair ? Str::ReadyRepairSub : remove ? Str::ReadyRemoveSub : Str::ReadySub), kMargin);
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
        DrawHeader(ex(Str::MaintTitle), ex(Str::MaintSub), kMargin);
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
        DrawHeader(ex(head), ex(Str::ProgressSub), kMargin);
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
        std::wstring title = ok ? ex(okTitle) : cancelled ? ex(Str::CancelledTitle) : ex(Str::FailTitle);
        std::wstring sub = ok ? ex(Str::DoneSub) : cancelled ? ex(Str::CancelledSub) : ex(Str::FailSub);
        DrawStatusIcon(kMargin, 28.0f, 40.0f, ok || cancelled);
        DrawHeader(title, sub, kMargin + 56.0f);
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
    const bool primary = id == ID_NEXT;
    const bool big = id == ID_REPAIR || id == ID_REMOVE;
    const bool disabled = (dis.itemState & ODS_DISABLED) != 0;
    const bool pressed = (dis.itemState & ODS_SELECTED) != 0;
    const bool focus = (dis.itemState & ODS_FOCUS) != 0;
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

    const bool inFooter = id == ID_NEXT || id == ID_BACK || id == IDCANCEL || id == ID_COPY;
    const D2D1_COLOR_F parentBg = inFooter ? pal_.footer : id >= kFieldIdBase ? pal_.card : pal_.bg;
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

    rt_->BindDC(dis.hDC, &rc);
    rt_->BeginDraw();
    rt_->Clear(parentBg);
    const float rad = S(big ? 8.0f : 6.0f);
    brush_->SetColor(fill);
    rt_->FillRoundedRectangle(D2D1::RoundedRect(D2D1::RectF(0.5f, 0.5f, static_cast<float>(w) - 0.5f, static_cast<float>(h) - 0.5f), rad, rad), brush_.Get());
    brush_->SetColor(border);
    rt_->DrawRoundedRectangle(D2D1::RoundedRect(D2D1::RectF(0.5f, 0.5f, static_cast<float>(w) - 0.5f, static_cast<float>(h) - 0.5f), rad, rad), brush_.Get(), 1.0f);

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

        ComPtr<IDWriteTextFormat> fmt;
        ComPtr<IDWriteTextLayout> layout;
        if (FAILED(dw_->CreateTextFormat(family_.c_str(), nullptr, weight, DWRITE_FONT_STYLE_NORMAL, DWRITE_FONT_STRETCH_NORMAL, S(sizeDip), L"", &fmt)))
        {
            return layout;
        }

        fmt->SetReadingDirection(rtl_ ? DWRITE_READING_DIRECTION_RIGHT_TO_LEFT : DWRITE_READING_DIRECTION_LEFT_TO_RIGHT);
        fmt->SetTextAlignment(center ? DWRITE_TEXT_ALIGNMENT_CENTER : DWRITE_TEXT_ALIGNMENT_LEADING);
        fmt->SetParagraphAlignment(vcenter ? DWRITE_PARAGRAPH_ALIGNMENT_CENTER : DWRITE_PARAGRAPH_ALIGNMENT_NEAR);
        fmt->SetWordWrapping(DWRITE_WORD_WRAPPING_NO_WRAP);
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
        const bool shield = primary && cfg_.needsElevation && page_ == Page::Ready && !disabled;
        const float iconW = shield ? S(16.0f) + S(8.0f) : 0.0f;
        auto l = layoutFor(text, 14.0f, DWRITE_FONT_WEIGHT_NORMAL, static_cast<float>(w) - S(12.0f) - iconW, static_cast<float>(h), true, true, true);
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
            l->SetMaxWidth(m.widthIncludingTrailingWhitespace + 1.0f);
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

void Wnd::FinishPreflow(bool cancelled)
{
    g_choice.cancelled = cancelled;
    g_choice.action = action_;
    g_choice.installDir = dir_;
    g_choice.dirChanged = _wcsicmp(dir_.c_str(), cfg_.installDir.c_str()) != 0;
    preflowActive_ = false;
    if (!cancelled)
    {
        CollectProperties();
        ShowPage(Page::Progress);
    }

    SetEvent(g_preDone);
}

void Wnd::RequestCancel()
{
    if (page_ == Page::Finish)
    {
        DestroyWindow(hwnd_);
        return;
    }

    if (cancelling_)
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
    if (page_ == Page::Finish)
    {
        DestroyWindow(hwnd_);
        return;
    }

    if (page_ == Page::Folder)
    {
        dir_ = PathText();
        dirCheck_ = CheckInstallDir(dir_);
        if (dirCheck_ != PathCheck::Ok)
        {
            UpdateNextEnabled();
            InvalidateRect(hwnd_, nullptr, FALSE);
            return;
        }
    }

    if (page_ == Page::Custom && !ValidateCurrent())
    {
        return;
    }

    if (page_ == Page::Ready)
    {
        FinishPreflow(false);
        return;
    }

    if (idx_ + 1 < seq_.size())
    {
        idx_++;
        while (idx_ + 1 < seq_.size() && !SeqVisible(idx_))
        {
            idx_++; // a custom page whose condition does not hold
        }

        ShowPage(seq_[idx_]);
    }
}

void Wnd::OnBack()
{
    if (page_ == Page::Folder)
    {
        dir_ = PathText();
    }

    if (idx_ > 0)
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
    {
        std::lock_guard<std::mutex> g(State().lock);
        target_ = State().tracker.Percent();
        hasTotal = State().tracker.HasTotal();
        scriptRunning = State().tracker.ScriptRunning();
    }

    indeterminate_ = !hasTotal || scriptRunning;
    if (ReducedMotion() || target_ < shown_)
    {
        shown_ = target_;
    }

    SetTaskbar(static_cast<int>(shown_), false, false);
    UpdateTitle();
    const bool cancelVisible = State().cancelVisible && !cancelling_;
    ShowWindow(Ctl(IDCANCEL), State().cancelVisible ? SW_SHOWNA : SW_HIDE);
    EnableWindow(Ctl(IDCANCEL), cancelVisible ? TRUE : FALSE);
    InvalidateRect(hwnd_, nullptr, FALSE);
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
            InvalidateRect(hwnd_, nullptr, FALSE);
        }
        else if (code == EN_SETFOCUS || code == EN_KILLFOCUS)
        {
            InvalidateRect(hwnd_, nullptr, FALSE);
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
            action_ = id == ID_REPAIR ? Action::Repair : Action::Remove;
            idx_ = 1;
            ShowPage(Page::Ready);
        }
        break;
    case ID_COPY:
        CopyDetails();
        break;
    default:
        if (id >= kFieldIdBase)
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
        SetBkColor(dc, pal_.cCard);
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
            pal_ = MakePalette();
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
        }
        else if (wp == kShotTimer)
        {
            KillTimer(hwnd, kShotTimer);
            Capture(shotPath_.c_str());
            DestroyWindow(hwnd);
        }
        else if (wp == kSpinTimer)
        {
            spin_++;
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
    case WM_EUI_MODAL:
    {
        auto* req = reinterpret_cast<ModalRequest*>(lp);
        req->result = Modal(*req);
        return 1;
    }
    case WM_CLOSE:
        if (page_ == Page::Finish)
        {
            DestroyWindow(hwnd);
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
        ShowPage(seq_[0]);
    }
    else
    {
        ShowPage(Page::Progress);
        OnProgressUpdate();
    }
}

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

void Wnd::CreateCustom()
{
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

    const DWORD rtlEx = rtl_ ? WS_EX_LAYOUTRTL : 0;
    int globalField = 0, globalAction = 0;
    for (size_t pi = 0; pi < cfg_.pageModel.pages.size(); pi++)
    {
        const pages::PageDef& page = cfg_.pageModel.pages[pi];
        PageView view;
        for (const pages::Field& field : page.fields)
        {
            FieldView fv;
            fv.def = &field;
            fv.baseId = kFieldIdBase + globalField * 16;
            const auto it = cfg_.pageModel.props.find(field.id);
            fv.value = it != cfg_.pageModel.props.end() ? it->second : field.def;
            fieldIndex_.push_back({static_cast<int>(pi), static_cast<int>(view.fields.size())});
            globalField++;

            const auto idOf = [&](int slot) { return reinterpret_cast<HMENU>(static_cast<INT_PTR>(fv.baseId + slot)); };
            switch (field.type)
            {
            case pages::FieldType::Checkbox:
                fv.main = CreateWindowExW(rtlEx, L"BUTTON", field.label.c_str(), WS_CHILD | WS_TABSTOP | WS_GROUP | BS_AUTOCHECKBOX | BS_MULTILINE | BS_NOTIFY,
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

                        HWND r = CreateWindowExW(rtlEx, L"BUTTON", field.options[i].c_str(), style, 0, 0, 10, 10, host_, idOf(3 + static_cast<int>(i)), inst, nullptr);
                        SendMessageW(r, BM_SETCHECK, field.options[i] == fv.value ? BST_CHECKED : BST_UNCHECKED, 0);
                        fv.radios.push_back(r);
                    }

                    fv.main = fv.radios.empty() ? nullptr : fv.radios[0];
                }
                else
                {
                    fv.main = CreateWindowExW(rtl_ ? WS_EX_RIGHT : 0, L"COMBOBOX", L"", WS_CHILD | WS_TABSTOP | WS_GROUP | WS_VSCROLL | CBS_DROPDOWNLIST | CBS_HASSTRINGS,
                                              0, 0, 10, 10, host_, idOf(0), inst, nullptr);
                    for (const auto& o : field.options)
                    {
                        SendMessageW(fv.main, CB_ADDSTRING, 0, reinterpret_cast<LPARAM>(o.c_str()));
                    }

                    SendMessageW(fv.main, CB_SELECTSTRING, static_cast<WPARAM>(-1), reinterpret_cast<LPARAM>(fv.value.c_str()));
                }

                break;
            default:
            {
                DWORD style = WS_CHILD | WS_TABSTOP | WS_GROUP | ES_AUTOHSCROLL;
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
                    SendMessageW(fv.main, EM_SETLIMITTEXT, 1024, 0);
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

            view.fields.push_back(std::move(fv));
        }

        for (const pages::Action& action : page.actions)
        {
            ActionView av;
            av.def = &action;
            av.button = MakeOwnerButton(host_, kActionIdBase + globalAction, action.label.c_str());
            actionIndex_.push_back({static_cast<int>(pi), static_cast<int>(view.actions.size())});
            globalAction++;
            view.actions.push_back(std::move(av));
        }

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
    for (const PageView& view : pageViews_)
    {
        for (const FieldView& fv : view.fields)
        {
            if (fv.def->id == name)
            {
                return fv.value;
            }
        }
    }

    const auto it = cfg_.pageModel.props.find(name);
    return it == cfg_.pageModel.props.end() ? std::wstring() : it->second;
}

bool Wnd::When(const std::wstring& condition) const
{
    pages::CondEnv env;
    env.prop = [this](const std::wstring& name) { return LiveProp(name); };
    env.atoms = &cfg_.pageModel.atoms;
    return pages::EvalCondition(condition, env);
}

bool Wnd::PageVisible(int page) const
{
    return page < 0 || static_cast<size_t>(page) >= cfg_.pageModel.pages.size() || When(cfg_.pageModel.pages[static_cast<size_t>(page)].when);
}

bool Wnd::SeqVisible(size_t index) const
{
    return index >= seqCustom_.size() || PageVisible(seqCustom_[index]);
}

void Wnd::UpdateProblem(FieldView& fv)
{
    const pages::Field& field = *fv.def;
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
    return fv.problem != pages::Problem::None || fv.pathCheck != PathCheck::Ok;
}

void Wnd::RefreshCustom(bool force)
{
    if (!host_ || curCustom_ < 0 || static_cast<size_t>(curCustom_) >= pageViews_.size())
    {
        return;
    }

    PageView& view = pageViews_[static_cast<size_t>(curCustom_)];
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
    if (!host_)
    {
        return;
    }

    MoveCtl(ID_PAGEHOST, kHostX, kHostY, kHostW, kHostH);
    if (curCustom_ < 0 || static_cast<size_t>(curCustom_) >= pageViews_.size())
    {
        return;
    }

    PageView& view = pageViews_[static_cast<size_t>(curCustom_)];
    const auto px = [&](float v) { return static_cast<int>(std::lround(S(v))); };
    const auto mx = [&](float x, float w) { return rtl_ ? kHostW - x - w : x; };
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
        const float ctlH = radios ? kRadioH * static_cast<float>(field.options.size()) : field.type == pages::FieldType::Checkbox ? kRadioH : kCtlH;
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

            place(fv.main, kInputX + 10.0f, y + 6.0f, editW - 20.0f, 20.0f, show);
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
    const float maxScroll = std::max(0.0f, contentH_ - kHostH);
    scrollY_ = std::min(scrollY_, maxScroll);
    SCROLLINFO si{sizeof(si)};
    si.fMask = SIF_RANGE | SIF_PAGE | SIF_POS;
    si.nMin = 0;
    si.nMax = static_cast<int>(std::lround(S(contentH_)));
    si.nPage = static_cast<UINT>(std::lround(S(kHostH)));
    si.nPos = static_cast<int>(std::lround(S(scrollY_)));
    SetScrollInfo(host_, SB_VERT, &si, TRUE);
    ShowScrollBar(host_, SB_VERT, maxScroll > 0.0f);
    InvalidateRect(host_, nullptr, FALSE);
}

void Wnd::ScrollTo(float dip)
{
    const float maxScroll = std::max(0.0f, contentH_ - kHostH);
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
    case SB_PAGEUP: target -= kHostH * 0.9f; break;
    case SB_PAGEDOWN: target += kHostH * 0.9f; break;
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
    else if (bottom + 4.0f > scrollY_ + kHostH)
    {
        ScrollTo(bottom - kHostH + 8.0f);
    }
}

void Wnd::ShowCustom()
{
    const bool on = page_ == Page::Custom && host_ != nullptr;
    if (host_)
    {
        ShowWindow(host_, on ? SW_SHOWNA : SW_HIDE);
    }

    if (!on)
    {
        return;
    }

    curCustom_ = idx_ < seqCustom_.size() ? seqCustom_[idx_] : -1;
    scrollY_ = 0.0f;
    if (curCustom_ >= 0)
    {
        for (FieldView& fv : pageViews_[static_cast<size_t>(curCustom_)].fields)
        {
            fv.value = FieldValue(fv);
            UpdateProblem(fv);
        }
    }

    RefreshCustom(true);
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
        if (!PageVisible(static_cast<int>(i)))
        {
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
}

void Wnd::OnCustomCommand(int id, int code)
{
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
            rt_->Clear(pal_.card);
            rt_->SetTransform(D2D1::Matrix3x2F::Translation(-S(kHostX), -S(kHostY)));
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

void Wnd::DrawCustom()
{
    if (curCustom_ < 0 || static_cast<size_t>(curCustom_) >= pageViews_.size())
    {
        return;
    }

    const PageView& view = pageViews_[static_cast<size_t>(curCustom_)];
    const float top = kHostY - scrollY_; // main DIP of host local y = 0
    const float left = kHostX;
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
            const std::wstring label = field.label + (field.required ? L" *" : L"");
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
            FillR(left + kInputX, y, frameW, kCtlH, pal_.field, 6.0f);
            StrokeR(left + kInputX, y, frameW, kCtlH, showError ? pal_.error : focus ? pal_.accent : pal_.ctrlBorder, 6.0f, focus || showError ? 2.0f : 1.0f);
        }

        const float msgY = y + fv.h + 2.0f;
        if (showError)
        {
            Text(ProblemText(fv), left + kInputX, msgY, kInputW, kMsgH, 12.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.error, false, false);
        }
        else if (!field.hint.empty())
        {
            Text(field.hint, left + kInputX, msgY, kInputW, kMsgH, 12.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.textDim, false, false);
        }
    }

    for (const ActionView& av : view.actions)
    {
        const float y = top + av.y;
        const float sx = left + kInputX + 172.0f + 12.0f;
        if (av.state == ActionState::Running)
        {
            const D2D1_RECT_F r = Mir(sx, y + 7.0f, 18.0f, 18.0f);
            const float cx = (r.left + r.right) / 2.0f, cy = (r.top + r.bottom) / 2.0f, rad = S(7.0f);
            for (int i = 0; i < 8; i++)
            {
                const float angle = (static_cast<float>(i) + static_cast<float>(spin_ % 8)) * 0.785398f;
                D2D1_COLOR_F c = pal_.accent;
                c.a = 0.15f + 0.85f * static_cast<float>(i) / 7.0f;
                brush_->SetColor(c);
                rt_->FillEllipse(D2D1::Ellipse(D2D1::Point2F(cx + rad * std::cos(angle), cy + rad * std::sin(angle)), S(1.9f), S(1.9f)), brush_.Get());
            }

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
    std::string data;
    HANDLE f = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (f == INVALID_HANDLE_VALUE)
    {
        return data;
    }

    LARGE_INTEGER size{};
    if (GetFileSizeEx(f, &size) && size.QuadPart > 0 && size.QuadPart < 4 * 1024 * 1024)
    {
        data.resize(static_cast<size_t>(size.QuadPart));
        DWORD read = 0;
        ReadFile(f, data.data(), static_cast<DWORD>(data.size()), &read, nullptr);
        data.resize(read);
    }

    CloseHandle(f);
    return data;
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
    cfg.flow = Flow::Install;
    cfg.preview = true;
    cfg.needsElevation = get(L"shield") == L"1";
    cfg.hebrew = get(L"lang") == L"he";
    cfg.rtl = cfg.hebrew || get(L"rtl") == L"1";
    const std::string licenseFile = get(L"license").empty() ? std::string() : ReadWholeFile(get(L"license"));
    cfg.licenseRtf = !licenseFile.empty() ? licenseFile : "{\\rtf1\\ansi\\deff0 {\\fonttbl{\\f0 Segoe UI;}}\\f0\\fs20 \\b License terms\\b0\\par This is sample license text. You may use this software at your own risk.\\par\\par Second paragraph with more words to fill the box.\\par}";
    if (get(L"old") == L"1")
    {
        cfg.oldVersion = L"2.3.0";
        cfg.oldVersionKnown = true;
    }

    const std::wstring dark = get(L"dark");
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
        if (!pages::ParseModel(json, cfg.pageModel))
        {
            MessageBoxW(nullptr, L"pages.json could not be read.", L"Installo preview", MB_OK | MB_ICONERROR);
            return;
        }

        if (file.empty())
        {
            cfg.pageModel.atoms[L"&Server=3"] = true;
        }
    }
    else if (page == L"license") p = Page::License;
    else if (page == L"folder") p = Page::Folder;
    else if (page == L"ready") p = Page::Ready;
    else if (page == L"maint") p = Page::Maint;
    else if (page == L"progress") p = Page::Progress;
    else if (page == L"ok" || page == L"fail" || page == L"cancel") p = Page::Finish;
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
    if (wnd.Create())
    {
        PlaceWindow(wnd.Hwnd(), DpiOf(wnd.Hwnd()));
        const bool shotOnly = !get(L"shot").empty();
        if (shotOnly)
        {
            // Studio asks for a picture only: keep the window off screen, out of the taskbar and never active.
            SetWindowLongPtrW(wnd.Hwnd(), GWL_EXSTYLE, (GetWindowLongPtrW(wnd.Hwnd(), GWL_EXSTYLE) | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE) & ~WS_EX_APPWINDOW);
            SetWindowPos(wnd.Hwnd(), nullptr, -32000, -32000, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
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
