# Changelog

All notable changes to Installo are documented here. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the project aims to follow [Semantic Versioning](https://semver.org/) from 1.0. Before 1.0, minor versions can contain breaking changes.

## [Unreleased]

First public development state of Installo. Pre-1.0: the YAML format (`schemaVersion: 1`), the CLI and the diagnostic codes are in place but can still change.

### Added

- **Authoring.** MSI packages from `installo.yaml` with a JSON Schema (`schema/installo.schema.json`): product identity, files and globs, features, shortcuts, registry values, environment variables, services, properties, upgrade settings.
- **Direct MSI writing.** Tables through `msi.dll` and cabinets through `cabinet.dll`, without WiX. Deterministic GUIDs (UUIDv5) and identifiers, correct components and key paths, always-on major upgrade.
- **Parsing diagnostics.** Line numbered messages with stable `INS1xxx` codes and "did you mean" suggestions.
- **ICE validation** on every build (`darice.cub`), also as `installo validate`.
- **Upgrade Guard** (`--baseline`, `upgrade.baseline`, `installo diff`) with `INS4xxx` codes and a Markdown report.
- **Modern installer UI** (native Direct2D Embedded UI, light and dark, per-monitor DPI, right-to-left) with classic dialogs as fallback, English and Hebrew strings, a logo, a license page and "launch after install".
- **Shell integration.** `fileAssociations` (ProgId, extensions, icon, extra verbs, Open with candidates and Default apps capabilities without touching the user's choice), `protocols` (`acme://`) and classic `contextMenu` entries for file types, folders and all files, written as Registry rows in the scope's hive (`INS1070` to `INS1076`, `INS3110` to `INS3113`).
- **Native custom actions** with rollback: firewall rules, URL reservations, scheduled tasks, service logon rights and JSON or XML config edits.
- **Permissions** on folders, registry keys and services: simple levels, detailed rights, raw SDDL, with lint warnings (`INS3032` to `INS3036`).
- **Signing** with certificate store, PFX file, Azure Artifact Signing or a custom command; correct signing order and an unsigned binary scan.
- **Outputs.** `.intunewin` package, winget manifests and a Markdown IT deployment guide.
- **SBOM, PSADT and answer file.** `outputs.sbom` writes a deterministic CycloneDX 1.5 and/or SPDX 2.3 JSON (product, installed files with SHA-256 and version, prerequisites, NuGet libraries from `.deps.json`). `outputs.psadt` writes a PSAppDeployToolkit v4 template. `outputs.answers` writes a documented answer file with every public property plus a script that passes it to msiexec. Codes `INS6301` to `INS6320`.
- **`installo test`.** Install, upgrade, repair and uninstall in Windows Sandbox with leftover detection. The logs folder holds the msiexec log of each step, `script.log` (a transcript of the test script) and `results.json`.
- **Custom wizard pages.** `pages:` in YAML: typed fields (text, password, number, port, path, choice, checkbox, url, email), `when` conditions on pages and fields, validation (`required`, `pattern`, `min`, `max`) and test buttons (`test-sql`, `test-port`, `test-http`, `test-path`). Every field is a public property; password fields are hidden properties. The modern UI supports everything, the classic dialogs support fields, conditions and required fields only. Codes `INS1050` to `INS1062` and `INS3050` to `INS3055`.
- **Prerequisites and `setup.exe`.** `prerequisites:` and `bundle:` in YAML build a native bootstrapper next to the MSI. A catalog of .NET runtimes, ASP.NET Core, VC++ 2015-2022, WebView2 and the Windows App SDK, custom prerequisites (an embedded `source`, or a `url` with a mandatory `sha256`) and drivers (installed with `pnputil`). Detection rules `registry`, `file`, `msiProduct`, `service` and `driver`, combined with `all` or `any`. Post-install verification (exit code 20701, or a warning with `verifyAfterReboot`), `/quiet /passive /norestart /log /layout`, online or `bundle.offline`. Protections: SHA-256 pins or signer checks, a protected work folder, https only, DLL loading limited to System32. Codes `INS1040` to `INS1045` and `INS3040` to `INS3064`. See [security](docs/security.md#setupexe-bootstrapper).
- **`installo log` and `installo doctor`.** Analyze a verbose msiexec log (failing action, likely cause, fix, files in use, slowest actions; secrets masked) and check an installed product (cached MSI, broken components, duplicate UpgradeCode, Add/Remove Programs entry, pending restart). Codes `INS8001` to `INS8004` and `INS8101` to `INS8109`.
- **`installo serve`.** A language server (diagnostics, hover, completion, document symbols) and the `installo/*` automation methods (`model`, `build`, `validate`, `diff`, `test`, `preview`) over JSON-RPC with LSP framing. See `src/Installo.Server/PROTOCOL.md`.
- **CLI.** `init`, `build`, `lint`, `validate`, `diff`, `outputs`, `sign`, `test`, `log`, `doctor`, `serve`, `version`; `--format json`, `--no-color`, `--verbose`; exit codes 0, 1 and 2.
- **Scripts.** `scripts:` runs an installed `.ps1`, `.exe`, `.cmd` or `.bat` file during install, uninstall or repair as a deferred custom action (LocalSystem by default). Uninstall scripts are skipped during a major upgrade unless `duringUpgrade: true`. Codes `INS1120` to `INS1124`, `INS3160` to `INS3162` and `INS4160` to `INS4162`. See [Scripts](docs/scripts.md).
- **COM registration.** `com:` registers COM classes (`InprocServer32` or `LocalServer32`, ProgIds, .NET classes through `mscoree.dll`), type libraries and interfaces as plain Registry rows in the component of the server file (no SelfReg table, no `regsvr32`): `HKCR` for per-machine, `HKCU\Software\Classes` for per-user packages. Codes `INS1140` to `INS1148`, `INS3170` to `INS3171` and `INS4170` to `INS4171`. See [COM registration](docs/com.md).
- **Instrumentation.** `instrumentation:` registers ETW manifests (`wevtutil im` and `um`) and performance counter manifests (`lodctr /m` and `unlodctr /m`) as deferred LocalSystem custom actions with rollback actions for install and uninstall, sequenced in their own ranges (6010 to 6099, 1910 to 1999). Codes `INS1150` to `INS1152`, `INS3180` to `INS3183` and `INS4180` to `INS4182`. See [Instrumentation](docs/instrumentation.md).
- **Merge modules.** A `mergeModules:` section merges `.msm` files into the package without `mergemod.dll`: directories, components (added to the chosen feature), files (re-packed into the package cabinet with new `File.Sequence` numbers), registry, custom actions and the `Module*Sequence` tables are merged, and conflicting rows are errors. Configurable modules are refused. Codes `INS1170` to `INS1173`, `INS3200` to `INS3209` and `INS4200` to `INS4202`. See [Merge modules](docs/merge-modules.md).
- **Docs.** Getting started, a generated YAML reference, cookbook (including prerequisites, drivers, custom pages and troubleshooting recipes), CLI reference, diagnostics (every code has an anchor, for example `#ins1023`), upgrades, security and architecture pages, in English; README also in Hebrew. The YAML reference generator now documents inline objects such as `bundle` and custom prerequisites.
- **Project files.** Apache-2.0 license and NOTICE, contributing guide, security policy, Contributor Covenant 2.1 code of conduct, issue and pull request templates.
- **CI and release.** GitHub Actions workflows for build and test, and for tagged releases (dotnet tool, native DLLs, SBOM, guarded NuGet publish), plus a reusable `installo-build` action. Third-party actions are pinned to commit SHAs.

### Not yet available

- Patches (MSP) and a visual editor ([Installo Studio](docs/STUDIO.md) design).
