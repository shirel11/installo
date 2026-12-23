<#
.SYNOPSIS
  Installs the packed Installo.Cli tool into a temporary folder and checks that it carries what a build needs.
.DESCRIPTION
  Also checks that the Installo.Build and Installo.Sdk packages, when present, carry the native binaries.
  The temporary folder is removed at the end.
#>
param(
    [Parameter(Mandatory)] [string] $PackageDirectory,
    [Parameter(Mandatory)] [string] $Version
)

$ErrorActionPreference = 'Stop'
$source = (Resolve-Path -LiteralPath $PackageDirectory).Path
$temp = Join-Path ([IO.Path]::GetTempPath()) "installo-tool-$([guid]::NewGuid())"
$updaterDir = $env:INSTALLO_UPDATER_DIR
try {
    # An own package cache, so that an older package with the same version number is never picked up.
    $previousPackages = $env:NUGET_PACKAGES
    $env:NUGET_PACKAGES = Join-Path $temp 'packages'
    $env:INSTALLO_UPDATER_DIR = ''
    dotnet tool install Installo.Cli --tool-path (Join-Path $temp 'tool') --add-source $source --version $Version
    if ($LASTEXITCODE -ne 0) { throw 'dotnet tool install failed.' }

    # Run from the temporary folder: the tool must not find anything of the source tree.
    Push-Location $temp
    try { $json = & (Join-Path $temp 'tool\installo.exe') doctor --format json | Out-String }
    finally { Pop-Location }
    # doctor exits with 1 when any optional tool is missing (Windows Sandbox on a CI runner). The checks below decide.
    if ($LASTEXITCODE -notin 0, 1) { throw "installo doctor failed with exit code $LASTEXITCODE." }
    $global:LASTEXITCODE = 0 # otherwise a 'shell: pwsh' step ends with the exit code of doctor
    Write-Host $json
    $checks = ($json | ConvertFrom-Json).checks
    foreach ($id in 'embeddedUi', 'bootstrapper', 'updater') {
        $check = $checks | Where-Object id -eq $id
        if ($check.status -ne 'ok' -or -not $check.detail.StartsWith($temp, [StringComparison]::OrdinalIgnoreCase)) {
            throw "The installed tool lacks '$id': $($check.detail)"
        }
    }
    if (-not (Get-ChildItem (Join-Path $temp 'tool') -Recurse -Filter Installo.CustomActions.dll)) { throw 'The installed tool lacks Installo.CustomActions.dll.' }

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    foreach ($id in 'Installo.Build', 'Installo.Sdk') {
        $package = Join-Path $source "$id.$Version.nupkg"
        if (-not (Test-Path -LiteralPath $package)) { continue }
        $zip = [IO.Compression.ZipFile]::OpenRead($package)
        try {
            if ($zip.Entries.FullName -notcontains 'tools/host/native/x64/Installo.CustomActions.dll') { throw "$id lacks the native binaries." }
        }
        finally { $zip.Dispose() }
    }
    Write-Host 'The packed tool is complete.'
}
finally {
    $env:NUGET_PACKAGES = $previousPackages
    $env:INSTALLO_UPDATER_DIR = $updaterDir
    Remove-Item -LiteralPath $temp -Recurse -Force -ErrorAction SilentlyContinue
}
