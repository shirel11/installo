using System.Text;
using System.Xml.Linq;

namespace Installo.Cli.Sandbox;

/// <summary>Generates the <c>.wsb</c> configuration and the PowerShell lifecycle script run inside Windows Sandbox.</summary>
internal static class SandboxFiles
{
    /// <summary>Folder inside the sandbox that the host folder is mapped to.</summary>
    public const string GuestFolder = @"C:\sbx";

    /// <summary>Name of the script written next to the MSI files.</summary>
    public const string ScriptName = "run.ps1";

    /// <summary>Name of the result file the script writes last.</summary>
    public const string ResultName = @"logs\results.json";

    /// <summary>Folder inside the sandbox that a read-only host folder (for example the folder of a setup program) is mapped to.</summary>
    public const string GuestSourceFolder = @"C:\src";

    /// <summary>
    /// Builds the <c>.wsb</c> XML: networking off, the host folder mapped read-write, optionally a second host folder
    /// mapped read-only at <see cref="GuestSourceFolder"/>, the script as logon command.
    /// </summary>
    /// <param name="hostFolder">Working folder, mapped read-write to <see cref="GuestFolder"/>.</param>
    /// <param name="readOnlyFolder">Optional host folder mapped read-only to <see cref="GuestSourceFolder"/>.</param>
    public static string BuildWsb(string hostFolder, string? readOnlyFolder = null)
    {
        var folders = new XElement("MappedFolders",
            new XElement("MappedFolder",
                new XElement("HostFolder", hostFolder),
                new XElement("SandboxFolder", GuestFolder),
                new XElement("ReadOnly", "false")));
        if (readOnlyFolder is not null)
        {
            folders.Add(new XElement("MappedFolder",
                new XElement("HostFolder", readOnlyFolder),
                new XElement("SandboxFolder", GuestSourceFolder),
                new XElement("ReadOnly", "true")));
        }

        var doc = new XDocument(
            new XElement("Configuration",
                new XElement("VGpu", "Disable"),
                new XElement("Networking", "Disable"),
                folders,
                new XElement("LogonCommand",
                    new XElement("Command", $"powershell.exe -NoProfile -ExecutionPolicy Bypass -File {GuestFolder}\\{ScriptName}"))));
        return doc.ToString();
    }

    /// <summary>
    /// Builds the lifecycle script: snapshot, optional baseline install, install, repair, uninstall, final snapshot,
    /// then <c>results.json</c> and shutdown. It never uses the automatic variable that holds script arguments.
    /// </summary>
    /// <param name="msiFileName">File name of the MSI under test, inside the mapped folder.</param>
    /// <param name="baselineFileName">File name of the older MSI to install first, or null.</param>
    /// <param name="manufacturer">Manufacturer, used to scope the registry snapshot.</param>
    /// <param name="keepOpen">True to leave the sandbox running after the script ends.</param>
    /// <param name="modify">True to add the modify steps (remove the optional features, add them back); needs <c>modify.json</c>.</param>
    /// <param name="rollback">True to add the rollback run (forced late failure); needs <c>rollback.mst</c>.</param>
    public static string BuildScript(string msiFileName, string? baselineFileName, string manufacturer, bool keepOpen, bool modify = false, bool rollback = false) =>
        Optional(Optional(Optional(Template.Replace("\r\n", "\n"), "@@MODIFYSTEPS@@", modify ? SandboxMatrix.ModifyScript : null),
                "@@ROLLBACKSTEPS@@", rollback ? SandboxMatrix.RollbackScript : null),
            "@@RESULTEXTRAS@@", modify || rollback ? SandboxMatrix.ResultScript(modify, rollback).TrimEnd('\n') : null)
            .Replace("@@MSI@@", Quote(msiFileName))
            .Replace("@@BASELINE@@", Quote(baselineFileName ?? ""))
            .Replace("@@MANUFACTURER@@", Quote(manufacturer))
            .Replace("@@KEEPOPEN@@", keepOpen ? "$true" : "$false")
            .Replace("@@RESULT@@", Quote(ResultName))
            .Replace("@@EXPECT@@", SandboxExpect.ScriptFunctions)
            .Replace("@@PROPERTIES@@", SandboxProperties.ScriptFunctions)
            .Replace("\r\n", "\n");

    /// <summary>Replaces a placeholder line (indentation included) by the text, or removes the whole line when the text is null.</summary>
    private static string Optional(string template, string marker, string? text)
    {
        var line = template.Contains("    " + marker + "\n") ? "    " + marker + "\n" : marker + "\n";
        return template.Replace(line, text is null ? "" : text + "\n");
    }

    private static string Quote(string value) => "'" + value.Replace("'", "''") + "'";

    /// <summary>The script text; written with a UTF-8 BOM so Windows PowerShell reads non-ASCII names correctly.</summary>
    public static Encoding ScriptEncoding { get; } = new UTF8Encoding(true);

    private const string Template = """
        $ErrorActionPreference = 'Continue'
        $root = 'C:\sbx'
        $logs = Join-Path $root 'logs'
        New-Item -ItemType Directory -Force -Path $logs | Out-Null
        Start-Transcript -LiteralPath (Join-Path $logs 'script.log') -Force | Out-Null
        $msiName = @@MSI@@
        $baselineName = @@BASELINE@@
        $manufacturer = @@MANUFACTURER@@
        $keepOpen = @@KEEPOPEN@@
        $steps = New-Object System.Collections.Generic.List[object]
        $fatal = ''

        # Offline trust lookups. Inside this disposable Sandbox only: msiexec's "SOFTWARE RESTRICTION POLICY: Verifying package"
        # step builds a certificate chain, and without network every online lookup (revocation lists, the automatic root
        # certificate update) runs into its timeout, about 2 minutes per msiexec run. Ignore revocation and shorten the chain
        # URL timeouts (CryptoAPI chain engine settings, WinTrust "Software Publishing" State, WTPF_IGNOREREVOKATION 0x200 and
        # WTPF_IGNOREREVOCATIONONTS 0x20000). The host is never touched: this script only runs in the Sandbox.
        function Set-OfflineTrust {
            try {
                $wt = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\WinTrust\Trust Providers\Software Publishing'
                if (-not (Test-Path -LiteralPath $wt)) { New-Item -Path $wt -Force | Out-Null }
                $state = 0x23c00
                $cur = (Get-ItemProperty -LiteralPath $wt -Name State -ErrorAction SilentlyContinue).State
                if ($null -ne $cur) { $state = [int]$cur }
                Set-ItemProperty -LiteralPath $wt -Name State -Type DWord -Value ($state -bor 0x200 -bor 0x20000)
                $chain = 'HKLM:\SOFTWARE\Microsoft\SystemCertificates\ChainEngine\Config'
                if (-not (Test-Path -LiteralPath $chain)) { New-Item -Path $chain -Force | Out-Null }
                Set-ItemProperty -LiteralPath $chain -Name ChainUrlRetrievalTimeoutMilliseconds -Type DWord -Value 1000
                Set-ItemProperty -LiteralPath $chain -Name ChainRevAccumulativeUrlRetrievalTimeoutMilliseconds -Type DWord -Value 2000
                $auth = 'HKLM:\SOFTWARE\Policies\Microsoft\SystemCertificates\AuthRoot'
                if (-not (Test-Path -LiteralPath $auth)) { New-Item -Path $auth -Force | Out-Null }
                Set-ItemProperty -LiteralPath $auth -Name DisableRootAutoUpdate -Type DWord -Value 1
                Write-Host 'Offline trust settings applied.'
            } catch { Write-Host ('Offline trust settings not applied: ' + $_.Exception.Message) }
        }
        Set-OfflineTrust

        function Get-Snapshot {
            $set = New-Object System.Collections.Generic.HashSet[string]
            $roots = @($env:ProgramFiles, ${env:ProgramFiles(x86)}, $env:ProgramData, (Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu'), (Join-Path $env:PUBLIC 'Desktop'))
            foreach ($r in $roots) {
                if (-not $r -or -not (Test-Path -LiteralPath $r)) { continue }
                Get-ChildItem -LiteralPath $r -Recurse -Force -ErrorAction SilentlyContinue | ForEach-Object {
                    $full = $_.FullName
                    if ($full -like (Join-Path $env:ProgramData 'Microsoft') + '\*' -and $full -notlike '*\Start Menu*') { return }
                    if ($full -like (Join-Path $env:ProgramData 'Package Cache') + '*') { return }
                    if ($full -like '*\Windows NT\TableTextService*') { return } # Windows adds input method data here on its own
                    [void]$set.Add('file:' + $full)
                }
            }
            $regRoots = @('HKLM:\SOFTWARE', 'HKLM:\SOFTWARE\WOW6432Node')
            foreach ($rr in $regRoots) {
                $own = Join-Path $rr $manufacturer
                if (Test-Path -LiteralPath $own) {
                    [void]$set.Add('reg:' + $own)
                    Get-ChildItem -LiteralPath $own -Recurse -ErrorAction SilentlyContinue | ForEach-Object { [void]$set.Add('reg:' + $_.Name) }
                }
                $unin = Join-Path $rr 'Microsoft\Windows\CurrentVersion\Uninstall'
                if (Test-Path -LiteralPath $unin) {
                    Get-ChildItem -LiteralPath $unin -ErrorAction SilentlyContinue | ForEach-Object { [void]$set.Add('uninstall:' + $_.Name) }
                }
            }
            try { Get-CimInstance Win32_Service | ForEach-Object { [void]$set.Add('service:' + $_.Name) } } catch { }
            try {
                Get-ScheduledTask -ErrorAction SilentlyContinue | Where-Object { $_.TaskPath -notlike '\Microsoft\*' } | ForEach-Object { [void]$set.Add('task:' + $_.TaskPath + $_.TaskName) }
            } catch { }
            $machineEnv = [Environment]::GetEnvironmentVariables('Machine')
            foreach ($key in $machineEnv.Keys) { [void]$set.Add('env:' + $key + '=' + $machineEnv[$key]) }
            try { Get-NetFirewallRule -ErrorAction SilentlyContinue | ForEach-Object { [void]$set.Add('firewall:' + $_.DisplayName) } } catch { }
            return $set
        }

        function Invoke-Step {
            param([string]$Name, [string]$MsiArguments, [string]$LogName)
            $logPath = Join-Path $logs $LogName
            $full = $MsiArguments + ' /qn /norestart /l*v "' + $logPath + '"'
            Write-Host ('Running step: ' + $Name)
            $proc = Start-Process -FilePath 'msiexec.exe' -ArgumentList $full -Wait -PassThru
            $script:lastExit = [int]$proc.ExitCode
            $steps.Add([pscustomobject]@{ name = $Name; exitCode = [int]$proc.ExitCode; log = $LogName })
        }

        @@EXPECT@@

        @@PROPERTIES@@

        $installed = @()
        $leftovers = @()
        try {
            $msi = Join-Path $root $msiName
            # Public properties for install and upgrade only. Read once, then delete the file: values can be secrets.
            $propertiesPath = Join-Path $root 'properties.json'
            $propArgs = Get-PropertyArguments $propertiesPath
            Remove-Item -LiteralPath $propertiesPath -Force -ErrorAction SilentlyContinue
            $before = Get-Snapshot
            if ($baselineName) {
                Invoke-Step -Name 'baseline-install' -MsiArguments ('/i "' + (Join-Path $root $baselineName) + '"' + $propArgs) -LogName 'baseline-install.log'
            }
            $installName = 'install'
            if ($baselineName) { $installName = 'upgrade' }
            Invoke-Step -Name $installName -MsiArguments ('/i "' + $msi + '"' + $propArgs) -LogName ($installName + '.log')
            $installOk = ($script:lastExit -eq 0) -or ($script:lastExit -eq 3010)
            if ($installOk) { Read-LogProperties (Join-Path $logs ($installName + '.log')) }
            $afterInstall = Get-Snapshot
            $installed = @($afterInstall | Where-Object { -not $before.Contains($_) } | Sort-Object)
            $applies = @('install')
            if ($baselineName) { $applies = @('install', 'upgrade') }
            Invoke-Expect -Phase $installName -Applies $applies -Negate $false -StepOk $installOk
            if (-not $baselineName) {
                foreach ($item in $expectItems) {
                    if ((@($item.after) -contains 'upgrade') -and -not (@($item.after) -contains 'install')) {
                        Add-Assertion $item 'upgrade' 'skip' '' 'No baseline MSI was given, so there is no upgrade step. Use --baseline.'
                    }
                }
            }
            @@MODIFYSTEPS@@
            Invoke-Step -Name 'repair' -MsiArguments ('/fa "' + $msi + '"') -LogName 'repair.log'
            $repairOk = ($script:lastExit -eq 0) -or ($script:lastExit -eq 3010)
            Invoke-Expect -Phase 'repair' -Applies @('repair') -Negate $false -StepOk $repairOk
            Invoke-Step -Name 'uninstall' -MsiArguments ('/x "' + $msi + '"') -LogName 'uninstall.log'
            $uninstallOk = ($script:lastExit -eq 0) -or ($script:lastExit -eq 3010)
            Invoke-Expect -Phase 'uninstall' -Applies @() -Negate $true -StepOk $uninstallOk
            $final = Get-Snapshot
            $leftovers = @($final | Where-Object { -not $before.Contains($_) } | Sort-Object)
            @@ROLLBACKSTEPS@@
        } catch {
            $fatal = $_.Exception.Message
        }

        # Typed values: on Windows PowerShell 5.1 an [ordered] literal holding @($list) throws "Argument types do not match".
        $result = [pscustomobject]@{
            steps = [object[]]$steps.ToArray()
            installedCount = [int]@($installed).Count
            installed = [string[]]@($installed)
            leftovers = [string[]]@($leftovers)
            assertions = [object[]]$assertionResults.ToArray()
            error = [string]$fatal
        }
        @@RESULTEXTRAS@@
        $json = ConvertTo-Json -InputObject $result -Depth 5
        # Set-Content into the logs subfolder: WriteAllText and Move-Item onto the mapped folder root left an empty file.
        Set-Content -LiteralPath (Join-Path $root @@RESULT@@) -Value $json -Encoding UTF8
        Stop-Transcript | Out-Null
        Start-Sleep -Seconds 5

        if (-not $keepOpen) { shutdown.exe /s /t 0 }
        """;
}
