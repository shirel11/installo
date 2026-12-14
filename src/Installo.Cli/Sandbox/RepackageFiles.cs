using System.Text;
using System.Text.Json;

namespace Installo.Cli.Sandbox;

/// <summary>
/// The Windows Sandbox side of <c>installo repackage</c>: the PowerShell script that takes the snapshots, runs the installer and
/// exports the differences, and the JSON data file it reads. The silent arguments can hold license keys, so they travel only as data
/// in <c>repackage.json</c> (never inside the script text), are never printed, and the file is removed from the host when the run ends.
/// </summary>
internal static class RepackageFiles
{
    /// <summary>Name of the data file next to the script.</summary>
    public const string ConfigName = "repackage.json";

    /// <summary>Name of the result file the script writes last (inside the mapped folder).</summary>
    public const string CaptureName = @"logs\capture.json";

    /// <summary>Folder (inside the work folder) that holds the stored copies of the captured files.</summary>
    public const string StoreFolder = "capture";

    /// <summary>The JSON the script reads: where the installer is, how to run it, how long to wait.</summary>
    /// <param name="installerFileName">File name of the installer inside the read-only source folder.</param>
    /// <param name="isMsi">True when the installer is an .msi (run through msiexec).</param>
    /// <param name="arguments">Silent arguments; empty for the defaults (<c>/qn /norestart</c> for an MSI, none for an exe).</param>
    /// <param name="timeoutSeconds">How long to wait for the installer and its child processes.</param>
    /// <param name="keepOpen">True to leave the sandbox running when the script ends.</param>
    public static string BuildConfig(string installerFileName, bool isMsi, string arguments, int timeoutSeconds, bool keepOpen) =>
        JsonSerializer.Serialize(new
        {
            installer = installerFileName,
            kind = isMsi ? "msi" : "exe",
            arguments,
            timeoutSeconds,
            sourceFolder = SandboxFiles.GuestSourceFolder,
            keepOpen,
        });

    /// <summary>Writes the script, the data file and the <c>.wsb</c> into the work folder. Returns the <c>.wsb</c> path.</summary>
    /// <param name="workFolder">Host folder mapped read-write into the sandbox.</param>
    /// <param name="installerPath">The setup program or MSI on the host.</param>
    /// <param name="arguments">Silent arguments, or empty.</param>
    /// <param name="timeoutSeconds">Time to wait for the installer.</param>
    /// <param name="keepOpen">True to leave the sandbox running after the script ends.</param>
    public static string Prepare(string workFolder, string installerPath, string arguments, int timeoutSeconds, bool keepOpen)
    {
        Directory.CreateDirectory(workFolder);
        Directory.CreateDirectory(Path.Combine(workFolder, "logs"));
        Directory.CreateDirectory(Path.Combine(workFolder, StoreFolder));
        var full = Path.GetFullPath(installerPath);
        var isMsi = full.EndsWith(".msi", StringComparison.OrdinalIgnoreCase);
        File.WriteAllText(Path.Combine(workFolder, ConfigName),
            BuildConfig(Path.GetFileName(full), isMsi, arguments, timeoutSeconds, keepOpen), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(workFolder, SandboxFiles.ScriptName), Script.Replace("\r\n", "\n"), SandboxFiles.ScriptEncoding);
        var wsb = Path.Combine(workFolder, "installo-repackage.wsb");
        File.WriteAllText(wsb, SandboxFiles.BuildWsb(workFolder, Path.GetDirectoryName(full)));
        return wsb;
    }

    /// <summary>Deletes the data file (it can hold secrets) from the work folder.</summary>
    public static void DeleteConfig(string workFolder)
    {
        try
        {
            File.Delete(Path.Combine(workFolder, ConfigName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort: the sandbox script removes it too.
        }
    }

    /// <summary>The script text. It has no placeholders: every value comes from <c>repackage.json</c>.</summary>
    public const string Script = """
        $ErrorActionPreference = 'Continue'
        $root = 'C:\sbx'
        $logs = Join-Path $root 'logs'
        $store = Join-Path $root 'capture'
        New-Item -ItemType Directory -Force -Path $logs | Out-Null
        New-Item -ItemType Directory -Force -Path $store | Out-Null
        Start-Transcript -LiteralPath (Join-Path $logs 'script.log') -Force | Out-Null
        $fatal = ''
        $timedOut = $false
        $exitCode = -1
        $rebootPending = $false
        $cfg = $null
        $files = New-Object System.Collections.Generic.List[object]
        $shortcuts = New-Object System.Collections.Generic.List[object]
        $registry = New-Object System.Collections.Generic.List[object]
        $services = New-Object System.Collections.Generic.List[object]
        $tasks = New-Object System.Collections.Generic.List[object]
        $firewall = New-Object System.Collections.Generic.List[object]
        $environment = New-Object System.Collections.Generic.List[object]
        $drivers = New-Object System.Collections.Generic.List[object]

        # The host filters noise again; this only keeps big Windows folders out of the copy.
        function Test-CoarseNoise {
            param([string]$Path)
            return ($Path -like '*\AppData\Local\Temp\*') -or ($Path -like '*\WindowsApps\*') -or ($Path -like '*\Windows Defender*') -or
                ($Path -like '*\Package Cache\*') -or ($Path -like '*\Microsoft\Windows\WER\*') -or ($Path -like '*\Microsoft\Windows\Caches\*') -or
                ($Path -like '*\Microsoft\Edge*') -or ($Path -like '*\Microsoft\Windows\INetCache\*')
        }

        function Get-FileSnapshot {
            $map = @{}
            $roots = @($env:ProgramFiles, ${env:ProgramFiles(x86)}, $env:ProgramData, (Join-Path $env:PUBLIC 'Desktop'),
                (Join-Path $env:USERPROFILE 'AppData\Local'), (Join-Path $env:USERPROFILE 'AppData\Roaming'), (Join-Path $env:USERPROFILE 'Desktop'))
            foreach ($r in $roots) {
                if (-not $r -or -not (Test-Path -LiteralPath $r)) { continue }
                Get-ChildItem -LiteralPath $r -Recurse -Force -File -ErrorAction SilentlyContinue | ForEach-Object {
                    $map[$_.FullName] = [string]$_.Length + '|' + [string]$_.LastWriteTimeUtc.Ticks
                }
            }
            return $map
        }

        $sep = [string][char]1
        $regSkip = @('SOFTWARE\Microsoft\Windows\CurrentVersion\Appx', 'SOFTWARE\Microsoft\Windows Defender', 'SOFTWARE\Microsoft\SystemCertificates',
            'SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer', 'Software\Microsoft\Windows\CurrentVersion\Explorer', 'SOFTWARE\Classes\Local Settings')

        function Convert-RegistryData {
            param($Kind, $Raw)
            switch ($Kind.ToString()) {
                'Binary' { return (($Raw | ForEach-Object { $_.ToString('x2') }) -join '') }
                'MultiString' { return (@($Raw) -join "`n") }
                'DWord' { return [string][BitConverter]::ToUInt32([BitConverter]::GetBytes([int]$Raw), 0) }
                'QWord' { return [string][BitConverter]::ToUInt64([BitConverter]::GetBytes([long]$Raw), 0) }
                default { return [string]$Raw }
            }
        }

        function Read-RegistryKey {
            param([Microsoft.Win32.RegistryKey]$Key, [string]$Hive, $Map)
            $full = $Key.Name
            $rel = $full.Substring($full.IndexOf('\') + 1)
            foreach ($skip in $regSkip) { if ($rel.StartsWith($skip, [StringComparison]::OrdinalIgnoreCase)) { return } }
            foreach ($name in $Key.GetValueNames()) {
                try {
                    $kind = $Key.GetValueKind($name)
                    if ($kind.ToString() -in @('None', 'Unknown')) { continue }
                    $raw = $Key.GetValue($name, $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames)
                    $data = Convert-RegistryData $kind $raw
                    $Map[$Hive + $sep + $rel + $sep + $name] = [pscustomobject]@{ Root = $Hive; Key = $rel; Name = $name; Kind = $kind.ToString(); Data = $data }
                } catch { }
            }
            foreach ($sub in $Key.GetSubKeyNames()) {
                $child = $null
                try { $child = $Key.OpenSubKey($sub) } catch { }
                if ($child) {
                    try { Read-RegistryKey $child $Hive $Map } finally { $child.Dispose() }
                }
            }
        }

        function Get-RegistrySnapshot {
            $map = @{}
            $hklm = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey('SOFTWARE')
            if ($hklm) { Read-RegistryKey $hklm 'HKLM' $map; $hklm.Dispose() }
            $hkcu = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey('Software')
            if ($hkcu) { Read-RegistryKey $hkcu 'HKCU' $map; $hkcu.Dispose() }
            return $map
        }

        function Get-ServiceSnapshot {
            $map = @{}
            try { Get-CimInstance Win32_Service | ForEach-Object { $map[[string]$_.Name] = [string]$_.PathName + '|' + [string]$_.StartMode + '|' + [string]$_.StartName } } catch { }
            return $map
        }

        function Get-DriverSnapshot {
            $map = @{}
            try { Get-CimInstance Win32_SystemDriver | ForEach-Object { $map[[string]$_.Name] = [string]$_.PathName } } catch { }
            return $map
        }

        function Get-TaskSnapshot {
            $map = @{}
            try {
                Get-ScheduledTask -ErrorAction SilentlyContinue | Where-Object { $_.TaskPath -notlike '\Microsoft\*' } | ForEach-Object {
                    $map[[string]$_.TaskPath + [string]$_.TaskName] = $_
                }
            } catch { }
            return $map
        }

        function Get-FirewallSnapshot {
            $map = @{}
            try { Get-NetFirewallRule -ErrorAction SilentlyContinue | ForEach-Object { $map[[string]$_.Name] = [string]$_.DisplayName } } catch { }
            return $map
        }

        function Get-EnvironmentSnapshot {
            $map = @{}
            foreach ($scope in @('Machine', 'User')) {
                $vars = [Environment]::GetEnvironmentVariables($scope)
                foreach ($key in $vars.Keys) { $map[$scope + $sep + [string]$key] = [string]$vars[$key] }
            }
            return $map
        }

        function Test-RebootPending {
            if (Test-Path -LiteralPath 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending') { return $true }
            if (Test-Path -LiteralPath 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired') { return $true }
            try {
                $pending = (Get-ItemProperty -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Control\Session Manager' -Name PendingFileRenameOperations -ErrorAction Stop).PendingFileRenameOperations
                if ($pending) { return $true }
            } catch { }
            return $false
        }

        function Get-ProcessTree {
            param([int]$RootId)
            $ids = New-Object System.Collections.Generic.HashSet[int]
            [void]$ids.Add($RootId)
            $all = @(Get-CimInstance Win32_Process | Select-Object ProcessId, ParentProcessId)
            $added = $true
            while ($added) {
                $added = $false
                foreach ($p in $all) {
                    if ($ids.Contains([int]$p.ParentProcessId) -and -not $ids.Contains([int]$p.ProcessId)) {
                        [void]$ids.Add([int]$p.ProcessId)
                        $added = $true
                    }
                }
            }
            return @($ids)
        }

        try {
            $cfg = [System.IO.File]::ReadAllText((Join-Path $root 'repackage.json'), [System.Text.Encoding]::UTF8) | ConvertFrom-Json
            # The silent arguments can hold secrets: read once, then delete the file.
            Remove-Item -LiteralPath (Join-Path $root 'repackage.json') -Force -ErrorAction SilentlyContinue

            Write-Host 'Taking the snapshot before the install'
            $filesBefore = Get-FileSnapshot
            $regBefore = Get-RegistrySnapshot
            $svcBefore = Get-ServiceSnapshot
            $drvBefore = Get-DriverSnapshot
            $taskBefore = Get-TaskSnapshot
            $fwBefore = Get-FirewallSnapshot
            $envBefore = Get-EnvironmentSnapshot
            $rebootBefore = Test-RebootPending

            Write-Host 'Running the installer'
            $installer = Join-Path ([string]$cfg.sourceFolder) ([string]$cfg.installer)
            $argLine = [string]$cfg.arguments
            $start = @{ PassThru = $true; WorkingDirectory = [string]$cfg.sourceFolder }
            if ([string]$cfg.kind -eq 'msi') {
                if (-not $argLine.Trim()) { $argLine = '/qn /norestart' }
                $start.FilePath = 'msiexec.exe'
                $start.ArgumentList = '/i "' + $installer + '" ' + $argLine + ' /l*v "' + (Join-Path $logs 'installer.log') + '"'
            } else {
                $start.FilePath = $installer
                if ($argLine.Trim()) { $start.ArgumentList = $argLine }
            }
            $proc = Start-Process @start
            $null = $proc.Handle

            $seen = New-Object System.Collections.Generic.HashSet[int]
            $deadline = (Get-Date).AddSeconds([int]$cfg.timeoutSeconds)
            $quiet = 0
            while ($true) {
                foreach ($id in @(Get-ProcessTree $proc.Id)) { [void]$seen.Add([int]$id) }
                $alive = @($seen | Where-Object {
                    $p = Get-Process -Id $_ -ErrorAction SilentlyContinue
                    $p -and $p.ProcessName -notin @('conhost', 'WmiPrvSE')
                })
                if ($alive.Count -eq 0) { $quiet++ } else { $quiet = 0 }
                if ($quiet -ge 3) { break }
                if ((Get-Date) -gt $deadline) { $timedOut = $true; break }
                Start-Sleep -Seconds 2
            }
            if ($proc.HasExited) { $exitCode = [int]$proc.ExitCode }
            Start-Sleep -Seconds 5

            Write-Host 'Taking the snapshot after the install'
            $filesAfter = Get-FileSnapshot
            $regAfter = Get-RegistrySnapshot
            $svcAfter = Get-ServiceSnapshot
            $drvAfter = Get-DriverSnapshot
            $taskAfter = Get-TaskSnapshot
            $fwAfter = Get-FirewallSnapshot
            $envAfter = Get-EnvironmentSnapshot
            $rebootPending = ($exitCode -eq 3010) -or ($exitCode -eq 1641) -or ((Test-RebootPending) -and -not $rebootBefore)

            Write-Host 'Exporting the differences'
            $shell = New-Object -ComObject WScript.Shell
            foreach ($path in @($filesAfter.Keys | Sort-Object)) {
                $change = 'added'
                if ($filesBefore.ContainsKey($path)) {
                    if ($filesBefore[$path] -eq $filesAfter[$path]) { continue }
                    $change = 'modified'
                }
                if (Test-CoarseNoise $path) { continue }
                if ($path -like '*.lnk' -and ($path -like '*\Start Menu\*' -or $path -like '*\Desktop\*')) {
                    try {
                        $link = $shell.CreateShortcut($path)
                        $shortcuts.Add([pscustomobject]@{ path = $path; target = [string]$link.TargetPath; arguments = [string]$link.Arguments
                            workingDirectory = [string]$link.WorkingDirectory; icon = [string]$link.IconLocation; description = [string]$link.Description })
                    } catch { Write-Host ('Could not read the shortcut ' + $path) }
                    continue
                }
                $stored = ''
                try {
                    $rel = $path -replace '^([A-Za-z]):', '$1'
                    $dest = Join-Path (Join-Path $store 'files') $rel
                    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $dest) | Out-Null
                    Copy-Item -LiteralPath $path -Destination $dest -Force -ErrorAction Stop
                    $stored = 'files\' + $rel
                } catch { Write-Host ('Could not copy ' + $path) }
                $files.Add([pscustomobject]@{ path = $path; stored = $stored; change = $change })
            }

            foreach ($k in @($regAfter.Keys | Sort-Object)) {
                $now = $regAfter[$k]
                if ($regBefore.ContainsKey($k)) {
                    $was = $regBefore[$k]
                    if ($was.Kind -eq $now.Kind -and $was.Data -eq $now.Data) { continue }
                }
                $registry.Add([pscustomobject]@{ root = [string]$now.Root; key = [string]$now.Key; name = [string]$now.Name; type = [string]$now.Kind; data = [string]$now.Data })
            }

            foreach ($name in @($svcAfter.Keys | Sort-Object)) {
                if ($svcBefore.ContainsKey($name)) { continue }
                $cim = Get-CimInstance Win32_Service -Filter ("Name='" + $name.Replace("'", "''") + "'")
                if (-not $cim) { continue }
                $deps = @()
                try { $deps = @((Get-Service -Name $name -ErrorAction Stop).ServicesDependedOn | ForEach-Object { [string]$_.Name }) } catch { }
                $delayed = $false
                try {
                    $dv = Get-ItemProperty -LiteralPath ('HKLM:\SYSTEM\CurrentControlSet\Services\' + $name) -Name DelayedAutostart -ErrorAction Stop
                    $delayed = ([int]$dv.DelayedAutostart -eq 1)
                } catch { }
                $services.Add([pscustomobject]@{ name = [string]$cim.Name; displayName = [string]$cim.DisplayName; description = [string]$cim.Description
                    path = [string]$cim.PathName; startMode = [string]$cim.StartMode; delayedAuto = [bool]$delayed; account = [string]$cim.StartName
                    dependencies = [string[]]@($deps) })
            }

            foreach ($name in @($drvAfter.Keys | Sort-Object)) {
                if ($drvBefore.ContainsKey($name)) { continue }
                $drivers.Add([pscustomobject]@{ name = [string]$name; path = [string]$drvAfter[$name] })
            }

            foreach ($k in @($taskAfter.Keys | Sort-Object)) {
                if ($taskBefore.ContainsKey($k)) { continue }
                $t = $taskAfter[$k]
                $xml = ''
                try { $xml = [string](Export-ScheduledTask -TaskName $t.TaskName -TaskPath $t.TaskPath) } catch { }
                $tasks.Add([pscustomobject]@{ path = [string]$k; xml = $xml })
            }

            foreach ($n in @($fwAfter.Keys | Sort-Object)) {
                if ($fwBefore.ContainsKey($n)) { continue }
                try {
                    $rule = Get-NetFirewallRule -Name $n -ErrorAction Stop
                    $app = $rule | Get-NetFirewallApplicationFilter
                    $port = $rule | Get-NetFirewallPortFilter
                    $firewall.Add([pscustomobject]@{ name = [string]$rule.DisplayName; program = [string]$app.Program; port = (@($port.LocalPort) -join ',')
                        protocol = [string]$port.Protocol; direction = [string]$rule.Direction; action = [string]$rule.Action; profiles = [string]$rule.Profile })
                } catch { Write-Host ('Could not read the firewall rule ' + $n) }
            }

            foreach ($k in @($envAfter.Keys | Sort-Object)) {
                $parts = $k.Split([char]1)
                $previous = $null
                if ($envBefore.ContainsKey($k)) {
                    if ($envBefore[$k] -eq $envAfter[$k]) { continue }
                    $previous = [string]$envBefore[$k]
                }
                $environment.Add([pscustomobject]@{ name = [string]$parts[1]; value = [string]$envAfter[$k]; previous = $previous; scope = [string]$parts[0] })
            }
        } catch {
            $fatal = $_.Exception.Message
        }

        # Typed values: on Windows PowerShell 5.1 an [ordered] literal holding @($list) throws "Argument types do not match".
        $capture = [pscustomobject]@{
            installer = [string]$cfg.installer
            exitCode = [int]$exitCode
            timedOut = [bool]$timedOut
            rebootPending = [bool]$rebootPending
            error = [string]$fatal
            files = [object[]]$files.ToArray()
            shortcuts = [object[]]$shortcuts.ToArray()
            registry = [object[]]$registry.ToArray()
            services = [object[]]$services.ToArray()
            tasks = [object[]]$tasks.ToArray()
            firewall = [object[]]$firewall.ToArray()
            environment = [object[]]$environment.ToArray()
            drivers = [object[]]$drivers.ToArray()
        }
        $json = ConvertTo-Json -InputObject $capture -Depth 6 -Compress
        # Set-Content into the logs subfolder: WriteAllText and Move-Item onto the mapped folder root left an empty file.
        Set-Content -LiteralPath (Join-Path $root 'logs\capture.json') -Value $json -Encoding UTF8
        Stop-Transcript | Out-Null
        Start-Sleep -Seconds 5

        $keepOpen = $false
        if ($cfg -and $cfg.keepOpen) { $keepOpen = $true }
        if (-not $keepOpen) { shutdown.exe /s /t 0 }
        """;
}
