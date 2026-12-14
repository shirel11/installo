# Installo

Build reliable MSI packages from a short YAML file. No WiX, no XML, no custom build farm.

[English](README.md) | [׳¢׳‘׳¨׳™׳×](README.he.md)

> **Status: pre-1.0.** The YAML format, the CLI and the diagnostics are usable today and covered by tests, but details can still change before 1.0. See [CHANGELOG.md](CHANGELOG.md) and the [status section](#status).

Installo is a .NET 10 command line tool that writes a Windows Installer package (`.msi`) directly through `msi.dll` and `cabinet.dll`. You describe the product in `installo.yaml`. Installo makes the package correct by default, checks it with Microsoft's ICE rules, compares it with the previous release so upgrades keep working, signs it, and writes the files your IT team needs for Intune and winget.

## 30-second example

`installo.yaml`:

```yaml
# yaml-language-server: $schema=https://raw.githubusercontent.com/installo/installo/main/schema/installo.schema.json
schemaVersion: 1

product:
  name: Acme Agent
  manufacturer: Acme Ltd
  version: 1.4.0
  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93   # generated once, never changes

files:
  - source: publish/
    exclude: ["*.pdb"]

shortcuts:
  - name: Acme Agent
    target: AcmeAgent.exe
    location: startMenu
```

Build:

```powershell
installo build
```

You get `out\Acme Agent-1.4.0-x64.msi`, validated with ICE. Run `installo init` to create a commented starter file with a fresh `upgradeCode`.

## Key features

- **Correct by default.** Components, keypaths, GUIDs and the major-upgrade sequence are generated for you. Identifiers are deterministic: the same input gives the same MSI structure and the same GUIDs.
- **ICE validation built in.** Every build runs Microsoft's ICE checks (`darice.cub`) on the result. Errors fail the build.
- **Upgrade Guard.** Give it the previous release as a baseline and it reports changes that break upgrade, repair or uninstall in the field (changed UpgradeCode, moved components, lower file versions, a missing `RemoveExistingProducts`). See [upgrades](docs/upgrades.md).
- **Modern installer UI.** An embedded native UI (Direct2D, light and dark, per-monitor DPI, right-to-left layout) inside the MSI itself. No wrapper EXE. It falls back to classic dialogs when it cannot load. Silent installs behave the same either way.
- **Permissions with linting.** Grant simple levels or detailed rights on folders, registry keys and services, or write raw SDDL. Dangerous grants (Everyone full control, writable Program Files) produce warnings. See [security](docs/security.md).
- **Firewall, services, URL reservations, scheduled tasks, config edits.** Declarative, with rollback, implemented in a small native custom action DLL.
- **Services.** Virtual accounts (`NT SERVICE\Name`) are the recommended default; delayed start and service rights are supported.
- **Intune and winget outputs.** A `.intunewin` package, winget manifests and a Markdown IT deployment guide after every build.
- **Signing.** Certificate store, PFX file, Azure Artifact Signing or any command. Files inside the package are signed before packaging, then the MSI, then hashes are computed.
- **Custom wizard pages.** A `pages:` section adds typed fields (text, password, number, port, path, choice, checkbox, url, email), conditions, validation and test buttons (SQL connection, port, HTTP, folder) to the installer. Every field is a public property, so silent installs set it on the command line. See the [cookbook](docs/cookbook.md#custom-pages-with-a-sql-test-button).
- **Prerequisites and `setup.exe`.** List `.NET`, `VC++`, WebView2 or the Windows App SDK by id, or add your own installers and drivers with detection rules. Installo builds a small native `setup.exe` that detects what is missing, installs it, verifies it afterwards (exit code 20701 when it is not there), then runs the MSI. Downloads are pinned by SHA-256 or checked by signer. See the [cookbook](docs/cookbook.md#prerequisites-net-and-vc) and [security](docs/security.md#setupexe-bootstrapper).
- **Sandbox lifecycle test.** `installo test` installs, upgrades, repairs and uninstalls the MSI in a throwaway Windows Sandbox and reports anything left behind. It keeps the msiexec log of each step, a script transcript and `results.json`. An `expect:` list adds your own assertions (file version, registry value, service running, a program or localhost URL answering, a listening port) that are checked inside the Sandbox. See [testing](docs/testing.md).
- **Sandbox lifecycle test.** `installo test` installs, upgrades, repairs and uninstalls the MSI in a throwaway Windows Sandbox and reports anything left behind. It keeps the msiexec log of each step, a script transcript and `results.json`.
- **IIS hosting.** An `iis:` section creates application pools and sites, or adds an application or virtual directory below an existing site, for ASP.NET Core and classic sites (per-machine only). Only what the package created is removed on uninstall. See [IIS hosting](docs/iis.md).
- **Scripts.** A `scripts:` section runs an installed PowerShell script or program during install, uninstall or repair, as LocalSystem or the installing user. See [Scripts](docs/scripts.md).
- **COM registration.** A `com:` section registers COM classes, type libraries and interfaces as Registry rows that install and uninstall with the server file. No `regsvr32`. See [COM registration](docs/com.md).
- **Instrumentation.** An `instrumentation:` section registers ETW manifests and performance counters with `wevtutil` and `lodctr`, with rollback. See [Instrumentation](docs/instrumentation.md).
- **SQL scripts.** A `sql:` section runs SQL Server scripts (split at `GO` lines, embedded in the MSI) through ODBC at install, repair and uninstall, with Windows or SQL authentication; the password is only ever a hidden property. The server must be reachable during the install. See [SQL scripts](docs/sql.md).
- **Built-in updates.** An `updates:` section installs a small updater that reads a signed JSON feed over https and runs the new MSI as a major upgrade, after checking the feed signature, the SHA-256 and the Authenticode signature. `installo feed` creates and signs the feed. No server is needed. See [Built-in updates](docs/updates.md).
- **Merge modules.** A `mergeModules:` section merges `.msm` files into the package (components, files, registry, custom actions and sequences) without `mergemod.dll`. See [Merge modules](docs/merge-modules.md).
- **Multiple instances.** [`instances:`](docs/instances.md) embeds one instance transform per instance (own ProductCode, UpgradeCode, product name, install folder and component GUIDs), installed with `MSINEWINSTANCE=1 TRANSFORMS=:id.mst`.
- **Troubleshooting.** `installo log` turns a verbose `msiexec` log into the failing action, the likely cause and a fix, and `installo doctor` checks a product that is already installed (cached MSI, broken components, duplicate versions). See the [cookbook](docs/cookbook.md#troubleshoot-a-failed-install-with-installo-log).
- **Editor support.** `installo serve` is a language server (diagnostics, hover, completion) and automation server for editors and for [Installo Studio](docs/STUDIO.md). The protocol is documented in [`src/Installo.Server/PROTOCOL.md`](src/Installo.Server/PROTOCOL.md).
- **Fonts and certificates.** Install `.ttf`, `.otf` and `.ttc` fonts, and add `.cer` or `.pfx` certificates to Windows certificate stores, with removal on uninstall only for what the package added. A PFX password is given at install time, never stored. See the [cookbook](docs/cookbook.md#fonts-and-certificates) and [security](docs/security.md#certificates-and-pfx-files).
- **MSIX.** `outputs.msix` also writes an `.msix` (Desktop Bridge, full trust) next to the MSI, with the manifest, logos, file associations and protocols, packed with `makeappx.exe` and signed like the MSI. What an MSIX cannot do is reported. See [MSIX](docs/msix.md).
- **Clear diagnostics.** Every message has a stable `INSxxxx` code, a file and line, and an explanation. See [diagnostics](docs/diagnostics.md).

### What the installer looks like

| | |
|---|---|
| ![Welcome page, English, light](docs/screenshots/welcome-en-light.png) | ![Install folder page, English, light](docs/screenshots/folder-en-light.png) |
| ![Ready to install, English, light](docs/screenshots/ready-en-light.png) | ![Progress page, English, dark](docs/screenshots/progress-en-dark.png) |
| ![Welcome page, Hebrew, light](docs/screenshots/welcome-he-light.png) | ![Finish page, Hebrew, dark](docs/screenshots/finish-he-dark.png) |
| ![Custom page with a test button, English](docs/screenshots/custom-en-dark.png) | ![Custom page, Hebrew, right to left](docs/screenshots/custom-he-dark.png) |

## Install

### As a .NET tool

Once the first version is published to NuGet:

```powershell
dotnet tool install -g Installo.Cli
installo version
```

Until then, or to try the latest code, build from source.

### Build from source

Requirements: the .NET 10 SDK. For the native parts you also need Visual Studio with the "Desktop development with C++" workload (MSBuild toolset v145).

```powershell
git clone https://github.com/installo/installo.git
cd installo

# Native custom actions and the modern UI (x86, x64 and ARM64 when its tools are installed)
./src/Native/CustomActions/build-native.ps1
./src/Native/EmbeddedUi/build-native.ps1
./src/Native/Bootstrapper/build-native.ps1   # only for projects with prerequisites (setup.exe)

dotnet build Installo.slnx
dotnet test Installo.slnx

dotnet run --project src/Installo.Cli -- build samples/basic
```

`dotnet build` does not build native code, so run the `build-native.ps1` scripts once and again after you change native sources. Without the DLLs, `installo build` reports INS3026 (modern UI), INS3028 (native actions) or INS3040 (the `setup.exe` bootstrapper) when a project needs them. You can also point to a folder with `x86`, `x64` and `arm64` subfolders using `INSTALLO_NATIVE_CA_DIR`, `INSTALLO_EMBEDDED_UI_DIR` and `INSTALLO_BOOTSTRAPPER_DIR`.

## Requirements

| For | You need |
|---|---|
| Running Installo | Windows 10 or Windows Server 2016 or later, .NET 10 runtime |
| Packages it builds | Install on Windows 10 / Server 2016 or later, x64 or ARM64 (x86 optional) |
| ICE validation and signing | Windows SDK (`darice.cub` and `signtool.exe`). Installo finds them, or use `INSTALLO_DARICE_CUB` and `INSTALLO_SIGNTOOL` |
| Building the native parts | Visual Studio C++ tools (and the ARM64 component for ARM64) |
| Prerequisite downloads in `setup.exe` | Internet access when it runs, unless `bundle.offline` embeds them or you use `setup.exe /layout` |
| `installo test` | Windows Pro or Enterprise with Windows Sandbox enabled |

## How it compares

A factual overview. Each tool has strengths that Installo does not have yet, and prices and terms change, so check the vendors for current details.

| | Installo | WiX Toolset | Advanced Installer | Visual Studio Installer Projects |
|---|---|---|---|---|
| Authoring | YAML with JSON Schema | XML (`.wxs`) | GUI project file | GUI in Visual Studio |
| Output | MSI | MSI, bundles (Burn), patches | MSI, EXE, MSIX and more | MSI, setup.exe |
| License | Apache-2.0, free | Open source, with an Open Source Maintenance Fee request for commercial use | Commercial, with a free edition | Free Visual Studio extension |
| Command line and CI | Yes, single tool | Yes | Yes | Needs Visual Studio on the build machine |
| ICE validation | Built in on every build | Run separately | See vendor docs | Run separately |
| Upgrade safety checks | Upgrade Guard against a baseline | Manual | See vendor docs | Manual |
| Modern UI without code | Embedded native UI, light and dark | Custom UI work required | Themes and dialog editor | Basic dialogs |
| Intune and winget files | Generated | Manual | See vendor docs | Manual |
| Sandbox lifecycle test | `installo test` | Manual | Manual | Manual |
| Visual editor | Planned | Third-party tools | Yes | Yes |
| Bootstrapper for prerequisites and drivers | `setup.exe` from YAML, with a catalog of runtimes | Yes (Burn) | Yes | Limited |
| Patches (MSP), managed custom actions | Not yet | Yes | Yes | Limited |
| Maturity | Pre-1.0 | Established | Established | Established |

Choose Installo when you want a small, readable, versionable definition, safe upgrades and a CI-friendly build. Choose another tool when you need patches, a fully customizable multi-package bootstrapper or a visual designer today.

## Status

Pre-1.0. Working today: parsing and linting, the MSI builder, ICE validation, the Upgrade Guard, signing, the Intune, winget and guide outputs, permissions, firewall, URL reservations, scheduled tasks, config edits, the modern UI, custom wizard pages, prerequisites and the `setup.exe` bundle (including drivers), the Windows Sandbox test, `installo log`, `installo doctor` and `installo serve`.

Not available yet: patches (MSP) and the visual editor ([Installo Studio](docs/STUDIO.md), design notes in Hebrew).

## Documentation

- [Getting started](docs/getting-started.md)
- [YAML reference](docs/yaml-reference.md) (generated from the schema)
- [Cookbook](docs/cookbook.md): recipes for common packages
- [Testing](docs/testing.md): the Sandbox test and `expect` assertions
- [Repackage](docs/repackage.md): turn a setup.exe into a project with `installo repackage`
- [CLI reference](docs/cli.md): commands, options, exit codes
- [Diagnostics](docs/diagnostics.md): every `INS` code
- [Upgrades](docs/upgrades.md)
- [Security](docs/security.md)
- [Architecture](docs/architecture.md)
- [Contributing](CONTRIBUTING.md), [Security policy](SECURITY.md), [Code of Conduct](CODE_OF_CONDUCT.md)

## License

Installo is licensed under the [Apache License 2.0](LICENSE). Copyright 2026 Shirel Shitrit and contributors. See [NOTICE](NOTICE) for third-party attributions.

Installo does not use, link to or depend on the WiX Toolset or any of its code. It writes MSI files with the Windows Installer API (`msi.dll`) and cabinets with `cabinet.dll` that ship with Windows, so no WiX license terms, and no Open Source Maintenance Foundation (OSMF) obligations, apply to using Installo or to the packages it produces.
