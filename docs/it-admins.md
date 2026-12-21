# Transforms and patches for IT admins

Two commands cover the usual IT needs after a package is built: customizing it for one site without rebuilding (a transform, `.mst`) and updating machines that already have it (a patch, `.msp`). Both use the Windows Installer APIs (`msi.dll`) directly. Nothing is installed.

## Transforms: `installo transform`

```powershell
installo transform Acme-1.4.0-x64.msi -o site.mst `
    --set LICENSEKEY=ABCD-1234 --set SERVERURL=https://corp.example/api `
    --set ARPNOREMOVE=1 --disable-feature Samples
msiexec /i Acme-1.4.0-x64.msi TRANSFORMS=site.mst /qn
```

| Option | Meaning |
|---|---|
| `--set PROP=value` | Set a public property (repeat as needed). An empty value removes the property. |
| `--disable-feature F` | Set the feature's install level to 0 so it is not installed. |
| `--from edited.msi` | Diff a hand-edited copy of the package (for example from Orca) against the original. `--set` and `--disable-feature` are applied on top of it. |
| `--applies-to` | Which products the transform accepts: `exact` (default: same language, ProductCode, UpgradeCode and version), `family` (same language and UpgradeCode, any version) or `any`. |
| `--no-ice` | Skip the ICE check of the transformed package. |

Rules checked when the transform is created:

- Property names must be public (upper case only). `ProductName` is rejected (INS6101), `PRODUCTNAME` is accepted.
- A property used by a custom action must be listed in `SecureCustomProperties`, otherwise elevated installs ignore it (INS6102, warning). In an Installo project, every property under `properties:` is added to it.
- A property the package does not define gets a warning (INS6103): a typo is the usual cause.

Windows Installer enforces the `--applies-to` rules when the transform is used in an install (`TRANSFORMS=`), not when it is applied by tools, so a wrong-product transform fails at install time.

After writing the transform, Installo applies it to a temporary copy and runs ICE on the result.

### See what a transform does

```powershell
installo transform show site.mst --msi Acme-1.4.0-x64.msi
```

prints the validation settings and one line per changed row (table, key, column, current value, new value). `--format json` prints the same as JSON.

Transforms work with packages that use the embedded modern UI: the UI payload lives in the package and is untouched by a property transform.

### Transforms in the YAML

Transforms you ship with every release can live in the YAML. `installo build` (or `installo transform installo.yaml`) writes one `<name>.mst` per entry next to the MSI and checks it like the command does:

```yaml
transforms:
  - name: corp
    appliesTo: family              # exact (default), family or any
    properties:
      ARPNOREPAIR: "1"
    features:
      Docs: off                    # off, on, or an install level 0..32767
    registry:
      set:
        - { root: HKLM, key: 'Software\Acme\App', name: Server, value: 'https://corp.example' }
      remove:
        - { root: HKLM, key: 'Software\Acme\App', name: Telemetry }
    shortcuts:
      remove: [Acme App]
    files:
      disable: ['bin\helper.exe']  # path below INSTALLDIR, or a unique file name
```

- `registry.set` changes a value the MSI already writes, or adds it in a new component of the first feature.
- `registry.remove`, `shortcuts.remove` and `files.disable` must name something in the MSI (INS6150, INS6151, INS6152).
- `files.disable` turns off the component of the file (condition `0`); other files of that component are not installed either (INS6153).

## Patches: `installo patch`

```powershell
installo patch --baseline releases\Acme-1.4.0-x64.msi --target out\Acme-1.4.1-x64.msi `
    -o releases\Acme-1.4.1.msp
installo patch show releases\Acme-1.4.1.msp
```

The result is a cumulative minor-upgrade patch for the baseline's ProductCode. Install it with `msiexec /p Acme-1.4.1.msp /qn` (or `REINSTALL=ALL REINSTALLMODE=omus` on the installed product).

### Setting up a project for patches

A patch updates an installed product in place, so the baseline and the target must share one ProductCode, and existing files must keep their File.Sequence numbers. In the YAML:

```yaml
product:
  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
  productCode: 1B2C3D4E-5F60-4718-8293-A4B5C6D7E8F9   # fixed: minor upgrade / patch mode
```

Build every version with the previous MSI as baseline (`installo build --baseline releases\Acme-1.4.0-x64.msi`, or `upgrade.baseline`) and with the same output file name (`-o`). Installo then keeps the sequence numbers of existing files and numbers new files after the highest one, so the patch can be created. See [upgrades.md](upgrades.md#minor-upgrades-and-patches-fixed-productcode).

### `--align-product-code` for older projects

If the project still uses `productCode: auto` (a new ProductCode per version), the two builds differ and you get INS6201. `--align-product-code` rewrites the ProductCode of a temporary copy of the target to the baseline's before creating the patch. The files you built are not changed. Prefer the fixed `productCode` above; the flag stays for projects that were released as major upgrades.

### Checks before the patch is created

Like the Upgrade Guard, but for patching. All are errors:

| Check | Code |
|---|---|
| Same ProductCode (fixed `product.productCode`, or `--align-product-code`), UpgradeCode and platform | INS6201, 6202, 6209 |
| Version increased in the first three fields | INS6203 |
| No component removed | INS6204 |
| No component key path changed | INS6205 |
| No file moved between components | INS6206 |
| New files have a file sequence after all baseline files, existing files keep theirs | INS6207, 6208 |

Note on sequences: Installo numbers files in path order. A new file that sorts before existing ones (for example `aaa.txt` next to `readme.txt`) renumbers every file after it, and the patch check reports it (INS6207 and INS6208). A new file that sorts after all existing paths is fine. This is a property of the builder today; the guard reports it instead of the builder changing.

### How the patch is built: PatchWiz

Patches are created with `UiCreatePatchPackageEx` from **PatchWiz.dll**, driven by a generated patch creation database (`.pcp`). PatchWiz is not part of Windows. It ships with the Windows SDK:

1. Install the Windows SDK (any 10.0.x) and select the component **MSI Tools** (it installs Orca, MsiVal2 and PatchWiz).
2. Installo finds `C:\Program Files (x86)\Windows Kits\10\bin\<version>\<arch>\PatchWiz.dll` for the architecture of the running process (newest SDK first).
3. Or set `INSTALLO_PATCHWIZ` (or pass `--patchwiz <path>`) to the full path of a `PatchWiz.dll` that matches the process architecture.

If it is missing you get INS6210 with these steps.

PatchWiz needs uncompressed images, so Installo extracts the baseline and target to temporary administrative images (`msiexec /a` equivalent: files are copied, nothing is installed or registered), builds the patch from them and deletes them.

### Offline validation

Unless `--no-validate` is given, Installo applies the patch to a fresh administrative image of the baseline (under the temp folder) and compares every file with an administrative image of the target (SHA-256). Differences are INS6221. This checks the patch contents; it does not install anything on the machine.

### Patches in the YAML

A `patch:` section builds the `.msp` together with the new MSI (`installo build`, or `installo patch installo.yaml`):

```yaml
patch:
  baselines:                         # relative to the YAML file
    - releases/Acme-1.4.0-x64.msi
    - releases/Acme-1.4.1-x64.msi
  output: out/Acme-1.4.2.msp         # default: next to the MSI, .msp
  family: AcmeUpdates                # default InstalloPatch
  sequence: 1.4.2                    # default: product version
  supersede: true                    # replaces earlier patches of the family
  classification: Hotfix             # Update, Hotfix, Security Update, Critical Update, Service Pack, Update Rollup
  alignProductCode: false
  displayName: Acme 1.4.2
```

One patch targets every baseline (one `TargetImages` row each), so machines on 1.4.0 and on 1.4.1 take the same `.msp`. Each baseline gets the checks above. With `alignProductCode`, all baselines must share one ProductCode (INS6250). On the command line, repeat `--baseline` and use `--family`, `--sequence` and `--no-supersede` for the same result.

### `installo patch show`

Prints title, manufacturer, patch code, classification, whether it can be removed, the target ProductCodes and the sequencing rows (family, sequence, whether it supersedes earlier patches).

## Limits

- Registry, shortcut and file edits are in YAML transforms only; for other table changes, edit a copy with Orca and use `--from`.
- Patches are cumulative: create a patch from the released versions to the newest build, not chains.
- The patch targets the ProductCodes of the baselines you list; it does not apply to other versions.
