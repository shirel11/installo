// Installo bootstrapper: reads the payload container appended to this exe (format described in Common.h).
#include "Common.h"

#include <bcrypt.h>

#include <cstring>

namespace bs
{
namespace
{

bool ReadAt(HANDLE file, uint64_t offset, void* buffer, DWORD size)
{
    LARGE_INTEGER li;
    li.QuadPart = static_cast<LONGLONG>(offset);
    if (!SetFilePointerEx(file, li, nullptr, FILE_BEGIN))
    {
        return false;
    }

    DWORD read = 0;
    return ReadFile(file, buffer, size, &read, nullptr) && read == size;
}

uint32_t U32(const unsigned char* p) { return p[0] | (p[1] << 8) | (p[2] << 16) | (static_cast<uint32_t>(p[3]) << 24); }
uint64_t U64(const unsigned char* p) { return U32(p) | (static_cast<uint64_t>(U32(p + 4)) << 32); }

// End of the container data: start of the certificate table for a signed exe, else the file size. 0 when not a PE file.
uint64_t DataEnd(HANDLE file, uint64_t fileSize)
{
    unsigned char dos[64];
    if (fileSize < sizeof(dos) || !ReadAt(file, 0, dos, sizeof(dos)) || dos[0] != 'M' || dos[1] != 'Z')
    {
        return 0;
    }

    const uint32_t pe = U32(dos + 0x3C);
    unsigned char head[26];
    if (pe == 0 || pe + sizeof(head) > fileSize || !ReadAt(file, pe, head, sizeof(head)) || memcmp(head, "PE\0\0", 4) != 0)
    {
        return 0;
    }

    const uint16_t magic = static_cast<uint16_t>(head[24] | (head[25] << 8));
    const uint64_t dir = static_cast<uint64_t>(pe) + 24 + (magic == 0x20B ? 112 : 96) + 4 * 8;
    unsigned char entry[8];
    if (dir + 8 > fileSize || !ReadAt(file, dir, entry, sizeof(entry)))
    {
        return 0;
    }

    const uint32_t offset = U32(entry), size = U32(entry + 4);
    return size != 0 && offset != 0 ? offset : fileSize;
}

} // namespace

Container::~Container()
{
    if (file_ != INVALID_HANDLE_VALUE)
    {
        CloseHandle(file_);
    }
}

bool Container::Open(const std::wstring& exePath, std::wstring& error)
{
    file_ = CreateFileW(exePath.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL | FILE_FLAG_SEQUENTIAL_SCAN, nullptr);
    if (file_ == INVALID_HANDLE_VALUE)
    {
        error = L"Cannot open the setup file.";
        return false;
    }

    if (!IsRunningImage(file_, error, IsElevated()))
    {
        return false;
    }

    LARGE_INTEGER size;
    if (!GetFileSizeEx(file_, &size))
    {
        error = L"Cannot read the setup file size.";
        return false;
    }

    const uint64_t fileSize = static_cast<uint64_t>(size.QuadPart);
    const uint64_t end = DataEnd(file_, fileSize);
    if (end < 128)
    {
        error = L"The setup file is not a valid bundle.";
        return false;
    }

    unsigned char tail[64];
    const DWORD window = static_cast<DWORD>(end < sizeof(tail) ? end : sizeof(tail));
    if (!ReadAt(file_, end - window, tail, window))
    {
        error = L"Cannot read the bundle footer.";
        return false;
    }

    static const char magic[] = "INSTALLO_BUNDLE_V1";
    constexpr size_t magicLen = sizeof(magic) - 1;
    long at = -1;
    for (long i = static_cast<long>(window) - static_cast<long>(magicLen); i >= 24; i--)
    {
        if (memcmp(tail + i, magic, magicLen) == 0)
        {
            at = i;
            break;
        }
    }

    if (at < 0)
    {
        error = L"This setup file carries no payload (the bundle footer was not found).";
        return false;
    }

    const unsigned char* f = tail + at - 24;
    const uint64_t containerOffset = U64(f);
    manifestOffset_ = U64(f + 8);
    const uint32_t count = U32(f + 16);
    const uint64_t footerStart = end - window + static_cast<uint64_t>(at) - 24;
    if (containerOffset == 0 || containerOffset > footerStart || count < 1 || count > 4096)
    {
        error = L"The bundle footer is damaged.";
        return false;
    }

    uint64_t pos = containerOffset;
    for (uint32_t i = 0; i < count; i++)
    {
        unsigned char nl[4];
        if (pos + 4 > footerStart || !ReadAt(file_, pos, nl, 4))
        {
            error = L"A bundle entry header is damaged.";
            return false;
        }

        const uint32_t nameLen = U32(nl);
        if (nameLen < 1 || nameLen > 512 || pos + 4 + nameLen + 8 + 32 > footerStart)
        {
            error = L"A bundle entry header is damaged.";
            return false;
        }

        std::string name(nameLen, '\0');
        unsigned char rest[40];
        if (!ReadAt(file_, pos + 4, name.data(), nameLen) || !ReadAt(file_, pos + 4 + nameLen, rest, sizeof(rest)))
        {
            error = L"A bundle entry header is damaged.";
            return false;
        }

        Entry e;
        e.name = Utf8ToWide(name);
        e.size = U64(rest);
        memcpy(e.sha256, rest + 8, 32);
        e.dataOffset = pos + 4 + nameLen + 40;
        if (e.dataOffset + e.size > footerStart || e.dataOffset + e.size < e.dataOffset)
        {
            error = L"A bundle entry is larger than the container.";
            return false;
        }

        if (pos == manifestOffset_)
        {
            manifestEntryIndex_ = entries_.size();
        }

        entries_.push_back(e);
        pos = e.dataOffset + e.size;
    }

    if (pos != footerStart)
    {
        error = L"The bundle entries do not end at the footer.";
        return false;
    }

    return true;
}

const Entry* Container::Find(const std::wstring& name) const
{
    for (const auto& e : entries_)
    {
        if (e.name == name)
        {
            return &e;
        }
    }

    return nullptr;
}

const Entry* Container::ManifestEntry() const
{
    return manifestEntryIndex_ < entries_.size() ? &entries_[manifestEntryIndex_] : nullptr;
}

namespace
{

// Streams an entry through SHA-256 into `sink` (a file or null) and compares with the stored hash.
class Hasher
{
public:
    Hasher()
    {
        ok_ = BCryptOpenAlgorithmProvider(&alg_, BCRYPT_SHA256_ALGORITHM, nullptr, 0) >= 0 && BCryptCreateHash(alg_, &hash_, nullptr, 0, nullptr, 0, 0) >= 0;
    }

    ~Hasher()
    {
        if (hash_) BCryptDestroyHash(hash_);
        if (alg_) BCryptCloseAlgorithmProvider(alg_, 0);
    }

    bool Ok() const { return ok_; }
    bool Update(const void* data, ULONG size) { return BCryptHashData(hash_, static_cast<PUCHAR>(const_cast<void*>(data)), size, 0) >= 0; }
    bool Finish(unsigned char out[32]) { return BCryptFinishHash(hash_, out, 32, 0) >= 0; }

private:
    BCRYPT_ALG_HANDLE alg_ = nullptr;
    BCRYPT_HASH_HANDLE hash_ = nullptr;
    bool ok_ = false;
};

} // namespace

bool Container::ReadAll(const Entry& e, std::string& data, std::wstring& error)
{
    if (e.size > 16u * 1024 * 1024)
    {
        error = L"The entry is too large to read into memory.";
        return false;
    }

    data.assign(static_cast<size_t>(e.size), '\0');
    if (e.size > 0 && !ReadAt(file_, e.dataOffset, data.data(), static_cast<DWORD>(e.size)))
    {
        error = L"Cannot read the bundle entry.";
        return false;
    }

    Hasher h;
    unsigned char actual[32];
    if (!h.Ok() || !h.Update(data.data(), static_cast<ULONG>(data.size())) || !h.Finish(actual) || memcmp(actual, e.sha256, 32) != 0)
    {
        error = L"The bundle entry '" + e.name + L"' does not match its SHA-256.";
        return false;
    }

    return true;
}

bool Container::ExtractTo(const Entry& e, const std::wstring& path, std::wstring& error, const std::atomic<bool>* cancel)
{
    // CREATE_NEW: never overwrite or follow a pre-planted file.
    HANDLE out = CreateFileW(path.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_NEW, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (out == INVALID_HANDLE_VALUE)
    {
        error = Err(Str::CannotCreateFile, {path, std::to_wstring(GetLastError())});
        return false;
    }

    Hasher h;
    bool ok = h.Ok();
    std::vector<unsigned char> buffer(256 * 1024);
    uint64_t left = e.size, pos = e.dataOffset;
    while (ok && left > 0)
    {
        if (cancel && cancel->load())
        {
            error = Err(Str::CancelledText);
            ok = false;
            break;
        }

        const DWORD n = static_cast<DWORD>(left < buffer.size() ? left : buffer.size());
        DWORD written = 0;
        ok = ReadAt(file_, pos, buffer.data(), n) && h.Update(buffer.data(), n) && WriteFile(out, buffer.data(), n, &written, nullptr) && written == n;
        pos += n;
        left -= n;
    }

    unsigned char actual[32];
    if (ok && (!h.Finish(actual) || memcmp(actual, e.sha256, 32) != 0))
    {
        error = Err(Str::PayloadHashMismatch, {e.name});
        ok = false;
    }
    else if (!ok && error.empty())
    {
        error = Err(Str::CannotExtract, {e.name, std::to_wstring(GetLastError())});
    }

    CloseHandle(out);
    if (!ok)
    {
        DeleteFileW(path.c_str());
    }

    return ok;
}

} // namespace bs
