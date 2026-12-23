# System integration and special actions

## Pick the mechanism

Take the first row that fits. Each row lower down means more code, more risk and more to test.

| Need | Use | Why |
|---|---|---|
| Something Windows knows how to register: service, registry, environment, shortcut, firewall, URL reservation, file type, protocol, context menu, scheduled task, Event Log, font, certificate, COM, driver, IIS, SQL, permissions, INI, JSON or XML config values | The dedicated section | Rollback, repair and a clean uninstall are built in |
| Stop before anything happens (Windows version, RAM, admin, other software present or absent) | `requirements` | A launch condition with a translated message |
| Validate a value or the machine when the user presses Next (and again at install) | field `checks` or top-level `checks` | Changes nothing; works silently too |
| Close the running app, create a folder, copy files from a path the user chose, write a text file with typed values, delete a cache | `steps` | Remembers what it created and removes it on uninstall (`onUninstall: remove`) |
| Run a PowerShell script or a program at a phase, with a rollback file | `steps` `run`, or `scripts` | Deferred, LocalSystem by default, exit code checked |
| Logic that needs the MSI session: read or set properties, decide at run time, call an API in-process | `customActions` | Full control, and full responsibility for rollback |

Prefer a section over code even when code looks shorter: the section knows how to undo itself on uninstall and on a failed install.

## Phases

Steps use `on:`, scripts and custom actions use `when:`. One value or a list. The meaning of `install` differs:

| Phase | `steps` (`on:`) | `scripts` and `customActions` (`when:`) |
|---|---|---|
| `install` | First install only | Every install, including a new version that replaces an older one |
| `upgrade` | A newer version replaces an older one | Only when a newer version replaces an older one |
| `repair` | Repair from Apps & Features or `msiexec /f` | Same |
| `uninstall` | Removal | Removal, but not when a major upgrade removes the old version unless `duringUpgrade: true` |

So a step that must run on a first install and on every upgrade says `on: [install, upgrade]`, while a script or custom action says `when: install`. Listing both for a script or custom action is an error (INS1122, INS1366).

## Requirements

```yaml
requirements:
  windows: "10"
  memoryMb: 4096
  installed:
    - name: Contoso Runtime 2
      registry: HKLM\Software\Contoso\Runtime@Version
      minVersion: "2.0"
    - name: The old Contoso Agent
      product: 6B1D7C1E-2F3A-4B5C-8D9E-0A1B2C3D4E5F    # its UpgradeCode
      present: false
      message: Remove the old Contoso Agent first.
```

## Steps

Exactly one kind per step: `copy`, `createFolder`, `delete`, `writeFile`, `run`, `closeApp`. `at: beforeFiles | afterFiles | end`, `on:` phases, `when:` condition, `status:` progress text, `onError: fail | continue`.

```yaml
steps:
  - id: close-app
    closeApp: Contoso.exe
    at: beforeFiles
    on: [upgrade, repair, uninstall]
  - id: data-folder
    createFolder: "[CommonAppDataFolder]Contoso\\Sync\\data"
    on: [install, upgrade]
    onUninstall: keep                 # user data survives uninstall
  - id: seed-config
    writeFile: "[CommonAppDataFolder]Contoso\\Sync\\server.txt"
    content: "server=[DB_SERVER]"
    overwrite: never                  # keep what the user changed
    on: [install, upgrade]
  - id: import-toolkit
    copy: "[TOOLKIT_PATH]"            # a folder the user picked on a page
    to: Toolkit                       # relative: inside the install folder
    exclude: ["*.log"]
    on: [install, upgrade]
    status: Copying the toolkit
  - id: warmup
    run: tools/warmup.ps1             # an installed file, or ${asset:Name} for a bundled .ps1
    arguments: "[INSTALLDIR] [SERVICE_PORT]"
    at: end
    on: [install, upgrade]
    onError: continue
```

`run` runs as LocalSystem; `asUser: true` runs it as the installing user. `rollback` with `rollbackArguments` names a file that undoes it.

## Scripts

A deferred action that runs an installed `.ps1`, `.exe`, `.cmd` or `.bat`.

```yaml
scripts:
  - run: tools/register.ps1
    arguments: -Port [SERVICE_PORT]
    when: install                     # first install and every upgrade
    rollback: tools/unregister.ps1
  - run: tools/cleanup.ps1
    when: uninstall
    ignoreExitCode: true
```

Runs as LocalSystem unless `impersonate: true`. As LocalSystem, a repair or uninstall gets the property values of the first install (hidden ones are empty), and the file must not be in a folder users can write. With `impersonate`, the whole command line is at most 255 characters. `feature:` ties it to a feature, `condition:` adds an MSI condition.

## Custom actions

Exactly one of `dll` (with `entry`), `exe`, `dotnet` (with `entry`), `setProperty` (with `value`), `setDirectory` (with `value`). Full guide: `docs/custom-actions.md`, sample: `samples/custom-actions`.

```yaml
customActions:
  # Immediate: decide something before the install script is written. Never change the system here.
  - id: SetDataDir
    setProperty: DATA_DIR
    value: "[CommonAppDataFolder]Contoso\\Sync\\"

  # Deferred C# method in the install script. Reads its values through data, not properties.
  - id: MigrateDatabase
    dotnet: actions/bin/Release/net8.0/Contoso.Setup.Actions.dll
    entry: Contoso.Setup.Actions.Database.Migrate
    data: "DIR=[INSTALLDIR];SERVER=[DB_SERVER]"
    when: install

  # Undo it when a later step fails.
  - id: MigrateDatabaseUndo
    dotnet: actions/bin/Release/net8.0/Contoso.Setup.Actions.dll
    entry: Contoso.Setup.Actions.Database.Undo
    execute: rollback
    before: MigrateDatabase
    data: "DIR=[INSTALLDIR];SERVER=[DB_SERVER]"
```

- `execute`: `immediate` (as the user, reads and sets properties, must not change the system), `deferred` (default for dll, exe, dotnet; runs in the script with install rights), `rollback`, `commit`.
- A deferred action cannot read properties: pass them in `data` and read them with `session.GetData("NAME")` (C#) or `CustomActionData` (native).
- Every deferred action that changes the system needs a `rollback` action placed `before` it, and an uninstall counterpart.
- `before` and `after` take a standard action (`InstallFiles`, `CostFinalize`, `PublishProduct`) or the id of another custom action. Default placement: after `CostFinalize` (immediate), after `PublishProduct` (deferred), before `RemoveFiles` (deferred with `when: uninstall`).
- A C# action needs the .NET runtime (8 or later) on the target machine; with `bundle.enabled: true` setup.exe installs it.

## System sections at a glance

| Section | Minimal entry | Sample |
|---|---|---|
| `services` | `name`, `executable`, `account` (LocalService, NetworkService, LocalSystem, `NT SERVICE\<name>`), `start` | basic |
| `firewall` | `name`, `program` or `port` with `protocol`, `direction`, `profiles`, `remoteAddresses` | basic |
| `urlReservations` | `url: http://+:5000/` | `aspnetcore-kestrel` template |
| `configEdits` | `file` (installed, relative), `path` (`/Json/Pointer` or an XPath), `value`, `type`, `action: set | ensure | add | remove` | basic |
| `registry` | `root`, `key`, `name`, `value`, `type` | basic |
| `environment` | `name`, `value`, `action` (PATH: append the install folder) | basic, `console` template |
| `permissions` | `path`, `registry` or `service`, with `grant` | basic |
| `iis` | `appPools`, `sites`, `applications` | iis |
| `sql` | `connections` and `scripts` | sql |
| `iniFiles`, `eventLogs` | | ini-eventlog |
| `fileAssociations`, `protocols`, `contextMenu` | | shell |
| `fonts`, `certificates` | | certs-fonts |
| `com` | | com |
| `drivers` | | drivers |
| `instrumentation` | | instrumentation |

Read the section in `docs/yaml-reference.md` and copy the sample before you write one of these.
