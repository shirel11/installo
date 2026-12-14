# Instances sample

One MSI that can be installed three times on the same machine: the default instance and the instances `Instance2` and `Test`.
Each extra instance is an embedded transform (`Instance2.mst`, `Test.mst`) with its own ProductCode, UpgradeCode, product name,
install folder and component GUIDs. See [docs/instances.md](../../docs/instances.md).

## Build

```powershell
installo build installo.yaml --output out\instances.msi
```

The build prints an info message (INS3195) with the install commands and each instance ProductCode. It has no warnings: the registry
key uses `[INSTANCEID]`.

## What to check (Windows Sandbox or a test VM)

1. Default instance: `msiexec /i instances.msi /l*v default.log`. Add or remove programs shows `Installo Instances Demo`;
   the files are in `C:\Program Files\Installo Samples\Installo Instances Demo`.
2. Instance 2: `msiexec /i instances.msi MSINEWINSTANCE=1 TRANSFORMS=:Instance2.mst /l*v instance2.log`.
   A second entry `Installo Instances Demo 2` appears and the default instance is untouched (no upgrade, no removal).
   The files are in `...\Installo Instances Demo 2`.
3. Test instance: `msiexec /i instances.msi MSINEWINSTANCE=1 TRANSFORMS=:Test.mst`. Files in `...\Installo Instances Demo (test) Test` (its `installDir` adds " Test" to the product name).
4. Registry: `HKLM\SOFTWARE\Installo Samples\Instances Demo\` (default), `...\Instance2` and `...\Test` each hold `InstalledBy`.
5. Product codes: take them from the INS3195 build message (or `Get-Package`), then remove only instance 2:
   `msiexec /x {Instance2 ProductCode}`. The default instance and `Test` stay installed with all their files and registry values.
6. Try the same with the default instance: `msiexec /x` its ProductCode removes only the default instance.
7. Install the default instance again, then instance 2 again, and check that the repair `msiexec /fa {ProductCode}` of one does not touch the other.

Not covered by the automatic `installo test` check: it installs the default instance only.
