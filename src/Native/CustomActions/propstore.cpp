// Property values saved at first install: HKLM\SOFTWARE\Installo\Products\<ProductCode>\Properties.
// The keys are created with a protected DACL (SYSTEM and Administrators only, nothing inherited), so a standard user can neither read nor
// change them. The 64-bit registry view is always used, so the x86 and x64 DLLs agree on the location.
#include "common.h"

#include <sddl.h>

namespace installo {
namespace propstore {

namespace {

constexpr const wchar_t* kKeySddl = L"D:P(A;OICI;KA;;;SY)(A;OICI;KA;;;BA)";

// Security descriptor of the keys, parsed from SDDL.
class KeySecurity {
public:
    KeySecurity() {
        if (ConvertStringSecurityDescriptorToSecurityDescriptorW(kKeySddl, SDDL_REVISION_1, &descriptor_, nullptr) == FALSE) {
            FailWin32(L"Could not prepare the permissions of the saved settings", GetLastError());
        }

        attributes_.nLength = sizeof(attributes_);
        attributes_.lpSecurityDescriptor = descriptor_;
    }

    ~KeySecurity() { LocalFree(descriptor_); }
    KeySecurity(const KeySecurity&) = delete;
    KeySecurity& operator=(const KeySecurity&) = delete;
    SECURITY_ATTRIBUTES* attributes() { return &attributes_; }
    PSECURITY_DESCRIPTOR descriptor() const { return descriptor_; }

private:
    PSECURITY_DESCRIPTOR descriptor_ = nullptr;
    SECURITY_ATTRIBUTES attributes_{};
};

class Key {
public:
    Key() = default;
    ~Key() {
        if (key_ != nullptr) {
            RegCloseKey(key_);
        }
    }

    Key(const Key&) = delete;
    Key& operator=(const Key&) = delete;
    HKEY* out() { return &key_; }
    HKEY get() const { return key_; }

private:
    HKEY key_ = nullptr;
};

std::wstring ProductPath(const std::wstring& productCode) {
    if (!IsProductCode(productCode)) {
        Fail(L"The product code of the saved settings is not valid.");
    }

    return L"SOFTWARE\\Installo\\Products\\" + productCode;
}

}  // namespace

bool Read(const std::wstring& productCode, std::map<std::wstring, std::wstring>& values) {
    Key key;
    const LONG rc = RegOpenKeyExW(HKEY_LOCAL_MACHINE, (ProductPath(productCode) + L"\\Properties").c_str(), 0, KEY_READ | KEY_WOW64_64KEY, key.out());
    if (rc == ERROR_FILE_NOT_FOUND || rc == ERROR_PATH_NOT_FOUND) {
        return false;
    }

    if (rc != ERROR_SUCCESS) {
        FailWin32(L"Could not read the settings saved at install time", static_cast<DWORD>(rc));
    }

    for (DWORD index = 0;; ++index) {
        wchar_t name[256];
        DWORD nameLength = 256;
        DWORD type = 0;
        DWORD size = 0;
        LONG status = RegEnumValueW(key.get(), index, name, &nameLength, nullptr, &type, nullptr, &size);
        if (status == ERROR_NO_MORE_ITEMS) {
            break;
        }

        if (status != ERROR_SUCCESS && status != ERROR_MORE_DATA) {
            FailWin32(L"Could not read the settings saved at install time", static_cast<DWORD>(status));
        }

        if (type != REG_SZ) {
            continue;
        }

        std::vector<wchar_t> data(size / sizeof(wchar_t) + 2, L'\0');
        DWORD dataSize = size;
        nameLength = 256;
        status = RegEnumValueW(key.get(), index, name, &nameLength, nullptr, &type, reinterpret_cast<BYTE*>(data.data()), &dataSize);
        if (status != ERROR_SUCCESS) {
            FailWin32(L"Could not read the settings saved at install time", static_cast<DWORD>(status));
        }

        values[std::wstring(name, nameLength)] = std::wstring(data.data());
    }

    return true;
}

namespace {

// Creates every level of a key below HKLM with the protected DACL (a level that already exists keeps its own), re-applies the protected DACL
// to the last level and leaves it open in leaf.
void CreateProtected(const std::wstring& path, Key& leaf) {
    KeySecurity security;
    std::wstring prefix;
    const std::vector<std::wstring> parts = Split(path, L'\\');
    for (size_t i = 0; i < parts.size(); ++i) {
        prefix += (prefix.empty() ? L"" : L"\\") + parts[i];
        Key level;
        Key* target = i + 1 == parts.size() ? &leaf : &level;
        DWORD disposition = 0;
        const LONG rc = RegCreateKeyExW(HKEY_LOCAL_MACHINE, prefix.c_str(), 0, nullptr, 0, KEY_READ | KEY_WRITE | WRITE_DAC | KEY_WOW64_64KEY,
                                        security.attributes(), target->out(), &disposition);
        if (rc != ERROR_SUCCESS) {
            FailWin32(L"Could not save the install settings", static_cast<DWORD>(rc));
        }
    }

    // Always (re)apply the protected DACL to the key that holds the values.
    const LONG secured = RegSetKeySecurity(leaf.get(), DACL_SECURITY_INFORMATION | PROTECTED_DACL_SECURITY_INFORMATION, security.descriptor());
    if (secured != ERROR_SUCCESS) {
        FailWin32(L"Could not protect the saved install settings", static_cast<DWORD>(secured));
    }
}

}  // namespace

void Write(const std::wstring& productCode, const std::map<std::wstring, std::wstring>& values) {
    Key leaf;
    CreateProtected(ProductPath(productCode) + L"\\Properties", leaf);
    for (const auto& pair : values) {
        const LONG rc = RegSetValueExW(leaf.get(), pair.first.c_str(), 0, REG_SZ, reinterpret_cast<const BYTE*>(pair.second.c_str()),
                                       static_cast<DWORD>((pair.second.size() + 1) * sizeof(wchar_t)));
        if (rc != ERROR_SUCCESS) {
            FailWin32(L"Could not save the install settings", static_cast<DWORD>(rc));
        }
    }
}

bool ReadValue(const std::wstring& productCode, const wchar_t* subKey, const std::wstring& name, std::wstring& value) {
    Key key;
    const LONG rc = RegOpenKeyExW(HKEY_LOCAL_MACHINE, (ProductPath(productCode) + L"\\" + subKey).c_str(), 0, KEY_READ | KEY_WOW64_64KEY, key.out());
    if (rc == ERROR_FILE_NOT_FOUND || rc == ERROR_PATH_NOT_FOUND) {
        return false;
    }

    if (rc != ERROR_SUCCESS) {
        FailWin32(L"Could not read the state saved at install time", static_cast<DWORD>(rc));
    }

    DWORD type = 0;
    DWORD size = 0;
    LONG status = RegQueryValueExW(key.get(), name.c_str(), nullptr, &type, nullptr, &size);
    if (status == ERROR_FILE_NOT_FOUND) {
        return false;
    }

    if (status != ERROR_SUCCESS || type != REG_SZ) {
        FailWin32(L"Could not read the state saved at install time", static_cast<DWORD>(status == ERROR_SUCCESS ? ERROR_INVALID_DATA : status));
    }

    std::vector<wchar_t> data(size / sizeof(wchar_t) + 2, L'\0');
    DWORD dataSize = size;
    status = RegQueryValueExW(key.get(), name.c_str(), nullptr, &type, reinterpret_cast<BYTE*>(data.data()), &dataSize);
    if (status != ERROR_SUCCESS) {
        FailWin32(L"Could not read the state saved at install time", static_cast<DWORD>(status));
    }

    value = data.data();
    return true;
}

void WriteValue(const std::wstring& productCode, const wchar_t* subKey, const std::wstring& name, const std::wstring& value) {
    Key leaf;
    CreateProtected(ProductPath(productCode) + L"\\" + subKey, leaf);
    const LONG rc = RegSetValueExW(leaf.get(), name.c_str(), 0, REG_SZ, reinterpret_cast<const BYTE*>(value.c_str()),
                                   static_cast<DWORD>((value.size() + 1) * sizeof(wchar_t)));
    if (rc != ERROR_SUCCESS) {
        FailWin32(L"Could not save the install state", static_cast<DWORD>(rc));
    }
}

void DeleteValue(const std::wstring& productCode, const wchar_t* subKey, const std::wstring& name) {
    const std::wstring path = ProductPath(productCode) + L"\\" + subKey;
    {
        Key key;
        const LONG open = RegOpenKeyExW(HKEY_LOCAL_MACHINE, path.c_str(), 0, KEY_READ | KEY_WRITE | KEY_WOW64_64KEY, key.out());
        if (open == ERROR_FILE_NOT_FOUND || open == ERROR_PATH_NOT_FOUND) {
            return;
        }

        if (open != ERROR_SUCCESS) {
            FailWin32(L"Could not remove the saved install state", static_cast<DWORD>(open));
        }

        const LONG del = RegDeleteValueW(key.get(), name.c_str());
        if (del != ERROR_SUCCESS && del != ERROR_FILE_NOT_FOUND) {
            FailWin32(L"Could not remove the saved install state", static_cast<DWORD>(del));
        }

        // Keep the sub key while it still holds other values (RegDeleteKeyEx would delete those with it).
        DWORD values = 0;
        DWORD subKeys = 0;
        if (RegQueryInfoKeyW(key.get(), nullptr, nullptr, nullptr, &subKeys, nullptr, nullptr, &values, nullptr, nullptr, nullptr, nullptr) != ERROR_SUCCESS ||
            values != 0 || subKeys != 0) {
            return;
        }
    }

    RegDeleteKeyExW(HKEY_LOCAL_MACHINE, path.c_str(), KEY_WOW64_64KEY, 0);
}

void Purge(const std::wstring& productCode) {
    ProductPath(productCode);  // validates the code
    Key products;
    const LONG open = RegOpenKeyExW(HKEY_LOCAL_MACHINE, L"SOFTWARE\\Installo\\Products", 0, KEY_READ | KEY_WRITE | DELETE | KEY_WOW64_64KEY, products.out());
    if (open == ERROR_FILE_NOT_FOUND || open == ERROR_PATH_NOT_FOUND) {
        return;
    }

    if (open != ERROR_SUCCESS) {
        FailWin32(L"Could not remove the saved install settings", static_cast<DWORD>(open));
    }

    // Deletes only the subkey of this product (and everything below it).
    const LONG del = RegDeleteTreeW(products.get(), productCode.c_str());
    if (del != ERROR_SUCCESS && del != ERROR_FILE_NOT_FOUND && del != ERROR_PATH_NOT_FOUND) {
        FailWin32(L"Could not remove the saved install settings", static_cast<DWORD>(del));
    }

    // Remove the Installo keys again when nothing else lives in them (fails harmlessly when not empty).
    RegDeleteKeyExW(HKEY_LOCAL_MACHINE, L"SOFTWARE\\Installo\\Products", KEY_WOW64_64KEY, 0);
    RegDeleteKeyExW(HKEY_LOCAL_MACHINE, L"SOFTWARE\\Installo", KEY_WOW64_64KEY, 0);
}

}  // namespace propstore
}  // namespace installo
