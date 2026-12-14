# Instrumentation sample

Per-machine package for a Windows Sandbox or test VM. It registers the ETW provider `Installo-Instrumentation-Demo`
(`{6F1C3E7A-2B84-4D95-A3C1-8E5B0D7F9A42}`, one event) with `wevtutil.exe`.

## Build

`wevtutil` needs a resource DLL with the message texts, and a DLL is not kept in the repository. Build it once from the manifest,
in a Developer PowerShell for Visual Studio (it needs `mc.exe`, `rc.exe` and `link.exe`):

```powershell
.\build-resources.ps1
installo build installo.yaml --output out\instrumentation.msi
```

The script writes `app\Provider.dll` (no code, only the message table that `mc.exe` generates from `Provider.man`).
Without that file the build stops with INS3181 (`resourceFile` is not among the installed files) or, if you remove `resourceFile`
from the YAML, the registration would depend on the paths written in the manifest (INS4180, info).
Do not point `resourceFile` at a system DLL such as `advapi32.dll` to avoid the build step: that is not tested and not a real resource file of your provider.

## What to check

Install: `msiexec /i instrumentation.msi /l*v install.log`

1. The log shows `InstalloEtw1Install` running `wevtutil.exe im ... /rf:... /mf:...`.
2. `wevtutil gp Installo-Instrumentation-Demo` prints the provider; `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\WINEVT\Publishers\{6F1C3E7A-2B84-4D95-A3C1-8E5B0D7F9A42}` exists and its `ResourceFileName` is `C:\Program Files\Installo Samples\Installo Instrumentation Demo\Provider.dll`.
3. Uninstall: `InstalloEtw1Uninstall` runs `wevtutil.exe um`, before the files are removed. The publisher key and the provider are gone.
4. Failed install: make the install fail after the registration (for example a custom action that returns an error) and check that `InstalloEtw1InstallRollback` removed the provider again.

Automatic check: `installo test installo.yaml instrumentation.msi` (Windows Sandbox).
