// Certificate store helpers of the certificate custom actions (certificate.cpp). Declared here so the self test can use them on an
// in-memory store; the custom action entry points are declared in common.h.
#pragma once

#include "common.h"

#include <wincrypt.h>

namespace installo {
namespace certificate {

// Base64 (no header lines) to bytes and back. DecodeBase64 fails with a readable message when the text is not base64.
std::string DecodeBase64(const std::wstring& text);
std::wstring EncodeBase64(const std::string& bytes);

// True for the store names a package may use: Root, CA, My, TrustedPeople, TrustedPublisher (case-insensitive).
bool IsStoreName(const std::wstring& name);

// 40 upper case hex digits (SHA-1) of a DER certificate. Fails when the bytes are not a certificate.
std::wstring ThumbprintOf(const std::string& der);

// Adds a DER certificate unless a certificate with the same thumbprint is already in the store. Returns true when it was added.
bool AddCertificate(HCERTSTORE store, const std::string& der, std::wstring& thumbprint);

// Removes the certificate with the thumbprint. Returns true when it was there; der receives its encoding. With deleteKey the private key
// container the certificate points to is deleted too.
bool RemoveCertificate(HCERTSTORE store, const std::wstring& thumbprint, bool deleteKey, std::string& der);

// True when the store holds a certificate with the thumbprint.
bool HasCertificate(HCERTSTORE store, const std::wstring& thumbprint);

// Imports a PFX into the target store: only the certificates that are not in the store yet are added (the key is persisted for those only).
// persistKey false never writes a key container (used by the self test with an in-memory store). machine selects the key container location.
// Returns the thumbprints that were added. On a failure in the middle the certificates added so far are removed again before the error is
// thrown. A wrong password fails with a message that says so.
std::vector<std::wstring> ImportPfx(HCERTSTORE target, const std::string& pfx, const std::wstring& password, bool machine, bool persistKey);

// The state kept for one table row: which store and kind (Cer or Pfx) and which thumbprints this package added.
struct Marker {
    std::wstring store;
    std::wstring kind;
    std::vector<std::wstring> thumbprints;
};

// "Store|Kind|THUMB1,THUMB2". Parse returns false for anything malformed.
std::wstring FormatMarker(const Marker& marker);
bool ParseMarker(const std::wstring& text, Marker& marker);

// Removes the "Password" key from every record of CustomActionData text (rollback and commit data never need it).
std::wstring StripSecrets(const std::wstring& data);

}  // namespace certificate
}  // namespace installo
