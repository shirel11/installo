# Contributing to Installo

Thanks for helping. Installo is an Apache-2.0 project. By contributing you agree that your contribution is licensed under the same license. Please read the [Code of Conduct](CODE_OF_CONDUCT.md) first.

## Ways to help

- Report a bug or ask for a feature with an [issue](https://github.com/shirel11/installo/issues/new/choose). For a bug, include `installo version`, your minimal `installo.yaml` and the output of the failing command with `--verbose`. For installation problems attach a Windows Installer log (`msiexec /i Your.msi /l*v install.log`).
- Report a security problem privately, see [SECURITY.md](SECURITY.md). Do not open a public issue.
- Improve the docs. Small fixes are welcome as direct pull requests.
- For larger changes, open an issue first so we can agree on the approach.

## Project layout

A short map. The full version, with the pipeline, is in [docs/architecture.md](docs/architecture.md), and the documentation index is [docs/README.md](docs/README.md).

| Path | Contents |
|---|---|
| `src/Installo.Core` | The library: parsing, model, build, validation, signing, outputs, import |
| `src/Installo.Cli` | The `installo` command |
| `src/Installo.Server` | `installo serve`, the language server for editors and Studio |
| `src/Installo.MsBuild`, `Installo.Updater`, `Installo.Updates` | MSBuild integration, the updater and its library |
| `src/Native` | C++ custom actions, the modern installer UI, the `setup.exe` bootstrapper |
| `src/studio-web`, `src/hosts` | Installo Studio: the web UI and its desktop, VS Code and Visual Studio hosts |
| `schema`, `samples`, `docs`, `tools`, `ci` | JSON Schema, examples, documentation, doc scripts, Azure DevOps task |

## Build and test

You need Windows 10 or later, the .NET 10 SDK and Git.

```powershell
git clone https://github.com/shirel11/installo.git
cd installo
dotnet build Installo.slnx
dotnet test Installo.slnx
```

Warnings are errors, so the build must be clean.

### Native parts

`dotnet build` does not build the C++ projects. You need Visual Studio with the "Desktop development with C++" workload (MSBuild toolset v145; add "MSVC ARM64 build tools" for ARM64). Then run:

```powershell
./src/Native/CustomActions/build-native.ps1    # x86, x64 and ARM64 when installed
./src/Native/EmbeddedUi/build-native.ps1       # same, plus -Preview for developer-only previews
./src/Native/Bootstrapper/build-native.ps1     # setup.exe (InstalloSetup.exe)
```

Outputs are written to `src/Native/CustomActions/bin/<arch>`, `src/Native/EmbeddedUi/bin/<arch>/Release` and `src/Native/Bootstrapper/bin/<arch>/Release`. Tests that need them skip with a message when they are missing. Platforms whose C++ toolset is not installed are skipped by the scripts.

### Studio web UI

Needs Node.js and npm. In `src/studio-web`:

```powershell
npm ci
npm run dev          # http://localhost:5173 (?locale=he&theme=dark&demo=1&empty=1), with a stand-in host
npm run typecheck
npm test             # Vitest: golden YAML edits, host, screens, accessibility
npm run build        # type check, then dist/
```

The hosts live in `src/hosts` (`dotnet build src/hosts/desktop`, `npm` scripts in `src/hosts/vscode`, `build.ps1 -Test` in `src/hosts/visualstudio`). See [Getting started](docs/getting-started.md) for running the desktop app, and the [Studio web UI README](src/studio-web/README.md) for its layout.

### Docs tooling

```powershell
./tools/generate-yaml-reference.ps1        # regenerate docs/yaml-reference.md from the schema
./tools/generate-yaml-reference.ps1 -Check # fail when it is out of date (CI does this)
./tools/check-links.ps1                    # relative Markdown links and headings resolve
./tools/check-no-em-dash.ps1               # no U+2014 anywhere
```

## Coding rules

These come from [CLAUDE.md](CLAUDE.md) and apply to everyone.

- .NET 10 (`net10.0-windows`), C# latest, nullable on, warnings are errors.
- The MSI is written directly through `msi.dll` and CABs through `cabinet.dll` (P/Invoke, `LibraryImport`). **No WiX, no DTF**, and no dependency on either.
- Public types get XML doc comments. Keep code small and readable. No speculative abstractions.
- Wrap native handles in `SafeHandle`. Every Win32 or MSI error becomes an exception with the error code and message.
- **Never write the em dash character** (U+2014) in code, comments, docs, commit messages or issue text. Use a hyphen, a colon, parentheses, or two sentences. The check script fails the build if one slips in.
- Diagnostic codes are `INS` plus 4 digits, grouped by area: Parsing 1xxx, Ids 2xxx, Build 3xxx, Lint 4xxx, Signing 5xxx, Outputs 6xxx, Sandbox 7xxx, Analysis 8xxx, Import 9xxx. See below for how to add one.
- Make the smallest change that solves the problem. Do not refactor unrelated code, and follow the existing structure and naming.

## How to add things

**A diagnostic code.** Pick the next free number in the right range. Add a `public const string` to the `*Codes` class of that area in `src/Installo.Core` (for example `Parsing/ParseCodes.cs`). Report it with a location where possible. Add a row to the table of [docs/diagnostics.md](docs/diagnostics.md): `DiagnosticCodeRegistryTests` fails when a constant and a row do not match, and Studio reads that file to explain codes. Add a test that triggers it.

**A YAML key.** (1) Add it to `schema/installo.schema.json` with a description. (2) Add it to the model in `src/Installo.Core/Model`. (3) Read it in `Parsing/ProjectParser*.cs` with diagnostics. (4) Use it in `Build/PackagePlanner*.cs` (or the area that needs it). (5) Add tests. (6) Run `tools/generate-yaml-reference.ps1` and commit `docs/yaml-reference.md`. (7) If it should be editable in Studio, add it to a page (below).

**A Studio page.** Pages are listed in `src/studio-web/src/doc/nav.ts` (a page id, the screen that renders it, a title string key and the top-level YAML keys it owns). Add the screen under `src/studio-web/src/screens`, add the strings in `src/studio-web/src/i18n/en/<area>.ts` and `he/<area>.ts` (a key must exist in both and in exactly one file; tests check this), and add tests. Use the shared components in `src/components` and follow the layout rules in the [Studio web UI README](src/studio-web/README.md).

**An installer UI language.** Copy `src/Installo.Core/Build/Ui/Languages/en.json` to `<culture>.json`, translate it and edit `_meta`. The steps and the checks are in [docs/languages.md](docs/languages.md#adding-a-language). This is the language of the installer, not of Studio.

**A Studio interface language.** Studio has English and Hebrew today (`Locale` in `src/studio-web/src/host/protocol.ts`, strings in `src/studio-web/src/i18n`, and the desktop shell texts in `src/hosts/desktop/Shell/Loc.cs`). A third language needs a new folder of string files, the `Locale` type, the switcher and the hosts, so please open an issue first.

### Tests

- xUnit in `tests/` (`Installo.Core.Tests`, `Installo.Cli.Tests`, `Installo.Server.Tests`, `Installo.MsBuild.Tests`, `Installo.Updater.Tests`, `Installo.Studio.Tests`), mirroring the `src` folders. The web UI uses Vitest.
- Tests must be deterministic and must not touch the real system: no installs, no registry or service changes. Write temp files under `Path.GetTempPath()` and clean them up.
- Add a test for every bug you fix and every behavior you add.

### Schema and docs

- If you change `schema/installo.schema.json`, run `tools/generate-yaml-reference.ps1` and commit the regenerated `docs/yaml-reference.md`.
- Update `CHANGELOG.md` (Unreleased section) for anything users can notice.
- Keep Markdown plain and factual.

## Commit style

- Short imperative subject line, about 72 characters: `Add firewall profile validation`, `Fix upgrade guard false positive on moved shortcuts`.
- A body that explains *why* when it is not obvious. Reference issues with `Fixes #123`.
- One logical change per commit. No merge noise in a pull request.
- No em dash characters.

## Pull requests

1. Fork and create a branch from `main`.
2. Make the change with tests and docs.
3. Run `dotnet build Installo.slnx` and `dotnet test Installo.slnx`, and the docs checks above.
4. Open the pull request and fill in the template checklist.

Maintainers review as time allows. A pull request that is small, tested and focused is merged fastest.
