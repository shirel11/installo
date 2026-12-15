# Installo

[![CI](https://github.com/shirel11/installo/actions/workflows/ci.yml/badge.svg)](https://github.com/shirel11/installo/actions/workflows/ci.yml)
[![License: Apache-2.0](https://img.shields.io/badge/license-Apache--2.0-blue.svg)](LICENSE)

**Build reliable MSI installers from a short YAML file, or draw them in a visual editor. No WiX, no XML.**

[English](README.md) | [עברית](README.he.md)

Installo is a .NET 10 tool that writes a Windows Installer package (`.msi`) directly through `msi.dll` and `cabinet.dll`. You describe the product in `installo.yaml`, by hand or in **Installo Studio**, a visual editor with a WYSIWYG designer for the installer screens. Installo makes the package correct by default, checks it with Microsoft's ICE rules, compares it with the previous release so upgrades keep working, signs it, and writes the files your IT team needs for Intune and winget.

> **Status: pre-1.0, no release yet.** The YAML format, the CLI and the diagnostics are usable and covered by tests, but details can still change. Build from source for now. See [Status](#status) and [CHANGELOG.md](CHANGELOG.md).

## What makes it different

- **A short YAML file** with a JSON Schema, instead of XML. Readable in a pull request.
- **No WiX, no DTF.** The MSI is written through the Windows APIs that ship with Windows.
- **A visual Studio** (desktop app, VS Code, Visual Studio) that edits the same YAML and keeps your comments.
- **A screen designer**: drag, drop and edit the installer pages on a canvas that looks like the real installer.
- **Correct by default.** Components, key paths, GUIDs and the major-upgrade sequence are generated. The same input gives the same identifiers.
- **Safe upgrades.** ICE validation on every build, and an Upgrade Guard that compares against the previous release.
- **Languages including right to left.** Eleven built-in installer languages, with a modern UI that mirrors for Hebrew and Arabic.

## A minimal example

`installo.yaml`:

```yaml
# yaml-language-server: $schema=https://raw.githubusercontent.com/shirel11/installo/main/schema/installo.schema.json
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

```powershell
installo build
```

You get `out\Acme Agent-1.4.0-x64.msi`, validated with ICE. `installo init` creates a commented starter file with a fresh `upgradeCode`, and `installo init --list-templates` lists templates for common app types.

## Quick start

There is no packaged release yet, so build from source (the .NET 10 SDK is required; the native parts need Visual Studio with the "Desktop development with C++" workload):

```powershell
git clone https://github.com/shirel11/installo.git
cd installo

./src/Native/CustomActions/build-native.ps1
./src/Native/EmbeddedUi/build-native.ps1
./src/Native/Bootstrapper/build-native.ps1   # only for projects with prerequisites (setup.exe)

dotnet build Installo.slnx
dotnet run --project src/Installo.Cli -- build samples/basic
```

`dotnet build` does not build native code, so run the scripts once, and again after native sources change. Without the DLLs, `installo build` reports INS3026 (modern UI), INS3028 (native actions) or INS3040 (`setup.exe`) when a project needs them. You can also point to a folder with `x86`, `x64` and `arm64` subfolders using `INSTALLO_NATIVE_CA_DIR`, `INSTALLO_EMBEDDED_UI_DIR` and `INSTALLO_BOOTSTRAPPER_DIR`.

Then follow [Getting started](docs/getting-started.md): your first installer in about 10 minutes, with Studio or with the command line. A dotnet tool package (`Installo.Cli`) is planned, but is not published yet.

## Features

**Authoring**
- YAML with a JSON Schema, line-numbered diagnostics with stable `INSxxxx` codes and "did you mean" hints.
- Installo Studio: forms for every section, the screen designer, variables, assets and translatable text keys, a Problems panel, a command palette, English and Hebrew interface.
- Templates for WPF, WinForms, WinUI 3, services, ASP.NET Core, worker, console, VSTO and C++ apps. Import from WiX, Inno Setup, Visual Studio setup projects and existing MSIs, or repackage a setup.exe.

**What gets installed**
- Files with globs and exclusions, nested optional features, shortcuts, file types, URL protocols and context menu entries, fonts and certificates, merge modules, multiple instances.
- Registry, environment variables, services (virtual accounts by default), permissions with linting, firewall rules, URL reservations, scheduled tasks, JSON and XML config edits, scripts, COM registration, IIS, SQL scripts, drivers, ETW and performance counters. Declarative, with rollback.

**Installer experience**
- Modern native UI inside the MSI (Direct2D, light and dark, per-monitor DPI, right to left) with a classic fallback, custom pages with typed fields, validation and test buttons, editable footer buttons, eleven languages, and a text-key system for your own translations.
- Prerequisites and a `setup.exe` bootstrapper: .NET, VC++, WebView2, Windows App SDK or your own installers and drivers, with detection rules and pinned hashes. Requirements that stop the install early with a clear message.

**Quality and delivery**
- ICE validation, Upgrade Guard against a baseline, an install, repair, upgrade and uninstall test in Windows Sandbox with your own assertions, `installo log` and `installo doctor`.
- Signing with a certificate store, a PFX, Azure Artifact Signing or any command, in the right order.
- Outputs: Intune package, winget manifests, IT deployment guide (Markdown and PDF), SBOM, PSADT template, answer file, ADMX, MSIX, built-in updates with a signed feed, transforms and patches for IT admins.
- CLI, MSBuild integration (`Installo.Build`, `Installo.Sdk`), a GitHub composite action, an Azure DevOps task, and a language server (`installo serve`).

### What the installer looks like

| | |
|---|---|
| ![Welcome page, English, light](docs/screenshots/welcome-en-light.png) | ![Install folder page, English, light](docs/screenshots/folder-en-light.png) |
| ![Ready to install, English, light](docs/screenshots/ready-en-light.png) | ![Progress page, English, dark](docs/screenshots/progress-en-dark.png) |
| ![Welcome page, Hebrew, light](docs/screenshots/welcome-he-light.png) | ![Finish page, Hebrew, dark](docs/screenshots/finish-he-dark.png) |
| ![Custom page with a test button, English](docs/screenshots/custom-en-dark.png) | ![Custom page, Hebrew, right to left](docs/screenshots/custom-he-dark.png) |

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
| Visual editor | Installo Studio (desktop, VS Code, Visual Studio) | Third-party tools | Yes | Yes |
| Bootstrapper for prerequisites and drivers | `setup.exe` from YAML, with a catalog of runtimes | Yes (Burn) | Yes | Limited |
| Patches (MSP), managed custom actions | Patches and transforms: yes, less proven. Managed custom actions: no | Yes | Yes | Limited |
| Maturity | Pre-1.0 | Established | Established | Established |

Choose Installo when you want a small, readable, versionable definition, safe upgrades and a CI-friendly build. Choose another tool when you need managed custom actions or a fully customizable multi-package bootstrapper today.

## Status

Pre-1.0 and not yet released. There is no NuGet package, installer or VS Code or Visual Studio extension to download.

- **Working and covered by tests:** parsing and linting, the MSI builder, ICE validation, the Upgrade Guard, signing, outputs, permissions, firewall, services and the other system changes, the modern UI, custom pages, prerequisites and `setup.exe`, the Sandbox test, `installo log`, `installo doctor`, `installo serve`, and the Studio web UI with its unit and accessibility tests.
- **Not verified by CI:** the Sandbox test and repackaging need Windows Sandbox, which hosted runners do not have. The Windows ARM64 job is optional. The VS Code and Visual Studio hosts of Studio have unit tests, but are not tested end to end in CI.
- **Not available:** managed custom actions. Transforms and patches exist but are newer and less proven than the core build.
- Details can still change before 1.0.

## Documentation

Start at the [documentation index](docs/README.md).

- [Getting started](docs/getting-started.md) and [Concepts](docs/concepts.md)
- [User guide](docs/user-guide.md) for Installo Studio, page by page (also in Hebrew)
- [YAML reference](docs/yaml-reference.md) (generated from the schema), [CLI reference](docs/cli.md), [Diagnostics](docs/diagnostics.md)
- [Cookbook](docs/cookbook.md), [Testing](docs/testing.md), [Upgrades](docs/upgrades.md), [Security](docs/security.md)
- [Architecture](docs/architecture.md) and [Contributing](CONTRIBUTING.md), [Security policy](SECURITY.md), [Code of Conduct](CODE_OF_CONDUCT.md)

## Contributing

Issues, ideas and pull requests are welcome. Read [CONTRIBUTING.md](CONTRIBUTING.md) for how to build, test and add things. Questions are welcome in [Discussions](https://github.com/shirel11/installo/discussions).

## License

Installo is licensed under the [Apache License 2.0](LICENSE). Copyright 2026 Shirel Shitrit and contributors. See [NOTICE](NOTICE) for third-party attributions.

Installo does not use, link to or depend on the WiX Toolset or any of its code. It writes MSI files with the Windows Installer API (`msi.dll`) and cabinets with `cabinet.dll` that ship with Windows, so no WiX license terms, and no Open Source Maintenance Foundation (OSMF) obligations, apply to using Installo or to the packages it produces.
