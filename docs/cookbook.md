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
- [Custom pages and settings](#custom-pages-and-settings)
- [Prerequisites bundle](#prerequisites-bundle)
- [Signing with Azure Artifact Signing](#signing-with-azure-artifact-signing)
- [Signing with a PFX in CI](#signing-with-a-pfx-in-ci)
- [Intune and winget outputs](#intune-and-winget-outputs)
- [Upgrade with a baseline](#upgrade-with-a-baseline)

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

Firewall rules are added on install and removed on uninstall, with rollback. A rule needs a program, a port, or both; a port cannot be combined with `protocol: any`.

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

## Custom pages and settings

Custom wizard pages (a `pages:` section with typed fields and built-in checks) exist in the project model but the YAML parser does not accept them yet: `installo lint` reports INS1002 for the `pages` key. Until they land, collect settings with public properties, which is also what pages will use underneath:

```yaml
properties:
  DB_SERVER: localhost
  DB_NAME: Acme

configEdits:
  - file: appsettings.json
    path: /ConnectionStrings/Default
    value: "Server=[DB_SERVER];Database=[DB_NAME];Integrated Security=true"
```

IT passes them on the command line (`msiexec /i Acme.msi /qn DB_SERVER=sql01`). The generated [deployment guide](#intune-and-winget-outputs) lists the install, uninstall and repair commands.

## Prerequisites bundle

A setup bundle that installs prerequisites (for example the .NET Desktop Runtime or the VC++ redistributable) before the MSI is planned: the `prerequisites` and `bundle` keys exist in the model only and are not accepted by the parser yet. For now, deploy prerequisites as separate packages (an Intune dependency, a winget dependency, or your software distribution tool) and publish self-contained if the target machines may lack the runtime.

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
- uses: installo/installo/.github/actions/installo-build@main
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
      - uses: installo/installo/.github/actions/installo-build@main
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
