# Architecture

Installo is a small pipeline: it turns a YAML file into an in-memory model, plans the MSI tables from the model, writes them through the Windows Installer API, and then checks, signs and packages the result.

```
                     installo.yaml  (+ schema/installo.schema.json for editors)
                            |
                            v
        +-------------------+--------------------+
        |  Parsing   YAML -> Model                |  INS1xxx, line numbered
        +-------------------+--------------------+
                            |  immutable InstalloProject
                            v
        +-------------------+--------------------+
        |  Signing   sign PE files in the package |  INS5xxx   (before packaging)
        +-------------------+--------------------+
                            v
        +-------------------+--------------------+
        |  Build     PackagePlanner -> PackagePlan|  INS3xxx
        |            Harvester, Ids (GUIDs)       |
        |            permissions, UI, native CAs  |
        +----------+--------+--------------------+
                   |        |
        MsiPackageWriter    CabinetBuilder
        (Msi: msi.dll)      (Cab: cabinet.dll FCI)
                   \        /
                    v      v
                  package.msi
                       |
                       v
        +--------------+---------------------+
        |  Validation   ICE (darice.cub)      |  ICExx
        |  Lint         Upgrade Guard         |  INS4xxx   (needs a baseline MSI)
        +--------------+---------------------+
                       v
        +--------------+---------------------+
        |  Signing      sign the MSI          |  INS5xxx
        +--------------+---------------------+
                       v
        +--------------+---------------------+
        |  Bundle       setup.exe: native stub|  INS3040 to INS3064
        |  (only with   + manifest + MSI +    |  (the stub is never signed
        |  prerequisites) payloads, then sign |   before the payload is added)
        +--------------+---------------------+
                       v
        +--------------+---------------------+
        |  Outputs      .intunewin, winget,   |  INS6xxx   (after signing: hashes)
        |               deployment guide      |
        +--------------+---------------------+
                       v
        installo test  (Windows Sandbox: install, upgrade, repair, uninstall)   INS7xxx

        installo log, installo doctor   (read a log, inspect an installed product)   INS8xxx
        installo serve                  (language server and installo/* methods for editors)
```

Each box maps to the numbered steps printed by `installo build`.

## Repository layout

| Path | Contents |
|---|---|
| `src/Installo.Cli` | The `installo` tool (`PackAsTool`): argument parsing, the build pipeline, diagnostics printing, `init`, `test` and the Sandbox runner (`Sandbox/`), `log` and `doctor` (`AnalysisCommands.cs`) and `serve` (`ServeCommand.cs`). |
| `src/Installo.Server` | The server behind `installo serve`: LSP (diagnostics, hover, completion, symbols) and the `installo/*` methods, JSON-RPC with LSP framing. Besides `model`, `build`, `validate`, `diff`, `test` and `preview` it serves what Studio needs (`inspectProject`, `scanFolder`, `resolveFiles`, `references`, `readImage`, `hashFile`) and wraps the other tools (`import`, `templates`, `init`, `sign`, `outputs`, `patch`, `transform`, `feed`, `analyzeLog`, `doctor`, `explain`, `quickFixes`, `suggest`). It reads the JSON Schema embedded as a resource. The wire protocol is in [`PROTOCOL.md`](../src/Installo.Server/PROTOCOL.md). |
| `src/Installo.Core` | The library. One folder per concern, described below. |
| `src/Installo.MsBuild` | MSBuild integration: the `Installo.Build` and `Installo.Sdk` packages. See [MSBuild](msbuild.md). |
| `src/Installo.Updater`, `src/Installo.Updates` | The small updater that ships in a package with an `updates:` section, and the library an application uses to check and start an update. See [Built-in updates](updates.md). |
| `src/studio-web` | Installo Studio web UI (React, Fluent UI, Vite, TypeScript): forms, the screen designer, Problems panel, i18n in English and Hebrew. It talks to its host only through the [Studio host protocol](studio-host-protocol.md). See its [README](../src/studio-web/README.md). |
| `src/hosts` | The three Studio hosts: `desktop` (WPF and WebView2, the standalone app), `vscode` (extension) and `visualstudio` (VSIX). Each starts `installo serve` and adapts text, theme and keys to its environment. |
| `src/Native/CustomActions` | C++ DLL with the native custom actions: firewall rules, URL reservations, scheduled tasks, service logon rights, JSON and XML config edits. Built per platform (x86, x64, ARM64) with `build-native.ps1`. |
| `src/Native/EmbeddedUi` | C++ DLL with the modern installer UI (Direct2D and DirectWrite, no .NET). Embedded in the MSI through the `MsiEmbeddedUI` table. It also reads `pages.json` (custom wizard pages), validates fields and runs the test buttons (`PagesLogic.cpp`, `PageChecks.cpp`). |
| `src/Native/Bootstrapper` | C++ executable (`InstalloSetup.exe`), the stub that becomes `setup.exe`. Reads the payload container appended to itself, detects and installs prerequisites, verifies them, then runs the MSI. Built per platform with `build-native.ps1`. |
| `tests/` | xUnit tests that mirror the source folders (`Installo.Core.Tests`, `Installo.Cli.Tests`, `Installo.Server.Tests`, `Installo.MsBuild.Tests`, `Installo.Updater.Tests`, `Installo.Studio.Tests`). The web UI has its own Vitest suite in `src/studio-web/tests`, and the hosts have tests under `src/hosts`. They are deterministic and do not install anything. |
| `schema/` | `installo.schema.json`, the JSON Schema for editors. The YAML reference is generated from it. |
| `samples/` | Example projects. |
| `docs/` | The documentation, indexed in [docs/README.md](README.md). `STUDIO.md` and `studio-host-protocol.md` belong to Studio; `docs/he/` holds the Hebrew guides; `screenshots/` holds pictures of the installer UI, and `images/studio/` the Studio screenshots of the README and the user guides (made with `npm run screenshots` in `src/studio-web`). |
| `tools/` | Scripts for docs: reference generator, link checker, em dash check. |
| `ci/` | The Azure DevOps task. |
| `.github/` | CI, release workflow, issue and PR templates, the reusable `installo-build` action. |

## `Installo.Core` folders

| Folder (namespace) | Owns |
|---|---|
| `Msi/` | Low-level `msi.dll` interop: database, views, records, summary information, streams. Handles are `SafeHandle`s and every error carries the Windows error code. |
| `Cab/` | Cabinet creation through `cabinet.dll` (FCI). |
| `Model/` | The immutable project model (records and enums). |
| `Parsing/` | YAML to model with line numbered diagnostics, key suggestions and the `INS1xxx` codes. `ProjectParser` is split by area (`Pages`, `Bundle`, `BundleCustom`). |
| `Ids/` | Deterministic GUIDs (UUIDv5), MSI identifiers, short names, version rules. |
| `Build/` | `PackagePlanner` turns the model into table rows; `MsiBuilder` and `MsiPackageWriter` write them. Subfolders: `Ui/` (classic dialogs and strings in English and Hebrew, including the custom page dialogs and their layout), `EmbeddedUi/` (locating and embedding the modern UI), `CustomActions/` (native action tables), `Permissions/` (rights and SDDL). Custom pages are planned in `PackagePlanner.Pages.cs`: every field becomes a public property, and the modern UI gets a `pages.json` resource. |
| `Bundle/` | The `setup.exe` side: the prerequisite catalog (`prerequisites.json`, embedded), detection rules, the payload container format, `BundleBuilder` (stub plus manifest, MSI and payloads), and locating the native stub. Codes `INS3040` to `INS3064`. |
| `Analysis/` | Read-only inspection of finished installs: `MsiLogAnalyzer` (verbose log to a structured result, with a table of Windows Installer error codes) and `InstalledProductInspector` (`doctor`). Codes `INS8xxx`. |
| `Validation/` | ICE: finds `darice.cub`, runs it against the finished MSI and converts messages to diagnostics. |
| `Lint/` | The Upgrade Guard: reads two MSIs into snapshots and compares them. |
| `Signing/` | `signtool` wrapper, signing pipeline and the unsigned binary scanner. |
| `Outputs/` | Intune packaging, winget manifests, the deployment guide (Markdown and PDF), SBOM, PSADT, answer file, ADMX and MSIX (`Msix/`). |
| `Detect/` | Looks at a publish folder and proposes settings (`SuggestionEngine`, `installo suggest`), the environment doctor, and the project inspector used by Studio. |
| `Import/` | Importers (WiX, MSI, Inno Setup, Visual Studio setup projects) and the repackager. Codes `INS9xxx`. |
| `Patching/`, `Transforms/` | MSP patches and MST transforms for IT admins. |
| `Pipeline/` | `BuildPipeline`, the one implementation of the build steps, used by the CLI, the server and MSBuild. |
| `Authoring/` | Operations shared by the CLI and the server: project templates (`Templates/*.yaml`), import, sign, outputs, admin operations, the diagnostic catalog (reads `docs/diagnostics.md`), feed publishing. |
| `Lifecycle/` | The Sandbox test codes (`INS7xxx`). The runner itself is in `Installo.Cli/Sandbox`. |
| `Diagnostics/` | The shared `Diagnostic` type (code, severity, message, location). |

## The setup.exe container

`setup.exe` is the unsigned native stub followed by a container: a `manifest.json` (product, the MSI, every prerequisite with its detection rules, exit codes and hashes), the MSI, and embedded payloads. Each entry is stored with its SHA-256, and a footer with the magic `INSTALLO_BUNDLE_V1` points to the manifest. The reader finds the footer before the certificate table, so a signed file still opens. The data is appended first and the file signed afterwards, because Authenticode covers appended data. The byte layout is documented in `BundleFormat.cs`.

## Design principles

- **Correct by default.** The planner makes the right Windows Installer choices (components, key paths, major upgrade sequence) so you cannot easily author a broken package.
- **Deterministic.** The same input gives the same identifiers and table contents.
- **No WiX, no DTF.** Tables are written directly through `msi.dll`, cabinets through `cabinet.dll`.
- **Declarative first.** Built-in actions (firewall, services, permissions) are described in YAML and carry rollback, instead of asking you to write custom actions.
- **Honest diagnostics.** Every problem has a stable `INSxxxx` code, a location and a fix.
- **Tests never touch the real system.** The Sandbox test is the only part that installs anything, and it does so in a disposable VM.

## Native components in a build

The managed tool reads the two native DLLs at build time and stores them inside the MSI (the bootstrapper is different: it is not in the MSI, it is the executable that carries the MSI):

- It looks for them in the folder named by `INSTALLO_NATIVE_CA_DIR` and `INSTALLO_EMBEDDED_UI_DIR`, then in `native\<platform>` next to the tool, then in the `build-native.ps1` output folders of the source tree.
- The bootstrapper is found the same way (`INSTALLO_BOOTSTRAPPER_DIR`, `native\<platform>`, `src\Native\Bootstrapper\bin`); a missing one is INS3040.
- A missing DLL is reported as INS3028 (custom actions) or INS3026 (modern UI). INS3027 warns when the modern UI is not available for a platform and the classic dialogs are used instead.
