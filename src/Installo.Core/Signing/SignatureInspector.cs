using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace Installo.Core.Signing;

/// <summary>Authenticode state of a file.</summary>
public enum SignatureStatus
{
    /// <summary>A signature exists and WinVerifyTrust accepts it.</summary>
    Signed,
    /// <summary>The file has no signature.</summary>
    Unsigned,
    /// <summary>A signature exists but is not trusted (untrusted root, expired, tampered file).</summary>
    Invalid,
}

/// <summary>Result of <see cref="SignatureInspector.GetStatus"/>.</summary>
/// <param name="Status">Trust state.</param>
/// <param name="SignerSubject">Subject of the signing certificate, when a signature exists and could be read.</param>
/// <param name="TrustResult">Raw WinVerifyTrust result (0 means trusted).</param>
public sealed record SignatureInfo(SignatureStatus Status, string? SignerSubject, int TrustResult);

/// <summary>Reads Authenticode signatures using WinVerifyTrust. Works for exe, dll, msi, cab and other signable files.</summary>
public static partial class SignatureInspector
{
    private const int TrustENoSignature = unchecked((int)0x800B0100);
    private const int TrustEProviderUnknown = unchecked((int)0x800B0001);
    private const int TrustESubjectFormUnknown = unchecked((int)0x800B0003);

    private const uint UiNone = 2;
    private const uint RevokeNone = 0;
    private const uint UnionFile = 1;
    private const uint StateIgnore = 0;
    private const uint RevocationCheckNone = 0x10;
    private const uint CacheOnlyUrlRetrieval = 0x1000;

    private static readonly Guid GenericVerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    /// <summary>Checks the signature of <paramref name="file"/>. Never throws for unsigned or unreadable signatures.</summary>
    public static SignatureInfo GetStatus(string file)
    {
        int result = Verify(file);
        SignatureStatus status = result switch
        {
            0 => SignatureStatus.Signed,
            TrustENoSignature or TrustEProviderUnknown or TrustESubjectFormUnknown => SignatureStatus.Unsigned,
            _ => SignatureStatus.Invalid,
        };

        string? subject = null;
        if (status != SignatureStatus.Unsigned)
        {
            try
            {
                // X509CertificateLoader has no equivalent that extracts the signer from a signed PE/MSI.
#pragma warning disable SYSLIB0057
                using X509Certificate cert = X509Certificate.CreateFromSignedFile(file);
#pragma warning restore SYSLIB0057
                subject = cert.Subject;
            }
            catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or IOException or ArgumentException)
            {
                // Signature exists but the signer could not be read; leave subject null.
            }
        }

        return new SignatureInfo(status, subject, result);
    }

    private static int Verify(string file)
    {
        IntPtr pathPtr = Marshal.StringToHGlobalUni(file);
        IntPtr filePtr = IntPtr.Zero;
        IntPtr dataPtr = IntPtr.Zero;
        try
        {
            var fileInfo = new WintrustFileInfo
            {
                cbStruct = (uint)Marshal.SizeOf<WintrustFileInfo>(),
                pcwszFilePath = pathPtr,
            };
            filePtr = Marshal.AllocHGlobal(Marshal.SizeOf<WintrustFileInfo>());
            Marshal.StructureToPtr(fileInfo, filePtr, false);

            var data = new WintrustData
            {
                cbStruct = (uint)Marshal.SizeOf<WintrustData>(),
                dwUIChoice = UiNone,
                fdwRevocationChecks = RevokeNone,
                dwUnionChoice = UnionFile,
                pFile = filePtr,
                dwStateAction = StateIgnore,
                dwProvFlags = RevocationCheckNone | CacheOnlyUrlRetrieval,
            };
            dataPtr = Marshal.AllocHGlobal(Marshal.SizeOf<WintrustData>());
            Marshal.StructureToPtr(data, dataPtr, false);

            Guid action = GenericVerifyV2;
            return WinVerifyTrust(new IntPtr(-1), in action, dataPtr);
        }
        finally
        {
            if (dataPtr != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(dataPtr);
            }

            if (filePtr != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(filePtr);
            }

            Marshal.FreeHGlobal(pathPtr);
        }
    }

    [LibraryImport("wintrust.dll")]
    private static partial int WinVerifyTrust(IntPtr hwnd, in Guid pgActionID, IntPtr pWVTData);

    [StructLayout(LayoutKind.Sequential)]
    private struct WintrustFileInfo
    {
        public uint cbStruct;
        public IntPtr pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WintrustData
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }
}
