# Installo - working rules

Open-source (Apache-2.0) MSI authoring tool. Product plan: `PLAN.md`. Personal project, not AuroraView.

## Stack
- .NET 10 (`net10.0-windows`), C# latest, nullable on, warnings are errors.
- MSI written directly through `msi.dll` and CABs through `cabinet.dll` (P/Invoke, `LibraryImport`). No WiX, no DTF.
- Tests: xUnit in `tests/Installo.Core.Tests`, mirroring `src` folders.
- Build/test: `dotnet build Installo.slnx` and `dotnet test Installo.slnx`.

## Layout (Installo.Core)
| Folder / namespace | Owns |
|---|---|
| `Msi/` `Installo.Core.Msi` | Low-level msi.dll interop: database, views, records, summary info, streams |
| `Cab/` `Installo.Core.Cab` | Cabinet creation via cabinet.dll FCI |
| `Model/` `Installo.Core.Model` | Immutable in-memory project model (records) |
| `Parsing/` `Installo.Core.Parsing` | YAML -> Model, with line-numbered diagnostics |
| `Ids/` `Installo.Core.Ids` | Deterministic GUIDs (UUIDv5), MSI identifiers, version rules |
| `Build/` `Installo.Core.Build` | Model -> MSI tables (later) |
| `Diagnostics/` | Shared `Diagnostic` type (code, severity, message, location) |

## Conventions
- Public types get XML doc comments. Keep code small and readable; no speculative abstractions.
- Native handles wrapped in `SafeHandle`; every Win32/MSI error becomes an exception with the error code and message.
- Never write the em dash character in code, comments or docs.
- Diagnostic codes: `INS` + 4 digits, grouped by area (Parsing 1xxx, Ids 2xxx, Build 3xxx, Lint 4xxx, Outputs 6xxx, Analysis 8xxx, Import 9xxx).
- Tests must be deterministic and must not touch the real system (no installs). Write temp files under `Path.GetTempPath()` and clean up.
