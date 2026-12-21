// Installo bootstrapper: the wizard window (Welcome, Prerequisites, Progress, Finish).
//
// Same look as the Installo Embedded UI: Direct2D (ID2D1DCRenderTarget over a back buffer DIB) and DirectWrite, owner drawn
// buttons, light and dark from the system setting, system accent color (or the bundle accent), per-monitor DPI v2 (manifest),
// right to left via WS_EX_LAYOUTRTL with hand mirrored drawing (see Mir). The install runs on a worker thread; the UI thread
// only reads the shared Progress under its lock.
//
// The prerequisites page is a header, a scrollable list (own child window class, owner drawn like the rest: mouse wheel, styled
// scrollbar, Tab / arrow keys / Space) and a footer note. Progress is mirrored on the taskbar button (ITaskbarList3).
#include "Common.h"

#include <d2d1.h>
#include <dwmapi.h>
#include <dwrite.h>
#include <shellapi.h>
#include <shobjidl.h>
#include <windowsx.h>
#include <wrl/client.h>

#include <algorithm>
#include <cmath>
#include <initializer_list>

#pragma comment(lib, "d2d1.lib")
#pragma comment(lib, "dwrite.lib")
#pragma comment(lib, "dwmapi.lib")
#pragma comment(lib, "user32.lib")
#pragma comment(lib, "gdi32.lib")
#pragma comment(lib, "shell32.lib")
#pragma comment(lib, "ole32.lib")
#ifdef INSTALLO_BS_PREVIEW
#include <wincodec.h>
#pragma comment(lib, "windowscodecs.lib")
#endif

using Microsoft::WRL::ComPtr;

extern "C" IMAGE_DOS_HEADER __ImageBase;

#ifndef DWMWA_USE_IMMERSIVE_DARK_MODE
#define DWMWA_USE_IMMERSIVE_DARK_MODE 20
#endif

namespace bs
{
namespace
{

constexpr float kW = 640.0f, kH = 480.0f, kFooterH = 64.0f, kMargin = 32.0f;
// Prerequisites page: the list viewport sits between the header and the footer note.
constexpr float kListY = 108.0f, kListH = 260.0f, kRowH = 44.0f, kScrollW = 14.0f, kThumbW = 6.0f, kThumbMin = 28.0f;
constexpr wchar_t kClass[] = L"InstalloSetupWindow";
constexpr wchar_t kListClass[] = L"InstalloPrereqList";
constexpr UINT WM_BS_UPDATE = WM_APP + 1;
constexpr UINT WM_BS_DONE = WM_APP + 2;
constexpr UINT WM_BS_SHOW = WM_APP + 3;
constexpr UINT WM_BS_START = WM_APP + 4;
constexpr UINT_PTR kAnimTimer = 1;
#ifdef INSTALLO_BS_PREVIEW
constexpr UINT_PTR kShotTimer = 3;
#endif
constexpr DWORD kWindowStyle = WS_OVERLAPPED | WS_CAPTION | WS_SYSMENU | WS_MINIMIZEBOX | WS_CLIPCHILDREN;

enum ControlId { ID_BACK = 1001, ID_NEXT, ID_RESTART, ID_LIST };

enum class Page { Welcome, Prereq, Progress, Finish };

struct Palette
{
    D2D1_COLOR_F bg, card, cardBorder, text, textDim, accent, accentText, ctrl, ctrlBorder, ctrlHover, ctrlPress, footer, footerLine, disabled, error,
        success, field;
    COLORREF cText = 0, cCard = 0;
    bool dark = false, highContrast = false;
};

D2D1_COLOR_F Rgb(unsigned rgb, float a = 1.0f)
{
    return D2D1::ColorF(static_cast<float>((rgb >> 16) & 0xFF) / 255.0f, static_cast<float>((rgb >> 8) & 0xFF) / 255.0f,
                        static_cast<float>(rgb & 0xFF) / 255.0f, a);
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

#ifdef INSTALLO_BS_PREVIEW
int g_forceDark = -1;   // preview: dark=0|1 overrides the system setting
UINT g_forceDpi = 0;    // preview: dpi=N overrides the monitor DPI
#endif

bool AppsUseLightTheme()
{
#ifdef INSTALLO_BS_PREVIEW
    if (g_forceDark >= 0)
    {
        return g_forceDark == 0;
    }
#endif

    DWORD value = 1, size = sizeof(value);
    if (RegGetValueW(HKEY_CURRENT_USER, L"Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize", L"AppsUseLightTheme", RRF_RT_REG_DWORD,
                     nullptr, &value, &size) != ERROR_SUCCESS)
    {
        return true;
    }

    return value != 0;
}

D2D1_COLOR_F SystemAccent()
{
    DWORD value = 0, size = sizeof(value);
    if (RegGetValueW(HKEY_CURRENT_USER, L"Software\\Microsoft\\Windows\\DWM", L"AccentColor", RRF_RT_REG_DWORD, nullptr, &value, &size) == ERROR_SUCCESS)
    {
        return D2D1::ColorF((value & 0xFF) / 255.0f, ((value >> 8) & 0xFF) / 255.0f, ((value >> 16) & 0xFF) / 255.0f, 1.0f);
    }

    return Rgb(0x0067C0);
}

Palette MakePalette(const std::wstring& accentText)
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
        p.dark = !AppsUseLightTheme();
        D2D1_COLOR_F accent = SystemAccent();
        if (accentText.size() == 7 && accentText[0] == L'#')
        {
            accent = Rgb(static_cast<unsigned>(wcstoul(accentText.c_str() + 1, nullptr, 16)));
        }

        if (p.dark)
        {
            p.bg = Rgb(0x202020); p.card = Rgb(0x2B2B2B); p.cardBorder = Rgb(0x3D3D3D); p.text = Rgb(0xFFFFFF); p.textDim = Rgb(0xC8C8C8);
            p.ctrl = Rgb(0x343434); p.ctrlBorder = Rgb(0x4B4B4B); p.ctrlHover = Rgb(0x3D3D3D); p.ctrlPress = Rgb(0x2A2A2A);
            p.footer = Rgb(0x1C1C1C); p.footerLine = Rgb(0x303030); p.disabled = Rgb(0x7C7C7C); p.error = Rgb(0xFF99A4);
            p.success = Rgb(0x6CCB5F); p.field = Rgb(0x333333);
            while (Luminance(accent) < 0.12f && accent.r + accent.g + accent.b < 2.7f)
            {
                accent = D2D1::ColorF(std::min(1.0f, accent.r + 0.08f), std::min(1.0f, accent.g + 0.08f), std::min(1.0f, accent.b + 0.08f));
            }
        }
        else
        {
            p.bg = Rgb(0xF3F3F3); p.card = Rgb(0xFBFBFB); p.cardBorder = Rgb(0xE0E0E0); p.text = Rgb(0x1A1A1A); p.textDim = Rgb(0x5A5A5A);
            p.ctrl = Rgb(0xFDFDFD); p.ctrlBorder = Rgb(0xD1D1D1); p.ctrlHover = Rgb(0xF4F4F4); p.ctrlPress = Rgb(0xEBEBEB);
            p.footer = Rgb(0xF0F0F0); p.footerLine = Rgb(0xDCDCDC); p.disabled = Rgb(0xA0A0A0); p.error = Rgb(0xC42B1C);
            p.success = Rgb(0x107C10); p.field = Rgb(0xFFFFFF);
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
    return p;
}

UINT RealDpiOf(HWND hwnd)
{
    using Fn = UINT(WINAPI*)(HWND);
    static const Fn fn = reinterpret_cast<Fn>(GetProcAddress(GetModuleHandleW(L"user32.dll"), "GetDpiForWindow"));
    if (fn && hwnd)
    {
        const UINT d = fn(hwnd);
        if (d) return d;
    }

    return 96u;
}

// The DPI the layout is computed for (the preview can force another one; the window itself still lives on the real monitor).
UINT DpiOf(HWND hwnd)
{
#ifdef INSTALLO_BS_PREVIEW
    if (g_forceDpi) return g_forceDpi;
#endif
    return RealDpiOf(hwnd);
}

LRESULT CALLBACK WndProcThunk(HWND, UINT, WPARAM, LPARAM);
LRESULT CALLBACK ListProcThunk(HWND, UINT, WPARAM, LPARAM);
LRESULT CALLBACK ButtonProc(HWND, UINT, WPARAM, LPARAM);
WNDPROC g_buttonOrig = nullptr;
HWND g_hoverButton = nullptr;

std::wstring ReplaceAll(std::wstring s, const std::wstring& token, const std::wstring& value)
{
    for (size_t at = s.find(token); at != std::wstring::npos; at = s.find(token, at + value.size()))
    {
        s.replace(at, token.size(), value);
    }

    return s;
}

class Wnd
{
public:
    Wnd(Engine& engine) : engine_(engine) {}

    bool Create();
    LRESULT Handle(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp);
    LRESULT ListHandle(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp);
    HWND Hwnd() const { return hwnd_; }
#ifdef INSTALLO_BS_PREVIEW
    void SetPreviewMode() { preview_ = true; }
    void Preview(const PreviewSpec& spec);
    void Capture(const std::wstring& path);
#endif

private:
    float S(float dip) const { return dip * scale_; }
    D2D1_RECT_F Mir(float x, float y, float w, float h) const;
    bool CreateDevice();
    void ReleaseDevice();
    void CreateFonts();
    void CreateControls();
    void Layout();
    void ApplyTheme();
    void MoveCtl(int id, float x, float y, float w, float h);
    HWND Ctl(int id) const { return GetDlgItem(hwnd_, id); }
    void ShowPage(Page page);

    // prerequisites list (child window ID_LIST)
    static float ListW() { return kW - 2 * kMargin; }
    float ListContentH() const { return kRowH * static_cast<float>(engine_.manifest.prereqs.size()); }
    float ListMax() const { return std::max(0.0f, ListContentH() - kListH); }
    bool ListScrollable() const { return ListMax() > 0.0f; }
    bool RowToggles(size_t i) const { return i < engine_.manifest.prereqs.size() && engine_.manifest.prereqs[i].optional && !engine_.manifest.prereqs[i].installed; }
    void SetScroll(float y);
    void EnsureRowVisible(int row);
    void ToggleRow(int row);
    int RowAt(float yDip) const;
    void ThumbGeometry(float& y, float& h) const;
    void PaintList();
    void DrawList();
    void DrawCheckBox(float x, float y, float size, bool checked);
    std::wstring Name(const std::wstring& s) const { return rtl_ ? Isolate(s) : s; }

    // taskbar button progress
    void SyncTaskbar();
    void SetTaskbar(TBPFLAG state, ULONGLONG done = 0, ULONGLONG total = 0);

    void OnPaint();
    void Draw();
    float Text(const std::wstring& t, float x, float y, float w, float h, float size, DWRITE_FONT_WEIGHT weight, const D2D1_COLOR_F& c, bool center = false,
               bool wrap = true, bool vcenter = false, bool display = false);
    void FillR(float x, float y, float w, float h, const D2D1_COLOR_F& c, float radius = 0.0f);
    void StrokeR(float x, float y, float w, float h, const D2D1_COLOR_F& c, float radius, float width = 1.0f);
    void DrawHeader(const std::wstring& title, const std::wstring& sub, float x);
    void DrawButton(const DRAWITEMSTRUCT& dis);
    void DrawStatusIcon(float x, float y, float size, bool ok);

    void OnCommand(int id, int code);
    void OnNext();
    void OnCancel();
    void StartRun();
    void OnDone();
    void Quit(int code);
    void PostUpdate();
    std::wstring Fmt(Str s) const { return Expand(Tr(Retitle(s)), engine_.manifest.productName, engine_.manifest.productVersion); }
    // /uninstall and /repair (a chained bundle from Apps & Features) reuse the install pages with their own titles.
    Str Retitle(Str s) const
    {
        if (s == Str::ProgressTitle && engine_.options.uninstall) return Str::UninstallTitle;
        if (s == Str::ProgressTitle && engine_.options.repair) return Str::RepairTitle;
        if (s == Str::DoneTitle && engine_.options.uninstall) return Str::UninstallDone;
        return s;
    }
    int DefaultId() const { return page_ == Page::Progress ? IDCANCEL : ID_NEXT; }
    void ReadSelections();
    static DWORD WINAPI WorkerMain(LPVOID param);

    Engine& engine_;
    HWND hwnd_ = nullptr;
    UINT dpi_ = 96;
    float scale_ = 1.0f;
    Palette pal_{};
    bool rtl_ = false;
    Page page_ = Page::Welcome;
    bool denied_ = false;
    bool waiting_ = false; // waiting for the UAC prompt / the elevated instance
    bool cancelRequested_ = false;
    int exitCode_ = 0;
    float marquee_ = 0.0f;
    double shown_ = 0.0;
    float mirW_ = kW; // width (DIPs) that Mir mirrors inside: the window, or the list while it paints
    // list state
    float scroll_ = 0.0f;
    int focusRow_ = 0, hoverRow_ = -1;
    bool listFocus_ = false, thumbHover_ = false, thumbDrag_ = false;
    float dragStartY_ = 0.0f, dragStartScroll_ = 0.0f;
    int wheelRemainder_ = 0;
    // taskbar
    UINT msgTaskbar_ = 0;
    ComPtr<ITaskbarList3> taskbar_;
    TBPFLAG tbState_ = TBPF_NOPROGRESS;
    ULONGLONG tbDone_ = 0, tbTotal_ = 0;
    bool preview_ = false;
    std::wstring shotPath_;
    std::atomic<bool> updatePending_{false};
    HANDLE thread_ = nullptr;

    HFONT font_ = nullptr;
    HBRUSH brushCard_ = nullptr;
    std::wstring family_ = L"Segoe UI", familyDisplay_ = L"Segoe UI";
    ComPtr<ID2D1Factory> d2d_;
    ComPtr<IDWriteFactory> dw_;
    ComPtr<ID2D1DCRenderTarget> rt_;
    ComPtr<ID2D1SolidColorBrush> brush_;
    HDC memDc_ = nullptr;
    HBITMAP memBmp_ = nullptr, memOld_ = nullptr;
    int memW_ = 0, memH_ = 0;
    HICON shield_ = nullptr;
};

D2D1_RECT_F Wnd::Mir(float x, float y, float w, float h) const
{
    float l = S(x), t = S(y), r = S(x + w), b = S(y + h);
    if (rtl_)
    {
        const float width = S(mirW_);
        const float nl = width - r, nr = width - l;
        l = nl;
        r = nr;
    }

    return D2D1::RectF(l, t, r, b);
}

bool Wnd::CreateDevice()
{
    if (rt_) return true;
    if (!d2d_) return false;
    const D2D1_RENDER_TARGET_PROPERTIES props = D2D1::RenderTargetProperties(
        D2D1_RENDER_TARGET_TYPE_DEFAULT, D2D1::PixelFormat(DXGI_FORMAT_B8G8R8A8_UNORM, D2D1_ALPHA_MODE_PREMULTIPLIED), 96.0f, 96.0f);
    if (FAILED(d2d_->CreateDCRenderTarget(&props, &rt_))) return false;
    rt_->SetTextAntialiasMode(D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE);
    rt_->CreateSolidColorBrush(D2D1::ColorF(0, 0, 0), &brush_);
    return brush_ != nullptr;
}

void Wnd::ReleaseDevice()
{
    brush_.Reset();
    rt_.Reset();
}

void Wnd::CreateFonts()
{
    if (font_) DeleteObject(font_);
    font_ = CreateFontW(-static_cast<int>(std::lround(S(14.0f))), 0, 0, 0, FW_NORMAL, FALSE, FALSE, FALSE, DEFAULT_CHARSET, OUT_DEFAULT_PRECIS,
                        CLIP_DEFAULT_PRECIS, CLEARTYPE_QUALITY, DEFAULT_PITCH, family_.c_str());
}

bool Wnd::Create()
{
    rtl_ = engine_.manifest.rtl;
    pal_ = MakePalette(engine_.manifest.accent);
    D2D1_FACTORY_OPTIONS opts{};
    D2D1CreateFactory(D2D1_FACTORY_TYPE_SINGLE_THREADED, __uuidof(ID2D1Factory), &opts, reinterpret_cast<void**>(d2d_.GetAddressOf()));
    DWriteCreateFactory(DWRITE_FACTORY_TYPE_SHARED, __uuidof(IDWriteFactory), reinterpret_cast<IUnknown**>(dw_.GetAddressOf()));
    if (dw_)
    {
        ComPtr<IDWriteFontCollection> fonts;
        UINT32 index = 0;
        BOOL exists = FALSE;
        if (SUCCEEDED(dw_->GetSystemFontCollection(&fonts, FALSE)) && fonts)
        {
            if (SUCCEEDED(fonts->FindFamilyName(L"Segoe UI Variable Text", &index, &exists)) && exists) family_ = L"Segoe UI Variable Text";
            exists = FALSE;
            if (SUCCEEDED(fonts->FindFamilyName(L"Segoe UI Variable Display", &index, &exists)) && exists) familyDisplay_ = L"Segoe UI Variable Display";
            else familyDisplay_ = family_;
        }
    }

    WNDCLASSEXW wc{sizeof(wc)};
    wc.lpfnWndProc = WndProcThunk;
    wc.hInstance = reinterpret_cast<HINSTANCE>(&__ImageBase);
    wc.hCursor = LoadCursorW(nullptr, IDC_ARROW);
    wc.lpszClassName = kClass;
    wc.hIcon = LoadIconW(nullptr, IDI_APPLICATION);
    if (!RegisterClassExW(&wc)) return false;
    WNDCLASSEXW lc{sizeof(lc)};
    lc.style = CS_DBLCLKS;
    lc.lpfnWndProc = ListProcThunk;
    lc.hInstance = reinterpret_cast<HINSTANCE>(&__ImageBase);
    lc.hCursor = LoadCursorW(nullptr, IDC_ARROW);
    lc.lpszClassName = kListClass;
    if (!RegisterClassExW(&lc)) return false;
    msgTaskbar_ = RegisterWindowMessageW(L"TaskbarButtonCreated");

    DWORD ex = WS_EX_CONTROLPARENT | WS_EX_APPWINDOW;
    if (rtl_) ex |= WS_EX_LAYOUTRTL | WS_EX_NOINHERITLAYOUT;
#ifdef INSTALLO_BS_PREVIEW
    if (preview_) ex |= WS_EX_TOPMOST;
#endif
    const std::wstring title = Isolate(engine_.manifest.productName) + L" " + Tr(Str::SetupSuffix);
    hwnd_ = CreateWindowExW(ex, kClass, title.c_str(), kWindowStyle, CW_USEDEFAULT, CW_USEDEFAULT, 640, 520, nullptr, nullptr,
                            reinterpret_cast<HINSTANCE>(&__ImageBase), this);
    return hwnd_ != nullptr;
}

void Wnd::MoveCtl(int id, float x, float y, float w, float h)
{
    if (HWND c = Ctl(id))
    {
        SetWindowPos(c, nullptr, static_cast<int>(std::lround(S(x))), static_cast<int>(std::lround(S(y))), static_cast<int>(std::lround(S(w))),
                     static_cast<int>(std::lround(S(h))), SWP_NOZORDER | SWP_NOACTIVATE);
    }
}

void Wnd::CreateControls()
{
    const HINSTANCE inst = reinterpret_cast<HINSTANCE>(&__ImageBase);
    // The prerequisites list is created first so Tab visits it before the footer buttons. It is not mirrored by the OS
    // (the window keeps its own layout direction); its drawing is mirrored by hand like the rest of the window.
    CreateWindowExW(0, kListClass, L"", WS_CHILD | WS_TABSTOP, 0, 0, 10, 10, hwnd_, reinterpret_cast<HMENU>(static_cast<INT_PTR>(ID_LIST)), inst, this);
    const auto& list = engine_.manifest.prereqs;
    for (size_t i = 0; i < list.size(); i++)
    {
        if (RowToggles(i))
        {
            focusRow_ = static_cast<int>(i);
            break;
        }
    }

    auto button = [&](int id, const wchar_t* text)
    {
        HWND b = CreateWindowExW(0, L"BUTTON", text, WS_CHILD | WS_TABSTOP | BS_OWNERDRAW, 0, 0, 10, 10, hwnd_, reinterpret_cast<HMENU>(static_cast<INT_PTR>(id)),
                                 inst, nullptr);
        if (b)
        {
            const WNDPROC prev = reinterpret_cast<WNDPROC>(SetWindowLongPtrW(b, GWLP_WNDPROC, reinterpret_cast<LONG_PTR>(ButtonProc)));
            if (!g_buttonOrig) g_buttonOrig = prev;
        }
    };
    button(ID_RESTART, Tr(Str::Restart));
    button(ID_BACK, Tr(Str::Back));
    button(ID_NEXT, Tr(Str::Next));
    button(IDCANCEL, Tr(Str::Cancel));
}

void Wnd::ApplyTheme()
{
    if (brushCard_) DeleteObject(brushCard_);
    brushCard_ = CreateSolidBrush(pal_.cCard);
    const BOOL dark = pal_.dark ? TRUE : FALSE;
    DwmSetWindowAttribute(hwnd_, DWMWA_USE_IMMERSIVE_DARK_MODE, &dark, sizeof(dark));
}

void Wnd::Layout()
{
    for (int id : std::initializer_list<int>{ID_RESTART, ID_BACK, ID_NEXT, IDCANCEL})
    {
        if (HWND c = Ctl(id)) SendMessageW(c, WM_SETFONT, reinterpret_cast<WPARAM>(font_), FALSE);
    }

    const float by = kH - kFooterH + 16.0f, bw = 104.0f, bh = 32.0f;
    MoveCtl(IDCANCEL, kW - 24.0f - bw, by, bw, bh);
    MoveCtl(ID_NEXT, kW - 24.0f - 2 * bw - 8.0f, by, bw, bh);
    MoveCtl(ID_BACK, kW - 24.0f - 3 * bw - 16.0f, by, bw, bh);
    MoveCtl(ID_RESTART, 24.0f, by, 148.0f, bh);
    MoveCtl(ID_LIST, kMargin, kListY, ListW(), kListH);
}

void Wnd::ShowPage(Page page)
{
    page_ = page;
    auto show = [&](int id, bool v)
    {
        if (HWND c = Ctl(id)) ShowWindow(c, v ? SW_SHOWNA : SW_HIDE);
    };
    show(ID_LIST, page == Page::Prereq);
    const bool hasList = !engine_.manifest.prereqs.empty();
    show(ID_BACK, page == Page::Prereq);
    show(ID_NEXT, page != Page::Progress);
    show(IDCANCEL, page != Page::Finish);
    show(ID_RESTART, page == Page::Finish && engine_.progress.rebootPending && !engine_.options.norestart);
    const wchar_t* next = page == Page::Prereq ? Tr(Str::Install) : page == Page::Finish ? Tr(Str::Close) : Tr(Str::Next);
    if (page == Page::Welcome && !hasList) next = Tr(Str::Install);
    SetWindowTextW(Ctl(ID_NEXT), next);
    SetWindowTextW(Ctl(IDCANCEL), Tr(Str::Cancel));
    EnableWindow(Ctl(IDCANCEL), page == Page::Progress && engine_.progress.noCancel ? FALSE : TRUE);
    if (page == Page::Progress) SetTimer(hwnd_, kAnimTimer, 33, nullptr);
    else KillTimer(hwnd_, kAnimTimer);
    HWND focus = page == Page::Progress ? Ctl(IDCANCEL) : Ctl(ID_NEXT);
    if (focus && IsWindowVisible(focus)) SetFocus(focus);
    InvalidateRect(hwnd_, nullptr, FALSE);
    for (int id : std::initializer_list<int>{ID_BACK, ID_NEXT, ID_RESTART, IDCANCEL, ID_LIST}) InvalidateRect(Ctl(id), nullptr, FALSE);
    SyncTaskbar();
}

// ---------------------------------------------------------------- painting

void Wnd::FillR(float x, float y, float w, float h, const D2D1_COLOR_F& c, float radius)
{
    brush_->SetColor(c);
    const D2D1_RECT_F r = Mir(x, y, w, h);
    if (radius > 0.0f) rt_->FillRoundedRectangle(D2D1::RoundedRect(r, S(radius), S(radius)), brush_.Get());
    else rt_->FillRectangle(r, brush_.Get());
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

float Wnd::Text(const std::wstring& t, float x, float y, float w, float h, float size, DWRITE_FONT_WEIGHT weight, const D2D1_COLOR_F& c, bool center, bool wrap,
                bool vcenter, bool display)
{
    if (!dw_ || !brush_ || t.empty()) return 0.0f;
    std::wstring clean;
    for (size_t i = 0; i < t.size(); i++)
    {
        if (t[i] == L'&' && i + 1 < t.size()) continue; // mnemonic marker
        clean.push_back(t[i]);
    }

    ComPtr<IDWriteTextFormat> fmt;
    if (FAILED(dw_->CreateTextFormat(display ? familyDisplay_.c_str() : family_.c_str(), nullptr, weight, DWRITE_FONT_STYLE_NORMAL,
                                     DWRITE_FONT_STRETCH_NORMAL, S(size), L"", &fmt)))
        return 0.0f;
    fmt->SetReadingDirection(rtl_ ? DWRITE_READING_DIRECTION_RIGHT_TO_LEFT : DWRITE_READING_DIRECTION_LEFT_TO_RIGHT);
    fmt->SetTextAlignment(center ? DWRITE_TEXT_ALIGNMENT_CENTER : DWRITE_TEXT_ALIGNMENT_LEADING);
    fmt->SetParagraphAlignment(vcenter ? DWRITE_PARAGRAPH_ALIGNMENT_CENTER : DWRITE_PARAGRAPH_ALIGNMENT_NEAR);
    fmt->SetWordWrapping(wrap ? DWRITE_WORD_WRAPPING_WRAP : DWRITE_WORD_WRAPPING_NO_WRAP);
    const D2D1_RECT_F r = Mir(x, y, w, h);
    ComPtr<IDWriteTextLayout> layout;
    if (FAILED(dw_->CreateTextLayout(clean.c_str(), static_cast<UINT32>(clean.size()), fmt.Get(), r.right - r.left, r.bottom - r.top, &layout))) return 0.0f;
    if (!wrap)
    {
        ComPtr<IDWriteInlineObject> ellipsis;
        if (SUCCEEDED(dw_->CreateEllipsisTrimmingSign(fmt.Get(), &ellipsis)))
        {
            const DWRITE_TRIMMING trimming{DWRITE_TRIMMING_GRANULARITY_CHARACTER, 0, 0};
            layout->SetTrimming(&trimming, ellipsis.Get());
        }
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
    const float h = Text(title, x, 24.0f, w, 40.0f, 22.0f, DWRITE_FONT_WEIGHT_SEMI_BOLD, pal_.text, false, true, false, true);
    Text(sub, x, 24.0f + std::max(h, 30.0f) + 4.0f, w, 40.0f, 13.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.textDim);
}

void Wnd::DrawStatusIcon(float x, float y, float size, bool ok)
{
    const D2D1_RECT_F r = Mir(x, y, size, size);
    const float cx = (r.left + r.right) / 2.0f, cy = (r.top + r.bottom) / 2.0f, rad = (r.right - r.left) / 2.0f;
    brush_->SetColor(ok ? pal_.success : pal_.error);
    rt_->FillEllipse(D2D1::Ellipse(D2D1::Point2F(cx, cy), rad, rad), brush_.Get());
    brush_->SetColor(pal_.dark && !pal_.highContrast ? Rgb(0x101010) : Rgb(0xFFFFFF));
    const float sw = std::max(1.5f, size * scale_ * 0.075f);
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

void Wnd::Draw()
{
    rt_->Clear(pal_.bg);
    const std::wstring product = engine_.manifest.productName;
    FillR(0, kH - kFooterH, kW, kFooterH, pal_.footer);
    FillR(0, kH - kFooterH, kW, 1.0f, pal_.footerLine);

    switch (page_)
    {
    case Page::Welcome:
    {
        float y = 48.0f;
        FillR(kMargin, y, 72.0f, 72.0f, pal_.accent, 16.0f);
        Text(std::wstring(1, product.empty() ? L'I' : product[0]), kMargin, y, 72.0f, 72.0f, 36.0f, DWRITE_FONT_WEIGHT_SEMI_BOLD, pal_.accentText, true, false,
             true, true);
        y += 72.0f + 28.0f;
        y += Text(Fmt(Str::WelcomeTitle), kMargin, y, kW - 2 * kMargin, 80.0f, 28.0f, DWRITE_FONT_WEIGHT_SEMI_BOLD, pal_.text, false, true, false, true) + 12.0f;
        y += Text(Fmt(Str::WelcomeText), kMargin, y, kW - 2 * kMargin, 100.0f, 15.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.text) + 12.0f;
        Text(Fmt(Str::WelcomeHint), kMargin, y, kW - 2 * kMargin, 30.0f, 13.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.textDim);
        if (!engine_.manifest.manufacturer.empty())
        {
            Text(engine_.manifest.manufacturer, kMargin, kH - kFooterH - 36.0f, kW - 2 * kMargin, 24.0f, 12.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.textDim);
        }

        break;
    }
    case Page::Prereq:
    {
        DrawHeader(Fmt(Str::PrereqTitle), Fmt(Str::PrereqSub), kMargin);
        const auto& list = engine_.manifest.prereqs;
        if (ListScrollable())
        {
            // hairlines frame the scrolling region, so rows that run under them read as clipped on purpose
            FillR(kMargin, kListY - 3.0f, kW - 2 * kMargin, 1.0f, pal_.footerLine);
            FillR(kMargin, kListY + kListH + 2.0f, kW - 2 * kMargin, 1.0f, pal_.footerLine);
        }

        const bool allInstalled = std::all_of(list.begin(), list.end(), [](const Prereq& p) { return p.installed; });
        const float noteY = kH - kFooterH - 36.0f;
        if (denied_)
        {
            Text(Tr(Str::ElevationDenied), kMargin, noteY, kW - 2 * kMargin, 32.0f, 13.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.error);
        }
        else if (engine_.NeedsElevation())
        {
            Text(Tr(Str::PrereqAdmin), kMargin, noteY, kW - 2 * kMargin, 32.0f, 13.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.textDim);
        }
        else if (allInstalled)
        {
            Text(Tr(Str::PrereqNone), kMargin, noteY, kW - 2 * kMargin, 32.0f, 13.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.textDim);
        }

        break;
    }
    case Page::Progress:
    {
        std::wstring title, detail;
        int step = 0, steps = 0;
        Phase phase;
        {
            std::lock_guard<std::mutex> g(engine_.progress.lock);
            title = engine_.progress.title;
            step = engine_.progress.step;
            steps = engine_.progress.steps;
            phase = engine_.progress.phase;
        }

        DrawHeader(Fmt(Str::ProgressTitle), Fmt(Str::ProgressSub), kMargin);
        if (waiting_) title = Tr(Str::WaitingElevation);
        else if (title.empty() || cancelRequested_) title = Tr(Str::StepPrepare);
        if (steps > 0 && !waiting_)
        {
            const std::wstring of = ReplaceAll(ReplaceAll(Tr(Str::StepOf), L"%1", std::to_wstring(step)), L"%2", std::to_wstring(steps));
            Text(of, kMargin, 120.0f, kW - 2 * kMargin, 22.0f, 12.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.textDim, false, false);
        }

        Text(title, kMargin, 150.0f, kW - 2 * kMargin, 30.0f, 16.0f, DWRITE_FONT_WEIGHT_SEMI_BOLD, pal_.text, false, false);
        const uint64_t done = engine_.progress.download.done.load(), total = engine_.progress.download.total.load();
        const bool downloading = phase == Phase::Downloading && total > 0;
        if (downloading)
        {
            detail = Isolate(FormatBytes(done) + L" / " + FormatBytes(total) + L"   " + FormatBytes(engine_.progress.download.bytesPerSecond.load()) + Tr(Str::SpeedPerSecond));
        }
        else if (phase == Phase::RunningMsi)
        {
            detail = Fmt(Str::MsiRunning);
        }

        Text(detail, kMargin, 182.0f, kW - 2 * kMargin, 22.0f, 12.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.textDim, false, false);
        const float bx = kMargin, by = 236.0f, bw = kW - 2 * kMargin, bh = 8.0f;
        FillR(bx, by, bw, bh, pal_.ctrlBorder, bh / 2);
        if (waiting_)
        {
            FillR(bx, by, bw, bh, pal_.disabled, bh / 2); // paused: nothing moves until Windows has the answer
        }
        else if (downloading)
        {
            const float fw = bw * static_cast<float>(shown_) / 100.0f;
            if (fw > 0.5f) FillR(bx, by, std::max(fw, bh), bh, pal_.accent, bh / 2);
        }
        else
        {
            const float seg = bw * 0.3f, pos = (bw + seg) * marquee_ - seg;
            const float l = std::max(0.0f, pos), r = std::min(bw, pos + seg);
            if (r > l) FillR(bx + l, by, r - l, bh, pal_.accent, bh / 2);
        }

        break;
    }
    case Page::Finish:
    {
        uint32_t code;
        bool failed, reboot;
        std::wstring failText;
        {
            std::lock_guard<std::mutex> g(engine_.progress.lock);
            code = engine_.progress.exitCode;
            failed = engine_.progress.failed;
            reboot = engine_.progress.rebootPending;
            failText = engine_.progress.failText;
        }

        const bool cancelled = failed && code == kExitUserCancel;
        DrawStatusIcon(kMargin, 28.0f, 40.0f, !failed || cancelled);
        DrawHeader(failed ? (cancelled ? Fmt(Str::CancelledTitle) : Fmt(Str::FailTitle)) : Fmt(Str::DoneTitle),
                   failed ? (cancelled ? Fmt(Str::CancelledSub) : Fmt(Str::FailSub)) : Fmt(Str::DoneSub), kMargin + 56.0f);
        float y = 120.0f;
        if (!failed && reboot)
        {
            Text(Tr(Str::DoneReboot), kMargin, y, kW - 2 * kMargin, 40.0f, 14.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.text);
        }

        if (failed && !cancelled)
        {
            y += Text(ReplaceAll(Tr(Str::FailCode), L"%CODE%", Isolate(std::to_wstring(code))), kMargin, y, kW - 2 * kMargin, 24.0f, 13.0f, DWRITE_FONT_WEIGHT_SEMI_BOLD,
                      pal_.error) + 8.0f;
            const float ch = kH - kFooterH - 16.0f - y;
            FillR(kMargin, y, kW - 2 * kMargin, ch, pal_.card, 8.0f);
            StrokeR(kMargin, y, kW - 2 * kMargin, ch, pal_.cardBorder, 8.0f);
            std::wstring logPath = LogPath();
#ifdef INSTALLO_BS_PREVIEW
            if (logPath.empty()) logPath = L"C:\\Users\\Sample\\AppData\\Local\\Temp\\Contoso_Sample-setup-20260101-120000.log";
#endif
            Text(failText + L"\n\n" + Tr(Str::LogFileLabel) + L" " + Isolate(logPath), kMargin + 12.0f, y + 10.0f, kW - 2 * kMargin - 24.0f, ch - 20.0f, 12.0f,
                 DWRITE_FONT_WEIGHT_NORMAL, pal_.text);
        }

        break;
    }
    }
}

void Wnd::DrawButton(const DRAWITEMSTRUCT& dis)
{
    if (!CreateDevice()) return;
    const int id = static_cast<int>(dis.CtlID);
    const bool primary = id == ID_NEXT;
    const bool disabled = (dis.itemState & ODS_DISABLED) != 0, pressed = (dis.itemState & ODS_SELECTED) != 0, focus = (dis.itemState & ODS_FOCUS) != 0;
    const bool hover = g_hoverButton == dis.hwndItem;
    RECT rc = dis.rcItem;
    const int w = rc.right - rc.left, h = rc.bottom - rc.top;
    if (w <= 0 || h <= 0) return;
    wchar_t buf[256] = {};
    GetWindowTextW(dis.hwndItem, buf, _countof(buf));
    std::wstring text;
    for (size_t i = 0; buf[i]; i++)
    {
        if (buf[i] != L'&') text.push_back(buf[i]);
    }

    D2D1_COLOR_F fill = pal_.ctrl, border = pal_.ctrlBorder, fg = pal_.text;
    if (primary)
    {
        fill = border = pal_.accent;
        fg = pal_.accentText;
        const float k = pressed ? 0.8f : hover ? 0.9f : 1.0f;
        fill = D2D1::ColorF(fill.r * k, fill.g * k, fill.b * k);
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
    rt_->Clear(pal_.footer);
    const float rad = S(6.0f);
    const D2D1_ROUNDED_RECT rr = D2D1::RoundedRect(D2D1::RectF(0.5f, 0.5f, static_cast<float>(w) - 0.5f, static_cast<float>(h) - 0.5f), rad, rad);
    brush_->SetColor(fill);
    rt_->FillRoundedRectangle(rr, brush_.Get());
    brush_->SetColor(border);
    rt_->DrawRoundedRectangle(rr, brush_.Get(), 1.0f);

    const bool shield = primary && page_ == Page::Prereq && engine_.NeedsElevation() && !disabled;
    const float iconW = shield ? S(16.0f) + S(8.0f) : 0.0f;
    ComPtr<IDWriteTextFormat> fmt;
    if (SUCCEEDED(dw_->CreateTextFormat(family_.c_str(), nullptr, DWRITE_FONT_WEIGHT_NORMAL, DWRITE_FONT_STYLE_NORMAL, DWRITE_FONT_STRETCH_NORMAL, S(14.0f), L"", &fmt)))
    {
        fmt->SetReadingDirection(rtl_ ? DWRITE_READING_DIRECTION_RIGHT_TO_LEFT : DWRITE_READING_DIRECTION_LEFT_TO_RIGHT);
        fmt->SetTextAlignment(DWRITE_TEXT_ALIGNMENT_CENTER);
        fmt->SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT_CENTER);
        fmt->SetWordWrapping(DWRITE_WORD_WRAPPING_NO_WRAP);
        ComPtr<IDWriteTextLayout> layout;
        const float left = rtl_ ? 0.0f : iconW;
        if (SUCCEEDED(dw_->CreateTextLayout(text.c_str(), static_cast<UINT32>(text.size()), fmt.Get(), static_cast<float>(w) - iconW, static_cast<float>(h), &layout)))
        {
            brush_->SetColor(fg);
            rt_->DrawTextLayout(D2D1::Point2F(left, 0.0f), layout.Get(), brush_.Get());
        }
    }

    if (focus && !disabled)
    {
        brush_->SetColor(pal_.highContrast ? pal_.text : (primary ? pal_.accentText : pal_.accent));
        const float inset = S(3.0f);
        rt_->DrawRoundedRectangle(D2D1::RoundedRect(D2D1::RectF(inset, inset, static_cast<float>(w) - inset, static_cast<float>(h) - inset), rad - 2, rad - 2),
                                  brush_.Get(), 1.5f * scale_);
    }

    if (rt_->EndDraw() == D2DERR_RECREATE_TARGET) ReleaseDevice();
    if (shield)
    {
        if (!shield_)
        {
            SHSTOCKICONINFO sii{sizeof(sii)};
            if (SUCCEEDED(SHGetStockIconInfo(SIID_SHIELD, SHGSI_ICON | SHGSI_SMALLICON, &sii))) shield_ = sii.hIcon;
        }

        if (shield_)
        {
            const int sz = static_cast<int>(S(16.0f));
            const int x = rtl_ ? w - sz - static_cast<int>(S(10.0f)) : static_cast<int>(S(10.0f));
            DrawIconEx(dis.hDC, rc.left + x, rc.top + (h - sz) / 2, shield_, sz, sz, 0, nullptr, DI_NORMAL);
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
            Draw();
            if (rt_->EndDraw() == D2DERR_RECREATE_TARGET) ReleaseDevice();
            SetLayout(hdc, 0);
            BitBlt(hdc, 0, 0, w, h, memDc_, 0, 0, SRCCOPY);
        }
    }

    EndPaint(hwnd_, &ps);
}

// ---------------------------------------------------------------- behaviour

// ---------------------------------------------------------------- prerequisites list

void Wnd::DrawCheckBox(float x, float y, float size, bool checked)
{
    if (checked)
    {
        FillR(x, y, size, size, pal_.accent, 4.0f);
        const D2D1_RECT_F r = Mir(x, y, size, size);
        brush_->SetColor(pal_.accentText);
        const float sw = std::max(1.5f, size * scale_ * 0.1f);
        auto pt = [&](float fx, float fy) { return D2D1::Point2F(r.left + (r.right - r.left) * fx, r.top + (r.bottom - r.top) * fy); };
        rt_->DrawLine(pt(0.24f, 0.52f), pt(0.42f, 0.70f), brush_.Get(), sw);
        rt_->DrawLine(pt(0.42f, 0.70f), pt(0.76f, 0.32f), brush_.Get(), sw);
    }
    else
    {
        StrokeR(x, y, size, size, pal_.highContrast ? pal_.text : pal_.textDim, 4.0f, 1.5f);
    }
}

void Wnd::ThumbGeometry(float& y, float& h) const
{
    const float content = ListContentH(), max = ListMax();
    h = std::clamp(kListH * kListH / std::max(content, 1.0f), kThumbMin, kListH);
    y = max > 0.0f ? (kListH - h) * scroll_ / max : 0.0f;
}

void Wnd::DrawList()
{
    rt_->Clear(pal_.bg);
    const auto& list = engine_.manifest.prereqs;
    const bool bar = ListScrollable();
    const float rowW = ListW() - (bar ? kScrollW : 0.0f);
    for (size_t i = 0; i < list.size(); i++)
    {
        const float y = kRowH * static_cast<float>(i) - scroll_;
        if (y + kRowH < 0.0f || y > kListH) continue;
        const Prereq& p = list[i];
        const bool toggles = RowToggles(i);
        const bool focused = listFocus_ && focusRow_ == static_cast<int>(i);
        const bool hover = toggles && hoverRow_ == static_cast<int>(i);
        FillR(0.0f, y + 2.0f, rowW, kRowH - 4.0f, hover ? pal_.ctrlHover : pal_.card, 6.0f);
        StrokeR(0.0f, y + 2.0f, rowW, kRowH - 4.0f, pal_.cardBorder, 6.0f);
        if (focused) StrokeR(0.0f, y + 2.0f, rowW, kRowH - 4.0f, pal_.highContrast ? pal_.text : pal_.accent, 6.0f, 2.0f);

        const float iy = y + (kRowH - 18.0f) / 2.0f;
        if (toggles)
        {
            DrawCheckBox(14.0f, iy, 18.0f, p.selected);
        }
        else if (p.installed)
        {
            DrawStatusIcon(14.0f, iy, 18.0f, true);
        }
        else
        {
            const D2D1_RECT_F r = Mir(14.0f + 5.0f, iy + 5.0f, 8.0f, 8.0f);
            brush_->SetColor(pal_.accent);
            rt_->FillEllipse(D2D1::Ellipse(D2D1::Point2F((r.left + r.right) / 2.0f, (r.top + r.bottom) / 2.0f), (r.right - r.left) / 2.0f, (r.right - r.left) / 2.0f), brush_.Get());
        }

        const float statusW = 188.0f, nameX = 44.0f;
        Text(Name(p.name), nameX, y, rowW - nameX - statusW - 22.0f, kRowH, 14.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.text, false, false, true);
        std::wstring status = p.installed ? Tr(Str::PrereqInstalled) : p.selected ? Tr(Str::PrereqWillInstall) : Tr(Str::PrereqSkipped);
        if (toggles && p.selected) status = std::wstring(Tr(Str::PrereqOptional)) + L" - " + Tr(Str::PrereqWillInstall);
        Text(status, rowW - statusW - 14.0f, y, statusW, kRowH, 13.0f, DWRITE_FONT_WEIGHT_NORMAL, p.installed ? pal_.success : pal_.textDim, false, false, true);
    }

    if (bar)
    {
        float ty, th;
        ThumbGeometry(ty, th);
        const float x = ListW() - kScrollW + (kScrollW - kThumbW) / 2.0f;
        FillR(x, 0.0f, kThumbW, kListH, pal_.footerLine, kThumbW / 2.0f);
        FillR(x, ty, kThumbW, th, thumbDrag_ ? pal_.accent : thumbHover_ ? pal_.text : pal_.disabled, kThumbW / 2.0f);
    }
}

void Wnd::PaintList()
{
    HWND list = Ctl(ID_LIST);
    PAINTSTRUCT ps;
    HDC dc = BeginPaint(list, &ps);
    RECT rc;
    GetClientRect(list, &rc);
    if (rc.right > 0 && rc.bottom > 0 && CreateDevice())
    {
        rt_->BindDC(dc, &rc);
        rt_->BeginDraw();
        rt_->SetTransform(D2D1::Matrix3x2F::Identity());
        mirW_ = ListW();
        DrawList();
        mirW_ = kW;
        if (rt_->EndDraw() == D2DERR_RECREATE_TARGET) ReleaseDevice();
    }

    EndPaint(list, &ps);
}

void Wnd::SetScroll(float y)
{
    y = std::clamp(y, 0.0f, ListMax());
    if (y != scroll_)
    {
        scroll_ = y;
        InvalidateRect(Ctl(ID_LIST), nullptr, FALSE);
    }
}

void Wnd::EnsureRowVisible(int row)
{
    const float top = kRowH * static_cast<float>(row), bottom = top + kRowH;
    if (top < scroll_) SetScroll(top);
    else if (bottom > scroll_ + kListH) SetScroll(bottom - kListH);
}

int Wnd::RowAt(float yDip) const
{
    const float content = yDip + scroll_;
    if (yDip < 0.0f || yDip >= kListH || content < 0.0f) return -1;
    const int row = static_cast<int>(content / kRowH);
    return row < static_cast<int>(engine_.manifest.prereqs.size()) ? row : -1;
}

void Wnd::ToggleRow(int row)
{
    if (row < 0 || !RowToggles(static_cast<size_t>(row))) return;
    Prereq& p = engine_.manifest.prereqs[static_cast<size_t>(row)];
    p.selected = !p.selected;
    InvalidateRect(Ctl(ID_LIST), nullptr, FALSE);
    InvalidateRect(hwnd_, nullptr, FALSE);                 // the footer note (administrator permission) depends on the selection
    InvalidateRect(Ctl(ID_NEXT), nullptr, FALSE);          // and so does the shield on the Install button
}

LRESULT Wnd::ListHandle(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp)
{
    // mouse position in DIPs of the (logical, left to right) list coordinates
    auto point = [&](LPARAM l, float& x, float& y)
    {
        x = static_cast<float>(GET_X_LPARAM(l)) / scale_;
        y = static_cast<float>(GET_Y_LPARAM(l)) / scale_;
        if (rtl_) x = ListW() - x;
    };
    const int count = static_cast<int>(engine_.manifest.prereqs.size());
    switch (msg)
    {
    case WM_ERASEBKGND:
        return 1;
    case WM_PAINT:
        PaintList();
        return 0;
    case WM_GETDLGCODE:
        return DLGC_WANTARROWS | DLGC_WANTCHARS;
    case WM_SETFOCUS:
    case WM_KILLFOCUS:
#ifdef INSTALLO_BS_PREVIEW
        if (preview_ && msg == WM_KILLFOCUS) return 0; // the screenshot keeps the focus ring even when the window is not active
#endif
        listFocus_ = msg == WM_SETFOCUS;
        InvalidateRect(hwnd, nullptr, FALSE);
        return 0;
    case WM_KEYDOWN:
    {
        int row = focusRow_;
        const int page = std::max(1, static_cast<int>(kListH / kRowH) - 1);
        switch (wp)
        {
        case VK_UP: row--; break;
        case VK_DOWN: row++; break;
        case VK_PRIOR: row -= page; break;
        case VK_NEXT: row += page; break;
        case VK_HOME: row = 0; break;
        case VK_END: row = count - 1; break;
        case VK_SPACE: ToggleRow(focusRow_); return 0;
        default: return DefWindowProcW(hwnd, msg, wp, lp);
        }

        focusRow_ = std::clamp(row, 0, std::max(0, count - 1));
        EnsureRowVisible(focusRow_);
        InvalidateRect(hwnd, nullptr, FALSE);
        return 0;
    }
    case WM_CHAR:
        return 0;
    case WM_MOUSEWHEEL:
    {
        // Notches add up (high resolution wheels send fractions); a notch moves the configured number of text lines of 16 DIPs.
        UINT lines = 3;
        SystemParametersInfoW(SPI_GETWHEELSCROLLLINES, 0, &lines, 0);
        wheelRemainder_ += GET_WHEEL_DELTA_WPARAM(wp);
        const int notches = wheelRemainder_ / WHEEL_DELTA;
        wheelRemainder_ -= notches * WHEEL_DELTA;
        if (notches != 0)
        {
            const float step = lines == WHEEL_PAGESCROLL ? kListH - kRowH : static_cast<float>(lines) * 16.0f;
            SetScroll(scroll_ - static_cast<float>(notches) * step);
        }

        return 0;
    }
    case WM_LBUTTONDOWN:
    case WM_LBUTTONDBLCLK:
    {
        float x, y;
        point(lp, x, y);
        SetFocus(hwnd);
        if (ListScrollable() && x >= ListW() - kScrollW)
        {
            float ty, th;
            ThumbGeometry(ty, th);
            if (y >= ty && y < ty + th)
            {
                thumbDrag_ = true;
                dragStartY_ = y;
                dragStartScroll_ = scroll_;
                SetCapture(hwnd);
            }
            else
            {
                SetScroll(scroll_ + (y < ty ? -1.0f : 1.0f) * (kListH - kRowH)); // click in the track: one page
            }

            InvalidateRect(hwnd, nullptr, FALSE);
            return 0;
        }

        const int row = RowAt(y);
        if (row >= 0)
        {
            focusRow_ = row;
            ToggleRow(row);
            InvalidateRect(hwnd, nullptr, FALSE);
        }

        return 0;
    }
    case WM_MOUSEMOVE:
    {
        float x, y;
        point(lp, x, y);
        if (thumbDrag_)
        {
            float ty, th;
            ThumbGeometry(ty, th);
            const float travel = kListH - th;
            if (travel > 0.0f) SetScroll(dragStartScroll_ + (y - dragStartY_) / travel * ListMax());
            return 0;
        }

        TRACKMOUSEEVENT tme{sizeof(tme), TME_LEAVE, hwnd, 0};
        TrackMouseEvent(&tme);
        float ty = 0.0f, th = 0.0f;
        ThumbGeometry(ty, th);
        const bool overThumb = ListScrollable() && x >= ListW() - kScrollW && y >= ty && y < ty + th;
        const int row = x < ListW() - (ListScrollable() ? kScrollW : 0.0f) ? RowAt(y) : -1;
        if (overThumb != thumbHover_ || row != hoverRow_)
        {
            thumbHover_ = overThumb;
            hoverRow_ = row;
            InvalidateRect(hwnd, nullptr, FALSE);
        }

        return 0;
    }
    case WM_MOUSELEAVE:
        thumbHover_ = false;
        hoverRow_ = -1;
        InvalidateRect(hwnd, nullptr, FALSE);
        return 0;
    case WM_LBUTTONUP:
    case WM_CAPTURECHANGED:
        if (thumbDrag_)
        {
            thumbDrag_ = false;
            if (GetCapture() == hwnd) ReleaseCapture();
            InvalidateRect(hwnd, nullptr, FALSE);
        }

        return 0;
    default:
        break;
    }

    return DefWindowProcW(hwnd, msg, wp, lp);
}

// ---------------------------------------------------------------- taskbar progress

void Wnd::SetTaskbar(TBPFLAG state, ULONGLONG done, ULONGLONG total)
{
    if (state == tbState_ && done == tbDone_ && total == tbTotal_) return;
    tbState_ = state;
    tbDone_ = done;
    tbTotal_ = total;
    if (!taskbar_) return; // applied when the button exists (TaskbarButtonCreated)
    taskbar_->SetProgressState(hwnd_, state);
    if (total > 0 && (state == TBPF_NORMAL || state == TBPF_PAUSED || state == TBPF_ERROR)) taskbar_->SetProgressValue(hwnd_, done, total);
}

// Normal while downloading and installing (overall: finished steps plus the download fraction), indeterminate while the size is unknown,
// paused while Windows asks for administrator permission, error after a failure or a declined prompt.
void Wnd::SyncTaskbar()
{
    if (preview_ || !hwnd_) return;
    if (waiting_)
    {
        SetTaskbar(TBPF_PAUSED, 1000, 1000);
    }
    else if (page_ == Page::Prereq)
    {
        if (denied_) SetTaskbar(TBPF_ERROR, 1000, 1000);
        else SetTaskbar(TBPF_NOPROGRESS);
    }
    else if (page_ == Page::Progress)
    {
        int step, steps;
        Phase phase;
        {
            std::lock_guard<std::mutex> g(engine_.progress.lock);
            step = engine_.progress.step;
            steps = engine_.progress.steps;
            phase = engine_.progress.phase;
        }

        const uint64_t done = engine_.progress.download.done.load(), total = engine_.progress.download.total.load();
        if (steps <= 0 || (phase == Phase::Downloading && total == 0))
        {
            SetTaskbar(TBPF_INDETERMINATE);
        }
        else
        {
            const double fraction = phase == Phase::Downloading ? static_cast<double>(done) / static_cast<double>(total) : 0.0;
            const double overall = (static_cast<double>(std::max(step, 1) - 1) + std::min(fraction, 1.0)) / static_cast<double>(steps);
            SetTaskbar(TBPF_NORMAL, static_cast<ULONGLONG>(overall * 1000.0), 1000);
        }
    }
    else if (page_ == Page::Finish)
    {
        bool failed;
        uint32_t code;
        {
            std::lock_guard<std::mutex> g(engine_.progress.lock);
            failed = engine_.progress.failed;
            code = engine_.progress.exitCode;
        }

        if (failed && code != kExitUserCancel) SetTaskbar(TBPF_ERROR, 1000, 1000);
        else SetTaskbar(TBPF_NOPROGRESS);
    }
    else
    {
        SetTaskbar(TBPF_NOPROGRESS);
    }
}

void Wnd::Quit(int code)
{
    exitCode_ = code;
    DestroyWindow(hwnd_);
}

DWORD WINAPI Wnd::WorkerMain(LPVOID param)
{
    auto* self = static_cast<Wnd*>(param);
    self->engine_.Run();
    PostMessageW(self->hwnd_, WM_BS_DONE, 0, 0);
    return 0;
}

void Wnd::PostUpdate()
{
    if (!updatePending_.exchange(true)) PostMessageW(hwnd_, WM_BS_UPDATE, 0, 0);
}

void Wnd::StartRun()
{
    denied_ = false;
    if (engine_.NeedsElevation())
    {
        // The window stays up (taskbar button paused) while Windows asks for permission; it is hidden once the elevated instance runs.
        waiting_ = true;
        ShowPage(Page::Progress);
        EnableWindow(Ctl(IDCANCEL), FALSE);
        UpdateWindow(hwnd_);
        bool denied = false;
        const uint32_t code = RelaunchElevated(engine_, denied, [this] { ShowWindow(hwnd_, SW_HIDE); });
        waiting_ = false;
        if (!denied)
        {
            Quit(static_cast<int>(code));
            return;
        }

        denied_ = true;
        ShowPage(Page::Prereq);
        return;
    }

    engine_.notify = [this] { PostUpdate(); };
    engine_.showUi = [this](bool show) { PostMessageW(hwnd_, WM_BS_SHOW, show ? 1 : 0, 0); };
    ShowPage(Page::Progress);
    thread_ = CreateThread(nullptr, 0, WorkerMain, this, 0, nullptr);
    if (!thread_)
    {
        Quit(static_cast<int>(kExitFailure));
    }
}

void Wnd::OnDone()
{
    if (thread_)
    {
        WaitForSingleObject(thread_, INFINITE);
        CloseHandle(thread_);
        thread_ = nullptr;
    }

    uint32_t code;
    bool failed, reboot;
    {
        std::lock_guard<std::mutex> g(engine_.progress.lock);
        code = engine_.progress.exitCode;
        failed = engine_.progress.failed;
        reboot = engine_.progress.rebootPending;
    }

    exitCode_ = static_cast<int>(code);
    // The MSI already showed its own finish page, so the window only stays for problems and for a pending restart.
    if (!failed && !reboot)
    {
        Quit(exitCode_);
        return;
    }

    ShowWindow(hwnd_, SW_SHOW);
    SetForegroundWindow(hwnd_);
    ShowPage(Page::Finish);
}

void Wnd::OnNext()
{
    switch (page_)
    {
    case Page::Welcome:
        if (engine_.manifest.prereqs.empty()) StartRun();
        else ShowPage(Page::Prereq);
        break;
    case Page::Prereq:
        StartRun();
        break;
    case Page::Finish:
        Quit(exitCode_);
        break;
    default:
        break;
    }
}

void Wnd::OnCancel()
{
    if (page_ == Page::Progress)
    {
        if (engine_.progress.noCancel.load()) return;
        if (MessageBoxW(hwnd_, Tr(Str::CancelConfirm), Tr(Str::CancelConfirmTitle), MB_YESNO | MB_ICONQUESTION | MB_DEFBUTTON2 | MessageBoxDirection()) == IDYES)
        {
            cancelRequested_ = true;
            engine_.progress.cancel = true;
            EnableWindow(Ctl(IDCANCEL), FALSE);
        }

        return;
    }

    Quit(page_ == Page::Finish ? exitCode_ : static_cast<int>(kExitUserCancel));
}

void Wnd::OnCommand(int id, int code)
{
    if (code != BN_CLICKED) return;
    if (id == ID_NEXT) OnNext();
    else if (id == ID_BACK) ShowPage(Page::Welcome);
    else if (id == IDCANCEL) OnCancel();
    else if (id == ID_RESTART)
    {
        if (RestartComputer()) Quit(exitCode_);
    }
}

LRESULT Wnd::Handle(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp)
{
    if (msgTaskbar_ && msg == msgTaskbar_)
    {
        // The taskbar button exists (again, after the window was hidden and shown): get the interface and replay the state.
        taskbar_.Reset();
        if (!preview_ && SUCCEEDED(CoCreateInstance(__uuidof(TaskbarList), nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&taskbar_))) && taskbar_ && FAILED(taskbar_->HrInit()))
        {
            taskbar_.Reset();
        }

        if (taskbar_)
        {
            const TBPFLAG state = tbState_;
            const ULONGLONG done = tbDone_, total = tbTotal_;
            tbState_ = TBPF_NOPROGRESS;
            tbDone_ = tbTotal_ = 0;
            SetTaskbar(state, done, total);
        }

        return 0;
    }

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
        Layout();
        // size the window so that the client area is 640 x 480 DIPs, centered on the screen
        RECT r{0, 0, static_cast<LONG>(std::lround(S(kW))), static_cast<LONG>(std::lround(S(kH)))};
        using Fn = BOOL(WINAPI*)(LPRECT, DWORD, BOOL, DWORD, UINT);
        static const Fn adjust = reinterpret_cast<Fn>(GetProcAddress(GetModuleHandleW(L"user32.dll"), "AdjustWindowRectExForDpi"));
        if (adjust) adjust(&r, kWindowStyle, FALSE, WS_EX_APPWINDOW, RealDpiOf(hwnd));
        else AdjustWindowRectEx(&r, kWindowStyle, FALSE, WS_EX_APPWINDOW);
        const int w = r.right - r.left, h = r.bottom - r.top;
        const int sx = GetSystemMetrics(SM_CXSCREEN), sy = GetSystemMetrics(SM_CYSCREEN);
        SetWindowPos(hwnd, nullptr, std::max(0, (sx - w) / 2), std::max(0, (sy - h) / 2), w, h, SWP_NOZORDER | SWP_NOACTIVATE);
        ShowPage(Page::Welcome);
        return 0;
    }
    case WM_BS_START:
        StartRun();
        return 0;
    case WM_ERASEBKGND:
    {
        HDC dc = reinterpret_cast<HDC>(wp);
        HWND child = WindowFromDC(dc);
        if (child && child != hwnd)
        {
            RECT r;
            GetClipBox(dc, &r);
            FillRect(dc, &r, brushCard_);
        }

        return 1;
    }
    case WM_PAINT:
        OnPaint();
        return 0;
    case WM_PRINTCLIENT:
        return 0;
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
            pal_ = MakePalette(engine_.manifest.accent);
            ApplyTheme();
            InvalidateRect(hwnd, nullptr, TRUE);
            for (int id : std::initializer_list<int>{ID_NEXT, ID_BACK, IDCANCEL, ID_RESTART, ID_LIST}) InvalidateRect(Ctl(id), nullptr, FALSE);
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
        InvalidateRect(hwnd, nullptr, TRUE);
        return 0;
    }
    case WM_TIMER:
#ifdef INSTALLO_BS_PREVIEW
        if (wp == kShotTimer)
        {
            KillTimer(hwnd, kShotTimer);
            if (!shotPath_.empty()) Capture(shotPath_);
            DestroyWindow(hwnd);
            return 0;
        }
#endif
        if (wp == kAnimTimer)
        {
            marquee_ += 0.012f;
            if (marquee_ > 1.0f) marquee_ = 0.0f;
            const uint64_t done = engine_.progress.download.done.load(), total = engine_.progress.download.total.load();
            const double target = total > 0 ? 100.0 * static_cast<double>(done) / static_cast<double>(total) : 0.0;
            shown_ += (target - shown_) * 0.3;
            EnableWindow(Ctl(IDCANCEL), cancelRequested_ || waiting_ || engine_.progress.noCancel.load() ? FALSE : TRUE);
            RECT r{0, static_cast<LONG>(S(110.0f)), static_cast<LONG>(S(kW)), static_cast<LONG>(S(260.0f))};
            InvalidateRect(hwnd, &r, FALSE);
            SyncTaskbar();
        }

        return 0;
    case WM_MOUSEWHEEL:
        // The wheel goes to the focused window; on the prerequisites page it always scrolls the list.
        if (page_ == Page::Prereq && Ctl(ID_LIST)) return SendMessageW(Ctl(ID_LIST), msg, wp, lp);
        break;
    case WM_BS_UPDATE:
        updatePending_ = false;
        InvalidateRect(hwnd, nullptr, FALSE);
        SyncTaskbar();
        return 0;
    case WM_BS_SHOW:
        ShowWindow(hwnd, wp ? SW_SHOW : SW_HIDE);
        return 0;
    case WM_BS_DONE:
        OnDone();
        return 0;
    case WM_CLOSE:
        if (page_ == Page::Progress)
        {
            OnCancel();
            return 0;
        }

        Quit(page_ == Page::Finish ? exitCode_ : static_cast<int>(kExitUserCancel));
        return 0;
    case WM_DESTROY:
        ReleaseDevice();
        if (memDc_)
        {
            SelectObject(memDc_, memOld_);
            DeleteObject(memBmp_);
            DeleteDC(memDc_);
            memDc_ = nullptr;
        }

        taskbar_.Reset();
        if (font_) DeleteObject(font_);
        if (brushCard_) DeleteObject(brushCard_);
        if (shield_) DestroyIcon(shield_);
        PostQuitMessage(exitCode_);
        return 0;
    default:
        break;
    }

    return DefWindowProcW(hwnd, msg, wp, lp);
}

LRESULT CALLBACK WndProcThunk(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp)
{
    Wnd* self = nullptr;
    if (msg == WM_NCCREATE)
    {
        self = static_cast<Wnd*>(reinterpret_cast<CREATESTRUCTW*>(lp)->lpCreateParams);
        SetWindowLongPtrW(hwnd, GWLP_USERDATA, reinterpret_cast<LONG_PTR>(self));
    }
    else
    {
        self = reinterpret_cast<Wnd*>(GetWindowLongPtrW(hwnd, GWLP_USERDATA));
    }

    return self ? self->Handle(hwnd, msg, wp, lp) : DefWindowProcW(hwnd, msg, wp, lp);
}

LRESULT CALLBACK ListProcThunk(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp)
{
    Wnd* self = nullptr;
    if (msg == WM_NCCREATE)
    {
        self = static_cast<Wnd*>(reinterpret_cast<CREATESTRUCTW*>(lp)->lpCreateParams);
        SetWindowLongPtrW(hwnd, GWLP_USERDATA, reinterpret_cast<LONG_PTR>(self));
    }
    else
    {
        self = reinterpret_cast<Wnd*>(GetWindowLongPtrW(hwnd, GWLP_USERDATA));
    }

    return self ? self->ListHandle(hwnd, msg, wp, lp) : DefWindowProcW(hwnd, msg, wp, lp);
}

LRESULT CALLBACK ButtonProc(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp)
{
    if (msg == WM_MOUSEMOVE && g_hoverButton != hwnd)
    {
        g_hoverButton = hwnd;
        TRACKMOUSEEVENT tme{sizeof(tme), TME_LEAVE, hwnd, 0};
        TrackMouseEvent(&tme);
        InvalidateRect(hwnd, nullptr, FALSE);
    }
    else if (msg == WM_MOUSELEAVE && g_hoverButton == hwnd)
    {
        g_hoverButton = nullptr;
        InvalidateRect(hwnd, nullptr, FALSE);
    }

    return CallWindowProcW(g_buttonOrig, hwnd, msg, wp, lp);
}

} // namespace

namespace
{

int MessageLoop(Wnd& wnd)
{
    MSG msg;
    while (GetMessageW(&msg, nullptr, 0, 0) > 0)
    {
        if (!IsDialogMessageW(wnd.Hwnd(), &msg))
        {
            TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }
    }

    return static_cast<int>(msg.wParam);
}

} // namespace

int RunUi(Engine& engine, bool startAtProgress)
{
    // The taskbar button interface needs COM on this (the UI) thread.
    const bool com = SUCCEEDED(CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED));
    int result;
    {
        Wnd wnd(engine);
        if (!wnd.Create())
        {
            Log(L"cannot create the window (%lu)", GetLastError());
            result = static_cast<int>(kExitFailure);
        }
        else
        {
            ShowWindow(wnd.Hwnd(), SW_SHOWNORMAL);
            UpdateWindow(wnd.Hwnd());
            if (startAtProgress) PostMessageW(wnd.Hwnd(), WM_BS_START, 0, 0);
            result = MessageLoop(wnd);
        }
    }

    if (com) CoUninitialize();
    return result;
}

#ifdef INSTALLO_BS_PREVIEW
// ---------------------------------------------------------------- developer preview (build-native.ps1 -Preview only)

void Wnd::Preview(const PreviewSpec& spec)
{
    denied_ = spec.page == L"denied";
    Page page = Page::Welcome;
    if (spec.page == L"prereqs" || spec.page == L"denied") page = Page::Prereq;
    else if (spec.page == L"progress") page = Page::Progress;
    else if (spec.page == L"finish" || spec.page == L"error") page = Page::Finish;
    shown_ = static_cast<double>(spec.pct);
    marquee_ = 0.35f;
    if (spec.focus >= 0)
    {
        focusRow_ = std::clamp(spec.focus, 0, std::max(0, static_cast<int>(engine_.manifest.prereqs.size()) - 1));
        EnsureRowVisible(focusRow_);
    }

    if (spec.scroll != 0) SetScroll(spec.scroll < 0 ? ListMax() : static_cast<float>(spec.scroll));
    ShowPage(page);
    if (page == Page::Prereq && spec.focus >= 0)
    {
        listFocus_ = true;
        SetFocus(Ctl(ID_LIST));
    }

    if (!spec.shot.empty())
    {
        shotPath_ = spec.shot;
        SetTimer(hwnd_, kShotTimer, 900, nullptr);
    }
}

// Copies the window from the screen (the preview window is topmost) into a PNG.
void Wnd::Capture(const std::wstring& path)
{
    ComPtr<IWICImagingFactory> wic;
    if (FAILED(CoCreateInstance(CLSID_WICImagingFactory, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&wic)))) return;
    RECT r;
    if (FAILED(DwmGetWindowAttribute(hwnd_, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS: without the invisible resize border */, &r, sizeof(r)))) GetWindowRect(hwnd_, &r);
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
    if (bits && SUCCEEDED(wic->CreateBitmapFromHBITMAP(bmp, nullptr, WICBitmapIgnoreAlpha, &wicBmp)))
    {
        ComPtr<IWICStream> stream;
        ComPtr<IWICBitmapEncoder> enc;
        ComPtr<IWICBitmapFrameEncode> frame;
        if (SUCCEEDED(wic->CreateStream(&stream)) && SUCCEEDED(stream->InitializeFromFilename(path.c_str(), GENERIC_WRITE))
            && SUCCEEDED(wic->CreateEncoder(GUID_ContainerFormatPng, nullptr, &enc)) && SUCCEEDED(enc->Initialize(stream.Get(), WICBitmapEncoderNoCache))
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

int RunUiPreview(Engine& engine, const PreviewSpec& spec)
{
    g_forceDark = spec.dark;
    g_forceDpi = spec.dpi > 0 ? static_cast<UINT>(spec.dpi) : 0u;
    const bool com = SUCCEEDED(CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED));
    int result = static_cast<int>(kExitFailure);
    {
        Wnd wnd(engine);
        wnd.SetPreviewMode();
        if (wnd.Create())
        {
            ShowWindow(wnd.Hwnd(), SW_SHOW);
            UpdateWindow(wnd.Hwnd());
            wnd.Preview(spec);
            result = MessageLoop(wnd);
        }
    }

    if (com) CoUninitialize();
    return result;
}
#endif

} // namespace bs
