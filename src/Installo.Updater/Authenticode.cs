using System.Formats.Asn1;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Installo.Updater;

/// <summary>Checks the Authenticode signature of a file. A test double replaces it in tests.</summary>
internal interface IAuthenticodeVerifier
{
    /// <summary>True when the file has a valid, trusted Authenticode signature.</summary>
    /// <param name="path">File to check.</param>
    /// <param name="detail">Explanation when the check fails.</param>
    bool IsSigned(string path, out string detail);

    /// <summary>Publisher in the signing certificate of a file: common name and organization. Null when the file has no readable signature.</summary>
    /// <remarks>Not the certificate itself: publishers renew it, some signing services every few days, while these names stay.</remarks>
    /// <param name="path">A file whose signature <see cref="IsSigned"/> accepted, or one from a folder only administrators can write: the signature is not validated here.</param>
    string? Publisher(string path);
}

/// <summary>Authenticode check through <c>WinVerifyTrust</c> (generic verify, no UI, no revocation download so it also works offline).</summary>
internal static partial class WinTrust
{
    private static readonly Guid GenericVerify = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInfo
    {
        public uint Size;
        public IntPtr FilePath;
        public IntPtr File;
        public IntPtr KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Data
    {
        public uint Size;
        public IntPtr PolicyCallbackData;
        public IntPtr SipClientData;
        public uint UiChoice;
        public uint RevocationChecks;
        public uint UnionChoice;
        public IntPtr FileInfo;
        public uint StateAction;
        public IntPtr StateData;
        public IntPtr UrlReference;
        public uint ProviderFlags;
        public uint UiContext;
        public IntPtr SignatureSettings;
    }

    [LibraryImport("wintrust.dll", EntryPoint = "WinVerifyTrust")]
    private static partial int WinVerifyTrust(IntPtr window, in Guid action, IntPtr data);

    /// <summary>Verifies the file and returns the raw <c>WinVerifyTrust</c> result (0 means trusted).</summary>
    public static int Verify(string path)
    {
        var pathPointer = Marshal.StringToHGlobalUni(path);
        var filePointer = Marshal.AllocHGlobal(Marshal.SizeOf<FileInfo>());
        var dataPointer = Marshal.AllocHGlobal(Marshal.SizeOf<Data>());
        try
        {
            Marshal.StructureToPtr(new FileInfo { Size = (uint)Marshal.SizeOf<FileInfo>(), FilePath = pathPointer }, filePointer, false);
            var data = new Data
            {
                Size = (uint)Marshal.SizeOf<Data>(),
                UiChoice = 2, // WTD_UI_NONE
                RevocationChecks = 0, // WTD_REVOKE_NONE
                UnionChoice = 1, // WTD_CHOICE_FILE
                FileInfo = filePointer,
                StateAction = 0, // WTD_STATEACTION_IGNORE
            };
            Marshal.StructureToPtr(data, dataPointer, false);
            return WinVerifyTrust(IntPtr.Zero, GenericVerify, dataPointer);
        }
        finally
        {
            Marshal.FreeHGlobal(dataPointer);
            Marshal.FreeHGlobal(filePointer);
            Marshal.FreeHGlobal(pathPointer);
        }
    }
}

/// <summary>The real verifier.</summary>
internal sealed class WinTrustVerifier : IAuthenticodeVerifier
{
    /// <inheritdoc />
    public bool IsSigned(string path, out string detail)
    {
        var result = WinTrust.Verify(path);
        detail = result == 0 ? "" : $"WinVerifyTrust returned 0x{result:X8}" + (result == unchecked((int)0x800B0100) ? " (the file is not signed)." : ".");
        return result == 0;
    }

    /// <inheritdoc />
    public string? Publisher(string path)
    {
        try
        {
#pragma warning disable SYSLIB0057 // the replacement (X509CertificateLoader) does not read the signer of a signed file
            using var certificate = new X509Certificate2(X509Certificate.CreateFromSignedFile(path));
#pragma warning restore SYSLIB0057
            return PublisherOf(certificate.SubjectName);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    /// <summary>"common name | organization" of a certificate subject; null without a common name.</summary>
    internal static string? PublisherOf(X500DistinguishedName subject)
    {
        string? name = null, organization = null;
        try
        {
            // Name ::= SEQUENCE OF (SET OF (SEQUENCE { type, value })). Read here because .NET gives no access to the parts of a set with several elements.
            var parts = new AsnReader(subject.RawData, AsnEncodingRules.DER).ReadSequence();
            while (parts.HasData)
            {
                var set = parts.ReadSetOf();
                while (set.HasData)
                {
                    var element = set.ReadSequence();
                    switch (element.ReadObjectIdentifier())
                    {
                        case "2.5.4.3": name ??= Text(element); break;
                        case "2.5.4.10": organization ??= Text(element); break;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is AsnContentException or ArgumentException)
        {
            return null; // not a readable name
        }

        return string.IsNullOrWhiteSpace(name) ? null : $"{name} | {organization}";

        static string Text(AsnReader reader) => reader.ReadCharacterString((UniversalTagNumber)reader.PeekTag().TagValue);
    }
}
