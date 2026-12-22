// Proposes the folder of the installed older version (major upgrade): immediate action Installo_InheritInstallDir.
// It runs in the UI and the execute sequence after FindRelatedProducts, before CostInitialize, with the condition
// "INSTALLO_OLDER_FOUND AND NOT INSTALLDIR AND NOT Installed", so an INSTALLDIR given by the caller always wins. It reads the
// "InstallLocation" of the first product in INSTALLO_OLDER_FOUND that has one (ARPINSTALLLOCATION, which every Installo package writes from
// [INSTALLDIR], so products installed by earlier versions of the package work too) and sets INSTALLDIR to it. It never fails the install:
// a problem is written to the log and the default folder stays.
// Security: a per-machine package only trusts a product installed per-machine (writable by administrators only). A per-user product
// could carry any path chosen by the user, which an elevated install must not follow.
#include "common.h"

namespace installo {
namespace installdir {

std::vector<std::wstring> ProductCodes(const std::wstring& found) {
    std::vector<std::wstring> codes;
    for (const std::wstring& part : Split(found, L';')) {
        const std::wstring code = Trim(part);
        if (IsProductCode(code)) {
            codes.push_back(code);
        }
    }

    return codes;
}

std::wstring NormalizeLocation(const std::wstring& location) {
    std::wstring path = Trim(location);
    const bool drive = path.size() >= 3 && ((path[0] >= L'A' && path[0] <= L'Z') || (path[0] >= L'a' && path[0] <= L'z')) && path[1] == L':' &&
                       (path[2] == L'\\' || path[2] == L'/');
    const bool unc = path.size() >= 3 && path[0] == L'\\' && path[1] == L'\\' && path[2] != L'\\';
    if (!drive && !unc) {
        return L"";
    }

    for (const wchar_t c : path) {
        if (c < L' ' || c == L'<' || c == L'>' || c == L'"' || c == L'|' || c == L'*' || c == L'?') {
            return L"";
        }
    }

    if (path.back() != L'\\') {
        path.push_back(L'\\');
    }

    return path;
}

namespace {

// A property of one installed product in one install context (empty when it is not installed there or has no value).
std::wstring ProductInfo(const std::wstring& productCode, MSIINSTALLCONTEXT context, const wchar_t* property) {
    DWORD length = 0;
    wchar_t empty[1] = {};
    const UINT rc = MsiGetProductInfoExW(productCode.c_str(), nullptr, context, property, empty, &length);
    if (rc != ERROR_MORE_DATA) {
        return L"";
    }

    std::wstring buffer(static_cast<size_t>(length) + 1, L'\0');
    DWORD size = length + 1;
    if (MsiGetProductInfoExW(productCode.c_str(), nullptr, context, property, buffer.data(), &size) != ERROR_SUCCESS) {
        return L"";
    }

    buffer.resize(size);
    return buffer;
}

std::wstring LocationIn(const std::wstring& productCode, MSIINSTALLCONTEXT context) {
    return ProductInfo(productCode, context, INSTALLPROPERTY_INSTALLLOCATION);
}

}  // namespace

bool InstallsPerMachine(MSIHANDLE h) {
    const std::wstring allUsers = GetProperty(h, L"ALLUSERS");
    return allUsers == L"1" || (allUsers == L"2" && GetProperty(h, L"MSIINSTALLPERUSER") != L"1");
}

bool IsInstalledForMachine(const std::wstring& productCode) {
    return ProductInfo(productCode, MSIINSTALLCONTEXT_MACHINE, INSTALLPROPERTY_PRODUCTSTATE) == L"5";  // INSTALLSTATE_DEFAULT
}

std::wstring MachineLocation(const std::wstring& productCode) { return NormalizeLocation(LocationIn(productCode, MSIINSTALLCONTEXT_MACHINE)); }

UINT Inherit(MSIHANDLE h) {
    try {
        if (!GetProperty(h, L"INSTALLDIR").empty()) {
            return ERROR_SUCCESS;
        }

        const bool perMachine = InstallsPerMachine(h);
        for (const std::wstring& code : ProductCodes(GetProperty(h, L"INSTALLO_OLDER_FOUND"))) {
            std::wstring location = NormalizeLocation(LocationIn(code, perMachine ? MSIINSTALLCONTEXT_MACHINE : MSIINSTALLCONTEXT_USERUNMANAGED));
            if (location.empty() && !perMachine) {
                location = NormalizeLocation(LocationIn(code, MSIINSTALLCONTEXT_USERMANAGED));
            }

            if (location.empty()) {
                continue;
            }

            const UINT rc = MsiSetPropertyW(h, L"INSTALLDIR", location.c_str());
            if (rc != ERROR_SUCCESS) {
                FailWin32(L"Could not set INSTALLDIR", rc);
            }

            LogInfo(h, L"The installed version " + code + L" is in " + location + L", so the upgrade proposes that folder.");
            return ERROR_SUCCESS;
        }
    } catch (const Error& e) {
        LogInfo(h, L"The folder of the installed version could not be read, the default folder is used: " + e.message);
    } catch (...) {
        LogInfo(h, L"The folder of the installed version could not be read, the default folder is used.");
    }

    return ERROR_SUCCESS;
}

}  // namespace installdir
}  // namespace installo
