<#
.SYNOPSIS
  Builds Installo Studio and its installer with Installo itself (src/hosts/desktop/installo.yaml).
.DESCRIPTION
  Needs the native binaries (the three build-native.ps1 scripts) and the web UI dependencies (npm ci in
  src/studio-web). Writes installo-studio-<version>-win-x64.zip (the published app), the MSI and setup.exe
  into -OutputDirectory.
.PARAMETER Version  Release version, for example 1.2.3 or 1.2.3-rc.1. The MSI uses the numeric part.
.PARAMETER Sign     Sign the Installo binaries, the MSI and setup.exe with the PFX of ci/sign-files.ps1.
#>
param(
    [Parameter(Mandatory)] [string] $Version,
    [Parameter(Mandatory)] [string] $OutputDirectory,
    [switch] $Sign
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$desktop = Join-Path $repo 'src\hosts\desktop'
$publish = Join-Path $desktop 'out\publish'
$out = (New-Item -ItemType Directory -Force -Path $OutputDirectory).FullName
$numeric = ($Version -split '-')[0]

Remove-Item -LiteralPath $publish -Recurse -Force -ErrorAction SilentlyContinue
dotnet publish $desktop -c Release -o $publish "-p:Version=$Version"
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish of Installo Studio failed.' }
foreach ($required in 'studio-web\index.html', 'cli\installo.exe', 'cli\updater\Installo.Updater.exe', 'cli\native\x64\Installo.CustomActions.dll') {
    if (-not (Test-Path (Join-Path $publish $required))) { throw "The published app lacks $required." }
}
# Signed here and not through signing.signFiles, which would also sign the bundled InstalloSetup.exe: the installed
# tool refuses a signed stub when it builds a setup.exe.
if ($Sign) {
    $binaries = Get-ChildItem $publish -Recurse -File -Include 'Installo*.exe', 'Installo*.dll' | Where-Object Name -ne 'InstalloSetup.exe'
    & (Join-Path $PSScriptRoot 'sign-files.ps1') -Path $binaries.FullName
}
Compress-Archive -Path "$publish\*" -DestinationPath (Join-Path $out "installo-studio-$Version-win-x64.zip") -Force

# The checked-in YAML carries a development version; the build gets a copy with the release version.
$yaml = Join-Path $desktop 'installo.release.yaml'
$pfx = Join-Path $desktop 'out\signing.pfx'
try {
    $text = Get-Content -LiteralPath (Join-Path $desktop 'installo.yaml') -Raw -Encoding UTF8
    $stamped = $text -replace '(?m)^(  version: )\S+', "`${1}$numeric"
    if ($stamped -notmatch "(?m)^  version: $([regex]::Escape($numeric))\s*$") { throw 'product.version was not found in installo.yaml.' }
    # Without a bundle there is no setup.exe to install the prerequisites of the YAML.
    $stamped = $stamped.TrimEnd() + "`nbundle:`n  enabled: true`n"
    $buildArgs = @('build', $yaml, '--output', (Join-Path $out "installo-studio-$Version-x64.msi"))
    if ($Sign) {
        [IO.File]::WriteAllBytes($pfx, [Convert]::FromBase64String($env:AUTHENTICODE_PFX_BASE64))
        $stamped += "`nsigning:`n  provider: pfxFile`n  pfxFile: out/signing.pfx`n  pfxPasswordEnv: AUTHENTICODE_PFX_PASSWORD`n  signFiles: false`n"
    } else {
        $buildArgs += '--no-sign'
    }
    [IO.File]::WriteAllText($yaml, $stamped)

    dotnet run --project (Join-Path $repo 'src\Installo.Cli') -c Release "-p:Version=$Version" -- @buildArgs
    if ($LASTEXITCODE -ne 0) { throw "installo build failed with exit code $LASTEXITCODE." }
    # The default name has spaces, which a GitHub release turns into dots.
    $setup = Get-ChildItem $out -Filter '*-setup.exe'
    if (-not $setup) { throw 'setup.exe was not built.' }
    Move-Item -LiteralPath $setup.FullName (Join-Path $out "installo-studio-$Version-x64-setup.exe") -Force
}
finally {
    Remove-Item -LiteralPath $yaml, $pfx -Force -ErrorAction SilentlyContinue
}
