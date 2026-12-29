# Installo

[![CI](https://github.com/shirel11/installo/actions/workflows/ci.yml/badge.svg)](https://github.com/shirel11/installo/actions/workflows/ci.yml)
[![License: Apache-2.0](https://img.shields.io/badge/license-Apache--2.0-blue.svg)](LICENSE)

**Build reliable MSI installers from a short YAML file, or design them in a visual editor. No WiX, no XML.**

[English](README.md) | [עברית](README.he.md)

Installo is an open-source tool for Windows installers. You describe your product in `installo.yaml`, by hand or in **Installo Studio**, and Installo writes the `.msi` directly through `msi.dll` and `cabinet.dll`, the libraries that ship with Windows. It makes the package correct by default, validates it with Microsoft's ICE rules, checks that upgrades from your last release still work, signs it, and produces what IT teams need for Intune and winget.

![Installo Studio: the flow board shows every installer screen, the paths between them and the work done while setup installs](docs/images/studio/board-en.png)

> **Status: pre-1.0.** The YAML format, the CLI and the diagnostics are usable and covered by tests, but details can still change. Download it from [Releases](https://github.com/shirel11/installo/releases). See [Status](#status) and [CHANGELOG.md](CHANGELOG.md).

## Why Installo

MSI is the format IT departments trust, but authoring it usually means WiX XML, GUID bookkeeping and upgrade rules learned the hard way. Installo keeps the MSI and removes the ceremony:

- **One readable file.** A short YAML with a JSON Schema, clean in a pull request, instead of XML.
- **No WiX, no DTF.** The MSI is written through the Windows Installer API itself.
- **Correct by default.** Components, key paths, GUIDs and the major upgrade are generated, the same way for the same input.
- **Safe releases.** ICE validation on every build, and an Upgrade Guard that compares each build with the previous release.
- **A visual editor that writes the same YAML**, keeping your comments and key order.

## Key features

| Area | What you get |
|---|---|
| **Authoring** | YAML with a JSON Schema, line-numbered `INSxxxx` diagnostics with "did you mean" hints, variables, assets and translatable texts, profiles per environment, templates for common app types, import from WiX, Inno Setup, Visual Studio setup projects and MSI, and repackaging of any `setup.exe`. |
| **Installo Studio** | A desktop app, a VS Code extension and a Visual Studio extension. Forms for every section, a WYSIWYG screen designer, a **flow board** for the path through the screens, Problems panel with quick fixes, command palette, English and Hebrew interface. |
| **What gets installed** | Files with globs and exclusions, optional features, shortcuts, file types, URL protocols and context menus, services, registry, environment, firewall, URL reservations, scheduled tasks, permissions, config file edits, scripts, custom actions (native or C#), drivers, COM, IIS, SQL, fonts, certificates, ETW and performance counters, merge modules, multiple instances. All declarative, with rollback. |
| **Installer experience** | A modern native UI inside the MSI (light and dark, per-monitor DPI, right to left, eleven languages) with a classic fallback. Custom pages with typed fields and validation, rules on screens, footer buttons, different screens for a new install and an upgrade. |
| **Checks and install steps** | Checks that stop a wrong choice before anything changes (folder contains, free space, port, address, script), and steps that copy a folder the user chose, create folders, write files, run programs or close an app, removed again on uninstall. |
| **Prerequisites** | A `setup.exe` bootstrapper that installs .NET, VC++, WebView2, the Windows App SDK or your own installers first, with detection rules and pinned hashes, and chains your own MSIs, patches and installers in order with one Apps & Features entry, upgrade and rollback. System requirements with clear messages. |
| **Quality** | ICE validation, Upgrade Guard, a trial of the real installer window (`installo try`), install, upgrade, repair and uninstall in Windows Sandbox with your own assertions (`installo test`), install log analysis and `installo doctor`. |
| **Delivery** | Signing in the right order (certificate store, PFX, Azure Artifact Signing, custom command), Intune package, winget manifests, IT deployment guide, SBOM, PSADT, answer file, ADMX, MSIX, built-in updates with a signed feed, transforms and patches (from the CLI or defined in YAML), merge module (`.msm`) output. CLI, MSBuild SDK, GitHub Action, Azure DevOps task. |

## A minimal example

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

You get `out\Acme Agent-1.4.0-x64.msi`, validated with ICE, plus a deployment guide, an Intune package and winget manifests. `installo init` writes a commented starter file with a fresh `upgradeCode`; `installo init --list-templates` lists the templates.

## Quick start

The easiest start is the Installo Studio `setup.exe` from [Releases](https://github.com/shirel11/installo/releases). The files are not code signed, so Windows SmartScreen may warn.

To build from source, you need the .NET 10 SDK, and Visual Studio with the "Desktop development with C++" workload for the native parts.

```powershell
git clone https://github.com/shirel11/installo.git
cd installo

./src/Native/CustomActions/build-native.ps1
./src/Native/EmbeddedUi/build-native.ps1
./src/Native/Bootstrapper/build-native.ps1   # only for projects with prerequisites (setup.exe)

dotnet build Installo.slnx
```

**Command line:**

```powershell
dotnet run --project src/Installo.Cli -- build samples/basic
```

For your own app, `installo init --template wpf` (or another template) writes a starter `installo.yaml` next to your publish folder.

**Installo Studio:** start the desktop app (`src/hosts/desktop`), or open `installo.yaml` in VS Code with **Open with Installo Studio**. To look around without building the hosts, run the web UI with a demo project:

```powershell
cd src/studio-web
npm ci
npm run dev    # then open http://localhost:5173/?demo=1
```

Without the native DLLs, `installo build` reports `INS3026` (modern UI), `INS3028` (native actions) or `INS3040` (`setup.exe`) when a project needs them. The full walkthrough is in [Getting started](docs/getting-started.md).

## Installo Studio

| | |
|---|---|
| ![The screen designer: toolbox, the installer window on the canvas, and the screen properties](docs/images/studio/designer-en.png) | ![Install steps: checks before setup starts and a copy step, on a timeline](docs/images/studio/steps-en.png) |
| ![The Files page with the install folder as the user gets it](docs/images/studio/files-en.png) | ![Build results with the output files and the Sandbox test](docs/images/studio/results-en.png) |

### What the installer looks like

| | |
|---|---|
| ![Welcome page, English, light](docs/screenshots/welcome-en-light.png) | ![Progress page, English, dark](docs/screenshots/progress-en-dark.png) |
| ![Custom page with a test button, English](docs/screenshots/custom-en-dark.png) | ![Custom page, Hebrew, right to left](docs/screenshots/custom-he-dark.png) |

## Documentation

Start at the [documentation index](docs/README.md).

| Read | For |
|---|---|
| [Getting started](docs/getting-started.md) | Your first installer in about 10 minutes |
| [User guide](docs/user-guide.md) ([עברית](docs/he/user-guide.md)) | Every task in Studio and in the YAML |
| [YAML reference](docs/yaml-reference.md), [CLI reference](docs/cli.md), [Diagnostics](docs/diagnostics.md) | The complete reference |
| [Installer screens](docs/ui-blocks.md), [Checks and steps](docs/steps.md), [Upgrades](docs/upgrades.md) | The main feature guides |
| [Cookbook](docs/cookbook.md), [Testing](docs/testing.md), [Security](docs/security.md) | Recipes, testing and signing |

## Requirements

| For | You need |
|---|---|
| Running Installo | Windows 10 or Windows Server 2016 or later, .NET 10 runtime |
| Packages it builds | Windows 10 / Server 2016 or later, x64 or ARM64 (x86 optional) |
| ICE validation and signing | Windows SDK (`darice.cub`, `signtool.exe`); Installo finds them, or set `INSTALLO_DARICE_CUB` and `INSTALLO_SIGNTOOL` |
| `installo test` | Windows Pro or Enterprise with Windows Sandbox enabled |

## How it compares

A short, factual overview; check the vendors for current details.

| | Installo | WiX Toolset | Advanced Installer | VS Installer Projects |
|---|---|---|---|---|
| Authoring | YAML with JSON Schema | XML | GUI project | GUI in Visual Studio |
| License | Apache-2.0 | Open source, maintenance fee request for commercial use | Commercial, free edition | Free extension |
| ICE validation on every build | Yes | Separate step | See vendor | Separate step |
| Upgrade safety checks | Upgrade Guard | Manual | See vendor | Manual |
| Modern UI without code | Yes | Custom work | Themes | Basic dialogs |
| Sandbox lifecycle test | `installo test` | Manual | Manual | Manual |
| Managed custom actions | Yes, C# out of process (.NET 8+) | Yes | Yes | Limited |
| Maturity | Pre-1.0 | Established | Established | Established |

Choose Installo for a small, readable, versionable definition, safe upgrades and a CI-friendly build. Choose another tool when you need a long track record today, or a bootstrapper with a fully custom user interface.

## Status

Pre-1.0. [Releases](https://github.com/shirel11/installo/releases) carry the Studio installer, the VS Code and Visual Studio extensions and the NuGet packages as files. They are not code signed, and nothing is on nuget.org yet.

- **Working and covered by tests:** parsing and linting, the MSI builder, ICE validation, the Upgrade Guard, signing, outputs, system changes, the modern UI, custom pages, checks and steps, prerequisites and `setup.exe`, the Sandbox test, `installo log`, `installo doctor`, `installo serve`, and the Studio web UI with unit and accessibility tests.
- **Not verified by CI:** the Sandbox test and repackaging need Windows Sandbox, which hosted runners do not have. The VS Code and Visual Studio hosts have unit tests but no end-to-end tests in CI.
- **Newer and less proven than the core build:** custom actions, bundle chains, merge module output, YAML patches and transforms, native driver install, and the deeper MSIX, IIS, SQL, firewall and config edit options. C# custom actions, config edits and firewall rules passed an install, repair and uninstall run in Windows Sandbox. Drivers, MSIX, IIS, SQL and bundle chains are covered by unit tests but not yet installed on a real machine.

## Contributing

Issues, ideas and pull requests are welcome. Read [CONTRIBUTING.md](CONTRIBUTING.md) for how to build, test and add features, and ask questions in [Discussions](https://github.com/shirel11/installo/discussions). See also the [Code of Conduct](CODE_OF_CONDUCT.md) and the [security policy](SECURITY.md).

## License

Installo is licensed under the [Apache License 2.0](LICENSE). Copyright 2026 Shirel Shitrit and contributors. See [NOTICE](NOTICE) for third-party attributions.

Installo does not use, link to or depend on the WiX Toolset or any of its code. It writes MSI files with the Windows Installer API (`msi.dll`) and cabinets with `cabinet.dll`, which ship with Windows, so no WiX license terms and no Open Source Maintenance Foundation obligations apply to Installo or to the packages it produces.
