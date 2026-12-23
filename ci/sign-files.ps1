<#
.SYNOPSIS
  Authenticode signs files with the PFX held in environment variables (release only).
.DESCRIPTION
  Reads AUTHENTICODE_PFX_BASE64 (the .pfx file, base64 encoded) and AUTHENTICODE_PFX_PASSWORD. The PFX is written
  to a temporary file only while signtool runs.
#>
param([Parameter(Mandatory)] [string[]] $Path)

$ErrorActionPreference = 'Stop'
if (-not $env:AUTHENTICODE_PFX_BASE64) { throw 'AUTHENTICODE_PFX_BASE64 is not set.' }

$signtool = Get-ChildItem (Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin\*\x64\signtool.exe') -ErrorAction SilentlyContinue |
    Sort-Object { [version] $_.Directory.Parent.Name } | Select-Object -Last 1 -ExpandProperty FullName
if (-not $signtool) { throw 'signtool.exe was not found in the Windows SDK.' }

$pfx = Join-Path ([IO.Path]::GetTempPath()) "$([guid]::NewGuid()).pfx"
try {
    [IO.File]::WriteAllBytes($pfx, [Convert]::FromBase64String($env:AUTHENTICODE_PFX_BASE64))
    & $signtool sign /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 /f $pfx /p $env:AUTHENTICODE_PFX_PASSWORD @Path
    if ($LASTEXITCODE -ne 0) { throw "signtool failed with exit code $LASTEXITCODE." }
}
finally {
    Remove-Item -LiteralPath $pfx -Force -ErrorAction SilentlyContinue
}
