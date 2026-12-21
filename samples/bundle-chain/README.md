# Bundle chain sample

One `setup.exe` that installs three packages in order: **Contoso Agent** (an MSI with a property), **Contoso Suite** (this project) and **Contoso Tools** (an MSI installed only with `TOOLS=1`, not vital). The files are placeholder text files. Use a Windows Sandbox or a test VM: the install is per machine.

How bundles work: [docs/bundles.md](../../docs/bundles.md).

## Build

The two companion MSIs are Installo projects too. Build them first, then the suite (it writes the setup.exe next to its MSI):

```powershell
installo build agent\installo.yaml --output agent\out\ContosoAgent.msi
installo build tools\installo.yaml --output tools\out\ContosoTools.msi
installo build installo.yaml --output out\ContosoSuite.msi
```

The native setup.exe must be built once (`src\Native\Bootstrapper\build-native.ps1`).

## What to check

1. `"out\Contoso Suite-1.0.0-x64-setup.exe" /passive /log setup.log`: progress shows "Installing Contoso Agent", then the suite. Tools is skipped (`package tools: skipped, its condition does not hold` in the log).
2. Apps & Features lists **Contoso Suite 1.0.0** once. Contoso Agent is installed (`HKLM\Software\Contoso Samples\Agent` value `Mode` = `server`) but has no entry of its own.
3. Run it again with `TOOLS=1`: only Contoso Tools is installed (the rest is detected).
4. `setup.exe /layout C:\layout` writes the three MSIs next to a copy of setup.exe.
5. Upgrade: raise `version` to 1.1.0 in `installo.yaml`, build, run the new setup.exe. Apps & Features shows only 1.1.0. Running the 1.0.0 setup.exe now stops with exit code 1638 (a newer version is installed).
6. Uninstall **Contoso Suite** in Apps & Features (or `setup.exe /uninstall`): Tools, the suite and the agent are removed in that order, and the entry is gone.
7. Rollback: on a clean machine, give Tools `vital: true` and `properties: { FAIL_TOOLS: 1 }`, build, and run setup.exe with `TOOLS=1`. Tools fails on purpose (its launch condition, exit code 1603), so the suite and the agent that this run installed are removed again, newest first, and nothing is left in Apps & Features.
