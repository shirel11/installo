using System.Runtime.InteropServices;

namespace Installo.Updater;

/// <summary>Checks the Authenticode signature of a file. A test double replaces it in tests.</summary>
internal interface IAuthenticodeVerifier
{
    /// <summary>True when the file has a valid, trusted Authenticode signature.</summary>
    /// <param name="path">File to check.</param>
    /// <param name="detail">Explanation when the check fails.</param>
    bool IsSigned(string path, out string detail);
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
}
