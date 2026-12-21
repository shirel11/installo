# Cookbook

Short recipes for common packages. Every key is described in the [YAML reference](yaml-reference.md). Each example shows only the sections that matter; add the usual `schemaVersion`, `product` (with a stable `upgradeCode`) and `files` around them.

Contents:

- [WPF desktop app](#wpf-desktop-app)
- [Windows Service with a virtual account and firewall](#windows-service-with-a-virtual-account-and-firewall)
- [ASP.NET Core with a URL reservation](#aspnet-core-with-a-url-reservation)
- [Per-user install](#per-user-install)
- [Config edits with properties](#config-edits-with-properties)
- [Detailed permissions and raw SDDL](#detailed-permissions-and-raw-sddl)
- [Scheduled task](#scheduled-task)
- [Custom pages with a SQL test button](#custom-pages-with-a-sql-test-button)
- [Open the release notes from the finish screen](#open-the-release-notes-from-the-finish-screen)
- [A welcome screen with a callout, a list and a button](#a-welcome-screen-with-a-callout-a-list-and-a-button)
- [Prerequisites: .NET and VC++](#prerequisites-net-and-vc)
- [A custom prerequisite with detection](#a-custom-prerequisite-with-detection)
- [A driver prerequisite](#a-driver-prerequisite)
- [Signing with Azure Artifact Signing](#signing-with-azure-artifact-signing)
- [Signing with a PFX in CI](#signing-with-a-pfx-in-ci)
- [Intune and winget outputs](#intune-and-winget-outputs)
- [SBOM, PSADT template and answer file](#sbom-psadt-template-and-answer-file)
- [Group Policy templates and a PDF guide](#group-policy-templates-and-a-pdf-guide)
- [Upgrade with a baseline](#upgrade-with-a-baseline)
- [Troubleshoot a failed install with installo log](#troubleshoot-a-failed-install-with-installo-log)

## WPF desktop app

Publish the app, package the output folder, add a Start menu and a desktop shortcut, and offer "Launch now" on the last page.

```powershell
dotnet publish -c Release -r win-x64 --self-contained false -o publish
```

```yaml
schemaVersion: 1
product:
  name: Acme Notes
  manufacturer: Acme Ltd
  version: 2.3.0
  upgradeCode: 11111111-2222-4333-8444-555555555555
  icon: assets/notes.ico
  license: LICENSE.rtf

platform: x64
scope: perMachine

files:
  - source: publish/
    exclude: ["*.pdb", "*.xml"]

shortcuts:
  - name: Acme Notes
    target: AcmeNotes.exe
    location: startMenu
    description: Take notes
  - name: Acme Notes
    target: AcmeNotes.exe
    location: desktop

ui:
  style: modern
  logo: assets/logo.png
  launchAfterInstall: AcmeNotes.exe
  accent: "#0067C0"        # accent color of the installer screens (default: the Windows accent color)
```

The default install folder is `[ProgramFiles]\[Manufacturer]\[ProductName]`, which becomes the 64-bit Program Files folder for an x64 package. Use `version: from-assembly` to read the version from the first shortcut target or executable.

## Windows Service with a virtual account and firewall

A virtual account (`NT SERVICE\<name>`) is the recommended default: it needs no password, has no rights outside the machine and is created by Windows when the service is installed. Avoid `LocalSystem` unless you need it (Installo lints it, see [security](security.md)).

```yaml
services:
  - name: AcmeSync
    displayName: Acme Sync
    description: Synchronizes data with the Acme cloud.
    executable: AcmeSync.Service.exe
    account: NT SERVICE\AcmeSync
    start: delayedAuto
    dependencies: [Tcpip]
    recovery:            # what Windows does when the service crashes
      first: restart
      second: restart
      later: none
      restartDelaySeconds: 60
      resetAfterDays: 1

firewall:
  - name: Acme Sync (inbound)
    program: AcmeSync.Service.exe
    port: "8443"
    protocol: tcp
    direction: in
    profiles: "domain,private"
    remoteAddresses: LocalSubnet

permissions:
  # the service writes its logs here
  - path: logs
    grant:
      NT SERVICE\AcmeSync: modify
  # let operators start and stop it without being administrators
  - service: AcmeSync
    grant:
      Users: start-stop
```

Firewall rules are added on install and removed on uninstall, with rollback. A rule needs a program, a port, a service, an ICMP protocol or `remoteAddresses`; a port needs `protocol: tcp` or `udp`.

Block rules, ICMP, service-scoped rules and the rest of the Windows Firewall settings:

```yaml
firewall:
  - name: Acme block telnet
    action: block              # allow (default) or block
    port: 23
    direction: in
  - name: Acme ping
    protocol: icmpv4           # or icmpv6
    icmpTypes: "8:*"           # type:code pairs; omit for every type
    profiles: "domain,private"
  - name: Acme Sync service
    service: AcmeSync          # only traffic of this service
    port: 8443
    localAddresses: 10.0.0.5   # local scope; remoteAddresses is the remote one
    interfaceTypes: lan        # all (default), or lan, wireless, remoteAccess
  - name: Acme peer to peer
    program: AcmePeer.exe
    edgeTraversal: true        # through NAT edge devices (Teredo); inbound allow rules only
```

## ASP.NET Core with a URL reservation

A non-administrator service cannot listen on `http://+:8080/` unless the URL is reserved for its account. Installo adds the reservation (and removes it on uninstall).

```yaml
services:
  - name: AcmeApi
    executable: AcmeApi.exe
    account: NT SERVICE\AcmeApi
    start: auto

urlReservations:
  - url: http://+:8080/
    # account defaults to the first service account

firewall:
  - name: Acme API
    port: 8080
    protocol: tcp
    profiles: "domain,private"

configEdits:
  - file: appsettings.json
    path: /Kestrel/Endpoints/Http/Url
    value: "http://+:[HTTP_PORT]"
    type: string

properties:
  HTTP_PORT: 8080
```

The URL must start with `http://` or `https://` and end with `/`. Admins can then change the port at install time: `msiexec /i AcmeApi.msi HTTP_PORT=9000` (note that the reservation and firewall rule above are fixed at `8080`; reference `[HTTP_PORT]` there too if you want them to follow).

## Add, ensure and remove config entries

`action` changes what a config edit does. `set` (the default) writes a value. `ensure` writes it only when it is missing, so a value the admin changed survives a repair or upgrade. `add` appends an array item or an XML element unless an equal one is already there. `remove` deletes a member, item, element or attribute.

```yaml
configEdits:
  - file: web.config
    path: /configuration/appSettings/add[@key='Mode']/@value
    value: Live
    action: ensure          # creates <add key="Mode" value="Live"/> when missing
  - file: web.config
    path: /configuration/system.webServer/modules
    value: <add name="AcmeAudit" type="Acme.Audit, Acme" />
    action: add
  - file: web.config
    path: /configuration/system.web/compilation/@debug
    action: remove
  - file: appsettings.json
    path: /AllowedOrigins
    value: https://acme.example.com
    action: add             # appends to the array (created when missing)
  - file: app.config
    path: /p:config/p:feature[@name='beta']/@enabled
    value: "false"
    action: ensure
    namespaces:
      p: urn:acme-config
```

An ensure edit needs a simple absolute XPath (`/a/b[@key='v']/@attr`); missing elements are created with their key attributes and indented like their siblings. On uninstall, an item that add inserted (not one that was already there) and whatever ensure created are removed again, but only while the file is still there (a permanent or shared file); `set` and `remove` are not undone. A failed install restores the file byte for byte.

## File associations, URL protocols and context menu

```yaml
files:
  - source: publish/

fileAssociations:
  - extensions: [.acme, .acmex]
    progId: Acme.Document            # optional; default is the product name plus the first extension
    description: Acme document
    program: Acme.exe                # an installed file; the open command is "<INSTALLDIR>\Acme.exe" "%1"
    icon: Acme.exe                   # an installed .exe, .dll or .ico; default is the program
    iconIndex: 1
    verbs:
      - name: print
        label: "&Print"
        arguments: '/print "%1"'

protocols:
  - scheme: acme                     # acme://open?id=7 starts: "<INSTALLDIR>\Acme.exe" "acme://open?id=7"
    program: Acme.exe

contextMenu:
  - name: Open with Acme
    program: Acme.exe
    icon: Acme.exe
    on: [allFiles, folders, background]   # background = empty space inside an open folder
  - name: Convert with Acme
    id: ConvertWithAcme
    program: Acme.exe
    arguments: '/convert "%1"'
    extensions: [.acme]               # only for this file type
```

The sample `samples/shell` is a complete project you can install in Windows Sandbox.

How it is written: plain Registry rows under `Software\Classes`, in HKCU for `scope: perUser`, HKLM for `perMachine`, and the hive of the chosen scope for `dual`. Uninstall removes everything. Installo does not use the Extension, ProgId and Verb tables because they register the association as advertised and cannot target the per-user hive.

- **Default apps are never taken over.** Since Windows 10 the user's choice is protected, and Installo never writes it. Each extension gets an `OpenWithProgids` entry, so the app shows in "Open with", and a `Capabilities` key published through `RegisteredApplications`, so it shows in Settings, Apps, Default apps. `setAsDefault: true` also writes the extension's default value; that only has an effect for extensions that no app owns yet.
- **Protocols.** Windows and browser schemes (`http`, `https`, `file`, `ftp`, `mailto` and similar) are refused (INS1073).
- **Context menu entries are classic verbs.** Windows 11's new context menu only shows packaged `IExplorerCommand` handlers, which are out of scope for an MSI. Classic entries appear on Windows 11 under "Show more options" (Shift+F10). With `extensions` the verb is registered under `SystemFileAssociations`, so it never changes which app owns the file type.
- **Paths.** `program` and `icon` must be listed in `files` (INS3110, INS3111). The command uses `[INSTALLDIR]relative\path`.

Check after installing: `reg query HKCU\Software\Classes\Acme.Document /s` (HKLM for per-machine), right click a file and look for "Open with", run `start acme://hello`, and look for the app in Settings, Apps, Default apps.

## Per-user install

No administrator rights, no UAC. The package installs under `%LocalAppData%\Programs`.

```yaml
scope: perUser
installDir: "[ProgramFiles]\\[Manufacturer]\\[ProductName]"

registry:
  - root: HKCU
    key: Software\Acme\Notes
    name: Channel
    value: stable

environment:
  - name: PATH
    value: "[INSTALLDIR]"
    action: append
    system: false
```

With `scope: perUser`, `[ProgramFiles]` maps to `%LocalAppData%\Programs`. Installo warns (INS3016) when a per-user package still contains something that needs administrator rights, such as HKLM values, machine environment variables, services or firewall rules. That mix triggers repair prompts, so fix it rather than ignoring it. Use `scope: dual` to let the user choose.

How the scopes are written (Microsoft docs: ALLUSERS property, MSIINSTALLPERUSER property, Single Package Authoring): `perMachine` sets `ALLUSERS=1`. `perUser` sets no `ALLUSERS` and no `MSIINSTALLPERUSER`, because an unset `ALLUSERS` always means the per-user context, even when the installer runs elevated, so Windows Installer registers the product for that user only (where Windows stores the Add/Remove Programs data is its own detail and differs between Windows versions); `ALLUSERS=2` would let an elevated run switch to per-machine. `dual` sets `ALLUSERS=2` and `MSIINSTALLPERUSER=1` (per-user by default, per-machine on request). `perUser` and `dual` also set the "elevated privileges are not required" bit of the summary Word Count. Every scope sets `ARPINSTALLLOCATION` to the install folder. Installo reports ICE91 (one warning per file in a per-user folder) as a single info line for `perUser`.

## Config edits with properties

Write values into an installed JSON or XML file at install time. The value can reference a public property, so IT can set it on the command line.

```yaml
configEdits:
  # JSON pointer for .json files
  - file: appsettings.json
    path: /Logging/LogLevel/Default
    value: "[LOG_LEVEL]"
    type: string
  - file: appsettings.json
    path: /Telemetry/Enabled
    value: false
    type: boolean
  # XPath 1.0 for .xml and .config files
  - file: App.config
    path: /configuration/appSettings/add[@key='Server']/@value
    value: "[SERVER]"

properties:
  LOG_LEVEL: Information
  SERVER: https://api.example.com
```

```powershell
msiexec /i Acme.msi /qn LOG_LEVEL=Debug SERVER=https://staging.example.com
```

Property names must be upper case (public properties) and must not collide with reserved Windows Installer names (INS3005). Properties with an empty value are not written (INS3023).

## Detailed permissions and raw SDDL

Simple levels (`read`, `modify`, `full`) cover most cases. Use a list of detailed rights for precision, and `sddl` as an escape hatch.

```yaml
permissions:
  # simple level
  - path: logs
    grant:
      Users: modify
  # detailed rights for a folder
  - path: data
    grant:
      Users: [readData, writeData, appendData, readAttributes, execute]
  # registry key
  - registry: HKLM\Software\Acme\Agent
    grant:
      Users: [keyRead, queryValue, enumerateSubkeys]
  # raw SDDL, written as is
  - path: config
    sddl: "D:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1200a9;;;BU)"
```

Each entry has exactly one of `path`, `registry` or `service`, and exactly one of `grant` or `sddl`. With `grant`, Installo adds full control for SYSTEM and Administrators so servicing keeps working. With `sddl` it adds nothing: a protected DACL (`D:P`) without full control for `SY` and `BA` is reported as INS3036. Allowed right names per target are listed in the [YAML reference](yaml-reference.md#permissionright).

## Fonts and certificates

```yaml
scope: perMachine
fonts:
  - file: fonts/AcmeSans-Regular.ttf
  - file: fonts/*.otf             # a wildcard in the file name installs every match

certificates:
  - file: certs/acme-root.cer     # public certificate, nothing secret in the MSI
    store: trustedPeople          # root | ca | my | trustedPeople | trustedPublisher
    location: localMachine        # default; needs scope: perMachine
  - file: certs/client.pfx        # private key: needs the password at install time
    store: my
    passwordProperty: CERT_PASSWORD
```

- **Fonts** are `.ttf`, `.otf` or `.ttc` files. A per-machine package registers them in the Windows fonts folder (the MSI `Font` table). A per-user package copies them to `%LOCALAPPDATA%\Microsoft\Windows\Fonts` and writes the matching value under `HKCU\Software\Microsoft\Windows NT\CurrentVersion\Fonts` (Windows 10 1809 or later). Dual-purpose packages cannot install fonts (INS3121). The title comes from the font file; `title:` overrides it.
- **Certificates** are added on install and removed on uninstall only when this package added them. A certificate that was already in the store is left alone. Rollback undoes what the install added.
- **PFX passwords** never go in the YAML or the MSI. Pass the password when installing: `msiexec /i app.msi CERT_PASSWORD=...`. The property is hidden in the log. Prefer a `.cer` when the target machines do not need the private key (a PFX stored in an MSI can be attacked offline, INS4123).
- `LocalMachine\Root` raises a warning (INS4120): the machine will trust everything that certificate issues.
- Repair without the password skips PFX files. `CurrentUser\Root` shows a Windows confirmation, so the install is not silent.

## INI files and Event Log sources

```yaml
scope: perMachine
iniFiles:
  - file: app.ini                 # in the install folder (folder: installDir, the default)
    section: Database
    key: Server
    value: "[DB_SERVER]"          # formatted properties work, so the user's choice ends up in the file
  - file: app.ini
    section: Database
    key: Timeout
    value: "30"
    action: addLine               # only when the key is missing, a changed value is kept
  - file: app.ini
    section: Plugins
    key: Enabled
    value: core
    action: addTag                # adds "core" to the comma-separated list
  - file: Acme\shared.ini
    folder: commonAppData         # installDir | commonAppData | appData | localAppData | windows
    section: Main
    key: Mode
    value: fast
    removeOnUninstall: false
  - { file: app.ini, section: Database, key: Legacy, action: remove }

eventLogs:
  - source: Acme.Service
    messageFile: bin\Acme.Messages.dll    # installed file, or %SystemRoot%\..., or "dotnet"
    categoryCount: 3
  - source: Acme.Worker
    log: Acme                              # custom log
    messageFile: dotnet                    # .NET EventLogMessages.dll (Framework64 for x64 and arm64)
```

- **INI actions:** `set` writes the value and replaces an existing one. `addLine` writes it only when the key does not exist. `addTag` adds the value to the comma-separated list of the key. `remove` deletes the line (no `value`). `removeTag` deletes one tag. They map to the standard `IniFile` and `RemoveIniFile` tables, run by the WriteIniValues and RemoveIniValues actions.
- **Uninstall:** a written line or tag is removed again unless `removeOnUninstall: false`. For `addLine` that also removes a line the user had before the install, so use `false` when the file is the user's. The INI file itself is never deleted.
- Values are at most 255 characters and cannot be empty (INS3152, INS1111). `windows` (win.ini) is shared by every program (INS4150). `appData` and `localAppData` are the profile of the account that runs the installer (INS4151).
- **Event sources** are Registry rows under `HKLM\SYSTEM\CurrentControlSet\Services\EventLog\<log>\<source>` with `EventMessageFile` and `TypesSupported` (error, warning and information), plus `CategoryCount` and `CategoryMessageFile` when `categoryCount` is set. Per-machine packages only (INS3151). Uninstall removes the source key, never the log.
- **Custom logs** need no extra rows: Windows creates the log when the Event Log service next reads the new source key, so the first events can be lost until the service or the machine restarts (INS4153). Installo never deletes a log, so events written to a custom log survive an uninstall. The first 8 characters of a log name must differ from every other log. `Security` is reserved (INS1115), and built-in logs such as `System` raise INS4152.

## Scheduled task

Register a task from a Task Scheduler XML file. Export one from Task Scheduler, or write it by hand.

```yaml
scheduledTasks:
  - path: \Acme\Updater
    definition: tasks/updater.xml
```

`tasks/updater.xml`:

```xml
<?xml version="1.0" encoding="UTF-16"?>
<Task version="1.4" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
  <Triggers>
    <CalendarTrigger>
      <StartBoundary>2026-01-01T03:00:00</StartBoundary>
      <ScheduleByDay><DaysInterval>1</DaysInterval></ScheduleByDay>
    </CalendarTrigger>
  </Triggers>
  <Principals>
    <Principal id="Author"><UserId>S-1-5-18</UserId><RunLevel>HighestAvailable</RunLevel></Principal>
  </Principals>
  <Actions Context="Author">
    <Exec><Command>C:\Program Files\Acme\Agent\AcmeUpdater.exe</Command></Exec>
  </Actions>
</Task>
```

The task is registered on install and removed on uninstall, with rollback.

## Custom pages with a SQL test button

A `pages:` section adds wizard pages between the install folder page and the Ready page. Every field is a public property, so the same values can be set silently on the `msiexec` command line. This page asks for a database server, shows the SQL login fields only when they are needed, and has a button that tries the connection before the install starts.

![Custom database page in the modern UI, English](screenshots/custom-en-dark.png)
![The same page in Hebrew, laid out right to left](screenshots/custom-he-dark.png)

```yaml
ui:
  style: modern

pages:
  - id: database
    title: Database connection
    description: Where should Acme Notes store its data?
    fields:
      - id: DB_SERVER
        label: Server
        type: text
        default: localhost
        required: true
        hint: Host name or IP address
      - id: DB_AUTH
        label: Authentication
        type: choice
        options: [Windows, SQL]
        default: Windows
      - id: DB_USER
        label: User
        type: text
        required: true
        when: DB_AUTH = "SQL"
      - id: DB_PASSWORD
        label: Password
        type: password
        when: DB_AUTH = "SQL"
      - id: DB_PORT
        label: Port
        type: port
        default: 1433
    actions:
      - label: Test connection
        run: test-sql
        arguments: Server=[DB_SERVER],[DB_PORT];User=[DB_USER];Password=[DB_PASSWORD];Auth=[DB_AUTH]

configEdits:
  - file: appsettings.json
    path: /ConnectionStrings/Default
    value: "Server=[DB_SERVER],[DB_PORT];Database=Acme;Integrated Security=true"
```

IT can skip the page and pass the values: `msiexec /i AcmeNotes.msi /qn DB_SERVER=sql01 DB_PORT=1433`. Password fields are added to `MsiHiddenProperties` and never get a default (INS1058), so the value stays out of the log. Do not copy a password into `configEdits`, which are not a secret store (see [security](security.md#secrets-handling)); the example above uses Windows authentication in the connection string on purpose.

What you can use:

- **Field types:** `text`, `password`, `number` (with `min` and `max`), `port` (1 to 65535), `path` (with a Browse button), `choice` (`options`, radio buttons up to four options, otherwise a list), `checkbox` (the property is `1` when ticked and empty otherwise), `url` and `email`.
- **Conditions:** `when` on a page or a field is an MSI condition. A page can depend on a feature (`when: "&Server=3"` shows it only when the `Server` feature is installed locally) and a field on another field (`DB_AUTH = "SQL"`). A page whose condition is false is skipped when going forward and back.
- **Rules:** `required`, `pattern` (a .NET regular expression), `min`, `max`, `hint`. Field ids are upper case property names, unique across all pages, and must not also appear under `properties` (INS3050).
- **Test buttons** (`actions`): `run` is one of the built-in checks below. The arguments are `Key=Value` pairs separated by `;` with `[PROPERTY]` references that are replaced by what the user typed. The result is shown next to the button.

| Check | Arguments | What it does |
|---|---|---|
| `test-sql` | `Server` (also `host`, `Data Source`; `host,port` works), `Database`, `Auth` (`Windows` or `SQL`; Windows when there is no `User`), `User`, `Password` | Connects through an installed SQL Server ODBC driver (ODBC Driver 18, 17 or 13, SQL Server Native Client 11, or the old `SQL Server` driver) with a 5 second timeout. No driver gives a clear message instead of a crash. |
| `test-port` | `host` and `port`, or `host,port` or `host:port` | Opens a TCP connection, 3 second timeout. |
| `test-http` | `url` | Sends a GET request over http or https, 5 second timeout. A status from 200 to 399 passes. |
| `test-path` | `path` | Checks that the folder or file exists and can be written. |

Classic and modern UI do not offer the same things. The classic dialogs (`ui.style: classic`) run inside the Windows Installer UI engine, which has no hook for code:

| | Modern | Classic |
|---|---|---|
| Fields, labels, hints, defaults, `required` | Yes | Yes |
| Conditional pages and fields (`when`) | Yes | Yes |
| Choice as radio buttons or list, checkbox, password, Browse | Yes | Yes |
| `pattern`, `min` and `max`, port, url and email checks | Yes | No, the value is taken as typed |
| Test buttons (`actions`) | Yes | No (INS3053 warning) |
| Many fields on one page | Scrolls as needed | Must fit the dialog, otherwise INS3051: split the page |

With `ui.style: none` the pages are not shown at all (INS3053) but the properties still exist with their defaults.

## Open the release notes from the finish screen

A checkbox on the finish screen that opens a file you installed, and a link that copies the support text. Needs the modern UI, and only acts after a successful install.

```yaml
files:
  - source: dist
    # dist/docs/ReleaseNotes.html is installed as [INSTALLDIR]docs\ReleaseNotes.html
ui:
  screens:
    finish:
      blocks:
        - part: resultMessage
        - part: launchApp
        - field: { id: OPEN_NOTES, type: checkbox, label: Open the release notes, default: 1 }
        - link: Contact support
          id: support
          url: https://example.com/support
      actions:
        - on: next                       # the Finish button
          when: OPEN_NOTES = "1"
          open: docs/ReleaseNotes.html   # relative to the install folder
        - on: click
          target: support
          copy: "Contoso 3-Axis Mill Controller [ProductVersion]"
```

A field can also drive the rest of the screen: `set` writes a property and the blocks that use it in `when` appear at once.

```yaml
pages:
  - id: mode
    title: Mode
    blocks:
      - field: { id: ADVANCED, type: checkbox, label: Show advanced options }
      - field: { id: PORT, type: port, label: Port, when: ADVANCED_SHOWN = "1" }
    actions:
      - on: change
        target: ADVANCED
        set: ADVANCED_SHOWN
        value: "[ADVANCED]"
```

See [UI blocks, Actions](ui-blocks.md#actions) for every trigger and action.

## Launch the app and open the user guide, as ordinary finish elements

Both are a checkbox plus a rule, nothing special. The guide is carried inside the installer, so it opens even when the package does not install it.

```yaml
assets:
  UserGuide: docs/UserGuide.html
ui:
  screens:
    finish:
      blocks:
        - part: resultMessage
        - field: { id: LAUNCH_APP, type: checkbox, label: Start the application, default: "1" }
        - field: { id: SHOW_GUIDE, type: checkbox, label: Open the user guide, default: "1" }
      actions:
        - on: next
          when: LAUNCH_APP = "1"
          run: bin/Mill.exe
        - on: next
          when: SHOW_GUIDE = "1"
          open: ${asset:UserGuide}
```

The build checks that `bin/Mill.exe` is installed. Do not also set `ui.launchAfterInstall` for the same file (INS3148). Check it all with `installo try`.

## Ask once at the first install, skip it in an upgrade

A page that is shown in a new install only, and whose answer is restored for the upgrade:

```yaml
pages:
  - id: toolkit
    title: Toolkit
    flow: install
    fields:
      - { id: TOOLKIT_PATH, label: Toolkit folder, type: path, required: true }
```

An upgrade skips the page, never blocks on its required field and puts the old value back in `TOOLKIT_PATH`. A password field is never remembered. See [UI blocks, Flows](ui-blocks.md#flows-a-different-path-for-a-new-install-and-an-upgrade).

## A welcome screen with a callout, a list and a button

A notice box, a checklist, a line and a button that opens the release notes page, all styled. `appearance` changes one block and nothing else; the modern UI draws it, the classic dialogs show the callout and the list as plain text (INS3146).

```yaml
ui:
  screens:
    welcome:
      blocks:
        - part: title
          appearance: { size: 22, color: accent }
        - callout: Close any running Mill session before you continue.
          kind: warning
          title: Before you start
        - list: [Axis calibration is kept, Tool offsets are kept, A new profile is created]
          marker: check
        - divider: true
        - button: Release notes
          id: notes
          style: primary
          appearance: { radius: 12 }
      actions:
        - on: click
          target: notes
          open: https://example.com/notes
    finish:
      blocks:
        - part: resultMessage
        - text: Thank you for choosing Contoso.
          appearance: { align: center, italic: true, color: dim }
```

A multiline field takes a few lines of free text: `field: { id: NOTES, label: Notes, type: multiline, rows: 4 }`. See [UI blocks, Appearance](ui-blocks.md#appearance) for the keys each block takes.

## Prerequisites: .NET and VC++

List runtimes under `prerequisites` and Installo builds a small `setup.exe` next to the MSI. It detects what is missing, downloads and installs it, then runs the MSI. Ids come from a built-in catalog, so you do not write URLs, arguments or detection rules.

```yaml
platform: x64

prerequisites:
  - dotnet-desktop-10
  - vcredist-2015-2022
  - id: webview2
    optional: true        # the user may untick it on the prerequisites page

bundle:
  fileName: AcmeNotes-setup.exe
  offline: false
```

Catalog ids: `dotnet-runtime-8`, `-9`, `-10`; `dotnet-desktop-8`, `-9`, `-10`; `aspnetcore-8`, `-9`, `-10`; `vcredist-2015-2022` (also `vcredist`, `vcredist-2022`, `vcredist-2015`, `vcredist-14`); `webview2` (`webview2-evergreen`); `windows-app-sdk-2.7` (`windows-app-sdk`, `windowsappsdk`). A mistyped id is INS1040 with a "did you mean" suggestion, and an id with no download for your `platform` is INS3043.

What the build produces, in `out\`:

- `AcmeNotes-setup.exe` (default name `<ProductName>-<Version>-<platform>-setup.exe`) for people and for a software distribution tool.
- The MSI, exactly as before. Intune and winget outputs still describe the MSI.

Online (`offline: false`, the default): `setup.exe` carries the MSI and downloads each missing runtime over https when it runs. Offline (`offline: true`): the build downloads every runtime, checks it, and embeds it, so `setup.exe` works without internet and is much larger. To get the same result later from an online `setup.exe`, run `setup.exe /layout D:\share\acme`: it copies the MSI, `setup.exe` and every verified payload into the folder, and a `setup.exe` started from that folder uses the local copies.

```powershell
# silent, with a log, passing a property to the MSI
.\AcmeNotes-setup.exe /quiet /norestart /log C:\Temp\acme.log INSTALLDIR="D:\Acme"
```

Every downloaded runtime is checked against its pinned SHA-256 or, for the evergreen Microsoft links, against the Authenticode signature of Microsoft Corporation, before it runs; see [security](security.md#setupexe-bootstrapper). After each runtime installs, `setup.exe` checks that detection now passes, and stops with exit code 20701 when it does not. The options and exit codes of `setup.exe` are in the [CLI reference](cli.md#setupexe-the-bundle). Without the native bootstrapper the build stops with INS3040.

## A custom prerequisite with detection

Anything that is not in the catalog is a custom prerequisite: an installer of your own or of a vendor. A custom entry has a `name` and exactly one of `source`, `url` or `driver`.

```yaml
prerequisites:
  - dotnet-desktop-10

  # an installer you ship: embedded in setup.exe, hashed at build time
  - name: Contoso Reporting Runtime 4.2
    source: redist/ContosoReporting-4.2.exe
    arguments: /S /norestart
    successCodes: [0, 1638]
    rebootCodes: [3010]
    detect:
      any:
        - registry:
            key: HKLM\SOFTWARE\Contoso\Reporting
            value: Version
            minVersion: 4.2
            view: 64
        - file:
            path: "[ProgramFiles64Folder]Contoso\\Reporting\\Reporting.dll"
            minVersion: 4.2.0.0

  # a download: the hash is mandatory
  - name: Contoso Agent 3.1
    url: https://downloads.contoso.example/agent-3.1.msi
    sha256: 9f2b6c1e5d0a4c88b3f7a1d2e4c6b8a0d1f3e5a7c9b2d4f6e8a0c1b3d5f7a9c2
    detect:
      - msiProduct:
          upgradeCode: "{7C1E0B7A-5D3F-4B9E-8A21-6D0F4C93E5B1}"
          minVersion: 3.1.0
```

Keys of a custom entry:

| Key | Meaning |
|---|---|
| `source` | `.exe`, `.msi` or `.msu` file in your project, embedded in `setup.exe`. Its SHA-256 is computed at build time (INS3060 if it is missing). |
| `url`, `sha256` | An https link and the 64 hex digit SHA-256 of the file. The hash is required (INS3061). With `bundle.offline: true` the file is downloaded at build time and embedded. |
| `type` | `exe`, `msi` or `msu`. Taken from the file name when omitted. |
| `arguments` | Silent arguments. Defaults: `/qn /norestart` for `msi`, `/quiet /norestart` for `msu`, none for `exe`. |
| `successCodes`, `rebootCodes` | Exit codes that mean success, and the success codes that need a restart. Numbers or `0x` hex. Defaults: 0, 3010 and 1641 (and 2359302, already installed, for `msu`). A restart is deferred to the end, after the MSI. |
| `detect` | Rules that tell whether it is installed. See below. |
| `optional`, `requiresAdmin`, `verifyAfterReboot` | The user may untick it; needs elevation (default `true`); see below. |

Detection rules decide two things: whether to skip the installer, and whether it worked afterwards. A list means every rule must pass. Use `all:` or `any:` to say it explicitly, for an "either of these is enough" check.

| Rule | Keys | Passes when |
|---|---|---|
| `registry` | `key` (starts with `HKLM\` or `HKCU\`), `value`, `equals` or `minVersion`, `view` (`32` or `64`) | The key exists; with `value`, the value exists; with `equals`, it equals the text; with `minVersion`, it is a version at least that high. |
| `file` | `path`, `minVersion` | The file exists, and its file version is at least `minVersion`. The path may start with `[ProgramFilesFolder]`, `[ProgramFiles64Folder]`, `[SystemFolder]`, `[System64Folder]`, `[WindowsFolder]`, `[CommonAppDataFolder]`, `[LocalAppDataFolder]`, `[AppDataFolder]` or use `%ENV%`. |
| `msiProduct` | `productCode` or `upgradeCode` (a GUID), `minVersion` | An installed MSI product matches. With an UpgradeCode, any related product counts. |
| `service` | `name`, `state` (`exists` or `running`) | The service exists, or is running. |
| `driver` | `inf` (file name only), `minVersion` | A package with that original `.inf` name is in the Driver Store, with a driver version at least `minVersion`. |

**Post-install verification.** When an installer returns a success code, `setup.exe` runs the detection rules again. If the product is still not found, the setup stops with exit code `20701` and the message says which rule failed, instead of continuing to an MSI that will not work. Some installers only become visible after a restart: they return 3010 or 1641 and detection fails until then. Add `verifyAfterReboot: true` to that entry and the failed check becomes a warning in the setup log, `setup.exe` asks for a restart at the end, and the install continues. Without it, that case is also 20701.

An entry with no `detect` rules builds with warning INS3049: `setup.exe` cannot tell whether it is installed, installs it every time, and cannot verify it.

## A driver prerequisite

A `driver` entry points at an `.inf`. Installo embeds the whole folder of the `.inf` (the `.sys`, the `.cat`, subfolders) and `setup.exe` installs it with `pnputil /add-driver <inf> /install`, always elevated.

```yaml
prerequisites:
  - name: Contoso Scanner Driver
    driver: drivers/scanner/contoso-scanner.inf
    detect:
      - driver:
          inf: contoso-scanner.inf
          minVersion: 3.0.1.0
    verifyAfterReboot: true
```

- The `.cat` catalog named by `CatalogFile` in the `.inf` must sit next to it (INS3063), and it should be Authenticode signed (INS3064 warns otherwise): Windows refuses unsigned drivers on machines with Secure Boot or driver signature enforcement.
- `arguments` and `type` do not apply to drivers. Default success codes are 0, 3010 (restart needed) and 259, which `pnputil` returns when no device needs the driver or it is already up to date. The `driver` detection rule decides whether that is good enough, so write one.
- The `driver` rule looks the original `.inf` name up in the Driver Store. A driver that is staged but has no device yet still counts as installed.

## Signing with Azure Artifact Signing

Azure Artifact Signing (formerly Trusted Signing) keeps the key in the cloud, which fits the short certificate lifetimes of today.

```yaml
signing:
  provider: azureArtifactSigning
  endpoint: https://eus.codesigning.azure.net
  account: acme-signing
  certificateProfile: acme-public-trust
  # timestampUrl: optional, defaults to http://timestamp.acs.microsoft.com
```

Prerequisites on the build machine: the Windows SDK (`signtool.exe`) and Microsoft's Artifact Signing client tools, which contain the signtool dlib (`Azure.CodeSigning.Dlib.dll` or `Microsoft.ArtifactSigning.Dlib.dll`). Installo looks for it in `%LocalAppData%\Microsoft\MicrosoftArtifactSigningClientTools` and the older `MicrosoftTrustedSigningClientTools` folder, or use `INSTALLO_ARTIFACT_SIGNING_DLIB` with the full path. Authentication uses the Azure identity that the dlib finds, for example `AZURE_TENANT_ID`, `AZURE_CLIENT_ID` and `AZURE_CLIENT_SECRET` in CI, or `az login` on a workstation. No secret appears in the YAML.

In GitHub Actions, with the reusable action from this repository:

```yaml
- uses: shirel11/installo/.github/actions/installo-build@main
  with:
    project: installo.yaml
    signing-env: |
      AZURE_TENANT_ID=${{ secrets.AZURE_TENANT_ID }}
      AZURE_CLIENT_ID=${{ secrets.AZURE_CLIENT_ID }}
      AZURE_CLIENT_SECRET=${{ secrets.AZURE_CLIENT_SECRET }}
```

## Signing with a PFX in CI

Never commit a PFX or its password. Store both as CI secrets and give Installo only the name of the environment variable that holds the password.

```yaml
signing:
  provider: pfxFile
  pfxFile: certs/codesign.pfx
  pfxPasswordEnv: CODESIGN_PFX_PASSWORD
  timestampUrl: http://timestamp.digicert.com
```

GitHub Actions workflow:

```yaml
jobs:
  build:
    runs-on: windows-latest
    steps:
      # pin third-party actions to a full commit SHA in your own workflows
      - uses: actions/checkout@v4
      - name: Restore the certificate
        shell: pwsh
        run: |
          New-Item -ItemType Directory -Force certs | Out-Null
          [IO.File]::WriteAllBytes('certs/codesign.pfx', [Convert]::FromBase64String($env:PFX_BASE64))
        env:
          PFX_BASE64: ${{ secrets.CODESIGN_PFX_BASE64 }}
      - uses: shirel11/installo/.github/actions/installo-build@main
        with:
          project: installo.yaml
          signing-env: |
            CODESIGN_PFX_PASSWORD=${{ secrets.CODESIGN_PFX_PASSWORD }}
```

Other providers: `certificateStore` (needs `thumbprint`, optional `machineStore: true`) and `command` (your own tool; the command must contain `{file}`). Without a `signing` section Installo warns (INS5101) about unsigned binaries it packages.

## Intune and winget outputs

```yaml
outputs:
  intune: true
  winget: true
  wingetPackageId: Acme.Notes
  wingetInstallerUrl: https://downloads.example.com/acme-notes-2.3.0-x64.msi
  guide: true
```

After signing, `installo build` writes into `out\outputs`:

- `<msi name>.intunewin`, ready to upload to Intune as a Windows app (Win32).
- `winget\` with the version, locale and installer manifests. The installer URL is where you publish the signed MSI; without it the manifest holds a placeholder (INS1026, INS6001).
- `<msi name>-deployment-guide.md`: product codes, SHA-256, install, uninstall and repair commands, and the public properties.

Regenerate them for an existing MSI at any time with `installo outputs <msi> [<installo.yaml>]`.

## SBOM, PSADT template and answer file

```yaml
outputs:
  sbom: true
  sbomFormat: both        # cycloneDx (default), spdx or both
  psadt: true
  answers: true
```

Written into `out\outputs` next to the other outputs:

- `<msi name>.cdx.json` (CycloneDX 1.5) and/or `<msi name>.spdx.json` (SPDX 2.3). The product is the main component. Every installed file is listed with its SHA-256 and, for PE files, the version resource. The `prerequisites` are dependencies, and when an installed `<name>.deps.json` exists its NuGet libraries are listed with a `pkg:nuget/...` purl. The output is deterministic: the serial number is a UUID derived from the ProductCode and version, and there is no timestamp unless the environment variable `SOURCE_DATE_EPOCH` is set (SPDX, which requires a creation time, uses 1970-01-01T00:00:00Z without it).
- `psadt\` with `Invoke-AppDeployToolkit.ps1` (PSAppDeployToolkit v4 style), the MSI in `Files\` and a README. It is a template you copy into your own PSADT 4 project; PSADT itself is not included. Install and repair run `Start-ADTMsiProcess` with the MSI and the project properties, uninstall uses the ProductCode, and PSADT writes its logs to its standard log folder.
- `answers\` with `<msi name>-answers.properties` (every public property with type, default and description), and `<msi name>-install-with-answers.ps1` plus `.cmd`, which read the file and run msiexec with correctly quoted properties (msiexec has no response file option). Secret properties (password fields, PFX passwords, service passwords) are left empty; the script takes them from an environment variable of the same name.

Write them for an existing MSI with `installo outputs <msi> <installo.yaml> --sbom --psadt --answers`. Codes: INS6301 to INS6320.

## Group Policy templates and a PDF guide

```yaml
outputs:
  guide:
    pdf: true             # also write <msi name>-deployment-guide.pdf
  admx:
    category: Acme Notes  # default: the product name
    policies:
      - name: EnableTelemetry
        registry: HKLM      # HKLM (computer), HKCU (user) or both
        value: Telemetry
        type: boolean       # boolean (default), text, number or enum
        displayName: Send usage data
        explain: Sends anonymous usage data to Acme.
      - name: UpdateChannel
        registry: HKLM
        value: Channel
        type: enum
        displayName: Update channel
        items:
          - { name: Stable, value: 0 }
          - { name: Beta, value: 1 }
      - name: MaxItems
        registry: both
        value: MaxItems
        type: number
        min: 1
        max: 500
        default: "50"
```

`outputs.admx` writes `admx\<Product>.admx` and `admx\en-US\<Product>.adml` into `out\outputs`. Copy them to `C:\Windows\PolicyDefinitions` (or the central store) to configure the application from Group Policy. Group Policy cannot set MSI properties, so these templates are for the application's own settings: the application must read the registry values. Values go under `Software\Policies\<Manufacturer>\<Product>` unless `key` is set (on the policy or on `admx`); a key outside `Software\Policies` works but gives a warning (INS6330), because Windows does not clean such values up. A boolean policy writes `1` when enabled and `0` when disabled, a number or an enum item that is a whole number writes a DWORD, text and other enum values write a string. Policy names are letters, digits and underscores (INS1190 to INS1193 report mistakes).

`guide: { pdf: true }` (or `installo outputs <msi> <yaml> --pdf`) writes the same guide as a PDF, built by a small built-in writer with the standard Helvetica and Courier fonts and no dependency. The standard fonts cannot show Hebrew or other non-Latin text: then no PDF is written, INS6340 says why, and the Markdown guide has the full text. The PDF is deterministic (no dates).

## Upgrade with a baseline

Keep every released MSI. Point the build at the last one and the Upgrade Guard checks that installed copies will upgrade cleanly.

```yaml
upgrade:
  baseline: releases/Acme-Notes-2.2.0-x64.msi
  allowDowngrade: false
  allowSameVersionUpgrade: false
```

Or pass it on the command line, which overrides the YAML:

```powershell
installo build --baseline releases\Acme-Notes-2.2.0-x64.msi
```

The build writes `<msi>.upgrade-report.md` next to the MSI. To compare two MSIs without building: `installo diff old.msi new.msi --report report.md`. To prove it end to end, run `installo test --baseline releases\Acme-Notes-2.2.0-x64.msi`, which installs the old version, upgrades, repairs and uninstalls in Windows Sandbox. See [upgrades](upgrades.md) for the rules behind it.

## Troubleshoot a failed install with installo log

A user says "the install failed". Get a verbose log, run `installo log` on it and read the answer instead of the 3000 lines.

Where a log comes from:

```powershell
# any MSI: ask msiexec for a verbose log
msiexec /i AcmeNotes.msi /l*v C:\Temp\install.log

# with setup.exe: the setup log, and next to it <name>-msi.log from msiexec
.\AcmeNotes-setup.exe /log C:\Temp\acme.log     # also writes C:\Temp\acme-msi.log

# in Windows Sandbox: installo test keeps one log per step in its logs folder
installo test --baseline releases\Acme-Notes-2.2.0-x64.msi
```

Then:

```powershell
installo log C:\Temp\install.log
```

```
Log:      C:\Temp\install.log
Product:  Acme Notes 2.3.0
Result:   Failed (exit code 1603)
Failed in: StartServices, log line 1342
Error:    1920: Service 'Acme Sync' (AcmeSync) failed to start. Verify that you have sufficient privileges to start system services.
Meaning:  Service failed to start. A service installed by the package did not start.
Fix:      Check the service account rights ('Log on as a service'), the executable path, missing dependencies, and the Windows Event Log (System/Application) for the real reason.
Exit 1603: Fatal error during installation. Generic failure. The real cause is the action that failed, see the failing action and the error near it.
Slowest actions:
    14s  InstallFiles
Full details: run with --verbose
```

(An abbreviated example.) The exit code 1603 says little; the failing action and the error next to it say a lot. `--verbose` adds the last 30 lines before the failure and the final properties (secrets are shown as `********`). `--format json` gives the same analysis to a script, with INS8001 to INS8004 diagnostics.

Other things it recognizes: a result that needs a restart (exit code 3010, reported as success), files held by a running process, another installation in progress (1618), a different version already installed (1638), and a log that is cut off.

When the product is already on the machine and something is wrong with it, look at the machine instead of a log:

```powershell
installo doctor "Acme Notes"        # or a product code or an UpgradeCode
```

`doctor` reads, never changes: it checks that the cached MSI exists (without it repair and uninstall fail), which components lost their key path, whether two versions share the UpgradeCode, the Add/Remove Programs entry and pending restarts. Findings are INS81xx, listed in [diagnostics](diagnostics.md#ins8xxx-log-analysis-and-installed-product-check).

## Copy a folder the user chose into the install folder

The user points at the folder of a vendor toolkit. Setup checks that it is the right folder, copies all of it next to the product, and installs the product files in a sub folder. Uninstall removes only what setup copied.

```yaml
files:
  - source: bin
    target: MillPM

pages:
  - id: toolkit
    title: Choose the Toolkit
    fields:
      - id: TOOLKIT_PATH
        label: Toolkit folder
        type: path
        required: true
        checks:
          - folderExists: true
            message: Choose an existing folder.
          - contains: ["bin\\Toolkit.exe", "config\\*.json"]
            message: This is not a Contoso Toolkit folder.

steps:
  - id: toolkit
    copy: "[TOOLKIT_PATH]"
    to: "[INSTALLDIR]"
    on: [install, upgrade]
    status: Copying the Contoso Toolkit
```

A silent install passes the folder with `TOOLKIT_PATH=D:\Toolkit` and fails at the start when the checks fail. An upgrade keeps the copied content and replaces the product files. See [checks and steps](steps.md).

