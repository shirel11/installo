# Explain an MSI

`installo explain <msi>` tells you what an MSI will do to a machine, in plain language, without installing it. It works on any MSI, not only ones Installo built. Add `--format json` for scripts.

```
installo explain Acme.msi
```

## What the report says

| Part | Meaning |
|---|---|
| Product, Manufacturer, ProductCode, UpgradeCode | Identity of the product and its upgrade family. |
| Installs for | Per-machine (`ALLUSERS=1`, needs admin), per-user (no `ALLUSERS` property: per-user even when started elevated: Windows Installer registers the product for that user only), or either (`ALLUSERS=2`; with `MSIINSTALLPERUSER=1` it is per-user by default). |
| Platform | x86, x64 or arm64, from the Template summary property. |
| Install to | The install folder, with standard folders in brackets such as `[ProgramFiles64Folder]`. |
| Contents | Number of files and components and the total file size. |
| Features | Each feature with its component count; "disabled" means install level 0. |
| Shortcuts | Name and place (Start menu, Desktop, Startup). |
| Services | Installed services with start type and account, and services the package starts, stops or deletes. |
| Registry, Environment | Registry values counted per hive (`HKMU` follows the install scope) and environment variable changes. |
| Custom actions | Grouped by risk, see below. |
| Launch conditions | Conditions that block the install, with their message. |
| Upgrade behavior | What the Upgrade table removes, and what it only detects (usually to block a downgrade). |
| Restart | `ScheduleReboot` or `ForceReboot` in the install sequence, or a `REBOOT` default. |
| Signed | Whether the MSI carries a digital signature. The signature is not verified. Use `signtool verify` for that. |
| Properties | Public (upper case) properties from the Property table that you can pass to `msiexec`. Names that look secret are shown as `********`. |
| Silent install and uninstall | A suggested `msiexec` command line for each. |

## Custom action risk

| Risk | Meaning |
|---|---|
| High | A program, script or DLL that runs deferred without impersonation, so it runs as SYSTEM. Read these first. |
| Medium | A program, script or DLL that runs as the installing user (immediate, or deferred with impersonation). |
| Low | Only sets a property or directory, or shows an error. |

Actions whose code is stored inside the MSI (the Binary table) are marked "embedded binary". An action that is not in the install sequence may still be started from a dialog or another action.

## JSON

`--format json` prints one object with the same parts, for example `ProductName`, `Scope`, `Platform`, `InstallFolder`, `Features`, `FileCount`, `TotalSizeBytes`, `ServicesInstalled`, `Registry.ByRoot`, `CustomActions` (each with `Risk`, `Timing`, `RunsAs`), `Upgrades`, `Signature.Signed`, `PublicProperties`, `SilentInstall`, `SilentUninstall` and `Diagnostics` (INS8201 to INS8203, see [diagnostics](diagnostics.md)). Enums are written as names.
