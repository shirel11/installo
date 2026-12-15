<#
.SYNOPSIS
  Builds the Installo Embedded UI DLL (src/Native/EmbeddedUi) for x86 and x64 (and ARM64 when the VS ARM64 C++ tools exist).

.DESCRIPTION
  `dotnet build Installo.slnx` does not build native code. Run this script once (and after changing native sources);
  the C# tests in tests/Installo.Core.Tests/Build/EmbeddedUi look for the result in
  src/Native/EmbeddedUi/bin/<x86|x64|arm64>/Release/InstalloEmbeddedUi.dll and skip, with a clear message, when it is missing.

.PARAMETER Configuration  Release (default) or Debug.
.PARAMETER Preview        Kept for old command lines. The developer-only preview copy (with the PreviewEmbeddedUIW export,
                          used by Studio to draw installer screens) is always built, into bin/<arch>/Preview, apart from the
                          shipping DLL in bin/<arch>/Release, which never has the export.
#>
param(
    [ValidateSet('Release', 'Debug')] [string] $Configuration = 'Release',
    [switch] $Preview
)

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'EmbeddedUi.vcxproj'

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
    Write-Host "Building $platform $Configuration ..."
    & $msbuild @args
    if ($LASTEXITCODE -ne 0) { throw "MSBuild failed for $platform ($LASTEXITCODE)." }
    Write-Host "Building $platform Preview (for the Studio preview, never shipped) ..."
    & $msbuild @args '/p:EuiPreview=true'
    if ($LASTEXITCODE -ne 0) { throw "MSBuild failed for $platform Preview ($LASTEXITCODE)." }
}

Write-Host 'Done. Output: src/Native/EmbeddedUi/bin/<arch>/' $Configuration
