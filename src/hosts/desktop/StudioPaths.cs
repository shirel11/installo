namespace Installo.Studio;

/// <summary>Well-known folders of the app.</summary>
internal static class StudioPaths
{
    /// <summary><c>%LOCALAPPDATA%\Installo\Studio</c>.</summary>
    public static string DataFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Installo", "Studio");

    /// <summary>The WebView2 user data folder.</summary>
    public static string WebViewData => Path.Combine(DataFolder, "WebView2");

    /// <summary>The folder of the running exe.</summary>
    public static string AppFolder => AppContext.BaseDirectory;
}
