# Instrumentation: ETW manifests and performance counters

The `instrumentation:` section registers an ETW provider and performance counters with the system tools, and removes them again on uninstall. There is no new native code: each item becomes deferred custom actions of the same kind as [scripts](scripts.md).

```yaml
files:
  - source: app/            # holds Provider.man, Provider.dll, Counters.man and Counters.dll

instrumentation:
  etwManifests:
    - manifest: Provider.man
      resourceFile: Provider.dll
  perfCounters:
    - manifest: Counters.man
      feature: Server
```

## Fields

`etwManifests` items:

| Field | Meaning |
|---|---|
| `manifest` | Required. Installed `.man` or `.xml` file, relative to the install folder (INS1150, INS1151, INS3180). |
| `resourceFile` | Installed `.dll` or `.exe` with the message table, passed as `/rf` and `/mf`. Omit it to use the `resourceFileName` and `messageFileName` written in the manifest (INS4180). |
| `feature` | A feature id. Registered only when the feature is installed locally, unregistered when it is removed. |
| `duringUpgrade` | Default `false`. See [major upgrade](#major-upgrade). |

`perfCounters` items have `manifest` (the `.man` or `.xml` file with a counters section), `feature` and `duringUpgrade`. A manifest can appear once per list (INS1152); the same file in both lists is fine when it has both a provider and counters.

## What runs

| Item | Install | Uninstall |
|---|---|---|
| ETW manifest | `"[System64Folder]wevtutil.exe" im "<manifest>" /rf:"<file>" /mf:"<file>"` | `"[System64Folder]wevtutil.exe" um "<manifest>"` |
| Performance counters | `"[System64Folder]lodctr.exe" /m:"<manifest>" "[INSTALLDIR]\"` | `"[System64Folder]unlodctr.exe" /m:"<manifest>"` |

`<manifest>` and `<file>` are the installed paths under `[INSTALLDIR]`. Without `resourceFile` the `/rf` and `/mf` switches are left out. `lodctr` gets the install folder as the folder of the counter DLL. A 32-bit package uses `[SystemFolder]`.

Every action is a deferred custom action of type 34 (exe, install folder as working directory) plus 1024 (deferred) and 2048 (no impersonation, so it runs as LocalSystem). Per item and phase there are two rows:

| Action name | Type | Does |
|---|---|---|
| `InstalloEtw<n>Install` / `InstalloPerf<n>Install` | 3106 | Registers. A failure fails the install. |
| `InstalloEtw<n>InstallRollback` / `InstalloPerf<n>InstallRollback` | 3426 (rollback, ignores its exit code) | Unregisters, when the install is rolled back after the action above. |
| `InstalloEtw<n>Uninstall` / `InstalloPerf<n>Uninstall` | 3170 (ignores its exit code) | Unregisters. A provider that is already gone never blocks the uninstall. |
| `InstalloEtw<n>UninstallRollback` / `InstalloPerf<n>UninstallRollback` | 3426 | Registers again, when the uninstall is rolled back after the action above. |

`n` is the position in its list. Each rollback row is sequenced just before the action it undoes.

## When it runs

| Phase | Condition | Position in InstallExecuteSequence |
|---|---|---|
| Install | `NOT Installed` (with `feature`: `&Feature=3 AND !Feature<>3`) | 6010 to 6099, after RegisterUser (6000) and before RegisterProduct (6100): the files exist |
| Uninstall | `REMOVE~="ALL" AND NOT UPGRADINGPRODUCTCODE` (with `feature`: `&Feature=2 AND !Feature=3`) | 1910 to 1999, after StopServices (1900) and before RemoveFiles (3500): the manifest is still on disk |

Both ranges are reserved for instrumentation and do not overlap the scripts ranges (6410 to 6589 install, 1810 to 1899 uninstall), the native actions (5710 to 5950, commit at 6590) or the standard actions. Each item uses two numbers per phase, so up to 45 manifests fit (INS3183). Items are scheduled in list order, `etwManifests` first, then `perfCounters`.

There is no repair action: a repair does not register again. Add a [script](scripts.md) with `when: repair` if you need that.

### Major upgrade

Installo packages upgrade by removing the old version first, with `UPGRADINGPRODUCTCODE` set. As for scripts, the uninstall action is skipped then, so the registration of the old version stays and the new version's install action runs on top of it. `wevtutil im` updates an existing provider. `lodctr` may refuse counters that are already loaded: set `duringUpgrade: true` on a performance counter item to unregister the old version's counters during the upgrade and register the new ones afterwards. The old version decides: an item added in a newer version does not run when the old one is removed.

## Notes

- **Paths in the manifest.** Without `resourceFile`, `wevtutil` registers the `resourceFileName` and `messageFileName` written in the manifest, so they must be the final full paths of the installed DLL (INS4180). With `resourceFile`, Installo passes the installed file as `/rf` and `/mf` and the manifest's paths are ignored. Installo does not read the manifest.
- **The resource DLL.** `wevtutil` needs a DLL with the message table that `mc.exe` generates from the manifest (then `rc.exe` and `link.exe /noentry`). The package must install that DLL. See `samples/instrumentation/build-resources.ps1`.
- **Administrator rights.** The commands run as LocalSystem and change machine-wide registrations. A per-user package gets INS4182 (warning). Performance counters read the counter DLL from the install folder (INS4181).
- **Logs.** The Windows Installer log shows the action names and, with a verbose log, the command lines.

## Sample

`samples/instrumentation` registers one ETW provider with one event. It has an `expect:` block for `installo test` that checks the publisher key under `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\WINEVT\Publishers\{provider guid}`: present after install, gone after uninstall. The resource DLL has to be built first with the script in that folder.
