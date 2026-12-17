using System.Text;
using Installo.Core.Msi.Schema;

namespace Installo.Core.Build.EmbeddedUi;

/// <summary>Windows Installer message types, as the bit flags used by the MsiEmbeddedUI <c>MessageFilter</c> column (INSTALLLOGMODE_*).</summary>
[Flags]
public enum EmbeddedUiMessages
{
    /// <summary>No messages.</summary>
    None = 0,

    /// <summary>INSTALLLOGMODE_FATALEXIT: premature termination.</summary>
    FatalExit = 0x1,

    /// <summary>INSTALLLOGMODE_ERROR: error messages.</summary>
    Error = 0x2,

    /// <summary>INSTALLLOGMODE_WARNING: warning messages.</summary>
    Warning = 0x4,

    /// <summary>INSTALLLOGMODE_USER: user messages.</summary>
    User = 0x8,

    /// <summary>INSTALLLOGMODE_INFO: unlogged status messages.</summary>
    Info = 0x10,

    /// <summary>INSTALLLOGMODE_FILESINUSE: files held in use.</summary>
    FilesInUse = 0x20,

    /// <summary>INSTALLLOGMODE_RESOLVESOURCE: source resolution requests.</summary>
    ResolveSource = 0x40,

    /// <summary>INSTALLLOGMODE_OUTOFDISKSPACE: disk space messages.</summary>
    OutOfDiskSpace = 0x80,

    /// <summary>INSTALLLOGMODE_ACTIONSTART: action start messages.</summary>
    ActionStart = 0x100,

    /// <summary>INSTALLLOGMODE_ACTIONDATA: action data messages.</summary>
    ActionData = 0x200,

    /// <summary>INSTALLLOGMODE_PROGRESS: progress bar messages.</summary>
    Progress = 0x400,

    /// <summary>INSTALLLOGMODE_COMMONDATA: language, caption and cancel button data.</summary>
    CommonData = 0x800,

    /// <summary>INSTALLLOGMODE_INITIALIZE: UI startup.</summary>
    Initialize = 0x1000,

    /// <summary>INSTALLLOGMODE_TERMINATE: UI shutdown.</summary>
    Terminate = 0x2000,

    /// <summary>INSTALLLOGMODE_SHOWDIALOG: before a dialog is shown.</summary>
    ShowDialog = 0x4000,

    /// <summary>INSTALLLOGMODE_RMFILESINUSE: Restart Manager files in use.</summary>
    RmFilesInUse = 0x2000000,

    /// <summary>INSTALLLOGMODE_INSTALLSTART: installation of the product begins.</summary>
    InstallStart = 0x4000000,

    /// <summary>INSTALLLOGMODE_INSTALLEND: installation of the product ends.</summary>
    InstallEnd = 0x8000000,

    /// <summary>Every message type the Installo handler processes (all of the above).</summary>
    All = FatalExit | Error | Warning | User | Info | FilesInUse | ResolveSource | OutOfDiskSpace | ActionStart | ActionData | Progress
        | CommonData | Initialize | Terminate | ShowDialog | RmFilesInUse | InstallStart | InstallEnd,
}

/// <summary>One row for the MsiEmbeddedUI table, as plain data the builder can insert later.</summary>
/// <param name="Table">Table name (always <c>MsiEmbeddedUI</c>).</param>
/// <param name="Values">Column values in table order: id, FileName, Attributes, MessageFilter, Data. Data is a <see cref="FileInfo"/> (stream source).</param>
public sealed record EmbeddedUiRow(string Table, object?[] Values);

/// <summary>Builds the MsiEmbeddedUI rows for the Installo Embedded UI handler DLL and its resource files.</summary>
public static class EmbeddedUiRows
{
    /// <summary>Primary key of the DLL row.</summary>
    public const string DllRowId = "InstalloEmbeddedUi";

    /// <summary>File name of the DLL inside the package (the handler extracts it next to its resources).</summary>
    public const string DllFileName = "InstalloEmbeddedUi.dll";

    /// <summary>Resource name the handler reads for the product logo (PNG).</summary>
    public const string LogoResource = "logo.png";

    /// <summary>Resource name the handler reads for the window and taskbar icon (ICO); without it the handler shows its own.</summary>
    public const string IconResource = "icon.ico";

    /// <summary>Resource name the handler reads for the license text (RTF).</summary>
    public const string LicenseResource = "license.rtf";

    /// <summary>Resource name for optional UTF-8 string overrides, one <c>Key=Value</c> per line.</summary>
    public const string StringsResource = "strings.txt";

    /// <summary>msidbEmbeddedUI: the primary UI DLL.</summary>
    public const int AttributeEmbeddedUi = 1;

    /// <summary>msidbEmbeddedHandlesBasic: also invoke the handler at the Basic UI level.</summary>
    public const int AttributeHandlesBasic = 2;

    /// <summary>Message filter written for the DLL row: every message type (see <see cref="EmbeddedUiMessages.All"/>).</summary>
    public const int MessageFilter = (int)EmbeddedUiMessages.All;

    /// <summary>
    /// Creates the DLL row (Attributes 3, all messages) followed by one resource row per entry (Attributes 0, no filter).
    /// </summary>
    /// <param name="dllPath">Path of the handler DLL whose bitness matches the package platform.</param>
    /// <param name="resources">Resource files: the name the handler sees (for example <c>logo.png</c>) and the path of the source file.</param>
    /// <exception cref="FileNotFoundException">A file does not exist.</exception>
    /// <exception cref="ArgumentException">A resource name has no extension, contains a path, or is used twice.</exception>
    public static IReadOnlyList<EmbeddedUiRow> Create(string dllPath, IEnumerable<(string name, string path)> resources)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dllPath);
        ArgumentNullException.ThrowIfNull(resources);

        var dll = new FileInfo(dllPath);
        if (!dll.Exists)
        {
            throw new FileNotFoundException("The Embedded UI DLL was not found. Build src/Native/EmbeddedUi with build-native.ps1.", dllPath);
        }

        var rows = new List<EmbeddedUiRow>
        {
            new(MsiTables.MsiEmbeddedUI.Name, [DllRowId, DllFileName, AttributeEmbeddedUi | AttributeHandlesBasic, MessageFilter, dll]),
        };

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DllFileName };
        var ids = new HashSet<string>(StringComparer.Ordinal) { DllRowId };
        foreach (var (name, path) in resources)
        {
            if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(['\\', '/', '|']) >= 0 || (!Path.HasExtension(name) && !IsImageResource(name)) || name.Length > 255)
            {
                throw new ArgumentException($"Resource name '{name}' must be a plain file name with an extension.", nameof(resources));
            }

            if (!names.Add(name))
            {
                throw new ArgumentException($"Resource name '{name}' is used more than once.", nameof(resources));
            }

            var file = new FileInfo(path);
            if (!file.Exists)
            {
                throw new FileNotFoundException($"The Embedded UI resource '{name}' was not found.", path);
            }

            rows.Add(new EmbeddedUiRow(MsiTables.MsiEmbeddedUI.Name, [ResourceId(name, ids), name, 0, null, file]));
        }

        return rows;
    }

    // Images of the blocks of pages.json are named img0, img1, ... (no extension).
    private static bool IsImageResource(string name) =>
        name.Length > 3 && name.StartsWith("img", StringComparison.Ordinal) && name.AsSpan(3).IndexOfAnyExceptInRange('0', '9') < 0;

    private static string ResourceId(string name, HashSet<string> used)
    {
        var sb = new StringBuilder("EuiRes_");
        foreach (var c in name)
        {
            sb.Append(char.IsAsciiLetterOrDigit(c) || c == '_' || c == '.' ? c : '_');
        }

        var id = sb.Length > 72 ? sb.ToString(0, 72) : sb.ToString();
        var candidate = id;
        for (var i = 2; !used.Add(candidate); i++)
        {
            candidate = id[..Math.Min(id.Length, 68)] + "_" + i;
        }

        return candidate;
    }
}
