<#
.SYNOPSIS
  Builds the Installo bootstrapper InstalloSetup.exe (src/Native/Bootstrapper) for x86 and x64 (and ARM64 when the VS ARM64 C++ tools exist).

.DESCRIPTION
  `dotnet build Installo.slnx` does not build native code. Run this script once (and after changing native sources);
  the C# tests in tests/Installo.Core.Tests/Bundle look for the result in
  src/Native/Bootstrapper/bin/<x86|x64|arm64>/Release/InstalloSetup.exe and skip, with a clear message, when it is missing.

  A normal build also builds the detection self test (BootstrapperSelfTest.vcxproj) into the same folder as
  BootstrapperSelfTest.exe. It is not shipped; tests/Installo.Core.Tests/Bundle/NativeDetectionSelfTests.cs runs it.

.PARAMETER Configuration  Release (default) or Debug.
.PARAMETER Preview        Developer preview build: InstalloSetup.exe understands `/preview page=... shot=<png>` and renders fake pages.
                          It goes to bin/<arch>/Preview/ (never to the Release folder) and the self test is not built.
                          Rebuild without -Preview before shipping or testing.
#>
param(
    [ValidateSet('Release', 'Debug')] [string] $Configuration = 'Release',
    [switch] $Preview
)

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'Bootstrapper.vcxproj'
$selfTest = Join-Path $PSScriptRoot 'BootstrapperSelfTest.vcxproj'

$msbuild = $null
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (Test-Path $vswhere) {
    $msbuild = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
}
if (-not $msbuild) {
    $msbuild = Get-ChildItem "$env:ProgramFiles\Microsoft Visual Studio\*\*\MSBuild\Current\Bin\MSBuild.exe" -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty FullName
}
if (-not $msbuild) { throw 'MSBuild with the C++ workload (Desktop development with C++) was not found.' }

$platforms = @('Win32', 'x64')
# ARM64 needs the "MSVC ARM64 build tools" component; build it only when its platform support is installed.
$vcRoot = Join-Path (Split-Path (Split-Path (Split-Path $msbuild))) 'MSBuild\Microsoft\VC'
if (Get-ChildItem (Join-Path $vcRoot '*\Platforms\ARM64') -ErrorAction SilentlyContinue) { $platforms += 'ARM64' }
else { Write-Host 'ARM64 C++ build tools not installed: skipping ARM64.' }

foreach ($platform in $platforms) {
    $args = @($project, "/p:Configuration=$Configuration", "/p:Platform=$platform", '/v:minimal', '/nologo', '/m')
    if ($Preview) { $args += '/p:BsPreview=true' }
    Write-Host "Building $platform $Configuration$(if ($Preview) { ' (preview)' }) ..."
    & $msbuild @args
    if ($LASTEXITCODE -ne 0) { throw "MSBuild failed for $platform ($LASTEXITCODE)." }
    if (-not $Preview) {
        $args = @($selfTest, "/p:Configuration=$Configuration", "/p:Platform=$platform", '/v:minimal', '/nologo', '/m')
        Write-Host "Building the detection self test for $platform $Configuration ..."
        & $msbuild @args
        if ($LASTEXITCODE -ne 0) { throw "MSBuild (self test) failed for $platform ($LASTEXITCODE)." }
    }
}

if ($Preview) { Write-Host 'Done. Preview output: src/Native/Bootstrapper/bin/<arch>/Preview/InstalloSetup.exe (developer only, not for shipping)' }
else { Write-Host 'Done. Output: src/Native/Bootstrapper/bin/<arch>/' $Configuration }
