using System.Text.RegularExpressions;
using Installo.Core.Diagnostics;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

/// <summary>
/// Finds property names in conditions (<c>when</c>, script <c>condition</c>, <c>requirements.custom</c>) that nothing defines. An unknown
/// property is empty at run time, so a condition such as <c>KS_OPT = "1"</c> never holds and the page or script silently never runs.
/// Known are the standard Windows Installer properties, the ones the project defines (<c>properties</c>, the ids of page fields, the
/// instance property), those Installo generates (<c>INSTALLO_*</c>) and feature, component and environment references.
/// </summary>
internal static partial class ConditionProperties
{
    /// <summary>Standard Windows Installer properties that conditions read (set by Windows Installer, by the command line, or documented as public).</summary>
    private static readonly HashSet<string> Standard = new(StringComparer.Ordinal)
    {
        // state of the installation
        "Installed", "REMOVE", "REINSTALL", "REINSTALLMODE", "ADDLOCAL", "ADDSOURCE", "ADDDEFAULT", "ADVERTISE", "FILEADDLOCAL", "FILEADDDEFAULT", "FILEADDSOURCE",
        "PATCH", "PATCHNEWPACKAGECODE", "PATCHNEWSUMMARYSUBJECT", "MSINEWINSTANCE", "MSIINSTANCEGUID", "MSIPATCHREMOVE", "MSIRESTARTMANAGERCONTROL", "MSIDISABLERMRESTART",
        "RESUME", "UPGRADINGPRODUCTCODE", "PREVIOUSVERSIONSINSTALLED", "ProductState", "OLDERVERSIONBEINGUPGRADED", "NEWERPRODUCTFOUND", "MaintenanceMode", "RollbackDisabled",
        "AdminUser", "Privileged", "MsiRunningElevated", "UserSID", "LogonUser", "ComputerName", "USERNAME", "COMPANYNAME", "PIDKEY", "PIDTemplate", "ProductID",
        "ALLUSERS", "MSIINSTALLPERUSER", "MSIFASTINSTALL", "MSIUSEREALADMINDETECTION", "REBOOT", "REBOOTPROMPT", "SecureCustomProperties", "ACTION", "EXECUTEACTION", "EXECUTEMODE",
        "INSTALLLEVEL", "SOURCELIST", "CCP_DRIVE", "COSTINGCOMPLETE", "ROOTDRIVE", "PROMPTROLLBACKCOST", "DISABLEROLLBACK", "DISABLEADVTSHORTCUTS", "DISABLEMEDIA", "DISABLEBUILTINUI",
        "CUSTOMACTIONDATA", "CustomActionData", "SHORTFILENAMES", "TRANSFORMS", "TRANSFORMSATSOURCE", "TRANSFORMSSECURE", "ENABLEUSERCONTROL", "LIMITUI", "UILevel", "ISOLATEDCOMPONENTS",
        "FASTOEM", "DontRemoveTempFolderWhenFinished", "SystemLanguageID", "UserLanguageID", "ProductLanguage", "DefaultUIFont", "MsiHiddenProperties", "IsolateFolder",
        // identity of the package
        "ProductName", "ProductCode", "ProductVersion", "Manufacturer", "UpgradeCode", "ARPCONTACT", "ARPCOMMENTS", "ARPHELPLINK", "ARPHELPTELEPHONE", "ARPINSTALLLOCATION", "ARPNOMODIFY", "ARPNOREMOVE",
        "ARPNOREPAIR", "ARPPRODUCTICON", "ARPREADME", "ARPSIZE", "ARPSYSTEMCOMPONENT", "ARPURLINFOABOUT", "ARPURLUPDATEINFO", "ARPAUTHORIZEDCDFPREFIX",
        "OriginalDatabase", "SourceDir", "SourcedirProduct", "TARGETDIR", "INSTALLDIR", "ProductToBeRegistered", "DATABASE", "CURRENTDIRECTORY",
        // computer
        "VersionNT", "VersionNT64", "VersionMsi", "Version9X", "VersionDatabase", "WindowsBuild", "ServicePackLevel", "ServicePackLevelMinor", "MsiNTProductType", "MsiNTSuiteBackOffice",
        "MsiNTSuiteDataCenter", "MsiNTSuiteEnterprise", "MsiNTSuiteSmallBusiness", "MsiNTSuiteSmallBusinessRestricted", "MsiNTSuiteWebServer", "MsiNTSuitePersonal", "MsiNTSuiteBlade",
        "MsiNetAssemblySupport", "MsiWin32AssemblySupport", "MsiAMD64", "Msix64", "MsiAdvertisedOnly", "WindowsVolume", "WindowsFolder", "SystemFolder", "System64Folder",
        "Intel", "Intel64", "AMD64", "ARM64", "x64", "PhysicalMemory", "VirtualMemory", "ColorBits", "ScreenX", "ScreenY", "TextHeight", "TTCSupport", "RedirectedDllSupport", "Preselected",
        "TempFolder", "ShellAdvSupport", "GPTSupport", "SharedWindows", "RemoteAdminTS", "TerminalServer", "IsWow64", "IsWOW64", "WindowsSdkDir",
        "InstallerVersion", "MsiLogFileLocation", "MsiLogging", "LogonUser", "CLIENTPROCESSID", "CLIENTUILEVEL", "MSIDEPLOYMENTCOMPLIANT", "MSIRESTARTMANAGERCONTROL",
        "ProgressType0", "ProgressType1", "ProgressType2", "ProgressType3", "InstallDate", "MsiSystemRebootPending", "FeaturePending", "SetupType", "ADDLOCALFEATURES",
    };

    // Everything below is matched by shape, so a new Windows or Installo property does not trigger a false warning.
    [GeneratedRegex(@"^(INSTALLO_.*|MSI[A-Z_].*|Msi[A-Z].*|ARP[A-Z_].*|_.*|[A-Za-z0-9]+Folder|[A-Za-z0-9]+Dir|SERVICE_.*|ProgramFiles.*|Version[A-Za-z0-9]*)$", RegexOptions.CultureInvariant)]
    private static partial Regex StandardShape();

    /// <summary>True when <paramref name="name"/> is a Windows Installer property or follows the naming of one.</summary>
    public static bool IsStandard(string name) => Standard.Contains(name) || StandardShape().IsMatch(name);

    /// <summary>
    /// Reports a warning for every property of the collected conditions that is not known, with a "Did you mean" hint when a defined
    /// property has a similar name. <paramref name="defined"/> is everything the project itself defines.
    /// </summary>
    public static void Check(ParseContext ctx, ISet<string> defined)
    {
        foreach (var (text, node) in ctx.Conditions)
        {
            foreach (var reference in MsiCondition.Analyze(text).Properties)
            {
                var name = reference.Name;
                if (defined.Contains(name) || IsStandard(name))
                {
                    continue;
                }

                var hint = EditDistance.Closest(name, defined.Concat(Standard));
                var suggestion = hint is null
                    ? " Define it under 'properties' (or as a page field), or check the spelling."
                    : $" Did you mean '{hint}'?";
                ctx.Add(ParseCodes.UnknownConditionProperty, Severity.Warning,
                    $"The condition '{text}' reads the property '{name}', which nothing defines. An unknown property is empty, so the condition does not work as written.{suggestion}",
                    PositionOf(node, reference.Position));
            }
        }
    }

    // Where the property is in the file: the scalar starts at its first character (plain) or at its opening quote (quoted).
    private static Mark PositionOf(YamlNode node, int offset)
    {
        var start = node.Start;
        var quoted = node is YamlScalarNode { Style: ScalarStyle.SingleQuoted or ScalarStyle.DoubleQuoted };
        if (node.Start.Line != node.End.Line)
        {
            return start;
        }

        var shift = offset + (quoted ? 1 : 0);
        return new Mark(start.Index + shift, start.Line, start.Column + shift);
    }
}
