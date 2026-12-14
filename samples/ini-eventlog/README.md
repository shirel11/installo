# INI edits and Event Log sources sample

Per-machine package for a Windows Sandbox or test VM. Build: `installo build installo.yaml --output out\ini-eventlog.msi`.
The build reports INS4153 (info): the custom log needs a service restart.

## Before installing

```powershell
New-Item -ItemType Directory C:\ProgramData\InstalloIniDemo | Out-Null
Set-Content C:\ProgramData\InstalloIniDemo\shared.ini "[Main]`r`nMode=slow`r`nLegacy=1`r`n[User]`r`nKeep=yes"
```

## What to check

Install: `msiexec /i ini-eventlog.msi DB_SERVER=sql01 /l*v install.log`

1. `C:\Program Files\Installo Samples\Installo Ini Demo\demo.ini` exists with `[Database]` `Server=sql01`, `Timeout=30` and `[Plugins]` `Enabled=core,extra` (tag order may vary).
2. `C:\ProgramData\InstalloIniDemo\shared.ini`: `Mode=slow` is unchanged (addLine keeps the existing value), `Legacy` is gone (remove), `[User]` `Keep=yes` is untouched.
3. Registry `HKLM\SYSTEM\CurrentControlSet\Services\EventLog\Application\InstalloIniDemo`: `EventMessageFile` (expandable, .NET `EventLogMessages.dll`), `TypesSupported=7`, `CategoryCount=2`, `CategoryMessageFile`.
4. `HKLM\SYSTEM\CurrentControlSet\Services\EventLog\InstalloIniDemoLog\InstalloIniDemo.Worker` exists with `EventMessageFile`.
5. `Write-EventLog -LogName Application -Source InstalloIniDemo -EventId 100 -Message "hello"` works and shows in Event Viewer. For the custom log, restart the Event Log service (or the machine) first, then `Write-EventLog -LogName InstalloIniDemoLog -Source InstalloIniDemo.Worker -EventId 100 -Message "hello"` and check that the log appears under Applications and Services Logs.
6. Repair (`msiexec /fa ini-eventlog.msi`): values are rewritten, `shared.ini` `Mode` is still `slow`.
7. Uninstall: both source keys are gone; `Server`, `Timeout` and the two tags are gone from `demo.ini` (the empty file may remain, so the install folder can stay); `Mode=fast` was never written, `Mode=slow` stays (removeOnUninstall is false); the `InstalloIniDemoLog` log key itself is still there (Installo never deletes a log).
8. Major upgrade (rebuild with `version: 1.0.1`, install over the old one): the INI lines are present afterwards.
