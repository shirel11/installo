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
- **Native custom actions** with rollback: firewall rules, URL reservations, scheduled tasks, service logon rights and JSON or XML config edits.
- **Permissions** on folders, registry keys and services: simple levels, detailed rights, raw SDDL, with lint warnings (`INS3032` to `INS3036`).
- **Signing** with certificate store, PFX file, Azure Artifact Signing or a custom command; correct signing order and an unsigned binary scan.
- **Outputs.** `.intunewin` package, winget manifests and a Markdown IT deployment guide.
- **`installo test`.** Install, upgrade, repair and uninstall in Windows Sandbox with leftover detection.
- **CLI.** `init`, `build`, `lint`, `validate`, `diff`, `outputs`, `sign`, `test`, `version`; `--format json`, `--no-color`, `--verbose`; exit codes 0, 1 and 2.
- **Docs.** Getting started, a generated YAML reference, cookbook, CLI reference, diagnostics, upgrades, security and architecture pages, in English; README also in Hebrew.
- **Project files.** Apache-2.0 license and NOTICE, contributing guide, security policy, Contributor Covenant 2.1 code of conduct, issue and pull request templates.
- **CI and release.** GitHub Actions workflows for build and test, and for tagged releases (dotnet tool, native DLLs, SBOM, guarded NuGet publish), plus a reusable `installo-build` action. Third-party actions are pinned to commit SHAs.

### Not yet available

- YAML keys for prerequisites, the setup bundle and custom wizard pages (the model exists, the parser rejects the keys).
- Patches (MSP) and a visual editor ([Installo Studio](docs/STUDIO.md) design).
