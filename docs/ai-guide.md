# Writing installo.yaml with an AI assistant

This page is written for an AI model (Claude, Copilot, ChatGPT or any other) that turns a user's description of an application into a working `installo.yaml`. A person can read it too: it is the shortest path from "what I need" to a file that builds.

Give the model this page first. For Claude Code, the `installo-yaml` skill in `.claude/skills/installo-yaml` goes further: discovery of the files and of what the app needs, a full question bank, screens and pages, special actions and a final review, each in its own reference file. It tells the model what to ask, which sections to use, which rules break builds, and how to check the result. For the exact fields of a section, the model then reads only that section of the [YAML reference](yaml-reference.md).

## Sources of truth

| Source | Use it for |
|---|---|
| [`schema/installo.schema.json`](../schema/installo.schema.json) | The final word on every key, type, default and allowed value. No other keys are allowed anywhere. |
| [YAML reference](yaml-reference.md) | The same schema as tables. Large (about 140 KB): read the `## <section>` you need, not the whole file. |
| [`samples/`](../samples) | Complete, building projects per topic (basic, bundle-chain, certs-fonts, com, custom-actions, drivers, iis, ini-eventlog, instances, instrumentation, merge-module, msix, scripts, shell, sql, transforms). Copy patterns from them. |
| [Cookbook](cookbook.md) | Short recipes for common tasks. |
| [Diagnostics](diagnostics.md) | What each `INSxxxx` code means and how to fix it. |

Do not invent keys from other tools (WiX, Inno Setup, InstallShield). When unsure, look the key up in the schema.

## Workflow

1. **Interview** the user with the checklist below. Ask only what changes the YAML, in small groups. Pick a sensible default for the rest and say which default you used.
2. **Start from something real.**
   - A publish folder exists: `installo suggest <publish folder>` proposes prerequisites, services, firewall, URL reservations, license, main executable, icon, config edits and signing.
   - A known kind of app: `installo init --template <t> --name "<Name>" --manufacturer "<Company>"` writes a starter with a fresh `upgradeCode`. Templates: `wpf`, `winforms`, `winui3`, `service`, `aspnetcore-iis`, `aspnetcore-kestrel`, `worker`, `console`, `vsto`, `cpp` (see [templates](templates.md)).
   - Moving from another tool: `installo import` (see [migrating from WiX](migrating-from-wix.md), [Inno Setup](migrating-from-inno.md), [vdproj](migrating-from-vdproj.md)).
3. **Write the YAML** with the needs map below, one section at a time.
4. **Lint**: `installo lint`. Fix every error. Each message has a line number and an `INSxxxx` code, and unknown keys come with "did you mean".
5. **Build**: `installo build`. It also runs ICE validation. Fix errors; explain the warnings you leave.
6. **Test** when Windows Sandbox is available: add `expect:` assertions and run `installo test` (install, repair, uninstall, leftovers). See [testing](testing.md).
7. **Report** to the user what the installer does, the defaults you chose, and what is not verified.

The `installo` command is `src\Installo.Cli\bin\Debug\net10.0-windows\installo.exe` after `dotnet build Installo.slnx`, unless it is on the PATH (see [getting started](getting-started.md)).

## Interview checklist

| Ask | Why it matters | Default when the user does not know |
|---|---|---|
| Product name, company, version | `product.name`, `product.manufacturer`, `product.version` | Version `1.0.0` |
| Where are the files to install: one or several folders, files or globs, relative, absolute or on a share | `files[].source`, `files[].target` | Search the build output first; ask when nothing or several candidates are found |
| Kind of app: desktop, service, web (IIS or Kestrel), console tool, add-in, driver | Picks the template and the sections | - |
| For all users (admin) or only the current user | `scope` | `perMachine` |
| Architecture | `platform` | `x64` |
| Runtimes the app needs (.NET, ASP.NET Core, VC++ redistributable, WebView2, Windows App SDK) | `prerequisites` plus `bundle.enabled: true` for a `setup.exe` | None |
| Shortcuts (Start menu, desktop) | `shortcuts` | One Start menu shortcut for a desktop app |
| Windows services, ports, firewall, URL reservations | `services`, `firewall`, `urlReservations` | - |
| Settings the installer writes (registry, environment, config files, INI) | `registry`, `environment`, `configEdits`, `iniFiles` | - |
| Values the person installing types in (server name, port, license key) | `pages` (fields become public properties) and `properties` defaults | - |
| Optional parts the user can choose | `features` | One required feature |
| Installer look: languages, logo, accent, or no UI | `ui` | Modern UI, English |
| Signing certificate | `signing` (environment variable names only) | Unsigned, with a warning |
| Where it is deployed: Intune, winget, MSIX, group policy | `outputs` | MSI only |
| How updates reach users | `upgrade`, `updates` | Major upgrade on every new version |

## Needs map

| The user needs | Section(s) | Read | Sample |
|---|---|---|---|
| Install files | `files` (folder, file or glob, `target`, `exclude`) | [fileSet](yaml-reference.md#fileset) | basic |
| Start menu or desktop shortcut | `shortcuts` | [shortcut](yaml-reference.md#shortcut) | basic |
| Registry values | `registry` | [registryValue](yaml-reference.md#registryvalue) | basic |
| Environment variables, PATH | `environment` | [environmentVariable](yaml-reference.md#environmentvariable) | basic |
| Windows service | `services` | [service](yaml-reference.md#service) | basic |
| Firewall rule, http.sys URL reservation | `firewall`, `urlReservations` | [firewallRule](yaml-reference.md#firewallrule) | basic |
| Edit JSON or XML config at install time | `configEdits` | [configEdit](yaml-reference.md#configedit) | basic |
| Edit INI files, Event Log sources | `iniFiles`, `eventLogs` | [iniFile](yaml-reference.md#inifile) | ini-eventlog |
| Folder, registry or service permissions | `permissions` | [permission](yaml-reference.md#permission) | basic |
| File types, URL protocols, context menu | `fileAssociations`, `protocols`, `contextMenu` | [shell](yaml-reference.md#fileassociation) | shell |
| Scheduled task | `scheduledTasks` | [scheduledTask](yaml-reference.md#scheduledtask) | - |
| Fonts, certificates | `fonts`, `certificates` | [font](yaml-reference.md#font) | certs-fonts |
| COM server registration | `com` | [com](yaml-reference.md#com) | com |
| IIS app pool, site, application | `iis` | [iis](iis.md) | iis |
| SQL Server scripts | `sql` | [sql](sql.md) | sql |
| Device driver | `drivers` | [drivers](drivers.md) | drivers |
| ETW manifests, performance counters | `instrumentation` | [instrumentation](instrumentation.md) | instrumentation |
| Windows version, RAM, disk, installed software checks | `requirements` | [requirements](requirements.md) | - |
| Runtimes installed before the MSI | `prerequisites`, `bundle` | [bundles](bundles.md) | - |
| Several MSIs and EXEs installed in order by one setup.exe | `bundle.chain` | [bundles](bundles.md) | bundle-chain |
| Custom wizard pages, input fields, validation | `pages`, `checks`, `ui.screens` | [UI blocks](ui-blocks.md), [steps](steps.md) | - |
| Copy, write a file, close a running app, run a script during install | `steps`, `scripts` | [steps](steps.md), [scripts](scripts.md) | scripts |
| Your own code in the installer (DLL, EXE, C#) | `customActions` | [custom actions](custom-actions.md) | custom-actions |
| Optional parts | `features` (and `feature:` on files and other items) | [feature](yaml-reference.md#feature) | - |
| Upgrades, downgrades, same version reinstall | `upgrade`, `product.productCode` | [upgrades](upgrades.md) | - |
| Built-in auto update | `updates` | [updates](updates.md) | - |
| Several instances on one machine | `instances` | [instances](instances.md) | instances |
| Languages and translated texts | `ui.languages`, `texts` | [languages](languages.md), [variables and texts](variables-and-texts.md) | - |
| dev, staging and prod builds | `variables`, `profiles` | [profiles](profiles.md) | - |
| Code signing | `signing` | [security](security.md) | - |
| Intune, winget, IT guide, ADMX, MSIX | `outputs` | [IT admins](it-admins.md), [MSIX](msix.md) | msix |
| Merge module (.msm) as output, or merge one in | `module`, `mergeModules` | [merge modules](merge-modules.md) | merge-module |
| Patch (.msp) or transforms (.mst) | `patch`, `transforms` | [IT admins](it-admins.md) | transforms |
| Assertions for the Sandbox test | `expect` | [testing](testing.md) | - |

## Rules that break builds or upgrades

- **`product.upgradeCode`** is a GUID made once for the product and never changed. Take it from `installo init`, or make one with `[guid]::NewGuid()` in PowerShell. Never reuse a GUID from a sample or another product, and never change it in an existing project.
- **`product.version`** is `major.minor.build[.revision]`. Major and minor go up to 255, build and revision up to 65535. It may also be `from-assembly` or a variable such as `${git.version}`. A new release needs a higher version, or the upgrade is refused.
- **Leave `product.productCode` out** (it is `auto`) unless the user asks for minor upgrades or patches.
- **Paths** in the YAML are relative to the folder of `installo.yaml`. Paths inside installed items (shortcut targets, service executables, config edit files) are relative to `installDir`.
- **MSI properties** are written in square brackets: `[INSTALLDIR]`, `[ProgramFiles64Folder]`. Properties that a person installing can set (`msiexec PROP=value`) are public, so their names must be UPPER_CASE.
- **Build variables** are `${name}` and are resolved at build time. They are not MSI properties.
- **Per-machine only:** `iis`, `eventLogs` and `drivers` work only with `scope: perMachine`. Services need administrator rights too, so use `perMachine` with them. `fonts` do not work with `scope: dual`.
- **No secrets in the YAML.** `signing` takes the names of environment variables, never passwords or certificates. Do not put passwords in `properties` either.
- **`setup.exe` needs `bundle.enabled: true`.** `prerequisites` alone build only the MSI. Prerequisite ids: `dotnet-runtime-8/9/10`, `dotnet-desktop-8/9/10`, `aspnetcore-8/9/10`, `vcredist-2015-2022`, `webview2`, `windows-app-sdk-2.7`.
- **`module:`** builds a `.msm` and does not allow product-only sections (`product`, `features`, `upgrade`, `ui`, `pages`, `prerequisites`, `bundle`, `updates`, `instances`, `mergeModules`, `outputs`, `patch`, `transforms`, `checks`).
- **Ids** of features, steps and custom actions follow MSI identifier rules: a letter or `_`, then letters, digits, `_` or `.`.
- **Prefer a declarative section over code.** Services, firewall, registry, config edits, IIS, SQL and permissions have their own sections with rollback and clean uninstall. Use `steps` or `scripts` only when no section fits, and `customActions` last. A C# custom action needs the .NET runtime on the target machine.
- **Scripts and deferred custom actions run as LocalSystem** unless `impersonate: true`. Do not use them for per-user settings.

## A complete example

A service with a web endpoint, configured at install time:

```yaml
# yaml-language-server: $schema=https://raw.githubusercontent.com/shirel11/installo/main/schema/installo.schema.json
schemaVersion: 1

product:
  name: Contoso Sync
  manufacturer: Contoso
  version: 2.1.0
  upgradeCode: 00000000-0000-0000-0000-000000000000   # replace with a new GUID, once
  description: Synchronizes Contoso data.

platform: x64
scope: perMachine
installDir: "[ProgramFiles64Folder]\\Contoso\\Sync"

files:
  - source: publish/
    exclude: ["*.pdb"]

prerequisites:
  - id: aspnetcore-10
bundle:
  enabled: true

services:
  - name: ContosoSync
    displayName: Contoso Sync
    executable: ContosoSync.exe
    account: NetworkService
    start: delayedAuto
    arguments: --urls http://+:5000

urlReservations:
  - url: http://+:5000/

firewall:
  - name: Contoso Sync
    port: 5000
    protocol: tcp
    direction: in
    profiles: domain,private

properties:
  DB_SERVER: localhost

configEdits:
  - file: appsettings.json
    path: /ConnectionStrings/Default
    value: "Server=[DB_SERVER];Database=Sync;Trusted_Connection=True"
    type: string

expect:
  - service: ContosoSync
    status: running
  - port: 5000
```

The person installing sets the server with `msiexec /i ContosoSync.msi DB_SERVER=sql01 /qn`, or on a wizard page added with `pages`.

## Definition of done

- `installo lint` and `installo build` end without errors.
- Every warning that is left is explained to the user.
- The upgradeCode is new for a new product, or unchanged for an existing one.
- The user is told which defaults were chosen and what was not tested (for example: built, but not installed in the Sandbox).
