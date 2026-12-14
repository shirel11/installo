# Migrating from a Visual Studio setup project (.vdproj) to Installo

```
installo import vdproj <Setup.vdproj | folder> [-o installo.yaml]
```

Reads the text format of Visual Studio Installer Projects (the `"DeployProject"` file) and writes `installo.yaml` and `import-report.md`. It is a best-effort import: it never touches the project, and the report tells you what to check. The YAML is parsed by the same parser as `installo lint` before it is written.

The importer is written from the observable file format and uses no Microsoft code. `.vdproj` files are not versioned or documented by Microsoft, so unusual files may report more than they map; please send them as examples.

## What maps to what

| .vdproj | Installo |
|---|---|
| `ProductName`, `Manufacturer`, `ProductVersion` | `product.name`, `product.manufacturer`, `product.version` |
| `UpgradeCode` | `product.upgradeCode`, kept as it is, with a loud comment and the warning INS9022. When missing, a deterministic code is generated (INS9012) |
| `ProductCode` | ignored (reported): Installo derives it from the UpgradeCode and the version |
| `InstallAllUsers` | `scope`: TRUE becomes `perMachine`, FALSE becomes `dual` (the user chooses) |
| `TargetPlatform` | `platform` (0 is `x86`, 1 is `x64`, 2 Itanium becomes `x64` with a note) |
| `RemovePreviousVersions`, `DetectNewerInstalledVersion` | upgrade behaviour (a FALSE `DetectNewerInstalledVersion` becomes `upgrade.allowDowngrade`) |
| `ARPHELPLINK`, `ARPURLINFOABOUT`, `Description` | `helpUrl`, `supportUrl`, `description` |
| Application Folder `DefaultLocation` (`[ProgramFilesFolder][Manufacturer]\[ProductName]`) | `installDir` (`[ProgramFiles]\[Manufacturer]\[ProductName]`) |
| Folder tree below the Application Folder | `target:` of file sets |
| `File` entries (`SourcePath`, `Folder`) | `files` (one file set per file; paths relative to the YAML) |
| `ProjectOutput` (Primary output: group `Built`, also `Content`, `Satellites`) | a `publish/` file set plus a note, see below |
| User's Programs Menu, User's Desktop folders | shortcut locations `startMenu` and `desktop` |
| `Shortcut` | `shortcuts` (the target must be a file installed in the Application Folder) |
| `Registry` tree (HKLM, HKCU, HKCR, HKU) | `registry` (`[TARGETDIR]` becomes `[INSTALLDIR]`) |
| `CustomAction` | report only, with the phase (install, commit, rollback, uninstall) |
| `BootstrapperPackage` | `prerequisites` (catalog ids for .NET 5+ runtimes and the VC++ runtime) |
| `LaunchCondition`, `MergeModule`, `FileType` | report only, with the Installo section to use |
| `UserInterface` dialogs | ignored: Installo uses `ui.style` |

### Primary output

A setup project does not contain the files of a project output: Visual Studio resolves them at build time. The importer writes the file set `source: publish/` (once per target folder) and reports it as approximated. Run `dotnet publish -o publish` (or your own build) next to `installo.yaml`, or edit `source:` to point at your publish folder. Output groups other than Built, Content and Satellites (Symbols, Source, Documentation) are reported and not imported.

### Registry value types

The importer reads `ValueTypes` (or `DataType`) of a registry value as 1 string, 2 binary (hex bytes), 3 DWORD. Other values are written as strings and listed as approximated.

### Prerequisites

Bootstrapper packages are matched by name against the Installo prerequisite catalog (for example `Microsoft.NetCore.DesktopRuntime.8.0.x64` becomes `dotnet-desktop-8`). .NET Framework packages and launch conditions are not in the catalog and are reported: .NET Framework 4.8 ships with Windows 10 and later.

### Custom actions

Custom actions are never imported. Each is listed with its phase, arguments and whether it is an installer class (`System.Configuration.Install`). Installer classes cannot run in Installo; move the work into a script (`scripts:`) or into the first start of your application.

## The UpgradeCode

The UpgradeCode of the project is kept. Never change it, or installed copies will not be upgraded. Make sure `product.version` is higher than the deployed version. If the project has no usable UpgradeCode, a generated one is written with a loud comment: replace it if an MSI of the product was ever released.

## Things to do after the import

1. Read `import-report.md`, "Could not be mapped" first.
2. Point `files` at your publish folder.
3. Run `installo lint`, then `installo build`.

## Diagnostic codes

INS9001 (project not found), INS9010 (approximated), INS9011 (not mapped), INS9012 (value generated), INS9022 (UpgradeCode kept), INS9030 (generated YAML invalid), INS9040 (nothing to import), INS9050 (not a valid .vdproj file).
