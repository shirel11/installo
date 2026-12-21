# Interview: what to ask

Ask only what discovery did not answer and what changes the YAML. Two or three questions at a time, in this order, each with the default you will take when the user does not know. Skip a phase that does not apply.

## Phase 1: identity and scope

| Question | Section | Default |
|---|---|---|
| Product name and company | `product.name`, `product.manufacturer` | From the main executable's file details |
| Version, and where it comes from (fixed, the program file, the git tag) | `product.version` (`1.0.0`, `from-assembly`, `${git.version}`) | `from-assembly` when there is a main executable |
| New product, or a new version of one already shipped (with which installer) | `product.upgradeCode` | New: a fresh GUID. Existing: the old UpgradeCode, or the old installer is never removed |
| For all users (needs admin), only the current user, or the user chooses | `scope`: `perMachine`, `perUser`, `dual` | `perMachine` |
| Architecture | `platform` | Taken from the binaries, else `x64` |
| Minimum Windows, RAM, other software that must be installed | `requirements` | None |

## Phase 2: what it installs

| Question | Section | Default |
|---|---|---|
| Where are the files (one folder or several) | `files` | See discovery |
| Optional parts the user can choose | `features` | One required feature |
| Shortcuts: Start menu, desktop, startup | `shortcuts` | One Start menu shortcut for a desktop app |
| Runtimes the app needs, and should setup.exe install them | `prerequisites`, `bundle.enabled` | From the runtimeconfig; setup.exe only when asked |
| Other installers that must run with it (a driver package, a third-party MSI or EXE) | `bundle.chain` | - |
| Data, logs or cache folders, and who writes there | `steps` (createFolder), `permissions` | `[CommonAppDataFolder]<Company>\<Product>` |

## Phase 3: system integration

| Question | Section |
|---|---|
| Runs as a Windows service: name, account, start type, recovery | `services` |
| Listens on a port: which, inbound from where | `urlReservations`, `firewall` |
| Hosted in IIS: site or application, app pool, bindings, certificate | `iis` |
| Uses SQL Server: create or upgrade a database with scripts | `sql` |
| Settings written at install: registry, environment, PATH | `registry`, `environment` |
| Config files changed at install (JSON, XML, INI) | `configEdits`, `iniFiles` |
| File types, URL protocols, Explorer context menu | `fileAssociations`, `protocols`, `contextMenu` |
| Scheduled tasks, Event Log sources, performance counters | `scheduledTasks`, `eventLogs`, `instrumentation` |
| Certificates, fonts, COM servers, drivers | `certificates`, `fonts`, `com`, `drivers` |

## Phase 4: the installer screens

| Question | Section | Default |
|---|---|---|
| Look: modern (logo, accent color), classic, or no UI | `ui.style`, `ui.logo`, `ui.accent` | `modern` with the Windows accent |
| Languages | `ui.languages`, `texts` | The product language |
| A license the user must accept | `product.license` | None |
| Values the person installing types in (server, port, URL, account, license key) | `pages` with fields, or fields on a standard screen | - |
| Validation of those values (path exists, port free, URL reachable, test connection) | field `checks`, top-level `checks`, action blocks | - |
| Screens to hide, retitle or change, buttons, links, rules (go to page, set a value, open a link) | `ui.screens` | Standard screens |
| A different path for an upgrade than for a first install | `flow` on pages and screens | Same path |
| Launch the app at the end, open release notes | `ui.launchAfterInstall`, finish screen `actions` | Launch the main app, ticked |

See [ui.md](ui.md) for the syntax.

## Phase 5: special actions

| Question | Mechanism |
|---|---|
| Stop the install unless something holds (Windows version, software present) | `requirements` |
| Validate a value or the machine when the user presses Next | `checks` |
| Close a running copy of the app before files are replaced | `steps` `closeApp` |
| Copy files to a data folder, create folders, write a file with typed values | `steps` |
| Run a PowerShell script or a program at install, upgrade, repair or uninstall | `steps` `run`, or `scripts` |
| Logic that needs the MSI session (read or set properties, decide at run time) | `customActions` |

Decide with the table in [actions.md](actions.md).

## Phase 6: delivery

| Question | Section | Default |
|---|---|---|
| Code signing certificate (where it is, not the password) | `signing` | Unsigned, with a warning |
| Deployment: Intune, winget, SCCM, group policy (ADMX), MSIX | `outputs` | MSI only |
| Upgrades: allow downgrade, same version reinstall, keep user files | `upgrade` | Major upgrade, no downgrade |
| Built-in updates from a feed | `updates` | None |
| Several side by side copies on one machine | `instances` | None |
| How to test: Sandbox assertions | `expect` | A few on the main file and service |
