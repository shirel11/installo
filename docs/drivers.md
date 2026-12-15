# Drivers

The `drivers:` section installs device driver packages with `pnputil`. Per-machine packages only (INS1089).

```yaml
files:
  - source: drv/            # device.inf, device.sys, device.cat

drivers:
  - inf: device.inf
  - inf: tools\other.inf
    feature: Tools
```

| Field | Meaning |
|---|---|
| `inf` | Required. A `.inf` file relative to the install folder (INS1088). The file, its `.sys` and its `.cat` must be part of `files` (INS3075). |
| `feature` | Optional feature id: the driver is added with the feature and removed when the feature is removed. |

## What happens

| Step | Action |
|---|---|
| Install and repair | `pnputil /add-driver "<inf>" /install` (deferred, LocalSystem). The published name Windows gives the package (`oem12.inf`) is stored in `HKLM\SOFTWARE\Installo\Drivers\{UpgradeCode}`, one value per inf. |
| Failed install | The rollback action removes the driver again. It runs only for a fresh install, so a failed repair keeps a driver that was there before. |
| Uninstall | `pnputil /delete-driver oemNN.inf /uninstall`, then the registry value is deleted. |
| Major upgrade | The old version does not remove the driver; the new version adds its package again and deletes the previous published package when the name changed. |

The actions are a JScript custom action stored in the MSI (Binary table `InstalloDriverScript`), because it must read the pnputil output to learn the published name. Sequence slots: install 5801 to 5849 (at most 12 drivers, INS3077), uninstall 2001 to 2099.

## Limits

- The driver must be signed for the target Windows. A driver still used by a device when the product is removed stays on the computer (INS3078).
- Exit code 3010 (restart required) counts as success; the restart is not requested.
- An x86 package on 64-bit Windows uses the 64-bit `pnputil` through `Sysnative`.
