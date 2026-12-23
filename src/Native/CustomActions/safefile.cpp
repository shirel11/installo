// Verified file access for the config edits (see VerifiedFile in common.h) and the folder permission check.
#include <aclapi.h>
#include <sddl.h>

#include <cwctype>

#include "common.h"

namespace installo {

namespace {

constexpr DWORD kFolderWriteMask = FILE_ADD_FILE | FILE_ADD_SUBDIRECTORY | FILE_DELETE_CHILD | DELETE | WRITE_DAC | WRITE_OWNER | GENERIC_WRITE | GENERIC_ALL;

std::wstring FullPath(const std::wstring& path) {
    std::vector<wchar_t> buffer(32768);
    const DWORD length = GetFullPathNameW(path.c_str(), static_cast<DWORD>(buffer.size()), buffer.data(), nullptr);
    if (length == 0 || length >= buffer.size()) {
        FailWin32(L"The path '" + path + L"' is not valid", GetLastError());
    }

    return std::wstring(buffer.data(), length);
}

std::wstring StripExtendedPrefix(const std::wstring& path) {
    if (path.compare(0, 8, L"\\\\?\\UNC\\") == 0) {
        return L"\\" + path.substr(7);
    }

    if (path.compare(0, 4, L"\\\\?\\") == 0) {
        return path.substr(4);
    }

    return path;
}

bool SidMatches(PSID sid, WELL_KNOWN_SID_TYPE type) {
    BYTE buffer[SECURITY_MAX_SID_SIZE];
    DWORD size = sizeof(buffer);
    if (CreateWellKnownSid(type, nullptr, buffer, &size) == FALSE) {
        return false;
    }

    return EqualSid(sid, buffer) != FALSE;
}

bool SidIsText(PSID sid, const wchar_t* text) {
    PSID other = nullptr;
    if (ConvertStringSidToSidW(text, &other) == FALSE) {
        return false;
    }

    const bool same = EqualSid(sid, other) != FALSE;
    LocalFree(other);
    return same;
}

// SYSTEM, Administrators and TrustedInstaller: the only trustees that may hold write access to a folder that SYSTEM edits files in.
bool IsTrustedWriter(PSID sid) {
    return SidMatches(sid, WinLocalSystemSid) || SidMatches(sid, WinBuiltinAdministratorsSid) ||
           SidIsText(sid, L"S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464");
}

// True when the DACL grants any right of the mask to an account that is not a trusted writer, or there is no DACL. ownerTrusted tells whether the
// owner is one (an owner can always change the DACL). With children, the question is about a file or folder SYSTEM creates below path later: only
// inherited entries count, and CREATOR OWNER is SYSTEM.
bool GrantsOthers(const std::wstring& path, DWORD mask, bool& ownerTrusted, bool children = false) {
    PACL dacl = nullptr;
    PSID owner = nullptr;
    PSECURITY_DESCRIPTOR descriptor = nullptr;
    const DWORD error = GetNamedSecurityInfoW(path.c_str(), SE_FILE_OBJECT, OWNER_SECURITY_INFORMATION | DACL_SECURITY_INFORMATION, &owner, nullptr, &dacl,
                                              nullptr, &descriptor);
    if (error != ERROR_SUCCESS) {
        FailWin32(L"Could not read the permissions of '" + path + L"'", error);
    }

    ownerTrusted = owner != nullptr && IsTrustedWriter(owner);

    bool writable = dacl == nullptr;  // no DACL: everyone has full access
    if (dacl != nullptr) {
        for (DWORD i = 0; i < dacl->AceCount && !writable; ++i) {
            void* raw = nullptr;
            if (GetAce(dacl, i, &raw) == FALSE) {
                continue;
            }

            const ACE_HEADER* header = static_cast<const ACE_HEADER*>(raw);
            const bool applies = children ? (header->AceFlags & (CONTAINER_INHERIT_ACE | OBJECT_INHERIT_ACE)) != 0 : (header->AceFlags & INHERIT_ONLY_ACE) == 0;
            // A conditional entry (callback) has the same layout; its condition is not evaluated, so it counts.
            if ((header->AceType != ACCESS_ALLOWED_ACE_TYPE && header->AceType != ACCESS_ALLOWED_CALLBACK_ACE_TYPE) || !applies) {
                continue;  // deny entries are ignored on purpose (strict); inherit-only entries do not apply to the folder itself
            }

            const ACCESS_ALLOWED_ACE* ace = static_cast<const ACCESS_ALLOWED_ACE*>(raw);
            if ((ace->Mask & mask) == 0) {
                continue;
            }

            PSID sid = const_cast<DWORD*>(&ace->SidStart);
            // Any other trustee with write access counts (Users, Everyone, a domain group, a single user ...), not only the well known four.
            // CREATOR OWNER and OWNER RIGHTS mean the owner, which is trusted only when the owner is an administrator.
            const bool ownerRights = SidMatches(sid, WinCreatorOwnerSid) || SidIsText(sid, L"S-1-3-4");
            const bool trusted = IsTrustedWriter(sid) || (ownerRights && (children || ownerTrusted));
            writable = !trusted;
        }
    }

    LocalFree(descriptor);
    return writable;
}

}  // namespace

bool IsFolderWritableByUsers(const std::wstring& folder) {
    bool ownerTrusted = false;
    return GrantsOthers(folder, kFolderWriteMask, ownerTrusted);
}

namespace {

// Empty for a full path on a local drive, which full and root then describe.
std::wstring LocalPathReason(const std::wstring& path, std::wstring& full, std::wstring& root) {
    if (path.size() > 3 && iswalpha(path[0]) != 0 && path[1] == L':' && path[2] == L'\\') {
        full = FullPath(path);
        root = full.substr(0, 3);
        if (GetDriveTypeW(root.c_str()) != DRIVE_REMOTE) {
            return L"";
        }
    }

    return L"the path is not on a local drive";
}

std::wstring ParentOf(const std::wstring& path, const std::wstring& root) {
    const size_t slash = path.find_last_of(L'\\');
    return slash <= 2 ? root : path.substr(0, slash);
}

// Checks path and every folder above it. The first strict levels must not be writable at all; a folder further up must not let anyone rename or
// delete what is below it. New entries there do no harm (every user can create a folder in the root of the system drive).
std::wstring ChainReason(std::wstring current, const std::wstring& root, int strict) {
    constexpr DWORD kReplaceMask = FILE_DELETE_CHILD | WRITE_DAC | WRITE_OWNER | GENERIC_ALL;
    for (int level = 0;; ++level) {
        const bool isRoot = current.size() <= 3;
        const DWORD attributes = GetFileAttributesW(current.c_str());
        if (attributes == INVALID_FILE_ATTRIBUTES) {
            FailWin32(L"'" + current + L"' could not be found", GetLastError());
        }

        if (!isRoot && (attributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0) {
            return L"'" + current + L"' is a link (junction or symbolic link)";
        }

        bool ownerTrusted = false;
        const DWORD mask = level < strict ? kFolderWriteMask : isRoot ? kReplaceMask : kReplaceMask | DELETE;
        if (GrantsOthers(current, mask, ownerTrusted)) {
            return L"'" + current + L"' can be changed by ordinary users";
        }

        if (!isRoot && !ownerTrusted) {
            return L"'" + current + L"' is owned by an account that is not SYSTEM, Administrators or TrustedInstaller";
        }

        if (isRoot) {
            return L"";
        }

        current = ParentOf(current, root);
    }
}

}  // namespace

std::wstring UnprotectedProgramReason(const std::wstring& path) {
    std::wstring full;
    std::wstring root;
    const std::wstring reason = LocalPathReason(path, full, root);
    return reason.empty() ? ChainReason(full, root, 2) : reason;
}

std::wstring UnprotectedTargetReason(const std::wstring& path) {
    std::wstring full;
    std::wstring root;
    const std::wstring reason = LocalPathReason(path, full, root);
    if (!reason.empty()) {
        return reason;
    }

    std::wstring folder = ParentOf(full, root);
    const std::wstring target = folder;
    while (folder.size() > 3 && GetFileAttributesW(folder.c_str()) == INVALID_FILE_ATTRIBUTES) {
        folder = ParentOf(folder, root);
    }

    bool ownerTrusted = false;
    if (GrantsOthers(folder, kFolderWriteMask, ownerTrusted, true)) {
        return L"what is created in '" + folder + L"' can be changed by ordinary users";
    }

    return ChainReason(folder, root, folder == target ? 1 : 0);
}

VerifiedFile::~VerifiedFile() {
    if (handle_ != INVALID_HANDLE_VALUE) {
        CloseHandle(handle_);
    }
}

VerifiedFile::VerifiedFile(VerifiedFile&& other) noexcept : handle_(other.handle_), path_(std::move(other.path_)) {
    other.handle_ = INVALID_HANDLE_VALUE;
}

VerifiedFile& VerifiedFile::operator=(VerifiedFile&& other) noexcept {
    if (this != &other) {
        if (handle_ != INVALID_HANDLE_VALUE) {
            CloseHandle(handle_);
        }

        handle_ = other.handle_;
        path_ = std::move(other.path_);
        other.handle_ = INVALID_HANDLE_VALUE;
    }

    return *this;
}

VerifiedFile VerifiedFile::Open(const std::wstring& path, bool requireProtectedFolder) {
    const std::wstring full = FullPath(path);
    const bool drivePath = full.size() >= 3 && ((full[0] >= L'A' && full[0] <= L'Z') || (full[0] >= L'a' && full[0] <= L'z')) && full[1] == L':' && full[2] == L'\\';
    if (!drivePath) {
        Fail(L"The path '" + path + L"' is not a local absolute path, so the file is not edited.");
    }

    // No reparse point (junction, symbolic link, mount point) on any component below the drive root.
    for (size_t pos = full.find(L'\\', 3);; pos = full.find(L'\\', pos + 1)) {
        const std::wstring prefix = pos == std::wstring::npos ? full : full.substr(0, pos);
        const DWORD attributes = GetFileAttributesW(prefix.c_str());
        if (attributes == INVALID_FILE_ATTRIBUTES) {
            FailWin32(L"The file '" + full + L"' could not be found", GetLastError());
        }

        if ((attributes & FILE_ATTRIBUTE_REPARSE_POINT) != 0) {
            Fail(L"'" + prefix + L"' is a link (junction or symbolic link). Files behind links are not edited.");
        }

        if (pos == std::wstring::npos) {
            break;
        }
    }

    HANDLE handle = CreateFileW(full.c_str(), GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ, nullptr, OPEN_EXISTING,
                                FILE_ATTRIBUTE_NORMAL | FILE_FLAG_OPEN_REPARSE_POINT, nullptr);
    if (handle == INVALID_HANDLE_VALUE) {
        FailWin32(L"Could not open the file '" + full + L"' for editing", GetLastError());
    }

    VerifiedFile file;
    file.handle_ = handle;
    file.path_ = full;

    BY_HANDLE_FILE_INFORMATION info{};
    if (GetFileInformationByHandle(handle, &info) == FALSE) {
        FailWin32(L"Could not inspect the file '" + full + L"'", GetLastError());
    }

    if ((info.dwFileAttributes & (FILE_ATTRIBUTE_REPARSE_POINT | FILE_ATTRIBUTE_DIRECTORY)) != 0) {
        Fail(L"'" + full + L"' is a link or a folder, not a regular file.");
    }

    if (info.nNumberOfLinks != 1) {
        Fail(L"The file '" + full + L"' has more than one hard link, so it is not edited.");
    }

    // The path of the opened object must be the requested one (compare long names, ignoring case).
    std::vector<wchar_t> longName(32768);
    const DWORD longLength = GetLongPathNameW(full.c_str(), longName.data(), static_cast<DWORD>(longName.size()));
    const std::wstring expected = longLength == 0 || longLength >= longName.size() ? full : std::wstring(longName.data(), longLength);
    std::vector<wchar_t> finalName(32768);
    const DWORD finalLength = GetFinalPathNameByHandleW(handle, finalName.data(), static_cast<DWORD>(finalName.size()), FILE_NAME_NORMALIZED | VOLUME_NAME_DOS);
    if (finalLength == 0 || finalLength >= finalName.size()) {
        FailWin32(L"Could not verify the location of the file '" + full + L"'", GetLastError());
    }

    const std::wstring actual = StripExtendedPrefix(std::wstring(finalName.data(), finalLength));
    if (!EqualsIgnoreCase(actual, expected)) {
        Fail(L"The file '" + full + L"' is really at '" + actual + L"', so it is not edited.");
    }

    if (requireProtectedFolder) {
        const std::wstring folder = full.substr(0, full.find_last_of(L'\\'));
        bool ownerTrusted = false;
        const bool writable = GrantsOthers(folder, kFolderWriteMask, ownerTrusted);
        if (!ownerTrusted) {
            // The owner can give himself write access at any time.
            Fail(L"The folder '" + folder + L"' is owned by an account that is not SYSTEM, Administrators or TrustedInstaller, so the file '" + full +
                 L"' is not edited with elevated rights. Change the owner to Administrators or install below Program Files.");
        }

        if (writable) {
            Fail(L"The folder '" + folder + L"' can be changed by ordinary users (Users, Everyone, Authenticated Users or Interactive), so the file '" + full +
                 L"' is not edited with elevated rights. Restrict the folder permissions or install below Program Files.");
        }
    }

    return file;
}

std::string VerifiedFile::ReadAll() const {
    LARGE_INTEGER zero{};
    if (SetFilePointerEx(handle_, zero, nullptr, FILE_BEGIN) == FALSE) {
        FailWin32(L"Could not read the file '" + path_ + L"'", GetLastError());
    }

    std::string bytes;
    char buffer[65536];
    DWORD read = 0;
    do {
        if (ReadFile(handle_, buffer, sizeof(buffer), &read, nullptr) == FALSE) {
            FailWin32(L"Could not read the file '" + path_ + L"'", GetLastError());
        }

        bytes.append(buffer, read);
    } while (read > 0);

    return bytes;
}

void VerifiedFile::Replace(const std::string& bytes) const {
    LARGE_INTEGER zero{};
    if (SetFilePointerEx(handle_, zero, nullptr, FILE_BEGIN) == FALSE) {
        FailWin32(L"Could not write the file '" + path_ + L"'", GetLastError());
    }

    size_t offset = 0;
    while (offset < bytes.size()) {
        DWORD written = 0;
        const DWORD chunk = static_cast<DWORD>(bytes.size() - offset > 1048576 ? 1048576 : bytes.size() - offset);
        if (WriteFile(handle_, bytes.data() + offset, chunk, &written, nullptr) == FALSE) {
            FailWin32(L"Could not write the file '" + path_ + L"'", GetLastError());
        }

        offset += written;
    }

    if (SetEndOfFile(handle_) == FALSE) {
        FailWin32(L"Could not write the file '" + path_ + L"'", GetLastError());
    }

    FlushFileBuffers(handle_);
}

}  // namespace installo
