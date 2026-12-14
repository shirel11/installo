# Merge modules

The `mergeModules:` section merges merge modules (`.msm`, for example the Visual C++ runtime or a vendor component) into your package. Installo does the merge itself: it reads the module with `msi.dll` and copies the rows into the package. `mergemod.dll` from the Windows SDK is not needed.

```yaml
features:
  - id: Main
  - id: Reporting
    title: Reporting tools

mergeModules:
  - file: modules/Acme_Runtime_x64.msm            # main feature, INSTALLDIR
  - file: modules/Acme_Charts.msm
    feature: Reporting
    directory: shared\charts                      # a folder below INSTALLDIR
    language: 1033
```

## Fields

| Field | Meaning |
|---|---|
| `file` | Required. The `.msm` file, relative to the YAML file (INS1170, INS1173, INS3200). |
| `feature` | Feature that installs the module components. Default: the first feature, the main one (INS1007). |
| `directory` | Where the module root goes. `INSTALLDIR` (default) or a relative folder path below it (INS1172). Folders that a file set already created are reused. |
| `language` | Language id (LCID) the module must have, or `0` (default) for any (INS1171, INS3201). |

## What the merge does

- **Directories.** The module root (`TARGETDIR` and `MergeRedirectFolder`) becomes the chosen directory. Standard folders such as `ProgramFilesFolder` are shared with the package. Other directories keep their keys.
- **Components and features.** Every component of the module is added to the chosen feature (`FeatureComponents`). Every `Feature_` column of the module rows (for example `Class.Feature_`) gets that feature.
- **Tables.** Rows of `Component`, `File`, `Registry`, `RemoveRegistry`, `CreateFolder`, `RemoveFile`, `Shortcut`, `Environment`, `ServiceInstall`, `ServiceControl`, `IniFile`, `ProgId`, `Extension`, `Verb`, `MIME`, `Class`, `TypeLib`, `AppId`, `Font`, `CustomAction`, `Binary`, `Icon`, `AppSearch`, `RegLocator` and the other tables Installo knows are copied. Keys are kept as they are: they already end with the module GUID.
- **Properties.** `Property` rows of the module are added when the package does not have the property. The package value always wins (INS3209).
- **Files.** The files are taken out of the `MergeModule.CABinet` stream and packed into the package cabinet. `File.Sequence` is renumbered after the files of the package (and after the baseline, see [Upgrades](upgrades.md)); the compression bits of the module are cleared.
- **Sequences.** The `Module*Sequence` tables are translated into the real sequence tables. A standard action keeps its standard number. Any other action is placed right after (`After = 1`) or before (`After = 0`) its `BaseAction`, in the first free number; an action with a fixed `Sequence` and no `BaseAction` keeps that number. When there is no free number, the BaseAction is unknown, or the fixed number is used, the build fails (INS3208).
- **Conflicts.** Two rows with the same key are merged once when their data is identical (the standard folders and shared directories of two modules are such rows). The same key with different data is an error (INS3205).

The module list and the module files are part of the package code, so a changed module gives a new package code.

## What is not supported

| Case | Result |
|---|---|
| Configurable modules (rows in `ModuleSubstitution` or `ModuleConfiguration`) | Error INS3202. Use a build of the module that is not configurable. |
| `ModuleDependency`: the required module is not in `mergeModules`, or has a lower version | Error INS3203. Add the required module. |
| `ModuleExclusion`: an excluded module is merged | Error INS3204. |
| A table with rows that Installo has no definition for (for example `SelfReg`, `Condition`) | Error INS3206, unless the module lists the table in `ModuleIgnoreTable`. |
| A 64-bit module in a 32-bit package | Error INS3201. A 32-bit module in a 64-bit package is a warning. |
| Module files that are not in the cabinet, or a module without `MergeModule.CABinet` | Error INS3207. |
| The same module (same `ModuleID`) twice | Error INS3205. |
| Standard actions that the module tables need but its sequence tables do not list | Not added. Modules built with WiX list them. |

The module dependency check only looks at the modules in the same project; Installo does not look for modules on disk. Language checks compare the language ids of the module and `language`; language groups (negative ids) are not interpreted.

## Review hints

- INS4201 (info): the module has custom actions. They run code during install and uninstall. Read the `CustomAction` table of the module before you ship it.
- INS4200 (warning): the module writes to `HKEY_LOCAL_MACHINE` but the package is per-user.
- INS4202 (info): the module language differs from `product.language`.

All codes are in [Diagnostics](diagnostics.md). The format of the section is in the [YAML reference](yaml-reference.md#mergemodule).
