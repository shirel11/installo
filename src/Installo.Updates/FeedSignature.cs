using System.Security.Cryptography;

namespace Installo.Updates;

/// <summary>
/// Detached signature of a feed file: the bytes of <c>feed.json</c> are signed as they are (no canonicalization) and the signature is stored
/// as one line of base64 in <c>feed.json.sig</c>. ECDSA P-256 keys sign SHA-256 in the fixed-size IEEE P1363 form (r followed by s, 64 bytes);
/// RSA keys (2048 bits or more) sign SHA-256 with PKCS#1 v1.5. The key type of the public key decides which one is checked.
/// </summary>
public static class FeedSignature
{
    private const string EcdsaP256Oid = "1.2.840.10045.3.1.7";

    /// <summary>Signs feed bytes.</summary>
    /// <param name="feed">The exact bytes to publish.</param>
    /// <param name="privateKeyPem">PEM text of an ECDSA P-256 or RSA private key (PKCS#8, SEC1 or PKCS#1).</param>
    /// <returns>The signature as base64 text.</returns>
    /// <exception cref="UpdateException">The key is not usable.</exception>
    public static string Sign(byte[] feed, string privateKeyPem)
    {
        ArgumentNullException.ThrowIfNull(feed);
        var key = LoadKey(privateKeyPem, requirePrivate: true);
        using (key.Ec)
        using (key.Rsa)
        {
            var signature = key.Ec is not null
                ? key.Ec.SignData(feed, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation)
                : key.Rsa!.SignData(feed, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            return Convert.ToBase64String(signature);
        }
    }

    /// <summary>Checks that a public key file is usable (ECDSA P-256 or RSA of 2048 bits or more) and is not a private key.</summary>
    /// <param name="publicKeyPem">PEM text.</param>
    /// <exception cref="UpdateException">The key is not usable.</exception>
    public static void ValidatePublicKey(string publicKeyPem)
    {
        var key = LoadKey(publicKeyPem, requirePrivate: false);
        key.Ec?.Dispose();
        key.Rsa?.Dispose();
    }

    /// <summary>Verifies a feed against its signature file.</summary>
    /// <param name="feed">The exact bytes that were downloaded.</param>
    /// <param name="signatureText">Content of the <c>.sig</c> file (base64, whitespace around it is ignored).</param>
    /// <param name="publicKeyPem">PEM text of the public key from the product configuration.</param>
    /// <exception cref="UpdateException">The key is not usable, the signature is missing or does not match.</exception>
    public static void Verify(byte[] feed, string signatureText, string publicKeyPem)
    {
        ArgumentNullException.ThrowIfNull(feed);
        byte[] signature;
        try
        {
            signature = Convert.FromBase64String((signatureText ?? "").Trim());
        }
        catch (FormatException ex)
        {
            throw new UpdateException(UpdateError.SignatureMissing, "The signature file is not base64 text.", ex);
        }

        if (signature.Length == 0)
        {
            throw new UpdateException(UpdateError.SignatureMissing, "The signature file is empty.");
        }

        var key = LoadKey(publicKeyPem, requirePrivate: false);
        bool ok;
        using (key.Ec)
        using (key.Rsa)
        {
            ok = key.Ec is not null
                ? key.Ec.VerifyData(feed, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation)
                : key.Rsa!.VerifyData(feed, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        }

        if (!ok)
        {
            throw new UpdateException(UpdateError.SignatureInvalid, "The feed signature does not match the public key of this product. The feed was changed or was not signed by the publisher. Nothing was installed.");
        }
    }

    private static (ECDsa? Ec, RSA? Rsa) LoadKey(string? pem, bool requirePrivate)
    {
        if (string.IsNullOrWhiteSpace(pem))
        {
            throw new UpdateException(UpdateError.KeyInvalid, "The key is empty.");
        }

        var hasPrivate = pem.Contains("PRIVATE KEY", StringComparison.Ordinal);
        if (!requirePrivate && hasPrivate)
        {
            throw new UpdateException(UpdateError.KeyInvalid, "The public key file contains a PRIVATE key. Never put a private key into a product. Export the public key and use that.");
        }

        if (requirePrivate && !hasPrivate)
        {
            throw new UpdateException(UpdateError.KeyInvalid, "The signing key is not a PEM private key (expected a PRIVATE KEY block).");
        }

        ECDsa? ec = null;
        try
        {
            ec = ECDsa.Create();
            ec.ImportFromPem(pem);
            if (ec.ExportParameters(false).Curve.Oid.Value != EcdsaP256Oid)
            {
                ec.Dispose();
                throw new UpdateException(UpdateError.KeyInvalid, "Only the ECDSA curve P-256 (nistP256) is supported. Use an RSA key of 2048 bits or more, or a P-256 key.");
            }

            return (ec, null);
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException)
        {
            ec?.Dispose();
        }

        RSA? rsa = null;
        try
        {
            rsa = RSA.Create();
            rsa.ImportFromPem(pem);
            if (rsa.KeySize < 2048)
            {
                var size = rsa.KeySize;
                rsa.Dispose();
                throw new UpdateException(UpdateError.KeyInvalid, $"The RSA key has {size} bits. At least 2048 bits are required.");
            }

            return (null, rsa);
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException)
        {
            rsa?.Dispose();
            throw new UpdateException(UpdateError.KeyInvalid, "The key is not an ECDSA P-256 or RSA key in PEM format.", ex);
        }
    }
}
