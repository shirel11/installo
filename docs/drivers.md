# Drivers

The `drivers:` section adds device driver packages to the Windows Driver Store and installs them on matching devices. Per-machine packages only (INS1089).

```yaml
files:
  - source: drv/            # device.inf, device.sys, device.cat

drivers:
  - inf: device.inf
  - inf: tools\other.inf
    feature: Tools
    force: true
  - inf: usb\dongle.inf
    stageOnly: true          # used when the device is plugged in
```

| Field | Meaning |
|---|---|
| `inf` | Required. A `.inf` file relative to the install folder (INS1088). The file, its `.sys` and its `.cat` must be part of `files` (INS3075). |
| `feature` | Optional feature id: the driver is added with the feature and removed when the feature is removed. Without it the driver follows its `.inf` file. |
| `force` | Install on matching devices even when the package is not a better match than their current driver (`DIIRFLAG_FORCE_INF`). |
| `stageOnly` | Only add the package to the Driver Store. Windows installs it when a matching device is connected. Not together with `force` (INS1300). |

## What happens

The work is done by the native custom action DLL (`driver.cpp`), like firewall rules and URL reservations: an immediate scheduler, a rollback action and a deferred action that runs as LocalSystem after `InstallServices` and before `StartServices`. There is no limit on the number of drivers.

| Step | Action |
|---|---|
| Install and repair | `DiInstallDriver` adds the package and installs it on matching devices (`SetupCopyOEMInf` only stages it with `stageOnly`). The published name Windows gives the package (`oem12.inf`) is stored in `HKLM\SOFTWARE\Installo\Drivers\{UpgradeCode}`, one value per inf, with the SHA-256 of that file. A package that was already in the Driver Store before the product is remembered as `kept:oem12.inf`. |
| Restart | When Windows reports that a restart is needed, the install asks for one at the end (`MsiSetMode REBOOTATEND`, exit code 3010). |
| Failed install | The rollback action removes the package again when this install added it. A package that was there before stays. |
| Uninstall | `DiUninstallDriver` removes the package from the devices and from the Driver Store, then the registry value is deleted. A package that was there before the product stays, and so does one that is not the file the product added any more (somebody deleted ours and Windows gave its name to another package). |
| Major upgrade | The old version does not remove the driver; the new version adds its package and removes the previous published package when the name changed. |

An x86 package on 64-bit Windows cannot call the driver functions from the 32-bit installer process, so it runs the 64-bit `pnputil` (through `Sysnative`) instead. `force` is ignored there.

## Limits

- When two products install the same driver package, the first one owns it: uninstalling that one removes the driver, also when the second product still needs it. A driver installed by an older Installo build counts as added by the product.
- The driver must be signed for the target Windows. A driver still used by a device when the product is removed stays on the computer (INS3078).
- A rollback does not bring back a driver removed by a failed uninstall, and removing the package of a previous version is not undone either.
- The native custom action DLL must be built (`src\Native\CustomActions\build-native.ps1`).
- MSIX packages cannot contain drivers (INS6450).
