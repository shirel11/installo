<#
.SYNOPSIS
  Fails when a tracked text file contains the em dash character (U+2014), which the project rules forbid.
.PARAMETER Root  Repository root. Default: the parent of the tools folder.
#>
param([string] $Root)

$ErrorActionPreference = 'Stop'
if (-not $Root) { $Root = Split-Path -Parent $PSScriptRoot }
$Root = (Resolve-Path -LiteralPath $Root).Path
$emDash = [string][char]0x2014
$skip = '^(.*[\\/])?(bin|obj|\.git|\.claude|\.vs|node_modules|TestResults|out)[\\/]'
$binary = '\.(png|jpg|jpeg|gif|ico|dll|exe|msi|cab|zip|nupkg|pdb|snk|pfx)$'

$hits = New-Object System.Collections.Generic.List[string]
foreach ($file in Get-ChildItem -LiteralPath $Root -Recurse -File | Where-Object { $_.FullName.Substring($Root.Length + 1) -notmatch $skip -and $_.Name -notmatch $binary }) {
    $text = [System.IO.File]::ReadAllText($file.FullName, [System.Text.Encoding]::UTF8)
    if ($text.Contains($emDash)) { $hits.Add($file.FullName.Substring($Root.Length + 1)) }
}

if ($hits.Count -gt 0) {
    $hits | ForEach-Object { Write-Host "em dash found in $_" }
    Write-Error "$($hits.Count) file(s) contain an em dash."
    exit 1
}
Write-Host 'No em dash characters found.'
