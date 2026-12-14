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

enum ControlId
{
    ID_BACK = 1001, ID_NEXT, ID_BROWSE, ID_PATH, ID_ACCEPT, ID_LICENSE, ID_REPAIR, ID_REMOVE, ID_COPY,
};

enum class Page { Welcome, License, Folder, Ready, Maint, Progress, Finish };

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

    Config cfg_;
    HWND hwnd_ = nullptr;
    UINT dpi_ = 96;
    float scale_ = 1.0f;
    bool mica_ = false;
    Palette pal_{};
    bool rtl_ = false;

    Page page_ = Page::Welcome;
    std::vector<Page> seq_;
    size_t idx_ = 0;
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
    const D2D1_COLOR_F parentBg = inFooter ? pal_.footer : pal_.bg;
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

    if (page_ == Page::Ready)
    {
        FinishPreflow(false);
        return;
    }

    if (idx_ + 1 < seq_.size())
    {
        idx_++;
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
    std::wstring probe = PathText();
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
            SetWindowTextW(Ctl(ID_PATH), path);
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
            seq_ = {Page::Welcome};
            if (hasLicense_)
            {
                seq_.push_back(Page::License);
            }

            seq_.push_back(Page::Folder);
            seq_.push_back(Page::Ready);
            break;
        case Flow::Maintenance:
            seq_ = {Page::Maint, Page::Ready};
            break;
        case Flow::RepairReady:
        case Flow::RemoveReady:
            seq_ = {Page::Ready};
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
    BitBlt(mem, 0, 0, w, h, screen, r.left, r.top, SRCCOPY | CAPTUREBLT);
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
// Developer preview: rundll32 InstalloEmbeddedUi.dll,PreviewEmbeddedUI page=folder lang=he dark=1 pct=40 shot=C:\x.png
void UiPreviewRun(const wchar_t* commandLine)
{
    std::wstring cl = commandLine ? commandLine : L"";
    auto get = [&](const wchar_t* key) -> std::wstring
    {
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
    cfg.flow = Flow::Install;
    cfg.preview = true;
    cfg.needsElevation = get(L"shield") == L"1";
    cfg.hebrew = get(L"lang") == L"he";
    cfg.rtl = cfg.hebrew || get(L"rtl") == L"1";
    cfg.licenseRtf = "{\\rtf1\\ansi\\deff0 {\\fonttbl{\\f0 Segoe UI;}}\\f0\\fs20 \\b License terms\\b0\\par This is sample license text. You may use this software at your own risk.\\par\\par Second paragraph with more words to fill the box.\\par}";
    if (get(L"old") == L"1")
    {
        cfg.oldVersion = L"2.3.0";
        cfg.oldVersionKnown = true;
    }

    const std::wstring dark = get(L"dark");
    g_forceDark = dark.empty() ? -1 : (dark == L"1" ? 1 : 0);
    const std::wstring page = get(L"page");
    Page p = Page::Welcome;
    if (page == L"license") p = Page::License;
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
        ShowWindow(wnd.Hwnd(), SW_SHOW);
        wnd.PreviewSetup(p, pct.empty() ? 42 : _wtoi(pct.c_str()), result);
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
