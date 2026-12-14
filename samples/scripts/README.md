# Scripts sample

Per-machine package for a Windows Sandbox or test VM. Build: `installo build installo.yaml --output out\scripts.msi`.
The build reports INS4160 (info): the scripts run as LocalSystem.

## What to check

Install: `msiexec /i scripts.msi DEMO_MESSAGE=hi /l*v install.log`

1. `C:\ProgramData\InstalloScriptsDemo\ran.txt` exists and starts with `hi (version 1.0.0)`.
2. The log shows the action `InstalloScript1Install` running `powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass -File ...install.ps1` (the arguments are hidden when they use a property, so the log shows only that the action ran).
3. Repair (`msiexec /fa scripts.msi`): the file is written again (new time stamp).
4. Uninstall: `C:\ProgramData\InstalloScriptsDemo` is gone (`InstalloScript2Uninstall`, run before the files are removed).
5. Major upgrade (rebuild with `version: 1.0.1`, install over the old one): the old version's uninstall script does not run (`duringUpgrade` is false), the new install script runs and the file holds `version 1.0.1`.

Automatic check: `installo test installo.yaml scripts.msi` (Windows Sandbox).
