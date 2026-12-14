// Small COM helpers (no ATL, no comsupp).
#pragma once

#include <windows.h>
#include <oleauto.h>

#include <string>

namespace installo {

// Owns a BSTR.
class Bstr {
public:
    explicit Bstr(const std::wstring& text) : value_(SysAllocStringLen(text.c_str(), static_cast<UINT>(text.size()))) {}
    ~Bstr() { SysFreeString(value_); }
    Bstr(const Bstr&) = delete;
    Bstr& operator=(const Bstr&) = delete;
    operator BSTR() const { return value_; }

private:
    BSTR value_;
};

// Takes ownership of a BSTR returned by a COM getter and converts it to a std::wstring.
inline std::wstring TakeBstr(BSTR value) {
    std::wstring text = value == nullptr ? std::wstring() : std::wstring(value, SysStringLen(value));
    SysFreeString(value);
    return text;
}

// Owns a VARIANT.
class Variant {
public:
    Variant() { VariantInit(&value_); }
    void SetString(const std::wstring& text) {
        VariantClear(&value_);
        value_.vt = VT_BSTR;
        value_.bstrVal = SysAllocStringLen(text.c_str(), static_cast<UINT>(text.size()));
    }
    ~Variant() { VariantClear(&value_); }
    Variant(const Variant&) = delete;
    Variant& operator=(const Variant&) = delete;
    VARIANT& get() { return value_; }

private:
    VARIANT value_;
};

}  // namespace installo
