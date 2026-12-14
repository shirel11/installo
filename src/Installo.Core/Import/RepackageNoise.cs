using System.Text.RegularExpressions;

namespace Installo.Core.Import;

/// <summary>
/// Knows which changes of a Windows machine come from Windows itself (updates, Defender, caches, Explorer state, temp folders)
/// and not from the installer. Every check returns the reason (a short label for the report) or null when the change is not noise.
/// </summary>
public static partial class RepackageNoise
{
    private static readonly (string Fragment, string Reason)[] FileFragments =
    [
        (@"\Windows Defender\", "Windows Defender"),
        (@"\Windows Defender Advanced Threat Protection\", "Windows Defender"),
        (@"\Microsoft\Windows Defender", "Windows Defender"),
        (@"\SoftwareDistribution\", "Windows Update"),
        (@"\Microsoft\Windows\WER\", "Windows Error Reporting"),
        (@"\Microsoft\Windows\Caches\", "Windows caches"),
        (@"\Microsoft\Windows\AppRepository\", "Windows app repository"),
        (@"\Microsoft\Windows\SystemData\", "Windows system data"),
        (@"\Microsoft\Windows\Explorer\", "Explorer state"),
        (@"\Microsoft\Windows\Recent\", "Explorer state"),
        (@"\Microsoft\Windows\History\", "Explorer state"),
        (@"\Microsoft\Windows\Notifications\", "Windows notifications"),
        (@"\Microsoft\Windows\PowerShell\", "PowerShell profile data"),
        (@"\Microsoft\Windows\Themes\", "Windows themes"),
        (@"\Microsoft\Windows\INetCache\", "Internet cache"),
        (@"\Microsoft\Windows\WebCache\", "Internet cache"),
        (@"\Microsoft\Windows\IECompatCache\", "Internet cache"),
        (@"\Microsoft\Windows\DeviceMetadataCache\", "Windows caches"),
        (@"\Microsoft\Windows\Start Menu\Programs\Windows PowerShell\", "Windows Start menu defaults"),
        (@"\Microsoft\Windows\Start Menu\Programs\Accessories\", "Windows Start menu defaults"),
        (@"\Microsoft\Windows\Start Menu\Programs\System Tools\", "Windows Start menu defaults"),
        (@"\Microsoft\Windows\Start Menu\Programs\Administrative Tools\", "Windows Start menu defaults"),
        (@"\Microsoft\Search\", "Windows Search"),
        (@"\Microsoft\Diagnosis\", "Windows telemetry"),
        (@"\Microsoft\Network\", "Windows network data"),
        (@"\Microsoft\Crypto\", "Windows cryptography data"),
        (@"\Microsoft\Edge\", "Microsoft Edge data"),
        (@"\Microsoft\EdgeUpdate\", "Microsoft Edge data"),
        (@"\Microsoft\CLR_v", "CLR native image cache"),
        (@"\Microsoft\OneDrive\", "OneDrive"),
        (@"\Microsoft\Windows NT\MSFax\", "Windows fax data"),
        (@"\Windows NT\TableTextService", "Input method data (TableTextService)"),
        (@"\Package Cache\", "Windows Installer package cache"),
        (@"\AppData\Local\Packages\", "Windows app packages"),
        (@"\WindowsApps\", "Windows app packages"),
        (@"\Prefetch\", "Prefetch"),
        (@"\AppData\Local\Temp\", "Temp folder"),
        (@"\Windows\Temp\", "Temp folder"),
        (@"\ProgramData\Temp\", "Temp folder"),
        (@"\INetCache\", "Internet cache"),
        (@"\CrashDumps\", "Crash dumps"),
        (@"\D3DSCache\", "Graphics shader cache"),
        (@"\Microsoft\Windows\UPPS\", "Windows system data"),
        (@"\Microsoft\Windows\ConnectedDevicesPlatform\", "Windows system data"),
        (@"\Microsoft\Windows\Sqm\", "Windows telemetry"),
        (@"\sbx\", "Installo Sandbox working folder"),
        (@"\Microsoft\DiagnosticLogCSP\", "Windows telemetry"),
        (@"\ConnectedDevicesPlatform\", "Windows system data"),
        (@"\Microsoft\Windows\UsrClass.dat", "Windows user registry hive"),
    ];

    private static readonly (string Prefix, string Reason)[] RegistryPrefixes =
    [
        (@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\", "Uninstall entry (the new MSI writes its own)"),
        (@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate", "Windows Update"),
        (@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing", "Windows servicing"),
        (@"SOFTWARE\Microsoft\Windows\CurrentVersion\Installer\", "Windows Installer bookkeeping"),
        (@"SOFTWARE\Microsoft\Windows\CurrentVersion\SideBySide", "Windows servicing"),
        (@"SOFTWARE\Microsoft\Windows\CurrentVersion\Appx", "Windows app packages"),
        (@"SOFTWARE\Microsoft\Windows\CurrentVersion\AppModel", "Windows app packages"),
        (@"SOFTWARE\Microsoft\Windows\CurrentVersion\Telemetry", "Windows telemetry"),
        (@"SOFTWARE\Microsoft\Windows\CurrentVersion\Group Policy", "Group Policy state"),
        (@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\", "Explorer state"),
        (@"SOFTWARE\Microsoft\Windows\CurrentVersion\Search", "Windows Search"),
        (@"SOFTWARE\Microsoft\Windows\CurrentVersion\Shell Extensions\Cached", "Explorer state"),
        (@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer", "Explorer state"),
        (@"SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication", "Windows sign-in state"),
        (@"SOFTWARE\Microsoft\Windows\CurrentVersion\Notifications", "Windows notifications"),
        (@"SOFTWARE\Microsoft\Windows\CurrentVersion\PushNotifications", "Windows notifications"),
        (@"SOFTWARE\Microsoft\Windows\CurrentVersion\CloudStore", "Windows settings sync"),
        (@"SOFTWARE\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "Windows suggestions"),
        (@"SOFTWARE\Microsoft\Windows\CurrentVersion\Holographic", "Windows system data"),
        (@"SOFTWARE\Microsoft\Windows\CurrentVersion\Internet Settings", "Internet settings state"),
        (@"SOFTWARE\Microsoft\Windows\CurrentVersion\Run\OneDriveSetup", "OneDrive"),
        (@"SOFTWARE\Microsoft\Windows\Shell\", "Explorer state"),
        (@"SOFTWARE\Microsoft\Windows\ShellNoRoam\MUICache", "MUI cache"),
        (@"SOFTWARE\Microsoft\Windows\Windows Error Reporting", "Windows Error Reporting"),
        (@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Schedule", "Task Scheduler bookkeeping"),
        (@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Svchost", "Windows services bookkeeping"),
        (@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Prefetcher", "Prefetch"),
        (@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\NetworkList", "Network state"),
        (@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Tracing", "Windows tracing"),
        (@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon", "Windows sign-in state"),
        (@"SOFTWARE\Microsoft\Windows Defender", "Windows Defender"),
        (@"SOFTWARE\Microsoft\Windows Advanced Threat Protection", "Windows Defender"),
        (@"SOFTWARE\Microsoft\Windows Search", "Windows Search"),
        (@"SOFTWARE\Microsoft\SystemCertificates", "Windows certificate stores"),
        (@"SOFTWARE\Microsoft\Cryptography", "Windows cryptography data"),
        (@"SOFTWARE\Microsoft\Tracing", "Windows tracing"),
        (@"SOFTWARE\Microsoft\SQMClient", "Windows telemetry"),
        (@"SOFTWARE\Microsoft\Internet Explorer", "Internet Explorer state"),
        (@"SOFTWARE\Microsoft\EdgeUpdate", "Microsoft Edge data"),
        (@"SOFTWARE\Microsoft\Edge", "Microsoft Edge data"),
        (@"SOFTWARE\Microsoft\Input", "Input method data"),
        (@"SOFTWARE\Microsoft\IME", "Input method data"),
        (@"SOFTWARE\Microsoft\CTF", "Input method data (TextServicesFramework)"),
        (@"SOFTWARE\Microsoft\Speech", "Windows speech data"),
        (@"SOFTWARE\Microsoft\Office\16.0\Common\ServicesManagerCache", "Office cache"),
        (@"SOFTWARE\Classes\Local Settings\", "MUI cache and app state"),
        (@"SOFTWARE\Classes\Installer\", "Windows Installer bookkeeping"),
        (@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\AppCompatFlags", "Windows compatibility telemetry"),
        (@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Notifications", "Windows notifications"),
        (@"SOFTWARE\Microsoft\DiagnosticLogCSP", "Windows telemetry"),
        (@"SOFTWARE\Microsoft\IdentityCRL", "Windows sign-in state"),
        (@"SOFTWARE\Microsoft\Provisioning", "Windows provisioning"),
        (@"SOFTWARE\Microsoft\RADAR", "Windows diagnostics"),
        (@"SOFTWARE\Microsoft\RemovalTools", "Windows Malicious Software Removal Tool"),
        (@"SOFTWARE\Microsoft\Wbem", "WMI bookkeeping"),
        (@"SOFTWARE\Microsoft\Windows\CurrentVersion\Fcon", "Windows system data"),
        (@"SOFTWARE\Microsoft\Windows\CurrentVersion\UFH", "Windows system data"),
        (@"SOFTWARE\Microsoft\Windows\CurrentVersion\VFUProvider", "Windows system data"),
        (@"SOFTWARE\Classes\AppX", "Windows app packages"),
        (@"SOFTWARE\Classes\ActivatableClasses", "Windows app packages"),
        (@"SOFTWARE\Classes\PackagedCom", "Windows app packages"),
        (@"SOFTWARE\Policies\Microsoft\Windows", "Windows policy state"),
    ];

    /// <summary>Returns why a captured file is Windows noise, or null when it belongs to the installer.</summary>
    /// <param name="path">Full path of the file.</param>
    public static string? FileReason(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var normalized = path.Replace('/', '\\');
        foreach (var (fragment, reason) in FileFragments)
        {
            if (normalized.Contains(fragment, StringComparison.OrdinalIgnoreCase))
            {
                return reason;
            }
        }

        var name = normalized[(normalized.LastIndexOf('\\') + 1)..];
        if (SelfUninstaller().IsMatch(name))
        {
            return "Uninstaller of the setup program (the MSI has its own)";
        }

        if (InstallerLog().IsMatch(name))
        {
            return "Log of the installer itself";
        }

        if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) || name.Equals("thumbs.db", StringComparison.OrdinalIgnoreCase))
        {
            return "Folder view state";
        }

        if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) || name.StartsWith("~$", StringComparison.Ordinal))
        {
            return "Temporary file";
        }

        return null;
    }

    /// <summary>Returns why a captured registry value is Windows noise, or null when it belongs to the installer.</summary>
    /// <param name="root">Hive: <c>HKLM</c> or <c>HKCU</c>.</param>
    /// <param name="key">Key path below the hive.</param>
    public static string? RegistryReason(string root, string key)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(key);
        var normalized = StripWow(key.Replace('/', '\\').Trim('\\'));
        if (root.Equals("HKCU", StringComparison.OrdinalIgnoreCase) && !normalized.StartsWith("SOFTWARE", StringComparison.OrdinalIgnoreCase))
        {
            normalized = "SOFTWARE\\" + normalized;
        }

        foreach (var (prefix, reason) in RegistryPrefixes)
        {
            if (normalized.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || normalized.Equals(prefix.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            {
                return reason;
            }
        }

        if (normalized.Contains(@"\UserAssist\", StringComparison.OrdinalIgnoreCase) || normalized.EndsWith(@"\UserAssist", StringComparison.OrdinalIgnoreCase))
        {
            return "UserAssist";
        }

        if (normalized.Contains(@"\MuiCache", StringComparison.OrdinalIgnoreCase))
        {
            return "MUI cache";
        }

        if (normalized.Contains(@"\TableTextService", StringComparison.OrdinalIgnoreCase))
        {
            return "Input method data (TableTextService)";
        }

        return null;
    }

    /// <summary>Returns why a firewall rule is Windows noise (store apps, core networking), or null.</summary>
    /// <param name="name">Display name of the rule.</param>
    public static string? FirewallReason(string name) =>
        name.StartsWith("@{", StringComparison.Ordinal) || name.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Core Networking", StringComparison.OrdinalIgnoreCase)
            ? "Windows firewall rule"
            : null;

    /// <summary>Returns why a service is Windows noise (a Windows service host or a file below the Windows folder), or null.</summary>
    /// <param name="commandLine">The command line of the service.</param>
    public static string? ServiceReason(string commandLine) =>
        commandLine.Contains(@"\Windows\", StringComparison.OrdinalIgnoreCase) && !commandLine.Contains(@"\Program Files", StringComparison.OrdinalIgnoreCase)
            ? "Windows service"
            : null;

    /// <summary>Returns why an environment variable is Windows noise (temp folders), or null.</summary>
    /// <param name="name">Variable name.</param>
    public static string? EnvironmentReason(string name) =>
        name.Equals("TEMP", StringComparison.OrdinalIgnoreCase) || name.Equals("TMP", StringComparison.OrdinalIgnoreCase)
            ? "Temp folder"
            : null;

    internal static string StripWow(string key)
    {
        const string wow = "WOW6432Node\\";
        var index = key.IndexOf(wow, StringComparison.OrdinalIgnoreCase);
        return index < 0 ? key : key.Remove(index, wow.Length);
    }

    [GeneratedRegex(@"^unins\d{3}\.(exe|dat|msg)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SelfUninstaller();

    [GeneratedRegex(@"^(setup|install|installer|msi[0-9a-f]*|unins\d*|vc_?redist.*|dd_.*|dotnet.*install.*|windows_?installer)[-_ .0-9a-z]*\.(log|txt|etl)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex InstallerLog();
}
