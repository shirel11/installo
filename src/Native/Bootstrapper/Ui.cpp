// Installo bootstrapper: the wizard window (Welcome, Prerequisites, Progress, Finish).
//
// Same look as the Installo Embedded UI: Direct2D (ID2D1DCRenderTarget over a back buffer DIB) and DirectWrite, owner drawn
// buttons, light and dark from the system setting, system accent color (or the bundle accent), per-monitor DPI v2 (manifest),
// right to left via WS_EX_LAYOUTRTL with hand mirrored drawing (see Mir). The install runs on a worker thread; the UI thread
// only reads the shared Progress under its lock.
#include "Common.h"

#include <d2d1.h>
#include <dwmapi.h>
#include <dwrite.h>
#include <shellapi.h>
#include <uxtheme.h>
#include <windowsx.h>
#include <wrl/client.h>

#include <algorithm>
#include <cmath>
#include <initializer_list>

#pragma comment(lib, "d2d1.lib")
#pragma comment(lib, "dwrite.lib")
#pragma comment(lib, "dwmapi.lib")
#pragma comment(lib, "uxtheme.lib")
#pragma comment(lib, "user32.lib")
#pragma comment(lib, "gdi32.lib")
#pragma comment(lib, "shell32.lib")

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
constexpr wchar_t kClass[] = L"InstalloSetupWindow";
constexpr UINT WM_BS_UPDATE = WM_APP + 1;
constexpr UINT WM_BS_DONE = WM_APP + 2;
constexpr UINT WM_BS_SHOW = WM_APP + 3;
constexpr UINT WM_BS_START = WM_APP + 4;
constexpr UINT_PTR kAnimTimer = 1;
constexpr DWORD kWindowStyle = WS_OVERLAPPED | WS_CAPTION | WS_SYSMENU | WS_MINIMIZEBOX | WS_CLIPCHILDREN;

enum ControlId { ID_BACK = 1001, ID_NEXT, ID_RESTART, ID_CHECK0 = 2000 };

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

bool AppsUseLightTheme()
{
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

UINT DpiOf(HWND hwnd)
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

LRESULT CALLBACK WndProcThunk(HWND, UINT, WPARAM, LPARAM);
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
    HWND Hwnd() const { return hwnd_; }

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
    float RowHeight() const;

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
    std::wstring Fmt(Str s) const { return Expand(Tr(s), engine_.manifest.productName, engine_.manifest.productVersion); }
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
    bool cancelRequested_ = false;
    int exitCode_ = 0;
    float marquee_ = 0.0f;
    double shown_ = 0.0;
    std::vector<int> checkIds_; // prerequisite index per checkbox (ID_CHECK0 + n)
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
        const float width = S(kW);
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

    DWORD ex = WS_EX_CONTROLPARENT | WS_EX_APPWINDOW;
    if (rtl_) ex |= WS_EX_LAYOUTRTL | WS_EX_NOINHERITLAYOUT;
    const std::wstring title = engine_.manifest.productName + L" " + Tr(Str::SetupSuffix);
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
    const DWORD rtlEx = rtl_ ? WS_EX_LAYOUTRTL : 0;
    // Checkboxes for optional prerequisites that are missing. They are created first so Tab visits them before the footer buttons.
    const auto& list = engine_.manifest.prereqs;
    for (size_t i = 0; i < list.size(); i++)
    {
        if (list[i].optional && !list[i].installed)
        {
            const int id = ID_CHECK0 + static_cast<int>(checkIds_.size());
            HWND c = CreateWindowExW(rtlEx, L"BUTTON", list[i].name.c_str(), WS_CHILD | WS_TABSTOP | BS_AUTOCHECKBOX, 0, 0, 10, 10, hwnd_,
                                     reinterpret_cast<HMENU>(static_cast<INT_PTR>(id)), inst, nullptr);
            if (c)
            {
                SendMessageW(c, BM_SETCHECK, list[i].selected ? BST_CHECKED : BST_UNCHECKED, 0);
                checkIds_.push_back(static_cast<int>(i));
            }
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
    const wchar_t* theme = pal_.dark && !pal_.highContrast ? L"DarkMode_Explorer" : nullptr;
    for (size_t n = 0; n < checkIds_.size(); n++)
    {
        if (HWND c = Ctl(ID_CHECK0 + static_cast<int>(n))) SetWindowTheme(c, theme, nullptr);
    }

    const BOOL dark = pal_.dark ? TRUE : FALSE;
    DwmSetWindowAttribute(hwnd_, DWMWA_USE_IMMERSIVE_DARK_MODE, &dark, sizeof(dark));
}

float Wnd::RowHeight() const
{
    const size_t n = std::max<size_t>(engine_.manifest.prereqs.size(), 1);
    return std::clamp(260.0f / static_cast<float>(n), 24.0f, 44.0f);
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
    const float rh = RowHeight();
    for (size_t n = 0; n < checkIds_.size(); n++)
    {
        const float y = 112.0f + rh * static_cast<float>(checkIds_[n]) + (rh - 22.0f) / 2.0f;
        const int id = ID_CHECK0 + static_cast<int>(n);
        MoveCtl(id, 44.0f, y, 330.0f, 22.0f);
        if (HWND c = Ctl(id)) SendMessageW(c, WM_SETFONT, reinterpret_cast<WPARAM>(font_), FALSE);
    }
}

void Wnd::ShowPage(Page page)
{
    page_ = page;
    auto show = [&](int id, bool v)
    {
        if (HWND c = Ctl(id)) ShowWindow(c, v ? SW_SHOWNA : SW_HIDE);
    };
    for (size_t n = 0; n < checkIds_.size(); n++) show(ID_CHECK0 + static_cast<int>(n), page == Page::Prereq);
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
    for (int id : std::initializer_list<int>{ID_BACK, ID_NEXT, ID_RESTART, IDCANCEL}) InvalidateRect(Ctl(id), nullptr, FALSE);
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
        const float rh = RowHeight();
        for (size_t i = 0; i < list.size(); i++)
        {
            const Prereq& p = list[i];
            const float y = 112.0f + rh * static_cast<float>(i);
            FillR(kMargin, y + 2.0f, kW - 2 * kMargin, rh - 4.0f, pal_.card, 6.0f);
            StrokeR(kMargin, y + 2.0f, kW - 2 * kMargin, rh - 4.0f, pal_.cardBorder, 6.0f);
            const bool hasCheck = p.optional && !p.installed;
            if (!hasCheck) Text(p.name, 48.0f, y, 320.0f, rh, 14.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.text, false, false, true);
            const wchar_t* status = p.installed ? Tr(Str::PrereqInstalled) : p.selected ? Tr(Str::PrereqWillInstall) : Tr(Str::PrereqSkipped);
            std::wstring statusText = status;
            if (hasCheck && p.selected) statusText = std::wstring(Tr(Str::PrereqOptional)) + L" - " + Tr(Str::PrereqWillInstall);
            Text(statusText, 380.0f, y, 190.0f, rh, 13.0f, DWRITE_FONT_WEIGHT_NORMAL, p.installed ? pal_.success : pal_.textDim, false, false, true);
            if (p.installed) DrawStatusIcon(580.0f, y + (rh - 18.0f) / 2.0f, 18.0f, true);
        }

        const bool allInstalled = std::all_of(list.begin(), list.end(), [](const Prereq& p) { return p.installed; });
        if (allInstalled)
        {
            Text(Tr(Str::PrereqNone), kMargin, 112.0f + rh * static_cast<float>(list.size()) + 8.0f, kW - 2 * kMargin, 24.0f, 13.0f, DWRITE_FONT_WEIGHT_NORMAL,
                 pal_.textDim);
        }

        if (denied_)
        {
            Text(Tr(Str::ElevationDenied), kMargin, kH - kFooterH - 40.0f, kW - 2 * kMargin, 32.0f, 13.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.error);
        }
        else if (engine_.NeedsElevation())
        {
            Text(Tr(Str::PrereqAdmin), kMargin, kH - kFooterH - 40.0f, kW - 2 * kMargin, 32.0f, 13.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.textDim);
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
        if (title.empty() || cancelRequested_) title = Tr(Str::StepPrepare);
        if (steps > 0)
        {
            const std::wstring of = ReplaceAll(ReplaceAll(Tr(Str::StepOf), L"%1", std::to_wstring(step)), L"%2", std::to_wstring(steps));
            Text(of, kMargin, 120.0f, kW - 2 * kMargin, 22.0f, 12.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.textDim, false, false);
        }

        Text(title, kMargin, 150.0f, kW - 2 * kMargin, 30.0f, 16.0f, DWRITE_FONT_WEIGHT_SEMI_BOLD, pal_.text, false, false);
        const uint64_t done = engine_.progress.download.done.load(), total = engine_.progress.download.total.load();
        const bool downloading = phase == Phase::Downloading && total > 0;
        if (downloading)
        {
            detail = FormatBytes(done) + L" / " + FormatBytes(total) + L"   " + FormatBytes(engine_.progress.download.bytesPerSecond.load()) + Tr(Str::SpeedPerSecond);
        }
        else if (phase == Phase::RunningMsi)
        {
            detail = Fmt(Str::MsiRunning);
        }

        Text(detail, kMargin, 182.0f, kW - 2 * kMargin, 22.0f, 12.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.textDim, false, false);
        const float bx = kMargin, by = 236.0f, bw = kW - 2 * kMargin, bh = 8.0f;
        FillR(bx, by, bw, bh, pal_.ctrlBorder, bh / 2);
        if (downloading)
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
            y += Text(ReplaceAll(Tr(Str::FailCode), L"%CODE%", std::to_wstring(code)), kMargin, y, kW - 2 * kMargin, 24.0f, 13.0f, DWRITE_FONT_WEIGHT_SEMI_BOLD,
                      pal_.error) + 8.0f;
            const float ch = kH - kFooterH - 16.0f - y;
            FillR(kMargin, y, kW - 2 * kMargin, ch, pal_.card, 8.0f);
            StrokeR(kMargin, y, kW - 2 * kMargin, ch, pal_.cardBorder, 8.0f);
            Text(failText + L"\n\n" + LogPath(), kMargin + 12.0f, y + 10.0f, kW - 2 * kMargin - 24.0f, ch - 20.0f, 12.0f, DWRITE_FONT_WEIGHT_NORMAL, pal_.text);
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

void Wnd::ReadSelections()
{
    for (size_t n = 0; n < checkIds_.size(); n++)
    {
        const bool checked = SendMessageW(Ctl(ID_CHECK0 + static_cast<int>(n)), BM_GETCHECK, 0, 0) == BST_CHECKED;
        engine_.manifest.prereqs[static_cast<size_t>(checkIds_[n])].selected = checked;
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
    ReadSelections();
    denied_ = false;
    if (engine_.NeedsElevation())
    {
        ShowWindow(hwnd_, SW_HIDE);
        bool denied = false;
        const uint32_t code = RelaunchElevated(engine_, denied);
        if (!denied)
        {
            Quit(static_cast<int>(code));
            return;
        }

        denied_ = true;
        ShowWindow(hwnd_, SW_SHOW);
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
        if (MessageBoxW(hwnd_, Tr(Str::CancelConfirm), Tr(Str::CancelConfirmTitle), MB_YESNO | MB_ICONQUESTION | MB_DEFBUTTON2) == IDYES)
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
    else if (id >= ID_CHECK0)
    {
        ReadSelections();
        InvalidateRect(hwnd_, nullptr, FALSE);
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
        Layout();
        // size the window so that the client area is 640 x 480 DIPs, centered on the screen
        RECT r{0, 0, static_cast<LONG>(std::lround(S(kW))), static_cast<LONG>(std::lround(S(kH)))};
        using Fn = BOOL(WINAPI*)(LPRECT, DWORD, BOOL, DWORD, UINT);
        static const Fn adjust = reinterpret_cast<Fn>(GetProcAddress(GetModuleHandleW(L"user32.dll"), "AdjustWindowRectExForDpi"));
        if (adjust) adjust(&r, kWindowStyle, FALSE, WS_EX_APPWINDOW, dpi_);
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
            for (int id : std::initializer_list<int>{ID_NEXT, ID_BACK, IDCANCEL, ID_RESTART}) InvalidateRect(Ctl(id), nullptr, FALSE);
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
        if (wp == kAnimTimer)
        {
            marquee_ += 0.012f;
            if (marquee_ > 1.0f) marquee_ = 0.0f;
            const uint64_t done = engine_.progress.download.done.load(), total = engine_.progress.download.total.load();
            const double target = total > 0 ? 100.0 * static_cast<double>(done) / static_cast<double>(total) : 0.0;
            shown_ += (target - shown_) * 0.3;
            EnableWindow(Ctl(IDCANCEL), cancelRequested_ || engine_.progress.noCancel.load() ? FALSE : TRUE);
            RECT r{0, static_cast<LONG>(S(110.0f)), static_cast<LONG>(S(kW)), static_cast<LONG>(S(260.0f))};
            InvalidateRect(hwnd, &r, FALSE);
        }

        return 0;
    case WM_BS_UPDATE:
        updatePending_ = false;
        InvalidateRect(hwnd, nullptr, FALSE);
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

int RunUi(Engine& engine, bool startAtProgress)
{
    Wnd wnd(engine);
    if (!wnd.Create())
    {
        Log(L"cannot create the window (%lu)", GetLastError());
        return static_cast<int>(kExitFailure);
    }

    ShowWindow(wnd.Hwnd(), SW_SHOWNORMAL);
    UpdateWindow(wnd.Hwnd());
    if (startAtProgress) PostMessageW(wnd.Hwnd(), WM_BS_START, 0, 0);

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

} // namespace bs
