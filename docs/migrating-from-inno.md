# Migrating from Inno Setup to Installo

```
installo import inno <script.iss | folder> [-o installo.yaml]
```

Reads one Inno Setup script and writes `installo.yaml` and `import-report.md` next to it (or where `-o` points). It is a best-effort import: it never touches the script, and the report tells you what to check. The YAML is parsed by the same parser as `installo lint` before it is written. Pascal Script (`[Code]`) is never converted.

The importer is written from the public Inno Setup documentation and uses no Inno Setup code.

## What maps to what

| Inno Setup | Installo |
|---|---|
| `[Setup]` AppName, AppVersion, AppPublisher | `product.name`, `product.version`, `product.manufacturer` (a short version such as `1.0` is written as `1.0.0`) |
| `AppId` | `product.upgradeCode` when it is a GUID (`{{GUID}` in the script means `{GUID}`). Otherwise a deterministic code is generated and a loud warning is written |
| `AppSupportURL`, `AppPublisherURL`, `AppComments`, `LicenseFile`, `SetupIconFile` | `supportUrl`, `helpUrl`, `description`, `license`, `icon` |
| `DefaultDirName` | `installDir` (see the constants table) |
| `PrivilegesRequired` | `scope`: `admin` and `poweruser` become `perMachine`, `lowest` becomes `perUser`; `PrivilegesRequiredOverridesAllowed=dialog` becomes `dual` |
| `ArchitecturesInstallIn64BitMode` | `platform`: `x64`, `x64os`, `x64compatible` become `x64`, `arm64` alone becomes `arm64`, empty becomes `x86` |
| `[Files]` | `files` (Source wildcards, `DestDir: {app}\sub` becomes `target: sub`, `recursesubdirs`, `Excludes`) |
| `[Components]`, `[Tasks]` | `features` (approximated, see below) |
| `[Icons]` | `shortcuts` (`{group}` is the start menu, `{autodesktop}` the desktop, `{autostartup}` the startup folder) |
| `[Registry]` | `registry` (string, expandsz, dword, qword, multisz, binary) |
| `[Run]` with `postinstall` | `ui.launchAfterInstall` (the first installed `.exe` without parameters) |
| `[Run]` without `postinstall`, `[UninstallRun]` | `scripts` with `when: install` or `when: uninstall`, always with a warning |
| `[UninstallDelete]`, `[InstallDelete]`, `[Dirs]`, `[INI]`, `[Languages]`, `[Messages]`, `[CustomMessages]` | report only |
| `[Code]` | report only: the routines found are listed |
| `[Types]`, output and look settings (OutputBaseFilename, Compression, WizardStyle, ...) | ignored: Installo decides them |

### Features from components and tasks

Every `[Components]` and `[Tasks]` entry becomes a feature (the id is the entry name made safe). `Flags: fixed` becomes `required: true`, `Flags: unchecked` becomes `default: false`. `[Files]` and `[Registry]` entries that name a component or task get `feature:`. When some entries have no component, a `Main` feature (or `Core` if `main` is already a component) is added first. These are approximations: Inno component trees and setup types are flattened, and a shortcut or script cannot belong to a feature, so a shortcut of a task is always created.

### Constants

| Inno constant | Installo |
|---|---|
| `{app}` | the install folder (`installDir`); in `target:` it is the empty path, in arguments and registry data it becomes `[INSTALLDIR]` |
| `{autopf}`, `{pf}`, `{commonpf}` | `[ProgramFiles]` (follows `platform`; per-user installs use the user's Programs folder) |
| `{pf32}`, `{commonpf32}` | `[ProgramFilesFolder]` |
| `{pf64}`, `{commonpf64}` | `[ProgramFiles64Folder]` |
| `{userpf}` | `[LocalAppDataFolder]\Programs` |
| `{localappdata}` | `[LocalAppDataFolder]` |
| `{userappdata}`, `{autoappdata}` | `[AppDataFolder]` |
| `{commonappdata}` | `[CommonAppDataFolder]` |
| `{cf}`, `{commoncf}`, `{cf32}` | `[CommonFilesFolder]` |
| `{cf64}`, `{commoncf64}` | `[CommonFiles64Folder]` |
| `{group}`, `{autoprograms}`, `{commonprograms}`, `{userprograms}` | shortcut location `startMenu` |
| `{autodesktop}`, `{commondesktop}`, `{userdesktop}` | shortcut location `desktop` |
| `{autostartup}`, `{commonstartup}`, `{userstartup}` | shortcut location `startup` |
| `{src}` | the script folder (the prefix is dropped) |
| `{uninstallexe}` | no shortcut: Add or remove programs already offers uninstall |
| Any other constant (`{sys}`, `{win}`, `{tmp}`, `{sd}`, `{cm:...}`, `{code:...}`, ...) | not mapped; the report says where it was used |

If the folder part of `DefaultDirName` equals AppName or AppPublisher it is written as `[ProductName]` or `[Manufacturer]`.

### Files

`Source: "dist\*"` with `recursesubdirs` becomes the folder source `dist/`. A wildcard such as `docs\*.pdf` stays a glob (`docs/**/*.pdf` with `recursesubdirs`). `Excludes` become `exclude` globs. Paths are rewritten relative to the folder of the generated YAML. The following are reported and not imported: files installed outside `{app}`, `external` and `dontcopy` files, `gacinstall`, `deleteafterinstall`, sources with constants, and `DestName` renames (Installo installs files under their source name). `regserver`, `regtypelib`, `sharedfile`, `uninsneveruninstall` and `onlyifdoesntexist` are approximated.

### Run entries

A `[Run]` entry that runs an installed `.exe`, `.cmd`, `.bat` or `.ps1` becomes a `scripts:` entry (a deferred custom action running as LocalSystem unless `runasoriginaluser`). Each one is listed as approximated: ordering, `nowait`, `shellexec` and `Check:` conditions are not carried over. Entries that run something outside the install folder (`{sys}\cmd.exe`, `{tmp}\setup.exe`) are reported and not imported.

## Preprocessor

Supported: `#define Name "value"` or `#define Name value` (plain values only), `#undef`, `#ifdef`, `#ifndef`, `#else`, `#endif`, and `{#Name}` substitution (also in later `#define` values). `#if` and `#elif` are not evaluated: the first branch is taken and a warning (INS9004) is written. `#include`, `#pragma`, `#emit`, `#expr`, `#sub`, and `#define` values that are expressions or function calls are reported and skipped. A `{#Name}` that is not defined stays as written and produces INS9003. You can pass defines with the API option `Defines`.

## The UpgradeCode

When `AppId` is a GUID it becomes the `upgradeCode`, with a loud comment at the top of the YAML and the warning INS9051. Two things to know:

- If you already shipped an MSI of this product, put its real UpgradeCode into the YAML. It must never change.
- Inno Setup and Windows Installer register uninstall information differently, so copies installed by the Inno installer are not upgraded by the MSI. Plan for an uninstall of the old version (for example a one-time script or a documented step).

Without a GUID AppId, a deterministic code is generated from the publisher and the name, and the warning INS9012 says so.

## Things to do after the import

1. Read `import-report.md`, "Could not be mapped" first. Rewrite what `[Code]` did with `prerequisites`, `scripts`, `pages` or `configEdits`.
2. Check `files`: source paths come from the script and must point at your build output.
3. Run `installo lint`, then `installo build`.

## Diagnostic codes

INS9001 (script not found), INS9003 (preprocessor variable not defined), INS9004 (directive not supported), INS9010 (approximated), INS9011 (not mapped), INS9012 (value generated), INS9030 (generated YAML invalid), INS9040 (nothing to import), INS9050 (not an Inno Setup script), INS9051 (UpgradeCode taken from AppId).
