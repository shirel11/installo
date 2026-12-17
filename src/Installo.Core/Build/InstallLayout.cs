using System.Text.RegularExpressions;
using Installo.Core.Diagnostics;
using Installo.Core.Model;

namespace Installo.Core.Build;

/// <summary>
/// The install directory template resolved into a standard folder plus subfolder names.
/// For example <c>[ProgramFiles]\[Manufacturer]\[ProductName]</c> on x64 becomes
/// <c>ProgramFiles64Folder</c> + <c>Acme</c> + <c>Agent</c>.
/// </summary>
/// <param name="Root">Standard directory property (Directory table key under TARGETDIR).</param>
/// <param name="Segments">Folder names below the root; the last one is INSTALLDIR. May be empty.</param>
/// <param name="InUserProfile">True when the root is inside the user profile (needs HKCU key paths and folder removal per ICE38/ICE64).</param>
/// <param name="NeedsElevation">True when the root is a machine-wide folder that normal users cannot write to.</param>
internal sealed partial record InstallLayout(string Root, IReadOnlyList<string> Segments, bool InUserProfile, bool NeedsElevation)
{
    private static readonly Dictionary<string, string> KnownRoots = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ProgramFilesFolder"] = "ProgramFilesFolder",
        ["ProgramFiles64Folder"] = "ProgramFiles64Folder",
        ["CommonFilesFolder"] = "CommonFilesFolder",
        ["CommonFiles64Folder"] = "CommonFiles64Folder",
        ["CommonAppDataFolder"] = "CommonAppDataFolder",
        ["LocalAppDataFolder"] = "LocalAppDataFolder",
        ["AppDataFolder"] = "AppDataFolder",
    };

    [GeneratedRegex(@"^\[(?<root>[A-Za-z0-9_]+)\](?:[\\/]?(?<rest>.*))?$", RegexOptions.CultureInvariant)]
    private static partial Regex TemplatePattern();

    /// <summary>The path used for component GUID names, for example <c>programfiles64folder\acme\agent</c> (lower case).</summary>
    public string LogicalPath => string.Join('\\', Segments.Prepend(Root)).ToLowerInvariant();

    /// <summary>Parses the template of a project. Returns null (after reporting an error) when it is not usable.</summary>
    public static InstallLayout? Parse(InstalloProject project, Action<Diagnostic> report)
    {
        var text = project.InstallDir
            .Replace("[Manufacturer]", Names.SafeFileName(project.Product.Manufacturer), StringComparison.OrdinalIgnoreCase)
            .Replace("[ProductName]", Names.SafeFileName(project.Product.Name), StringComparison.OrdinalIgnoreCase)
            .Trim();

        var match = TemplatePattern().Match(text);
        if (!match.Success)
        {
            report(Error($"The install directory '{project.InstallDir}' must start with a folder property in brackets, for example [ProgramFiles]\\[Manufacturer]\\[ProductName]. " +
                "Absolute paths such as C:\\App are not supported because users can change the drive."));
            return null;
        }

        var rootName = match.Groups["root"].Value;
        string root;
        var userPrograms = false;
        if (rootName.Equals("ProgramFiles", StringComparison.OrdinalIgnoreCase))
        {
            if (project.Scope == InstallScope.PerUser)
            {
                root = "LocalAppDataFolder";
                userPrograms = true;
            }
            else
            {
                root = project.Platform == Platform.X86 ? "ProgramFilesFolder" : "ProgramFiles64Folder";
            }
        }
        else if (!KnownRoots.TryGetValue(rootName, out root!))
        {
            report(Error($"The install directory '{project.InstallDir}' starts with unknown folder [{rootName}]. " +
                $"Use one of: [ProgramFiles], {string.Join(", ", KnownRoots.Keys.Select(k => "[" + k + "]"))}."));
            return null;
        }

        // A 64-bit package cannot install into the 32-bit folders: ICE80 would report every component. Say it once, clearly.
        if (project.Platform != Platform.X86 && root is "ProgramFilesFolder" or "CommonFilesFolder")
        {
            var fix = root == "ProgramFilesFolder" ? "[ProgramFiles] (follows the platform) or [ProgramFiles64Folder]" : "[CommonFiles64Folder]";
            report(Error($"The install directory '{project.InstallDir}' starts with [{root}], the 32-bit folder (for example 'Program Files (x86)'), but the package is 64-bit. Use {fix}."));
            return null;
        }

        var segments = new List<string>();
        if (userPrograms)
        {
            segments.Add("Programs");
        }

        foreach (var segment in match.Groups["rest"].Value.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (!Names.IsValidSegment(segment))
            {
                report(Error($"The install directory '{project.InstallDir}' contains the folder name '{segment}', which is not valid. " +
                    "Only [Manufacturer] and [ProductName] can be used inside the path."));
                return null;
            }

            segments.Add(segment);
        }

        var inProfile = root is "LocalAppDataFolder" or "AppDataFolder";
        var elevation = root is "ProgramFilesFolder" or "ProgramFiles64Folder" or "CommonFilesFolder" or "CommonFiles64Folder" or "CommonAppDataFolder";
        return new InstallLayout(root, segments, inProfile, elevation);
    }

    private static Diagnostic Error(string message) => new(BuildCodes.InvalidInstallDir, Severity.Error, message);
}
