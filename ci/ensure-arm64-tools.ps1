<#
.SYNOPSIS
  Installs the Visual Studio ARM64 C++ tools when the runner image lacks them (CI and release only).
#>
$ErrorActionPreference = 'Stop'
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$component = 'Microsoft.VisualStudio.Component.VC.Tools.ARM64'
$found = & $vswhere -latest -products * -requires $component -property installationPath
if ($found) { Write-Host "ARM64 C++ tools present: $found"; exit 0 }
$vs = & $vswhere -latest -products * -property installationPath
$installer = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\setup.exe'
Write-Host "Installing $component into $vs"
$p = Start-Process -FilePath $installer -ArgumentList @('modify', '--installPath', "`"$vs`"", '--add', $component, '--quiet', '--norestart', '--noUpdateInstaller') -Wait -PassThru
if ($p.ExitCode -notin 0, 3010) { throw "Visual Studio installer failed with exit code $($p.ExitCode)" }
