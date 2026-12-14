# Migrating from WiX to Installo

`installo import` turns an existing installer into an `installo.yaml` you can build with `installo build`.
It never touches the source, and it always writes a report that tells you what to check.

```
installo import wix <Product.wxs | folder> [-o installo.yaml]
installo import msi <file.msi>              [-o installo.yaml]
```

Next to the YAML you get `import-report.md`. The YAML is parsed by the same parser as `installo lint` before it is written, so an import that succeeds always produces a valid project.

## Importing WiX source

Supported: WiX v3 (`http://schemas.microsoft.com/wix/2006/wi`) and v4, v5, v6 (`http://wixtoolset.org/schemas/v4/wxs`). Pass one `.wxs` file or a folder; every `.wxs` below the folder is read (`bin`, `obj`, `.git` and similar are skipped), so Fragments, ComponentGroups and DirectoryRefs in other files resolve.

### Preprocessor

`<?include?>`, `<?define?>`, `<?undef?>`, `<?ifdef?>`, `<?ifndef?>`, `<?if?>`, `<?foreach?>` and `$(var.Name)` are resolved. Conditions that cannot be evaluated take the first branch and produce a warning (INS9004). A variable that is not defined stays as written and produces INS9003: replace it in the YAML or pass it with the API option `Defines`.

### What maps to what

| WiX | Installo |
|---|---|
| Product / Package (name, manufacturer, version, UpgradeCode) | `product` |
| InstallScope, Platform / Bitness | `scope`, `platform` |
| MajorUpgrade | `upgrade` (AllowSameVersionUpgrades, AllowDowngrades) |
| Directory tree | `installDir` (the folder holding the files) and `target:` of file sets |
| Component / File | `files` (see collapsing below) |
| Shortcut | `shortcuts` (start menu, desktop, startup) |
| RegistryKey / RegistryValue | `registry` |
| Environment | `environment` (set, append, prepend) |
| ServiceInstall, ServiceControl, ServiceConfig | `services` (start type, delayed auto, account, dependencies) |
| Feature tree | `features` (flattened) |
| Property | `properties`, or the matching `product.*` field for the ARP properties |
| util:XmlFile, util:XmlConfig | `configEdits` |
| fw:FirewallException | `firewall` |
| http:UrlReservation | `urlReservations` |
| util:PermissionEx, util:Permission | `permissions` with detailed rights |
| UIRef | `ui.style` (WixUI sets become `classic`, none becomes `none`) |
| Bundle / ExePackage | `prerequisites` (catalog ids for .NET, VC++ and WebView2, otherwise a custom prerequisite) |
| Media, MediaTemplate, Compressed, InstallerVersion | ignored: Installo decides them |
| CustomAction | report only, with a suggested Installo alternative |

### Collapsing files

Installo installs a folder from one `source:` line. The importer groups the components by folder and emits a folder source when it can: when the folder exists on disk and every file in it is installed, when at most a few files must be excluded, or when no folder is available but five or more files share one. Output of `heat` with hundreds of components typically ends up as a handful of lines. Collapsed entries are listed as "Approximated" in the report because new files in that folder will be installed from now on.

### Bind paths

`$(var.MyApp.TargetDir)` and `!(bindpath.X)` are mapped to a `publish/MyApp/` style folder and reported. Edit the `source:` paths so they point at your real build output.

### Things to know

- Installo installs files under their source name, below `installDir`. Renamed files and files outside the install folder are reported.
- Custom actions are never imported. The report names each one, says when it runs, and suggests the Installo setting that usually replaces it (for example `firewall:` for `netsh advfirewall`).
- When the source has no `UpgradeCode`, a deterministic one is generated and a loud warning (INS9012) is written. Keep the old one if you have it.
- Launch conditions and searches are not supported; use `prerequisites:`.

## Importing an MSI

`installo import msi` reads the Property, Directory, Component, File, Feature, FeatureComponents, Shortcut, Registry, Environment, ServiceInstall, Upgrade, CustomAction and other tables with msi.dll, and extracts the files into an `extracted/` folder next to the YAML. Files come from embedded cabinets, cabinets next to the MSI, or the uncompressed source tree next to the MSI. The generated `files:` section points at `extracted/` (one folder per feature when the MSI has several features).

The UpgradeCode is kept. The YAML starts with a loud comment, and the report repeats it: never change it, and make `product.version` higher than the deployed version, or the new package will not upgrade installed copies.

An MSI built by Installo imports back to an equivalent project: the same UpgradeCode, version, file names and sizes, registry values, shortcuts, services and environment variables (this is covered by a round-trip test).

MSI features without an equivalent (Class, ProgId, Extension, Verb, TypeLib, Font, IniFile, CopyFile, MoveFile, LaunchCondition, MsiAssembly and others) are listed in the report with a suggestion.

## The report

`import-report.md` has three parts:

1. **Could not be mapped**: nothing was written to the YAML. Decide for each one.
2. **Approximated**: written, but not identical. Review these.
3. **Mapped cleanly**: for reference.

Each line names the WiX file and line (or MSI table and row) and, where one exists, the Installo alternative.

## Diagnostic codes

| Code | Meaning |
|---|---|
| INS9001 | Source not found |
| INS9002 | Invalid XML |
| INS9003 | Preprocessor variable not defined |
| INS9004 | Preprocessor condition could not be evaluated |
| INS9010 | Approximated |
| INS9011 | Not mapped |
| INS9012 | Value generated (for example an UpgradeCode) |
| INS9020 | MSI could not be read |
| INS9021 | File could not be extracted |
| INS9022 | UpgradeCode kept from the MSI |
| INS9030 | Generated YAML is invalid (importer bug, please report) |
| INS9040 | Nothing to import |
| INS9050 | Not an Inno Setup script or a valid .vdproj file (see [Inno Setup](migrating-from-inno.md) and [setup projects](migrating-from-vdproj.md)) |
| INS9051 | UpgradeCode taken from the Inno Setup AppId |

## After the import

1. Read `import-report.md`, top to bottom.
2. Fix the `files:` sources so they point at your build output.
3. `installo lint`, then `installo build`.
4. Install the result next to the old package on a test machine and compare.
