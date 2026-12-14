<#
.SYNOPSIS
  Builds app\Provider.dll, the resource-only DLL with the message table of app\Provider.man.
.DESCRIPTION
  wevtutil needs a resource DLL: the manifest only describes the provider, the DLL holds the message texts.
  Run this once before `installo build`, in a "Developer PowerShell for VS" window (it needs mc.exe, rc.exe and link.exe on PATH,
  from the Windows SDK and the Visual Studio C++ tools). The DLL has no code; pass the -Machine value of the package platform.
.PARAMETER Machine  x64 (default), x86 or arm64.
#>
param([ValidateSet('x64', 'x86', 'arm64')] [string] $Machine = 'x64')

$ErrorActionPreference = 'Stop'
foreach ($tool in 'mc.exe', 'rc.exe', 'link.exe') {
    if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) {
        throw "$tool was not found. Open a Developer PowerShell for Visual Studio (Windows SDK and C++ build tools installed) and run this script again."
    }
}

$here = $PSScriptRoot
$work = Join-Path ([IO.Path]::GetTempPath()) ('installo-instrumentation-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
try {
    & mc.exe -um -h $work -r $work (Join-Path $here 'app\Provider.man')
    if ($LASTEXITCODE -ne 0) { throw 'mc.exe failed.' }
    & rc.exe /nologo /r /fo (Join-Path $work 'Provider.res') (Join-Path $work 'Provider.rc')
    if ($LASTEXITCODE -ne 0) { throw 'rc.exe failed.' }
    & link.exe /nologo /dll /noentry /machine:$Machine "/out:$(Join-Path $here 'app\Provider.dll')" (Join-Path $work 'Provider.res')
    if ($LASTEXITCODE -ne 0) { throw 'link.exe failed.' }
    Write-Host "Built $(Join-Path $here 'app\Provider.dll')"
}
finally {
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
