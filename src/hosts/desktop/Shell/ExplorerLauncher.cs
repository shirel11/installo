using System.Diagnostics;

namespace Installo.Studio.Shell;

/// <summary>Opens Windows Explorer on a folder or with a file selected.</summary>
internal static class ExplorerLauncher
{
    /// <summary>
    /// The command line that selects <paramref name="path"/> in Explorer. The quotes go around the path only
    /// (<c>/select,"C:\a b\x.msi"</c>); quoting the whole argument, which a path with a space gets when it is passed as one
    /// argument, makes Explorer ignore it and open the Documents folder instead.
    /// </summary>
    internal static string SelectArguments(string path) => "/select,\"" + path + "\"";

    /// <summary>The command line that opens the folder <paramref name="folder"/>.</summary>
    internal static string OpenFolderArguments(string folder) => "\"" + folder + "\"";

    /// <summary>Shows the file in its folder, selected.</summary>
    internal static void Select(string path) =>
        Process.Start(new ProcessStartInfo("explorer.exe", SelectArguments(path)) { UseShellExecute = false });

    /// <summary>Opens the folder.</summary>
    internal static void OpenFolder(string folder) =>
        Process.Start(new ProcessStartInfo("explorer.exe", OpenFolderArguments(folder)) { UseShellExecute = false });
}
