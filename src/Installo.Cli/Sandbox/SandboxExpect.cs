using System.Text.Json;
using Installo.Core.Diagnostics;
using Installo.Core.Model;

namespace Installo.Cli.Sandbox;

/// <summary>One assertion outcome reported by the script inside the Sandbox.</summary>
/// <param name="Index">Position of the assertion in the <c>expect</c> list.</param>
/// <param name="Description">Human readable description of the assertion.</param>
/// <param name="Phase">Step after which it was evaluated: install, upgrade, repair or uninstall.</param>
/// <param name="Status">pass, fail, error (could not be evaluated) or skip.</param>
/// <param name="Actual">What was found.</param>
/// <param name="Message">Extra explanation for fail, error and skip, empty otherwise.</param>
internal sealed record SandboxAssertion(int Index, string Description, string Phase, string Status, string Actual, string Message)
{
    /// <summary>True when the assertion held.</summary>
    public bool Passed => Status == "pass";

    /// <summary>True for fail and error: these fail the test.</summary>
    public bool Failed => Status is "fail" or "error";

    /// <summary>Maps the outcome to a diagnostic (INS7010 fail, INS7011 error, INS7012 skip), or null for a pass.</summary>
    public Diagnostic? ToDiagnostic() => Status switch
    {
        "fail" => new Diagnostic(SandboxCodes.AssertionFailed, Severity.Error,
            $"Assertion failed after {Phase}: {Description}. Found: {Actual}." + (Message.Length > 0 ? " " + Message : "")),
        "error" => new Diagnostic(SandboxCodes.AssertionError, Severity.Error,
            $"Assertion could not be evaluated after {Phase}: {Description}. {Message}"),
        "skip" => new Diagnostic(SandboxCodes.AssertionSkipped, Severity.Warning,
            $"Assertion skipped ({Phase}): {Description}. {Message}"),
        _ => null,
    };
}

/// <summary>Diagnostic codes of the Sandbox assertions (INS7010 to INS7019).</summary>
internal static class SandboxCodes
{
    /// <summary>An <c>expect</c> assertion did not hold.</summary>
    public const string AssertionFailed = "INS7010";

    /// <summary>An <c>expect</c> assertion could not be evaluated (unknown property, script error).</summary>
    public const string AssertionError = "INS7011";

    /// <summary>An <c>expect</c> assertion was skipped (its step failed or there was no baseline).</summary>
    public const string AssertionSkipped = "INS7012";
}

/// <summary>Writes the <c>expect.json</c> file and holds the PowerShell that evaluates it inside the Sandbox.</summary>
/// <remarks>
/// Values from the YAML never become part of the script text: they travel in <c>expect.json</c>, which the script reads with
/// <c>ConvertFrom-Json</c>. The script then only passes them to .NET and CIM APIs as data.
/// </remarks>
internal static class SandboxExpect
{
    /// <summary>Name of the JSON file next to the script.</summary>
    public const string FileName = "expect.json";

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>Builds the JSON the script reads: platform, scope and one object per assertion.</summary>
    public static string BuildJson(IReadOnlyList<ExpectSpec> expect, Platform platform, InstallScope scope)
    {
        var assertions = expect.Select((e, i) => new
        {
            index = i,
            kind = Camel(e.Kind),
            description = e.Description,
            target = e.Target,
            after = e.After.Select(Camel).ToArray(),
            afterUninstall = Camel(e.AfterUninstall),
            timeoutSeconds = e.TimeoutSeconds,
            minVersion = e.MinVersion,
            name = e.ValueName,
            value = e.Value,
            contains = e.Contains,
            status = e.ServiceStatus is { } s ? Camel(s) : null,
            start = e.StartType is { } t ? Camel(t) : null,
            arguments = e.Arguments,
            exitCode = e.ExitCode,
            httpStatus = e.HttpStatus,
            location = e.Location is { } l ? Camel(l) : null,
            shortcutTarget = e.ShortcutTarget,
        }).ToArray();
        return JsonSerializer.Serialize(new { platform = Camel(platform), scope = Camel(scope), assertions }, Options);
    }

    private static string Camel<T>(T value) where T : struct, Enum => JsonNamingPolicy.CamelCase.ConvertName(value.ToString());

    /// <summary>PowerShell functions inserted into the lifecycle script. Idle when <c>expect.json</c> does not exist.</summary>
    public const string ScriptFunctions = """
        $expectItems = @()
        $expectInfo = $null
        $props = @{}
        $assertionResults = New-Object System.Collections.Generic.List[object]
        $expectPath = Join-Path $root 'expect.json'
        if (Test-Path -LiteralPath $expectPath) {
            try {
                $expectInfo = Get-Content -LiteralPath $expectPath -Raw -Encoding UTF8 | ConvertFrom-Json
                $expectItems = @($expectInfo.assertions | Where-Object { $_ })
            } catch { $fatal = 'Cannot read expect.json: ' + $_.Exception.Message }
        }

        function Add-Assertion {
            param($Item, [string]$Phase, [string]$Status, [string]$Actual, [string]$Message)
            $assertionResults.Add([pscustomobject]@{
                index = [int]$Item.index
                kind = [string]$Item.kind
                description = [string]$Item.description
                phase = $Phase
                status = $Status
                actual = $Actual
                message = $Message
            })
        }

        function New-Outcome {
            param([bool]$Present, [bool]$Ok, [string]$Actual)
            return [pscustomobject]@{ present = $Present; ok = $Ok; actual = $Actual }
        }

        # Property values of the installed product come from the verbose log of the install step.
        function Read-LogProperties {
            param([string]$Path)
            if (-not (Test-Path -LiteralPath $Path)) { return }
            foreach ($line in (Get-Content -LiteralPath $Path -ErrorAction SilentlyContinue)) {
                if ($line -match 'Property\([A-Z]\): ([A-Za-z0-9_.]+) = (.*)$') { $script:props[$Matches[1]] = $Matches[2] }
                elseif ($line -match 'PROPERTY CHANGE: Adding ([A-Za-z0-9_.]+) property\. Its value is ''(.*)''\.\s*$') { $script:props[$Matches[1]] = $Matches[2] }
            }
        }

        function Get-Prop {
            param([string]$Name)
            if ($script:props.ContainsKey($Name)) { return $script:props[$Name] }
            switch ($Name) {
                'ProgramFiles' {
                    if ($expectInfo.scope -eq 'perUser') { return (Join-Path $env:LOCALAPPDATA 'Programs') + '\' }
                    if ($expectInfo.platform -eq 'x86') { return ${env:ProgramFiles(x86)} + '\' }
                    return $env:ProgramFiles + '\'
                }
                'ProgramFiles64Folder' { return $env:ProgramFiles + '\' }
                'ProgramFilesFolder' { return ${env:ProgramFiles(x86)} + '\' }
                'CommonAppDataFolder' { return $env:ProgramData + '\' }
                'LocalAppDataFolder' { return $env:LOCALAPPDATA + '\' }
                'AppDataFolder' { return $env:APPDATA + '\' }
                'WindowsFolder' { return $env:SystemRoot + '\' }
                'TempFolder' { return $env:TEMP + '\' }
            }
            return $null
        }

        # Replaces [Name] with a property of the installed product and [%NAME] with an environment variable.
        function Expand-Value {
            param([string]$Text)
            if ([string]::IsNullOrEmpty($Text)) { return $Text }
            $missing = New-Object System.Collections.Generic.List[string]
            $sb = New-Object System.Text.StringBuilder
            $pos = 0
            foreach ($m in [regex]::Matches($Text, '\[(%?)([A-Za-z0-9_.]+)\]')) {
                [void]$sb.Append($Text.Substring($pos, $m.Index - $pos))
                $pos = $m.Index + $m.Length
                if ($m.Groups[1].Value -eq '%') { $val = [Environment]::GetEnvironmentVariable($m.Groups[2].Value) }
                else { $val = Get-Prop $m.Groups[2].Value }
                if ($null -eq $val) { $missing.Add($m.Value); [void]$sb.Append($m.Value) } else { [void]$sb.Append($val) }
            }
            [void]$sb.Append($Text.Substring($pos))
            if ($missing.Count -gt 0) { throw ('Unknown property ' + ($missing -join ', ') + ': it is not in the install log.') }
            return $sb.ToString()
        }

        # A relative path is relative to INSTALLDIR. With IfExists, a relative name that is not in INSTALLDIR is left alone (PATH lookup).
        function Expand-Path {
            param([string]$Text, [bool]$IfExists = $false)
            $p = Expand-Value $Text
            if (-not [System.IO.Path]::IsPathRooted($p)) {
                $dir = Get-Prop 'INSTALLDIR'
                if ($dir) {
                    $candidate = Join-Path $dir $p
                    if ((-not $IfExists) -or (Test-Path -LiteralPath $candidate)) { $p = $candidate }
                }
            }
            return [regex]::Replace($p, '(?<=.)\\{2,}', '\')
        }

        function ConvertTo-RegistryText {
            param($Value)
            if ($null -eq $Value) { return '' }
            if ($Value -is [byte[]]) { return ([BitConverter]::ToString($Value)).Replace('-', '').ToLowerInvariant() }
            if ($Value -is [array]) { return ($Value -join "`n") }
            return [string]$Value
        }

        function Test-FileItem {
            param($Item)
            $p = Expand-Path ([string]$Item.target)
            if (-not (Test-Path -LiteralPath $p)) { return New-Outcome $false $false ('not found: ' + $p) }
            if (-not $Item.minVersion) { return New-Outcome $true $true ('found: ' + $p) }
            $vi = (Get-Item -LiteralPath $p).VersionInfo
            $actual = New-Object System.Version($vi.FileMajorPart, $vi.FileMinorPart, $vi.FileBuildPart, $vi.FilePrivatePart)
            $min = [version][string]$Item.minVersion
            return New-Outcome $true ($actual -ge $min) ('version ' + $actual.ToString() + ' of ' + $p)
        }

        function Test-RegistryItem {
            param($Item)
            $full = [string]$Item.target
            $slash = $full.IndexOf('\')
            $sub = $full.Substring($slash + 1)
            $hive = [Microsoft.Win32.RegistryHive]::Users
            switch ($full.Substring(0, $slash).ToUpperInvariant()) {
                'HKLM' { $hive = [Microsoft.Win32.RegistryHive]::LocalMachine }
                'HKCU' { $hive = [Microsoft.Win32.RegistryHive]::CurrentUser }
                'HKCR' { $hive = [Microsoft.Win32.RegistryHive]::ClassesRoot }
            }
            $name = [string]$Item.name
            $keyFound = $false
            foreach ($view in @([Microsoft.Win32.RegistryView]::Registry64, [Microsoft.Win32.RegistryView]::Registry32)) {
                $key = [Microsoft.Win32.RegistryKey]::OpenBaseKey($hive, $view).OpenSubKey($sub)
                if ($null -eq $key) { continue }
                $keyFound = $true
                if (-not $name) { return New-Outcome $true $true ('key exists (' + $view.ToString() + ')') }
                if (@($key.GetValueNames()) -contains $name) {
                    $text = ConvertTo-RegistryText ($key.GetValue($name, $null, [Microsoft.Win32.RegistryValueOptions]::DoNotExpandEnvironmentNames))
                    if ($null -eq $Item.value) { return New-Outcome $true $true ("value '" + $name + "' = '" + $text + "'") }
                    $want = Expand-Value ([string]$Item.value)
                    return New-Outcome $true ($text -ceq $want) ("value '" + $name + "' = '" + $text + "'")
                }
            }
            if ($keyFound) { return New-Outcome $false $false ("key exists but value '" + $name + "' is missing") }
            return New-Outcome $false $false 'key not found'
        }

        function Test-ServiceItem {
            param($Item, [bool]$Wait)
            $name = [string]$Item.target
            $deadline = (Get-Date).AddSeconds([int]$Item.timeoutSeconds)
            while ($true) {
                $svc = Get-CimInstance Win32_Service | Where-Object { $_.Name -eq $name } | Select-Object -First 1
                if (-not $svc) { return New-Outcome $false $false 'service not found' }
                $state = ([string]$svc.State).ToLowerInvariant()
                $start = ([string]$svc.StartMode).ToLowerInvariant()
                if ($start -eq 'auto' -and $svc.DelayedAutoStart) { $start = 'delayedAuto' }
                $statusOk = (-not $Item.status) -or ($state -eq [string]$Item.status)
                $startOk = (-not $Item.start) -or ($start -eq [string]$Item.start)
                $actual = 'status ' + $state + ', start ' + $start
                if ($statusOk -or (-not $startOk) -or (-not $Wait) -or ((Get-Date) -ge $deadline)) { return New-Outcome $true ($statusOk -and $startOk) $actual }
                Start-Sleep -Seconds 1
            }
        }

        function Test-RunItem {
            param($Item)
            $exe = Expand-Path ([string]$Item.target) $true
            $argumentText = ''
            if ($Item.arguments) { $argumentText = Expand-Value ([string]$Item.arguments) }
            $psi = New-Object System.Diagnostics.ProcessStartInfo
            $psi.FileName = $exe
            $psi.Arguments = $argumentText
            $psi.UseShellExecute = $false
            $psi.RedirectStandardOutput = $true
            $psi.RedirectStandardError = $true
            $psi.CreateNoWindow = $true
            if ([System.IO.Path]::IsPathRooted($exe)) { $psi.WorkingDirectory = [System.IO.Path]::GetDirectoryName($exe) }
            try { $proc = [System.Diagnostics.Process]::Start($psi) }
            catch { return New-Outcome $true $false ('could not start ' + $exe + ': ' + $_.Exception.Message) }
            $out = $proc.StandardOutput.ReadToEndAsync()
            $err = $proc.StandardError.ReadToEndAsync()
            if (-not $proc.WaitForExit([int]$Item.timeoutSeconds * 1000)) {
                try { $proc.Kill() } catch { }
                return New-Outcome $true $false ('did not exit within ' + $Item.timeoutSeconds + ' seconds')
            }
            $proc.WaitForExit()
            $text = ($out.Result + $err.Result).Trim()
            $first = ($text -split "`r?`n")[0]
            if ($first.Length -gt 100) { $first = $first.Substring(0, 100) }
            $ok = ($proc.ExitCode -eq [int]$Item.exitCode)
            if ($Item.contains -and ($text.IndexOf([string]$Item.contains, [StringComparison]::OrdinalIgnoreCase) -lt 0)) { $ok = $false }
            return New-Outcome $true $ok ('exit code ' + $proc.ExitCode + ", output '" + $first + "'")
        }

        function Test-HttpItem {
            param($Item)
            $url = Expand-Value ([string]$Item.target)
            $want = [int]$Item.httpStatus
            $deadline = (Get-Date).AddSeconds([int]$Item.timeoutSeconds)
            while ($true) {
                $code = $null
                try {
                    $req = [System.Net.HttpWebRequest]::Create($url)
                    $req.Method = 'GET'
                    $req.Timeout = 5000
                    $req.AllowAutoRedirect = $false
                    $req.Proxy = $null
                    $resp = $req.GetResponse()
                    $code = [int]$resp.StatusCode
                    $resp.Close()
                    $actual = 'status ' + $code
                } catch [System.Net.WebException] {
                    $resp = $_.Exception.Response
                    if ($resp) { $code = [int]$resp.StatusCode; $resp.Close(); $actual = 'status ' + $code }
                    else { $actual = 'no answer: ' + $_.Exception.Message }
                }
                if ($code -eq $want) { return New-Outcome $true $true $actual }
                if ((Get-Date) -ge $deadline) { return New-Outcome $true $false $actual }
                Start-Sleep -Seconds 1
            }
        }

        function Test-PortItem {
            param($Item, [bool]$Wait)
            $port = [int]$Item.target
            $deadline = (Get-Date).AddSeconds([int]$Item.timeoutSeconds)
            while ($true) {
                $listening = @([System.Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners() | Where-Object { $_.Port -eq $port })
                if ($listening.Count -gt 0) { return New-Outcome $true $true ('listening on ' + $listening[0].ToString()) }
                if ((-not $Wait) -or ((Get-Date) -ge $deadline)) { return New-Outcome $false $false ('nothing listening on port ' + $port) }
                Start-Sleep -Seconds 1
            }
        }

        function Test-ShortcutItem {
            param($Item)
            $name = [string]$Item.target
            $location = [string]$Item.location
            $dirs = @()
            if ((-not $location) -or $location -eq 'startMenu') { $dirs += [Environment]::GetFolderPath('CommonPrograms'); $dirs += [Environment]::GetFolderPath('Programs') }
            if ((-not $location) -or $location -eq 'desktop') { $dirs += [Environment]::GetFolderPath('CommonDesktopDirectory'); $dirs += [Environment]::GetFolderPath('DesktopDirectory') }
            if ((-not $location) -or $location -eq 'startup') { $dirs += [Environment]::GetFolderPath('CommonStartup'); $dirs += [Environment]::GetFolderPath('Startup') }
            $found = $null
            foreach ($dir in $dirs) {
                if ((-not $dir) -or (-not (Test-Path -LiteralPath $dir))) { continue }
                $found = Get-ChildItem -LiteralPath $dir -Filter '*.lnk' -Recurse -File -ErrorAction SilentlyContinue | Where-Object { $_.BaseName -eq $name } | Select-Object -First 1
                if ($found) { break }
            }
            if (-not $found) { return New-Outcome $false $false 'shortcut not found' }
            $targetPath = [string](New-Object -ComObject WScript.Shell).CreateShortcut($found.FullName).TargetPath
            $actual = $found.FullName + ' -> ' + $targetPath
            if (-not $Item.shortcutTarget) { return New-Outcome $true $true $actual }
            $want = Expand-Path ([string]$Item.shortcutTarget)
            return New-Outcome $true ([string]::Equals($targetPath.TrimEnd('\'), $want.TrimEnd('\'), [StringComparison]::OrdinalIgnoreCase)) $actual
        }

        function Test-EnvironmentItem {
            param($Item)
            $name = [string]$Item.target
            $want = $null
            if ($Item.contains) { $want = Expand-Value ([string]$Item.contains) }
            $seen = New-Object System.Collections.Generic.List[string]
            $hit = $false
            foreach ($scope in @('Machine', 'User')) {
                $val = [Environment]::GetEnvironmentVariable($name, $scope)
                if ($null -eq $val) { continue }
                $seen.Add($scope + ": '" + $val + "'")
                if ($null -eq $want) { $hit = $true }
                elseif ($val.IndexOf($want, [StringComparison]::OrdinalIgnoreCase) -ge 0) { $hit = $true }
                elseif ($want.EndsWith('\') -and $val.IndexOf($want.TrimEnd('\'), [StringComparison]::OrdinalIgnoreCase) -ge 0) { $hit = $true }
            }
            if ($seen.Count -eq 0) { return New-Outcome $false $false 'variable not set' }
            return New-Outcome $hit $hit ($seen -join '; ')
        }

        # Evaluates the assertions of one phase. With Negate it checks that things are gone (after uninstall).
        function Invoke-Expect {
            param([string]$Phase, [string[]]$Applies, [bool]$Negate, [bool]$StepOk)
            foreach ($item in $expectItems) {
                if ($Negate) {
                    if ([string]$item.afterUninstall -ne 'absent') { continue }
                } else {
                    $hit = $false
                    foreach ($a in $Applies) { if (@($item.after) -contains $a) { $hit = $true } }
                    if (-not $hit) { continue }
                }
                if (-not $StepOk) { Add-Assertion $item $Phase 'skip' '' ('The ' + $Phase + ' step failed, so the assertion was not evaluated.'); continue }
                try {
                    $wait = -not $Negate
                    switch ([string]$item.kind) {
                        'file' { $o = Test-FileItem $item }
                        'registry' { $o = Test-RegistryItem $item }
                        'service' { $o = Test-ServiceItem $item $wait }
                        'run' { $o = Test-RunItem $item }
                        'http' { $o = Test-HttpItem $item }
                        'port' { $o = Test-PortItem $item $wait }
                        'shortcut' { $o = Test-ShortcutItem $item }
                        'environment' { $o = Test-EnvironmentItem $item }
                        default { throw ('Unknown assertion kind ' + $item.kind) }
                    }
                    if ($Negate) {
                        if ($o.present) { Add-Assertion $item $Phase 'fail' $o.actual 'It should be gone after uninstall.' }
                        else { Add-Assertion $item $Phase 'pass' $o.actual 'Gone after uninstall.' }
                    } elseif ($o.ok) { Add-Assertion $item $Phase 'pass' $o.actual '' }
                    else { Add-Assertion $item $Phase 'fail' $o.actual '' }
                } catch { Add-Assertion $item $Phase 'error' '' $_.Exception.Message }
            }
        }
        """;
}
