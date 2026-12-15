# Contributing to Installo

Thanks for helping. Installo is an Apache-2.0 project. By contributing you agree that your contribution is licensed under the same license. Please read the [Code of Conduct](CODE_OF_CONDUCT.md) first.

## Ways to help

- Report a bug or ask for a feature with an [issue](https://github.com/shirel11/installo/issues/new/choose). For a bug, include `installo version`, your minimal `installo.yaml` and the output of the failing command with `--verbose`. For installation problems attach a Windows Installer log (`msiexec /i Your.msi /l*v install.log`).
- Report a security problem privately, see [SECURITY.md](SECURITY.md). Do not open a public issue.
- Improve the docs. Small fixes are welcome as direct pull requests.
- For larger changes, open an issue first so we can agree on the approach.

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

Outputs are written to `src/Native/CustomActions/bin/<arch>` `src/Native/EmbeddedUi/bin/<arch>/Release` and `src/Native/Bootstrapper/bin/<arch>/Release`. Tests that need them skip with a message when they are missing. Platforms whose C++ toolset is not installed are skipped by the scripts.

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
- Diagnostic codes are `INS` plus 4 digits, grouped by area: Parsing 1xxx, Ids 2xxx, Build 3xxx, Lint 4xxx, Signing 5xxx, Outputs 6xxx, Sandbox 7xxx. A new diagnostic needs a constant, a test and a row in [docs/diagnostics.md](docs/diagnostics.md).
- Make the smallest change that solves the problem. Do not refactor unrelated code, and follow the existing structure and naming.

### Tests

- xUnit in `tests/Installo.Core.Tests` and `tests/Installo.Cli.Tests`, mirroring the `src` folders.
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
