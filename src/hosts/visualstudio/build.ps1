<#
.SYNOPSIS
  Builds the Installo Visual Studio extension (VSIX) and, optionally, runs its unit tests.

.DESCRIPTION
  The VSIX project uses the VSSDK build tools, which need the Visual Studio MSBuild (not `dotnet build`),
  so it is not part of Installo.slnx. This script finds MSBuild.exe with vswhere (Visual Studio 18 first,
  then any newer-than-17 or 17 installation), restores NuGet packages, builds the VSIX and prints its size.

  If src\studio-web\dist exists, the web UI is packed into the VSIX (Studio\ folder). Without it the visual
  editor shows a placeholder page. Build studio-web first (npm run build in src\studio-web) to include it.

  The script never installs the VSIX and never starts Visual Studio.

.PARAMETER Configuration
  Release (default) or Debug.

.PARAMETER Test
  Also run the unit tests (tests\Installo.VisualStudio.Tests, net472, xUnit) with `dotnet test`.

.PARAMETER Version
  Numeric version (for example 1.2.3) written into the VSIX manifest for this build. The checked-in manifest is restored.

.PARAMETER MSBuild
  Explicit path to MSBuild.exe. By default the VS 18 Community path is tried, then vswhere.
#>
[CmdletBinding()]
param(
    [ValidateSet('Release', 'Debug')]
    [string]$Configuration = 'Release',
    [switch]$Test,
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string]$Version,
    [string]$MSBuild
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$project = Join-Path $root 'Installo.VisualStudio\Installo.VisualStudio.csproj'

function Find-MSBuild {
    $preferred = 'C:\Program Files\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe'
    if (Test-Path $preferred) { return $preferred }

    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (-not (Test-Path $vswhere)) { throw 'vswhere.exe not found. Install Visual Studio 2022 or later, or pass -MSBuild.' }

    # Newest installation first (VS 18, then 17); prerelease installs count too.
    $found = & $vswhere -all -prerelease -latest -version '[17.0,19.0)' -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
    if (-not $found) { throw 'No Visual Studio 2022 or later with MSBuild was found. Pass -MSBuild.' }
    return $found
}

if (-not $MSBuild) { $MSBuild = Find-MSBuild }
Write-Host "MSBuild: $MSBuild"

$dist = Join-Path $root '..\..\studio-web\dist\index.html'
if (Test-Path $dist) {
    Write-Host 'studio-web bundle found: it will be packed into the VSIX.'
} else {
    Write-Warning 'src\studio-web\dist was not found: the visual editor will show a placeholder page.'
}

$manifest = Join-Path $root 'Installo.VisualStudio\source.extension.vsixmanifest'
$original = [IO.File]::ReadAllBytes($manifest)
try {
    if ($Version) {
        [xml]$xml = Get-Content -LiteralPath $manifest -Raw -Encoding UTF8
        $xml.PackageManifest.Metadata.Identity.Version = $Version
        $xml.Save($manifest)
    }
    & $MSBuild $project -restore -nologo -v:m "-p:Configuration=$Configuration" -p:DeployExtension=false
    if ($LASTEXITCODE -ne 0) { throw "MSBuild failed with exit code $LASTEXITCODE" }
}
finally {
    [IO.File]::WriteAllBytes($manifest, $original)
}

$vsix = Join-Path $root "Installo.VisualStudio\bin\$Configuration\net472\Installo.VisualStudio.vsix"
if (-not (Test-Path $vsix)) { throw "The VSIX was not produced: $vsix" }
$item = Get-Item $vsix
Write-Host ("VSIX: {0}" -f $item.FullName)
Write-Host ("Size: {0:N0} bytes ({1:N2} MB)" -f $item.Length, ($item.Length / 1MB))

if ($Test) {
    dotnet test (Join-Path $root 'tests\Installo.VisualStudio.Tests') -nologo
    if ($LASTEXITCODE -ne 0) { throw "Unit tests failed with exit code $LASTEXITCODE" }
}
