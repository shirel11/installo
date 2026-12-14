using Microsoft.Web.WebView2.Core;

namespace Installo.Studio.Hosting;

/// <summary>Detects the WebView2 runtime.</summary>
internal static class WebViewRuntime
{
    /// <summary>The download page of the Evergreen runtime.</summary>
    public const string DownloadUrl = "https://developer.microsoft.com/microsoft-edge/webview2/#download-section";

    /// <summary>The installed runtime version, or null when no runtime is installed.</summary>
    public static string? GetVersion()
    {
        try
        {
            string? version = CoreWebView2Environment.GetAvailableBrowserVersionString();
            return string.IsNullOrWhiteSpace(version) ? null : version;
        }
        catch (WebView2RuntimeNotFoundException)
        {
            return null;
        }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or BadImageFormatException or FileNotFoundException)
        {
            return null;
        }
    }
}
