// Installo bootstrapper: SHA-256 of files, Authenticode verification (signer, Microsoft root, product family, revocation) and random names.
#include "Common.h"

#include <bcrypt.h>
#include <softpub.h>
#include <wincrypt.h>
#include <wintrust.h>
#include <winver.h>

namespace bs
{

namespace
{

bool HashOpenFile(HANDLE f, std::vector<unsigned char>& hash, const std::atomic<bool>* cancel)
{
    BCRYPT_ALG_HANDLE alg = nullptr;
    BCRYPT_HASH_HANDLE h = nullptr;
    bool ok = BCryptOpenAlgorithmProvider(&alg, BCRYPT_SHA256_ALGORITHM, nullptr, 0) >= 0 && BCryptCreateHash(alg, &h, nullptr, 0, nullptr, 0, 0) >= 0;
    std::vector<unsigned char> buf(256 * 1024);
    while (ok)
    {
        if (cancel && cancel->load())
        {
            ok = false;
            break;
        }

        DWORD n = 0;
        if (!ReadFile(f, buf.data(), static_cast<DWORD>(buf.size()), &n, nullptr))
        {
            ok = false;
            break;
        }

        if (n == 0)
        {
            break;
        }

        ok = BCryptHashData(h, buf.data(), n, 0) >= 0;
    }

    hash.assign(32, 0);
    if (ok)
    {
        ok = BCryptFinishHash(h, hash.data(), 32, 0) >= 0;
    }

    if (h) BCryptDestroyHash(h);
    if (alg) BCryptCloseAlgorithmProvider(alg, 0);
    return ok;
}

} // namespace

bool Sha256File(const std::wstring& path, std::vector<unsigned char>& hash, const std::atomic<bool>* cancel)
{
    HANDLE f = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL | FILE_FLAG_SEQUENTIAL_SCAN, nullptr);
    if (f == INVALID_HANDLE_VALUE)
    {
        return false;
    }

    const bool ok = HashOpenFile(f, hash, cancel);
    CloseHandle(f);
    return ok;
}

bool Sha256Handle(HANDLE file, std::vector<unsigned char>& hash, const std::atomic<bool>* cancel)
{
    LARGE_INTEGER zero{};
    return SetFilePointerEx(file, zero, nullptr, FILE_BEGIN) && HashOpenFile(file, hash, cancel);
}

namespace
{

struct SignerCert
{
    HCERTSTORE store = nullptr;
    HCRYPTMSG msg = nullptr;
    PCCERT_CONTEXT cert = nullptr;
    ~SignerCert()
    {
        if (cert) CertFreeCertificateContext(cert);
        if (store) CertCloseStore(store, 0);
        if (msg) CryptMsgClose(msg);
    }
};

// The signing certificate of the first signature. False when the file has no readable embedded signature.
bool OpenSignerCert(const std::wstring& path, SignerCert& out)
{
    DWORD encoding = 0, content = 0, format = 0;
    if (!CryptQueryObject(CERT_QUERY_OBJECT_FILE, path.c_str(), CERT_QUERY_CONTENT_FLAG_PKCS7_SIGNED_EMBED, CERT_QUERY_FORMAT_FLAG_BINARY, 0,
                          &encoding, &content, &format, &out.store, &out.msg, nullptr))
    {
        return false;
    }

    DWORD size = 0;
    if (!CryptMsgGetParam(out.msg, CMSG_SIGNER_INFO_PARAM, 0, nullptr, &size))
    {
        return false;
    }

    std::vector<unsigned char> buffer(size);
    auto* info = reinterpret_cast<CMSG_SIGNER_INFO*>(buffer.data());
    if (!CryptMsgGetParam(out.msg, CMSG_SIGNER_INFO_PARAM, 0, info, &size))
    {
        return false;
    }

    CERT_INFO ci{};
    ci.Issuer = info->Issuer;
    ci.SerialNumber = info->SerialNumber;
    out.cert = CertFindCertificateInStore(out.store, X509_ASN_ENCODING | PKCS_7_ASN_ENCODING, 0, CERT_FIND_SUBJECT_CERT, &ci, nullptr);
    return out.cert != nullptr;
}

// Simple display name of the signing certificate (its CN), empty when unreadable.
std::wstring SignerName(const SignerCert& c)
{
    wchar_t buf[256] = {};
    CertGetNameStringW(c.cert, CERT_NAME_SIMPLE_DISPLAY_TYPE, 0, nullptr, buf, _countof(buf));
    return buf;
}

// True when the chain of the signing certificate ends at a Microsoft root (CERT_CHAIN_POLICY_MICROSOFT_ROOT, production roots only).
bool ChainsToMicrosoftRoot(const SignerCert& c)
{
    CERT_CHAIN_PARA para{};
    para.cbSize = sizeof(para);
    PCCERT_CHAIN_CONTEXT chain = nullptr;
    if (!CertGetCertificateChain(nullptr, c.cert, nullptr, c.store, &para, 0, nullptr, &chain) || !chain)
    {
        return false;
    }

    CERT_CHAIN_POLICY_PARA policy{};
    policy.cbSize = sizeof(policy);
    CERT_CHAIN_POLICY_STATUS status{};
    status.cbSize = sizeof(status);
    const bool ok = CertVerifyCertificateChainPolicy(CERT_CHAIN_POLICY_MICROSOFT_ROOT, chain, &policy, &status) && status.dwError == 0;
    CertFreeCertificateChain(chain);
    return ok;
}

// ProductName, FileDescription, InternalName and OriginalFilename of the version resource (every translation).
std::vector<std::wstring> VersionTexts(const std::wstring& path)
{
    std::vector<std::wstring> out;
    DWORD handle = 0;
    const DWORD size = GetFileVersionInfoSizeW(path.c_str(), &handle);
    if (size == 0)
    {
        return out;
    }

    std::vector<unsigned char> data(size);
    if (!GetFileVersionInfoW(path.c_str(), 0, size, data.data()))
    {
        return out;
    }

    struct Translation
    {
        WORD language, codePage;
    };
    std::vector<Translation> translations;
    void* block = nullptr;
    UINT length = 0;
    if (VerQueryValueW(data.data(), L"\\VarFileInformation\\Translation", &block, &length) && block)
    {
        const auto* t = static_cast<const Translation*>(block);
        for (UINT i = 0; i < length / sizeof(Translation); i++)
        {
            translations.push_back(t[i]);
        }
    }

    translations.push_back({0x0409, 0x04B0});
    translations.push_back({0x0000, 0x04B0});
    for (const Translation& t : translations)
    {
        for (const wchar_t* name : {L"ProductName", L"FileDescription", L"InternalName", L"OriginalFilename"})
        {
            const std::wstring key = Format(L"\\StringFileInfo\\%04x%04x\\%s", t.language, t.codePage, name);
            void* value = nullptr;
            UINT valueLength = 0;
            if (VerQueryValueW(data.data(), key.c_str(), &value, &valueLength) && value && valueLength > 0)
            {
                out.emplace_back(static_cast<const wchar_t*>(value));
            }
        }
    }

    return out;
}

} // namespace

bool VerifySigner(const std::wstring& path, HANDLE fileHandle, const std::vector<std::wstring>& signers, const SignerPolicy& policy, std::wstring& error)
{
    WINTRUST_FILE_INFO file{};
    file.cbStruct = sizeof(file);
    file.pcwszFilePath = path.c_str();
    file.hFile = fileHandle != INVALID_HANDLE_VALUE ? fileHandle : nullptr;
    WINTRUST_DATA data{};
    data.cbStruct = sizeof(data);
    data.dwUIChoice = WTD_UI_NONE;
    data.fdwRevocationChecks = WTD_REVOKE_WHOLECHAIN;
    data.dwUnionChoice = WTD_CHOICE_FILE;
    data.pFile = &file;
    data.dwStateAction = WTD_STATEACTION_VERIFY;
    // Offline (a local copy or an embedded file): only the revocation data in the local cache is used, nothing is fetched.
    data.dwProvFlags = policy.offline ? WTD_CACHE_ONLY_URL_RETRIEVAL : 0;
    GUID action = WINTRUST_ACTION_GENERIC_VERIFY_V2;
    const LONG status = WinVerifyTrust(nullptr, &action, &data);
    data.dwStateAction = WTD_STATEACTION_CLOSE;
    WinVerifyTrust(nullptr, &action, &data);
    if (status != 0)
    {
        if (policy.offline && RevocationUnreachable(status))
        {
            Log(L"revocation of the signature of %s could not be checked (0x%08lX); accepted because the file was not downloaded now", path.c_str(),
                static_cast<unsigned long>(status));
        }
        else
        {
            error = Err(Str::SignatureInvalid, {Format(L"0x%08lX", static_cast<unsigned long>(status))});
            return false;
        }
    }

    SignerCert cert;
    const std::wstring signer = OpenSignerCert(path, cert) ? SignerName(cert) : std::wstring();
    if (!SignerNameAccepted(signer, signers))
    {
        error = Err(Str::SignerNotAccepted, {signer});
        return false;
    }

    if (policy.strict)
    {
        if (!ChainsToMicrosoftRoot(cert))
        {
            error = Err(Str::NotMicrosoftRoot);
            return false;
        }

        const std::vector<std::wstring> texts = VersionTexts(path);
        if (!ProductMatches(policy.expectedProduct, texts))
        {
            error = Err(Str::ProductNotAccepted, {texts.empty() ? std::wstring(L"?") : texts.front()});
            return false;
        }
    }

    return true;
}

std::wstring RandomHex(size_t bytes)
{
    std::vector<unsigned char> b(bytes);
    if (BCryptGenRandom(nullptr, b.data(), static_cast<ULONG>(b.size()), BCRYPT_USE_SYSTEM_PREFERRED_RNG) < 0)
    {
        return {}; // never fall back to something guessable (a tick count): the caller fails
    }

    return HexOf(b.data(), b.size());
}

} // namespace bs
