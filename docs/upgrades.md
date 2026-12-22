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

## The folder of the installed version

An upgrade installs into the folder the old version was installed in, not into the default folder, unless you say otherwise. If version 1.0 was installed to `D:\Apps\Mill` and the user runs the 1.1 MSI, the folder page proposes `D:\Apps\Mill` and a silent install (`msiexec /i app.msi /qn`) uses it too.

- **Where it comes from.** The "install location" Windows Installer keeps for the old product. Every Installo package writes it (`ARPINSTALLLOCATION`, set from `[INSTALLDIR]`), so it also works for products that are already installed today, with no extra registry value.
- **An explicit `INSTALLDIR` always wins.** `msiexec /i app.msi INSTALLDIR=E:\Mill` installs to `E:\Mill`. In the dialogs the user can still change the folder.
- **Where it runs.** The modern UI reads it when it starts and shows the old folder as the initial one. The classic dialogs and silent installs use an immediate custom action (`InstalloInheritInstallDir`, sequence 30: after `FindRelatedProducts`, before `CostInitialize`, in both the UI and the execute sequence, condition `INSTALLO_OLDER_FOUND AND NOT INSTALLDIR AND NOT Installed`). It lives in the native custom action DLL, which is embedded in every package that builds a major upgrade (about 0.5 MB). Without the DLL at build time the package still builds, with INS3264, and uses the default folder in classic dialogs and silent installs.
- **Which product.** The first older product found by `FindRelatedProducts` that has an install location. A per-machine package only follows a per-machine product: a per-user entry is written by the user and an elevated install must not trust a folder chosen that way. A per-user package follows the current user's product.
- **Not applicable** with a fixed `product.productCode` (no major upgrade is built), and when the old product has no install location (installed by another tool): the default folder is used.

## Different screens for a new install and an upgrade

A page or screen can be limited to one kind of setup with `flow: install` or `flow: upgrade`, and `INSTALLO_OLDER_FOUND` can be used in any `when` (it is not empty during an upgrade). The values of the fields of an install-only page are remembered in the registry and restored for the upgrade, so a path asked once is not asked again. See [UI blocks, Flows](ui-blocks.md#flows-a-different-path-for-a-new-install-and-an-upgrade).

## Replace only the files that changed

```yaml
upgrade:
  replace: changed   # all (default) or changed
```

With `all` (the default) the old product is removed first and the new one is installed in full, as described above. With `changed`, `RemoveExistingProducts` is scheduled after `InstallFinalize` (sequence 6601), and the package sets `REINSTALLMODE=emus` in its Property table. The new version is installed over the old one, so Windows Installer file versioning decides per file. Afterwards the old product is removed: files that the new version still owns are kept, files that no longer exist in the new version are deleted.

Component GUIDs come from the UpgradeCode, the platform and the logical path, never from the version, so the same file belongs to the same component in both versions.

What happens to each file (verified in Windows Sandbox with two builds of a sample product):

| File in the old install | Result |
|---|---|
| Versioned (exe, dll) with a higher version in the new package | Replaced |
| Versioned with the same version but different content | Replaced (this is what `REINSTALLMODE=emus` is for; without it the old file would be kept) |
| Unversioned (config, text, data) whose content changed in the package, not edited since install | Replaced |
| Unversioned that the user edited after the install | Kept, even if the package has a newer content |
| Identical file | Not meaningfully changed. Identical unversioned files are skipped by their hash. Identical versioned files may be rewritten with the same content (`emus` also replaces equal versions) |
| File only in the new package | Added |
| File only in the old package | Removed with the old product |

Not verified: a versioned file with a LOWER version in the new package. Windows Installer keeps the higher installed one.

Trade-offs and limits:

- A user-edited unversioned file stays on the old content. Use `all` if every file must be reset.
- Windows Installer treats a file as "edited by the user" when its modification time is later than its creation time. Installo writes a fixed timestamp into the cabinet, so an installed file is unedited until someone changes it. Tools that touch the files after install (for example a backup or antivirus that rewrites them) can make them count as edited.
- The old product's uninstall actions run after the new version is installed. Installo reports an error for combinations that this breaks: uninstall scripts with `duringUpgrade` (INS3262), and event tracing manifests or performance counters removed during an upgrade (INS3263).
- `allowDowngrade: true` together with `changed` is an error (INS3261): a downgrade has to replace newer files, which file versioning refuses.
- With a fixed productCode `replace` is ignored and a warning is shown (INS3260).
- `REINSTALLMODE` also applies to a repair started without its own mode. The repair button and `msiexec /f` pass their own mode.

Installo sets the property `INSTALLO_REPLACE_CHANGED=1` so that the Upgrade Guard accepts the late `RemoveExistingProducts` (INS4018 is not raised).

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

## The rule for component GUIDs

A file's component GUID comes from the UpgradeCode, the platform and the path it is installed to (install folder plus `target` plus the path below `source`). Where the file comes from on the build machine does not matter.

- Moving or renaming the `source` folder is safe as long as the installed paths stay the same.
- Changing `target`, `installDir` or a file name installs a different path, so it is a different component. In a major upgrade that is fine. With a fixed `productCode` (minor upgrade or patch) it is not allowed: the baseline component is missing (INS4143).
- A file that stays at the same installed path must keep its component GUID (INS4010), and a GUID that stays must keep its key path (INS4008) and folder (INS4009).

The Upgrade Guard checks this only when it has a baseline, so build every release with `--baseline` or `upgrade.baseline`.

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
