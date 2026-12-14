// Installo bootstrapper: SHA-256 of files, Authenticode verification and random names.
#include "Common.h"

#include <bcrypt.h>
#include <softpub.h>
#include <wincrypt.h>
#include <wintrust.h>

namespace bs
{

bool Sha256File(const std::wstring& path, std::vector<unsigned char>& hash, const std::atomic<bool>* cancel)
{
    HANDLE f = CreateFileW(path.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL | FILE_FLAG_SEQUENTIAL_SCAN, nullptr);
    if (f == INVALID_HANDLE_VALUE)
    {
        return false;
    }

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
    CloseHandle(f);
    return ok;
}

namespace
{

// Simple display name of the signing certificate of the first signature, empty when unreadable.
std::wstring SignerName(const std::wstring& path)
{
    HCERTSTORE store = nullptr;
    HCRYPTMSG msg = nullptr;
    DWORD encoding = 0, content = 0, format = 0;
    if (!CryptQueryObject(CERT_QUERY_OBJECT_FILE, path.c_str(), CERT_QUERY_CONTENT_FLAG_PKCS7_SIGNED_EMBED, CERT_QUERY_FORMAT_FLAG_BINARY, 0,
                          &encoding, &content, &format, &store, &msg, nullptr))
    {
        return {};
    }

    std::wstring name;
    DWORD size = 0;
    if (CryptMsgGetParam(msg, CMSG_SIGNER_INFO_PARAM, 0, nullptr, &size))
    {
        std::vector<unsigned char> buffer(size);
        auto* info = reinterpret_cast<CMSG_SIGNER_INFO*>(buffer.data());
        if (CryptMsgGetParam(msg, CMSG_SIGNER_INFO_PARAM, 0, info, &size))
        {
            CERT_INFO ci{};
            ci.Issuer = info->Issuer;
            ci.SerialNumber = info->SerialNumber;
            PCCERT_CONTEXT cert = CertFindCertificateInStore(store, X509_ASN_ENCODING | PKCS_7_ASN_ENCODING, 0, CERT_FIND_SUBJECT_CERT, &ci, nullptr);
            if (cert)
            {
                wchar_t buf[256] = {};
                CertGetNameStringW(cert, CERT_NAME_SIMPLE_DISPLAY_TYPE, 0, nullptr, buf, _countof(buf));
                name = buf;
                CertFreeCertificateContext(cert);
            }
        }
    }

    if (store) CertCloseStore(store, 0);
    if (msg) CryptMsgClose(msg);
    return name;
}

} // namespace

bool VerifySigner(const std::wstring& path, const std::vector<std::wstring>& signers, std::wstring& error)
{
    WINTRUST_FILE_INFO file{};
    file.cbStruct = sizeof(file);
    file.pcwszFilePath = path.c_str();
    WINTRUST_DATA data{};
    data.cbStruct = sizeof(data);
    data.dwUIChoice = WTD_UI_NONE;
    data.fdwRevocationChecks = WTD_REVOKE_NONE;
    data.dwUnionChoice = WTD_CHOICE_FILE;
    data.pFile = &file;
    data.dwStateAction = WTD_STATEACTION_VERIFY;
    data.dwProvFlags = WTD_CACHE_ONLY_URL_RETRIEVAL | WTD_REVOCATION_CHECK_NONE;
    GUID action = WINTRUST_ACTION_GENERIC_VERIFY_V2;
    const LONG status = WinVerifyTrust(nullptr, &action, &data);
    data.dwStateAction = WTD_STATEACTION_CLOSE;
    WinVerifyTrust(nullptr, &action, &data);
    if (status != 0)
    {
        error = Format(L"The Authenticode signature is not valid (0x%08lX).", static_cast<unsigned long>(status));
        return false;
    }

    const std::wstring signer = SignerName(path);
    for (const auto& s : signers)
    {
        if (EqualsNoCase(signer, s))
        {
            return true;
        }
    }

    error = L"The file is signed by '" + signer + L"', which is not an accepted publisher.";
    return false;
}

std::wstring RandomHex(size_t bytes)
{
    std::vector<unsigned char> b(bytes);
    if (BCryptGenRandom(nullptr, b.data(), static_cast<ULONG>(b.size()), BCRYPT_USE_SYSTEM_PREFERRED_RNG) < 0)
    {
        const DWORD t = GetTickCount();
        for (size_t i = 0; i < bytes; i++)
        {
            b[i] = static_cast<unsigned char>(t >> (i % 4 * 8));
        }
    }

    return HexOf(b.data(), b.size());
}

} // namespace bs
