# Upgrades

Upgrades are where most MSI packages break in the field. Installo makes the safe choice by default and then checks your work. This page explains what it does and why.

## How a major upgrade works in Installo

Every package Installo builds is a major-upgrade package. You do not write the `Upgrade` table or schedule actions yourself.

1. **Find related products.** Early in the install (`FindRelatedProducts`), Windows Installer looks for installed products with the same `UpgradeCode`.
2. **Older versions** (from `0.0.0` up to, but not including, this version) are migrated and removed. Features the user had selected are carried over.
3. **Newer versions** are only detected. Unless `upgrade.allowDowngrade` is true, a launch condition then blocks the install with a clear message. The condition is `Installed OR ...`, so repair and uninstall of the newer product still work.
4. **`RemoveExistingProducts`** runs right after `InstallValidate` and before `InstallInitialize`. The old product is removed first in its own transaction, then the new one is installed. This is the schedule that keeps component rules simple and avoids files being deleted after the new ones were written.

Two options change the behavior:

| Key | Effect |
|---|---|
| `upgrade.allowDowngrade` | Installing an older version over a newer one is allowed. The newer product is removed like an older one. |
| `upgrade.allowSameVersionUpgrade` | Reinstalling the same version counts as an upgrade (the version range becomes inclusive). The ProductCode then also depends on the package content, so a rebuilt MSI with the same version is treated as a different product. |

## Minor upgrades and patches: fixed ProductCode

`product.productCode` decides which kind of upgrade a project builds:

| `productCode` | ProductCode | Kind of upgrade | How users get the new version |
|---|---|---|---|
| `auto` (default, or omitted) | New for every version | Major upgrade | Run the new MSI. The old product is removed and the new one installed. |
| A GUID | Same in every version | Minor upgrade or patch | `installo patch` creates an MSP, or `msiexec /i new.msi REINSTALL=ALL REINSTALLMODE=vomus` (`/fvomus`) on the installed product. Running the new MSI alone is a repair of the installed product, not an upgrade. |

With a fixed ProductCode Installo does not write the major upgrade tables (`Upgrade`, `FindRelatedProducts`, `RemoveExistingProducts`), because the product never replaces a different one. The Upgrade Guard then expects the same ProductCode (INS4004 is not raised).

Windows Installer rules for keeping a ProductCode, checked against the baseline:

- Keep the same `.msi` file name in every version (INS4142 warns).
- Do not remove components (INS4143 is an error). Use `productCode: auto` for a release that does.
- Raise the version in the first three fields.

Also needed for patches: **existing files keep their File.Sequence numbers**. Build with the previous MSI as baseline (`installo build --baseline <previous.msi>` or `upgrade.baseline`). Files that existed keep their number, new files get numbers after the highest baseline number (the cabinet stays one cabinet, in sequence order, `Media.LastSequence` is the highest number), and removed files leave gaps. Without a baseline the numbers are 1..n in the deterministic file order, so adding a file that sorts early renumbers the files after it and breaks patches. Component GUIDs come from the UpgradeCode, platform and target path, so they stay the same across versions. See [it-admins.md](it-admins.md#patches-installo-patch).

## Why the 4th version field is ignored

Windows Installer compares only the first three fields of `ProductVersion` (`major.minor.build`) when it decides about upgrades. `1.4.0.1` and `1.4.0.2` look identical to it, so an MSI that differs only in the 4th field is not an upgrade and will not be offered as one.

Installo therefore:

- Uses only the first three fields for the version ranges in the `Upgrade` table.
- Warns with INS1013 when your version has a 4th field ("this field is ignored by upgrades").
- Fails the Upgrade Guard with INS4003 when two MSIs differ only in the 4th field.

Increase the third field (the build number) for every release you want customers to receive. The limits are major and minor up to 255, build up to 65535.

## The UpgradeCode lives forever

`product.upgradeCode` is the identity of your product family. Windows finds older versions only through it. If it changes, installed copies are never upgraded and both products sit side by side (INS4001).

- Generate it once (`installo init` does), commit it, never change it.
- Use a different UpgradeCode only for a genuinely different product that must coexist.
- Do not copy a YAML file from another product without changing its UpgradeCode.

Installo derives all other identifiers from it, deterministically:

| Identifier | Derived from |
|---|---|
| ProductCode | UpgradeCode, version and platform (plus the package content when same-version upgrades are allowed) |
| PackageCode | UpgradeCode, version, platform and a hash of everything that ends up in the package |
| Component GUIDs | UpgradeCode, platform and the logical install path of the item |

Because component GUIDs are stable across versions, an upgrade knows that `bin\app.dll` in version 2 is the same component as in version 1. Same input, same MSI structure, and no GUID bookkeeping for you.

## Upgrade Guard

The Upgrade Guard compares the MSI you just built with the previous release (the baseline) and reports changes that break upgrade, repair or uninstall in the field.

```powershell
installo build --baseline releases\Acme-1.3.0-x64.msi
installo diff releases\Acme-1.3.0-x64.msi out\Acme-1.4.0-x64.msi --report upgrade.md
```

Or set `upgrade.baseline` in the YAML. A report named `<msi>.upgrade-report.md` is written next to the new MSI.

What it checks (codes in [diagnostics](diagnostics.md#ins4xxx-upgrade-guard)):

| Area | Problems it catches |
|---|---|
| Identity | UpgradeCode changed (INS4001), version not higher in the first three fields (INS4002), only the 4th field changed (INS4003), same ProductCode or PackageCode although content changed (INS4004, INS4005) |
| Platform and scope | Platform changed (INS4006), install scope changed (INS4007) |
| Components | A component GUID got a different key path or directory (INS4008, INS4009), the same file moved to a component with another GUID (INS4010), one GUID shared by two components (INS4011) |
| Files | A file version went down (INS4012), a versioned file changed without a new version (INS4013) |
| Layout | Default install folder changed (INS4014), a feature or service was removed or renamed (INS4015, INS4016) |
| Upgrade sequence | `RemoveExistingProducts` missing or scheduled after `InstallFinalize` (INS4017, INS4018) |

Errors fail the build; warnings are advice. Every message says why the change matters and how to fix it. If the baseline cannot be read or is not found, the build fails with INS4099.

### Why these rules

- **Component rules.** Windows Installer tracks installed files by component GUID. If a GUID points to a different key path or folder in the next version, files can be orphaned, left behind on uninstall or removed on upgrade.
- **File versioning.** For versioned files, Windows Installer keeps the higher version. A lower version, or a changed file with an unchanged version, silently keeps the old file on the customer machine.
- **Same ProductCode.** Two different MSIs that share a ProductCode make Windows treat the second as a repair of the first.

## Proving it: the Sandbox test

The guard checks the package tables. To prove the upgrade end to end, run the lifecycle in a clean Windows Sandbox:

```powershell
installo test --baseline releases\Acme-1.3.0-x64.msi
```

It installs the baseline, upgrades to the new MSI, repairs it, uninstalls it, and lists anything left behind. See the [CLI reference](cli.md#installo-test).

## Checklist for each release

1. Raise the version (third field at least).
2. Keep the UpgradeCode.
3. Keep file names and install folders stable, or accept the INS4xxx warnings consciously.
4. Build with the previous release as baseline.
5. Run `installo test --baseline ...` before you publish.
6. Archive the released MSI for the next baseline.
