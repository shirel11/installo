# Multiple instances

One MSI can be installed several times on the same machine, for example a production and a test copy of a service. Windows Installer
supports this with instance transforms: transforms that give the second copy a different ProductCode, installed with `MSINEWINSTANCE=1`.
Installo builds these transforms for you and embeds them in the MSI.

## YAML

```yaml
registry:
  - root: HKLM
    key: Software\Acme\Agent\[INSTANCEID]
    name: Port
    value: "8080"
    type: string

services:
  - name: AcmeAgent_[INSTANCEID]
    executable: AcmeAgent.exe

instances:
  property: INSTANCEID          # public property set by each instance transform
  list:
    - id: Instance2             # also the transform name: Instance2.mst
      productName: Acme Agent 2 # optional
      installDir: "[ProgramFiles]\\[Manufacturer]\\[ProductName]"   # optional
    - id: Test
      productName: Acme Agent (test)
```

- `property`: the public property that selects the instance. Its value is the instance id (empty in the default instance).
  Registry keys and service names can contain `[INSTANCEID]`.
- `id`: 1 to 20 letters, digits or `_`, starting with a letter. The embedded transform is named `id.mst`.
- `productName`: shown in Add or remove programs and used for the Start menu folder and for `[ProductName]` in `installDir`.
- `installDir`: same form as the top level `installDir`. It must start with the same folder and have the same number of subfolders
  (the transform renames folders; it does not add or remove them). Without it the instance uses the top level `installDir`,
  with the instance `productName` where the template says `[ProductName]`.

The default instance (installed without a transform) always exists.

## What each transform changes

| Table | Change |
| --- | --- |
| Property | New `ProductCode`, new `UpgradeCode`, `ProductName` (if set), and the instance property set to the id |
| Upgrade | Rows move to the instance's own UpgradeCode, so a major upgrade of one instance never removes another |
| Component | Every `ComponentId` is replaced by a new GUID, so instances do not share reference counts (otherwise uninstalling one would remove files and keys the other still needs) |
| Directory | Names of the install folders, and the Start menu folder when the instance has a `productName` |

All new GUIDs are UUIDv5 values derived from the product's `upgradeCode` and the instance id. They are the same in every build.
Component GUIDs and the UpgradeCode of an instance are also the same in every version, so a major upgrade works per instance.
The ProductCode changes with the version, like the one of the default instance.

The MSI stays byte-for-byte reproducible: Installo clears the timestamps that msi.dll writes into the embedded transforms.

## Install, maintain, remove

```bat
rem default instance
msiexec /i app.msi

rem instance Instance2: MSINEWINSTANCE=1 makes it a new product
msiexec /i app.msi MSINEWINSTANCE=1 TRANSFORMS=:Instance2.mst

rem repair or remove one instance: its own ProductCode, no transform needed
msiexec /fa {instance ProductCode}
msiexec /x {instance ProductCode}

rem upgrade an instance with a newer MSI: same transform, no MSINEWINSTANCE
msiexec /i app-2.0.msi TRANSFORMS=:Instance2.mst
```

The ProductCode of each instance is printed by the build (INS3195) and written to the IT deployment guide (`outputs`), together with these commands.

## Names that clash

Everything that has a fixed name is shared by all instances. Installo warns about it (INS4190 to INS4197):

- Service names: put `[INSTANCEID]` in the name.
- Registry keys: put `[INSTANCEID]` in the key path.
- Firewall rules, scheduled tasks, URL reservations, Event Log sources, IIS sites and pools, file associations, URL protocols and
  machine environment variables cannot vary per instance in the current version. Declare them only if sharing is acceptable, or build a separate package.
- Two instances in the same folder (INS3192) or with the same product name (INS3193).

## Limits

- Per-instance values are limited to the transform contents above. Files, features and most other settings are the same in every instance.
- With a fixed `product.productCode` (minor upgrade mode) the instance product codes are derived from it and do not change with the version (INS3194).
- Not verified by automated tests on a real install: the tests apply every transform to a copy of the database and compare tables. Install the sample in `samples/instances` in a Sandbox.
