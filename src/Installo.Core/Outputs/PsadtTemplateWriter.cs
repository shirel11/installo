using System.Text;
using Installo.Core.Diagnostics;
using Installo.Core.Model;

namespace Installo.Core.Outputs;

/// <summary>
/// Writes a PSAppDeployToolkit v4 template folder: <c>Invoke-AppDeployToolkit.ps1</c>, the MSI in <c>Files</c> and a README.
/// PSAppDeployToolkit itself is not included; the IT admin drops these files into a PSADT 4 project.
/// </summary>
public static class PsadtTemplateWriter
{
    /// <summary>GUID of the PSAppDeployToolkit module (used by the import in the generated script).</summary>
    public const string ModuleGuid = "8c3c366b-8606-4576-9f2d-4051144f7ca2";

    /// <summary>Oldest PSAppDeployToolkit version the generated script accepts.</summary>
    public const string MinimumModuleVersion = "4.0.0";

    /// <summary>Writes the template into <paramref name="folder"/> and copies the MSI into its <c>Files</c> folder.</summary>
    public static OutputsResult Write(InstalloProject project, MsiInfo info, string folder)
    {
        var diagnostics = new List<Diagnostic>();
        var files = new List<string>();
        var filesFolder = Path.Combine(folder, "Files");
        Directory.CreateDirectory(filesFolder);

        var script = Path.Combine(folder, "Invoke-AppDeployToolkit.ps1");
        File.WriteAllText(script, RenderScript(project, info), new UTF8Encoding(true));
        files.Add(script);

        var readme = Path.Combine(folder, "README.md");
        File.WriteAllText(readme, RenderReadme(project, info), new UTF8Encoding(false));
        files.Add(readme);

        var msiCopy = Path.Combine(filesFolder, Path.GetFileName(info.Path));
        try
        {
            File.Copy(info.Path, msiCopy, overwrite: true);
            files.Add(msiCopy);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            diagnostics.Add(new Diagnostic(ExtraOutputCodes.PsadtMsiCopyFailed, Severity.Warning,
                $"The MSI could not be copied into the PSADT Files folder ({ex.Message}). Copy {Path.GetFileName(info.Path)} there by hand."));
        }

        diagnostics.AddRange(PublicPropertyCatalog.Collect(project).Where(p => p.Secret).Select(p => new Diagnostic(
            ExtraOutputCodes.PsadtSecretProperty, Severity.Info,
            $"The secret property {p.Name} is not set in the PSADT script. Pass it with -AdditionalArgumentList from your deployment tool or add it to $msiProperties from a secure source.")));
        return new OutputsResult(files, diagnostics);
    }

    /// <summary>Builds <c>Invoke-AppDeployToolkit.ps1</c>.</summary>
    public static string RenderScript(InstalloProject project, MsiInfo info)
    {
        var msi = Path.GetFileName(info.Path);
        var properties = PublicPropertyCatalog.Collect(project)
            .Where(p => p.HasLiteralDefault && p.Name != "INSTALLDIR")
            .Select(p => "    " + PsString($"{p.Name}=\"{p.Default!.Replace("\"", "\"\"", StringComparison.Ordinal)}\""))
            .ToList();
        var propertyBlock = properties.Count == 0 ? "" : "\n" + string.Join("\n", properties) + "\n";
        var processes = project.Shortcuts
            .Select(s => s.Target)
            .Where(t => t.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            .Select(t => Path.GetFileNameWithoutExtension(t.Replace('\\', '/')))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(t => t, StringComparer.OrdinalIgnoreCase)
            .Select(PsString);
        var arch = info.Platform;

        return Template.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("@@VENDOR@@", PsString(info.Manufacturer), StringComparison.Ordinal)
            .Replace("@@NAME@@", PsString(info.ProductName), StringComparison.Ordinal)
            .Replace("@@VERSION@@", PsString(info.ProductVersion), StringComparison.Ordinal)
            .Replace("@@ARCH@@", PsString(arch), StringComparison.Ordinal)
            .Replace("@@LANG@@", PsString("EN"), StringComparison.Ordinal)
            .Replace("@@PROCESSES@@", string.Join(", ", processes), StringComparison.Ordinal)
            .Replace("@@REQUIREADMIN@@", project.Scope == InstallScope.PerUser ? "$false" : "$true", StringComparison.Ordinal)
            .Replace("@@MSI@@", PsString(msi), StringComparison.Ordinal)
            .Replace("@@PRODUCTCODE@@", PsString(info.ProductCode), StringComparison.Ordinal)
            .Replace("@@PROPERTIES@@", propertyBlock, StringComparison.Ordinal)
            .Replace("@@GUID@@", ModuleGuid, StringComparison.Ordinal)
            .Replace("@@MINVERSION@@", MinimumModuleVersion, StringComparison.Ordinal)
            .Replace("@@DISPLAY@@", $"{info.ProductName} {info.ProductVersion}".Replace("#>", "# >", StringComparison.Ordinal), StringComparison.Ordinal);
    }

    /// <summary>Builds the README of the template.</summary>
    public static string RenderReadme(InstalloProject project, MsiInfo info)
    {
        var msi = Path.GetFileName(info.Path);
        var sb = new StringBuilder();
        void Line(string text = "") => sb.Append(text).Append('\n');

        Line($"# PSAppDeployToolkit template for {info.ProductName} {info.ProductVersion}");
        Line();
        Line("Generated by Installo. This folder is a template for PSAppDeployToolkit (PSADT) v4. It does not contain PSADT itself.");
        Line();
        Line("## Use");
        Line();
        Line("1. Create a PSADT 4 project (`New-ADTTemplate -Destination <folder> -Name <name>`), or take an existing one.");
        Line("2. Copy `Invoke-AppDeployToolkit.ps1` over the one in the project and copy `Files\\" + msi + "` into the project's `Files` folder.");
        Line("3. Keep the project's `Config`, `Strings`, `Assets` and `PSAppDeployToolkit` folders as they are.");
        Line("4. Test on a clean machine or in Windows Sandbox before you deploy.");
        Line();
        Line("## Commands");
        Line();
        Line("```powershell");
        Line("# Silent install");
        Line("powershell.exe -ExecutionPolicy Bypass -File .\\Invoke-AppDeployToolkit.ps1 -DeploymentType Install -DeployMode Silent");
        Line();
        Line("# Silent uninstall (by product code)");
        Line("powershell.exe -ExecutionPolicy Bypass -File .\\Invoke-AppDeployToolkit.ps1 -DeploymentType Uninstall -DeployMode Silent");
        Line();
        Line("# Silent repair");
        Line("powershell.exe -ExecutionPolicy Bypass -File .\\Invoke-AppDeployToolkit.ps1 -DeploymentType Repair -DeployMode Silent");
        Line("```");
        Line();
        Line("Intune: use the install and uninstall commands above and the MSI detection rule for product code `" + info.ProductCode + "`.");
        Line();
        Line("## What the script does");
        Line();
        Line("- Install and repair call `Start-ADTMsiProcess` with `Files\\" + msi + "`. PSADT adds the silent switches and writes the verbose MSI log.");
        Line("- Uninstall calls `Start-ADTMsiProcess -Action Uninstall -ProductCode " + info.ProductCode + "`.");
        Line("- Exit codes: 0 is success, 1641 and 3010 mean a restart is needed (`AppRebootExitCodes`).");
        Line("- Properties of the package are passed through the `$msiProperties` list in the script (see below).");
        Line();
        Line("## Logs");
        Line();
        Line("PSADT writes its own log and the MSI log to the folder set by `LogPath` in `Config\\config.psd1`. The PSADT 4 default is `C:\\Windows\\Logs\\Software` for administrator deployments.");
        Line();
        Line("## Properties");
        Line();
        Line("| Property | Type | Default | Passed by the script | Description |");
        Line("|---|---|---|---|---|");
        foreach (var p in PublicPropertyCatalog.Collect(project))
        {
            var passed = p.HasLiteralDefault && p.Name != "INSTALLDIR" ? "yes" : "no";
            var def = p.Secret ? "(secret)" : string.IsNullOrEmpty(p.Default) ? "-" : "`" + Cell(p.Default) + "`";
            Line($"| `{p.Name}` | {p.Type} | {def} | {passed} | {Cell(p.Description)} |");
        }

        Line();
        Line("Edit `$msiProperties` in the script to change a value. Never write passwords into the script; secret properties are not set by it.");
        Line("Pass them from your deployment tool, for example by adding them to `$msiProperties` from an environment variable.");
        Line();
        Line("## Notes");
        Line();
        Line("- The script follows the structure of the PSADT 4.0 and 4.1 template (`Install-ADTDeployment`, `Uninstall-ADTDeployment`, `Repair-ADTDeployment`). It has not been run against every PSADT 4 release; check it against your PSADT version.");
        Line($"- `AppProcessesToClose` lists the executables of the project's shortcuts. Adjust it for your users.");
        return sb.ToString();
    }

    private static string PsString(string text) => "'" + text.Replace("'", "''", StringComparison.Ordinal) + "'";

    private static string Cell(string text) => text.Replace("|", "\\|", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);

    private const string Template = """
        <#
        .SYNOPSIS
        PSAppDeployToolkit v4 deployment of @@DISPLAY@@. Generated by Installo.
        .DESCRIPTION
        Installs, uninstalls or repairs the MSI in the Files folder through PSAppDeployToolkit. Drop this file into a PSADT 4 project.
        .PARAMETER DeploymentType
        Install, Uninstall or Repair.
        .PARAMETER DeployMode
        Auto, Interactive, NonInteractive or Silent.
        .EXAMPLE
        powershell.exe -File Invoke-AppDeployToolkit.ps1 -DeploymentType Install -DeployMode Silent
        #>

        [CmdletBinding()]
        param
        (
            [Parameter(Mandatory = $false)]
            [ValidateSet('Install', 'Uninstall', 'Repair')]
            [System.String]$DeploymentType = 'Install',

            [Parameter(Mandatory = $false)]
            [ValidateSet('Auto', 'Interactive', 'NonInteractive', 'Silent')]
            [System.String]$DeployMode = 'Interactive',

            [Parameter(Mandatory = $false)]
            [System.Management.Automation.SwitchParameter]$SuppressRebootPassThru,

            [Parameter(Mandatory = $false)]
            [System.Management.Automation.SwitchParameter]$TerminalServerMode,

            [Parameter(Mandatory = $false)]
            [System.Management.Automation.SwitchParameter]$DisableLogging
        )

        ##================================================
        ## MARK: Variables
        ##================================================

        $adtSession = @{
            # App variables.
            AppVendor = @@VENDOR@@
            AppName = @@NAME@@
            AppVersion = @@VERSION@@
            AppArch = @@ARCH@@
            AppLang = @@LANG@@
            AppRevision = '01'
            AppSuccessExitCodes = @(0)
            AppRebootExitCodes = @(1641, 3010)
            AppProcessesToClose = @(@@PROCESSES@@)
            AppScriptVersion = '1.0.0'
            AppScriptDate = '2000-12-31'
            AppScriptAuthor = 'Installo'
            RequireAdmin = @@REQUIREADMIN@@

            # Script variables.
            DeployAppScriptFriendlyName = $MyInvocation.MyCommand.Name
            DeployAppScriptParameters = $PSBoundParameters
        }

        # The MSI in the Files folder, its product code, and the public properties passed to it (NAME="value").
        $msiFile = @@MSI@@
        $productCode = @@PRODUCTCODE@@
        $msiProperties = @(@@PROPERTIES@@)

        function Install-ADTDeployment
        {
            [CmdletBinding()]
            param
            (
            )

            ##================================================
            ## MARK: Pre-Install
            ##================================================
            $adtSession.InstallPhase = "Pre-$($adtSession.DeploymentType)"

            if ($adtSession.AppProcessesToClose.Count -gt 0)
            {
                Show-ADTInstallationWelcome -CloseProcesses $adtSession.AppProcessesToClose -CloseProcessesCountdown 60
            }
            Show-ADTInstallationProgress

            ##================================================
            ## MARK: Install
            ##================================================
            $adtSession.InstallPhase = $adtSession.DeploymentType

            $msiParams = @{
                Action = 'Install'
                FilePath = Join-Path -Path $adtSession.DirFiles -ChildPath $msiFile
            }
            if ($msiProperties.Count -gt 0)
            {
                $msiParams.AdditionalArgumentList = $msiProperties
            }
            Start-ADTMsiProcess @msiParams

            ##================================================
            ## MARK: Post-Install
            ##================================================
            $adtSession.InstallPhase = "Post-$($adtSession.DeploymentType)"
        }

        function Uninstall-ADTDeployment
        {
            [CmdletBinding()]
            param
            (
            )

            ##================================================
            ## MARK: Pre-Uninstall
            ##================================================
            $adtSession.InstallPhase = "Pre-$($adtSession.DeploymentType)"

            if ($adtSession.AppProcessesToClose.Count -gt 0)
            {
                Show-ADTInstallationWelcome -CloseProcesses $adtSession.AppProcessesToClose -CloseProcessesCountdown 60
            }
            Show-ADTInstallationProgress

            ##================================================
            ## MARK: Uninstall
            ##================================================
            $adtSession.InstallPhase = $adtSession.DeploymentType

            Start-ADTMsiProcess -Action Uninstall -ProductCode ([System.Guid]$productCode)

            ##================================================
            ## MARK: Post-Uninstallation
            ##================================================
            $adtSession.InstallPhase = "Post-$($adtSession.DeploymentType)"
        }

        function Repair-ADTDeployment
        {
            [CmdletBinding()]
            param
            (
            )

            ##================================================
            ## MARK: Pre-Repair
            ##================================================
            $adtSession.InstallPhase = "Pre-$($adtSession.DeploymentType)"

            if ($adtSession.AppProcessesToClose.Count -gt 0)
            {
                Show-ADTInstallationWelcome -CloseProcesses $adtSession.AppProcessesToClose -CloseProcessesCountdown 60
            }
            Show-ADTInstallationProgress

            ##================================================
            ## MARK: Repair
            ##================================================
            $adtSession.InstallPhase = $adtSession.DeploymentType

            Start-ADTMsiProcess -Action Repair -FilePath (Join-Path -Path $adtSession.DirFiles -ChildPath $msiFile)

            ##================================================
            ## MARK: Post-Repair
            ##================================================
            $adtSession.InstallPhase = "Post-$($adtSession.DeploymentType)"
        }

        ##================================================
        ## MARK: Initialization
        ##================================================

        # Set strict error handling across entire operation.
        $ErrorActionPreference = [System.Management.Automation.ActionPreference]::Stop
        $ProgressPreference = [System.Management.Automation.ActionPreference]::SilentlyContinue
        Set-StrictMode -Version 1

        # Import the module and instantiate a new session.
        try
        {
            # Import the module locally if available, otherwise try to find it from PSModulePath.
            if (Test-Path -LiteralPath "$PSScriptRoot\PSAppDeployToolkit\PSAppDeployToolkit.psd1" -PathType Leaf)
            {
                Get-ChildItem -LiteralPath "$PSScriptRoot\PSAppDeployToolkit" -Recurse -File | Unblock-File -ErrorAction Ignore
                Import-Module -FullyQualifiedName @{ ModuleName = "$PSScriptRoot\PSAppDeployToolkit\PSAppDeployToolkit.psd1"; Guid = '@@GUID@@'; ModuleVersion = '@@MINVERSION@@' } -Force
            }
            else
            {
                Import-Module -FullyQualifiedName @{ ModuleName = 'PSAppDeployToolkit'; Guid = '@@GUID@@'; ModuleVersion = '@@MINVERSION@@' } -Force
            }

            # Open a new deployment session, replacing $adtSession with a DeploymentSession.
            $iadtParams = Get-ADTBoundParametersAndDefaultValues -Invocation $MyInvocation
            $adtSession = Remove-ADTHashtableNullOrEmptyValues -Hashtable $adtSession
            $adtSession = Open-ADTSession -SessionState $ExecutionContext.SessionState @adtSession @iadtParams -PassThru
        }
        catch
        {
            $Host.UI.WriteErrorLine((Out-String -InputObject $_ -Width ([System.Int32]::MaxValue)))
            exit 60008
        }

        ##================================================
        ## MARK: Invocation
        ##================================================

        try
        {
            & "$($adtSession.DeploymentType)-ADTDeployment"
            Close-ADTSession
        }
        catch
        {
            # An unhandled error has been caught.
            $mainErrorMessage = "An unhandled error within [$($MyInvocation.MyCommand.Name)] has occurred.`n$(Resolve-ADTErrorRecord -ErrorRecord $_)"
            Write-ADTLogEntry -Message $mainErrorMessage -Severity 3
            Close-ADTSession -ExitCode 60001
        }

        """;
}
