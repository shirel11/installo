<#
.SYNOPSIS
  Builds the Installo native custom action DLL for x86, x64 and (when the toolset is installed) ARM64.
.DESCRIPTION
  Output: src\Native\CustomActions\bin\<x86|x64|arm64>\Installo.CustomActions.dll
  Uses MSBuild from the newest Visual Studio with the C++ workload (found through vswhere).
  Platforms whose C++ toolset is not installed are skipped with a message. Use -Configuration Debug for debug builds.
  It also builds the self test (selftest\CustomActionsSelfTest.vcxproj) into the same folder as CustomActionsSelfTest.exe. It is not shipped;
  tests/Installo.Core.Tests/Build/CustomActions/NativeCustomActionsSelfTests.cs runs it.
#>
param(
    [ValidateSet('Release', 'Debug')][string]$Configuration = 'Release',
    [string[]]$Platforms = @('Win32', 'x64', 'ARM64')
)

$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (-not (Test-Path $vswhere)) { throw 'vswhere.exe not found. Install Visual Studio with the C++ desktop workload.' }

$vs = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $vs) { throw 'No Visual Studio with the C++ build tools was found.' }
$msbuild = Join-Path $vs 'MSBuild\Current\Bin\MSBuild.exe'
$project = Join-Path $here 'Installo.CustomActions.vcxproj'
$selfTest = Join-Path $here 'selftest\CustomActionsSelfTest.vcxproj'

$failed = $false
foreach ($platform in $Platforms) {
    $platformDir = Get-ChildItem (Join-Path $vs 'MSBuild\Microsoft\VC') -Directory -ErrorAction SilentlyContinue |
        ForEach-Object { Join-Path $_.FullName "Platforms\$platform" } | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $platformDir) {
        Write-Warning "Skipping ${platform}: the C++ toolset for this platform is not installed."
        continue
    }

    Write-Host "Building $Configuration|$platform"
    & $msbuild $project /nologo /v:m /m "/p:Configuration=$Configuration" "/p:Platform=$platform"
    if ($LASTEXITCODE -ne 0) { $failed = $true }
    Write-Host "Building the self test for $Configuration|$platform"
    & $msbuild $selfTest /nologo /v:m /m "/p:Configuration=$Configuration" "/p:Platform=$platform"
    if ($LASTEXITCODE -ne 0) { $failed = $true }
}

if ($failed) { exit 1 }
