using System.Runtime.InteropServices;

namespace Installo.Studio;

/// <summary>The few Win32 calls the shell needs.</summary>
internal static partial class NativeMethods
{
    /// <summary>Any process may take the foreground.</summary>
    public const int AsfwAny = -1;

    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaSystemBackdropType = 38;
    private const int DwmsbtMainWindow = 2; // Mica

    /// <summary>Lets the process we forward to come to the front.</summary>
    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool AllowSetForegroundWindow(int processId);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

    /// <summary>
    /// Applies the Windows 11 Mica backdrop and the dark title bar to a window. On Windows 10 (or when the call fails)
    /// the window keeps the standard opaque chrome. Returns true when Mica was applied.
    /// </summary>
    public static bool ApplyWindowChrome(nint hwnd, bool dark)
    {
        int darkValue = dark ? 1 : 0;
        _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref darkValue, sizeof(int));
        if (Environment.OSVersion.Version.Build < 22621)
        {
            return false;
        }

        int backdrop = DwmsbtMainWindow;
        return DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref backdrop, sizeof(int)) == 0;
    }
}
