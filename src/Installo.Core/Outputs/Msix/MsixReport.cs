using System.Text;
using Installo.Core.Diagnostics;
using Installo.Core.Model;

namespace Installo.Core.Outputs.Msix;

/// <summary>Finds what the MSIX cannot do for a project and writes the short <c>msix-report.md</c>.</summary>
public static class MsixReport
{
    /// <summary>File name of the report.</summary>
    public const string FileName = "msix-report.md";

    /// <summary>Lists the sections of <paramref name="project"/> that an MSIX package does not carry, as warnings and infos.</summary>
    public static IReadOnlyList<Diagnostic> Unsupported(InstalloProject project)
    {
        var list = new List<Diagnostic>();

        void Add(string code, Severity severity, bool present, string message)
        {
            if (present)
                list.Add(new Diagnostic(code, severity, message));
        }

        Add(MsixCodes.Services, Severity.Warning, project.Services.Count > 0,
            $"{project.Services.Count} Windows service(s) are not part of the MSIX. A packaged service needs the desktop6 service extension with elevated capabilities; add it by hand or keep the MSI for service installs.");
        Add(MsixCodes.Registry, Severity.Warning, project.Registry.Count > 0,
            $"{project.Registry.Count} registry value(s) are not written. An MSIX does not write HKLM, and registry content in a package needs a Registry.dat from the MSIX Packaging Tool. The app's own writes to HKCU at run time are virtualized.");
        Add(MsixCodes.Environment, Severity.Warning, project.Environment.Count > 0,
            $"{project.Environment.Count} environment variable change(s) are not applied. An MSIX cannot change the user or machine environment.");
        Add(MsixCodes.Scripts, Severity.Warning, project.Scripts.Count > 0,
            $"{project.Scripts.Count} install-time script(s) and program(s) are not run. An MSIX has no custom actions; move the work into the application's first run.");
        Add(MsixCodes.Iis, Severity.Warning, !project.Iis.IsEmpty,
            "IIS pools, sites and applications are not created. An MSIX cannot configure IIS.");
        Add(MsixCodes.Certificates, Severity.Warning, project.Certificates.Count > 0,
            $"{project.Certificates.Count} certificate(s) are not added to the certificate stores. Trust for a package comes from its signature only.");
        Add(MsixCodes.Fonts, Severity.Warning, project.Fonts.Count > 0,
            $"{project.Fonts.Count} font(s) are not installed. The files are in the package, but Windows does not register them for other programs.");
        Add(MsixCodes.Com, Severity.Warning, !project.Com.IsEmpty,
            "COM class, type library and interface registration is not part of the package. Declare the servers with the windows.comServer extension by hand.");
        Add(MsixCodes.Instrumentation, Severity.Warning, project.Instrumentation.EtwManifests.Count + project.Instrumentation.PerfCounters.Count > 0,
            "ETW providers and performance counters are not registered.");
        Add(MsixCodes.Network, Severity.Warning, project.Firewall.Count + project.UrlReservations.Count > 0,
            $"{project.Firewall.Count} firewall rule(s) and {project.UrlReservations.Count} URL reservation(s) are not created. An MSIX cannot change machine networking settings.");
        Add(MsixCodes.ScheduledTasks, Severity.Warning, project.ScheduledTasks.Count > 0,
            $"{project.ScheduledTasks.Count} scheduled task(s) are not created. Use a background task or startup task declared in the manifest instead.");
        Add(MsixCodes.Permissions, Severity.Warning, project.Permissions.Count > 0,
            $"{project.Permissions.Count} permission grant(s) are not applied. The package folder is read-only for the app.");
        Add(MsixCodes.ConfigEdits, Severity.Warning, project.ConfigEdits.Count + project.IniFiles.Count > 0,
            $"{project.ConfigEdits.Count} config file edit(s) and {project.IniFiles.Count} INI edit(s) are not applied.");
        Add(MsixCodes.EventLogs, Severity.Warning, project.EventLogs.Count > 0,
            $"{project.EventLogs.Count} Event Log source(s) are not registered.");
        Add(MsixCodes.ContextMenu, Severity.Warning, project.ContextMenu.Count > 0,
            $"{project.ContextMenu.Count} Explorer context menu entry or entries are not created. Packaged apps can only add menu items through an IExplorerCommand COM server.");
        Add(MsixCodes.MergeModules, Severity.Warning, project.MergeModules.Count > 0,
            $"{project.MergeModules.Count} merge module(s) are not merged, so their files, registry and actions are missing.");
        Add(MsixCodes.Prerequisites, Severity.Warning, project.Prerequisites.Count > 0,
            $"{project.Prerequisites.Count} prerequisite(s) are not installed. An MSIX can only depend on framework packages from the Microsoft Store.");
        Add(MsixCodes.Instances, Severity.Warning, !project.Instances.IsEmpty,
            "Side-by-side instances are not supported. An MSIX has one identity, so there is one copy per user.");
        Add(MsixCodes.ScopeNotUsed, Severity.Info, true,
            $"The install scope ({project.Scope}) is not used: an MSIX installs for the current user. An administrator can provision it for all users with DISM or Add-AppxProvisionedPackage.");
        Add(MsixCodes.InstallerBehavior, Severity.Info, true,
            "The installer UI, custom properties, features, and the upgrade settings do not exist in an MSIX. Windows upgrades a package when the version is higher.");
        return list;
    }

    /// <summary>Writes the report file.</summary>
    /// <param name="path">Target file.</param>
    /// <param name="input">Manifest facts.</param>
    /// <param name="packagePath">The .msix file, or null when it was not packed.</param>
    /// <param name="signed">True when the package was signed.</param>
    /// <param name="diagnostics">All diagnostics of the MSIX output; only the INS64xx ones are listed.</param>
    public static void Write(string path, MsixManifestInput input, string? packagePath, bool signed, IReadOnlyList<Diagnostic> diagnostics)
    {
        var text = new StringBuilder();
        text.AppendLine("# MSIX report").AppendLine();
        text.AppendLine($"- Package: `{input.IdentityName}` version `{input.Version}` ({input.Architecture})");
        text.AppendLine($"- Publisher: `{input.Publisher}` (must equal the subject of the signing certificate)");
        text.AppendLine($"- File: {(packagePath is null ? "not packed (makeappx.exe was not available, see the package folder)" : "`" + Path.GetFileName(packagePath) + "`")}");
        text.AppendLine($"- Signed: {(signed ? "yes" : "no, Windows installs only signed MSIX packages")}");
        text.AppendLine();
        text.AppendLine("## Applications").AppendLine();
        foreach (var app in input.Applications)
            text.AppendLine($"- `{app.Id}`: `{app.Executable}`{(app.Hidden ? " (no Start menu entry)" : "")}");

        var notes = diagnostics.Where(d => d.Code.StartsWith("INS64", StringComparison.Ordinal)).OrderBy(d => d.Code, StringComparer.Ordinal).ToList();
        text.AppendLine().AppendLine("## What the MSIX does not carry").AppendLine();
        if (notes.Count == 0)
            text.AppendLine("Nothing was left out.");
        foreach (var note in notes)
            text.AppendLine($"- {note.Code} ({note.Severity.ToString().ToLowerInvariant()}): {note.Message}");

        File.WriteAllText(path, text.ToString().ReplaceLineEndings("\n"), new UTF8Encoding(false));
    }
}
