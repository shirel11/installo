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
        |  Outputs      .intunewin, winget,   |  INS6xxx   (after signing: hashes)
        |               deployment guide      |
        +--------------+---------------------+
                       v
        installo test  (Windows Sandbox: install, upgrade, repair, uninstall)   INS7xxx
```

Each box maps to the numbered steps printed by `installo build`.

## Repository layout

| Path | Contents |
|---|---|
| `src/Installo.Cli` | The `installo` tool (`PackAsTool`): argument parsing, the build pipeline, diagnostics printing, `init`, `test` and the Sandbox runner (`Sandbox/`). |
| `src/Installo.Core` | The library. One folder per concern, described below. |
| `src/Native/CustomActions` | C++ DLL with the native custom actions: firewall rules, URL reservations, scheduled tasks, service logon rights, JSON and XML config edits. Built per platform (x86, x64, ARM64) with `build-native.ps1`. |
| `src/Native/EmbeddedUi` | C++ DLL with the modern installer UI (Direct2D and DirectWrite, no .NET). Embedded in the MSI through the `MsiEmbeddedUI` table. |
| `tests/` | xUnit tests that mirror the source folders. They are deterministic and do not install anything. |
| `schema/` | `installo.schema.json`, the JSON Schema for editors. The YAML reference is generated from it. |
| `samples/` | Example projects. |
| `docs/` | This documentation. `STUDIO.md` and `screenshots/` belong to the Studio design and the README. |
| `tools/` | Scripts for docs: reference generator, link checker, em dash check. |
| `.github/` | CI, release workflow, issue and PR templates, the reusable `installo-build` action. |

## `Installo.Core` folders

| Folder (namespace) | Owns |
|---|---|
| `Msi/` | Low-level `msi.dll` interop: database, views, records, summary information, streams. Handles are `SafeHandle`s and every error carries the Windows error code. |
| `Cab/` | Cabinet creation through `cabinet.dll` (FCI). |
| `Model/` | The immutable project model (records and enums). |
| `Parsing/` | YAML to model with line numbered diagnostics, key suggestions and the `INS1xxx` codes. |
| `Ids/` | Deterministic GUIDs (UUIDv5), MSI identifiers, short names, version rules. |
| `Build/` | `PackagePlanner` turns the model into table rows; `MsiBuilder` and `MsiPackageWriter` write them. Subfolders: `Ui/` (classic dialogs and strings in English and Hebrew), `EmbeddedUi/` (locating and embedding the modern UI), `CustomActions/` (native action tables), `Permissions/` (rights and SDDL). |
| `Validation/` | ICE: finds `darice.cub`, runs it against the finished MSI and converts messages to diagnostics. |
| `Lint/` | The Upgrade Guard: reads two MSIs into snapshots and compares them. |
| `Signing/` | `signtool` wrapper, signing pipeline and the unsigned binary scanner. |
| `Outputs/` | Intune packaging, winget manifests, the deployment guide. |
| `Diagnostics/` | The shared `Diagnostic` type (code, severity, message, location). |

## Design principles

- **Correct by default.** The planner makes the right Windows Installer choices (components, key paths, major upgrade sequence) so you cannot easily author a broken package.
- **Deterministic.** The same input gives the same identifiers and table contents.
- **No WiX, no DTF.** Tables are written directly through `msi.dll`, cabinets through `cabinet.dll`.
- **Declarative first.** Built-in actions (firewall, services, permissions) are described in YAML and carry rollback, instead of asking you to write custom actions.
- **Honest diagnostics.** Every problem has a stable `INSxxxx` code, a location and a fix.
- **Tests never touch the real system.** The Sandbox test is the only part that installs anything, and it does so in a disposable VM.

## Native components in a build

The managed tool reads the two native DLLs at build time and stores them inside the MSI:

- It looks for them in the folder named by `INSTALLO_NATIVE_CA_DIR` and `INSTALLO_EMBEDDED_UI_DIR`, then in `native\<platform>` next to the tool, then in the `build-native.ps1` output folders of the source tree.
- A missing DLL is reported as INS3028 (custom actions) or INS3026 (modern UI). INS3027 warns when the modern UI is not available for a platform and the classic dialogs are used instead.
