# YAML reference

> This file is generated from [`schema/installo.schema.json`](../schema/installo.schema.json) by [`tools/generate-yaml-reference.ps1`](../tools/generate-yaml-reference.ps1). Do not edit it by hand: change the schema and run the script again.

Schema: Installo project file (installo.yaml), schema version 1. Describes an MSI package.

Add this line at the top of `installo.yaml` for completion and validation in editors that use the YAML language server:

```yaml
# yaml-language-server: $schema=https://raw.githubusercontent.com/installo/installo/main/schema/installo.schema.json
```

Paths in the file are relative to the folder that contains `installo.yaml`. Properties are written in square brackets, for example `[INSTALLDIR]`.

## Sections

| Section | Kind | Description |
|---|---|---|
| [`$schema`](#top-level-keys) | string | Optional schema reference for editors. |
| [`schemaVersion`](#top-level-keys) | constant | Version of the YAML format. Only 1 exists today. |
| [`product`](#top-level-keys) | object ([product](#product)) | Product identity and metadata. |
| [`platform`](#top-level-keys) | enum | Target architecture. |
| [`scope`](#top-level-keys) | enum | perMachine installs for all users (needs admin), perUser installs for the current user, dual lets the user choose. |
| [`installDir`](#top-level-keys) | string | Install directory template. MSI properties go in square brackets. |
| [`files`](#top-level-keys) | list of string or object ([fileSet](#fileset)) | Files to install. At least one entry. An entry can be just a source path. |
| [`shortcuts`](#top-level-keys) | list of object ([shortcut](#shortcut)) | Shortcuts to installed files. |
| [`registry`](#top-level-keys) | list of object ([registryValue](#registryvalue)) | Registry values to write. |
| [`environment`](#top-level-keys) | list of object ([environmentVariable](#environmentvariable)) | Environment variable changes. |
| [`services`](#top-level-keys) | list of object ([service](#service)) | Windows services to install. |
| [`features`](#top-level-keys) | list of object ([feature](#feature)) | Selectable features. When omitted, one implicit required feature named Main is used. |
| [`upgrade`](#top-level-keys) | object ([upgrade](#upgrade)) | Upgrade behaviour. |
| [`properties`](#top-level-keys) | map of text to string or number or boolean | Extra MSI properties (NAME: value). |
| [`ui`](#top-level-keys) | object ([ui](#ui)) | Installer UI settings. |
| [`signing`](#top-level-keys) | object ([signing](#signing)) | Code signing. Secrets are never written here, only environment variable names. |
| [`outputs`](#top-level-keys) | object ([outputs](#outputs)) | Extra deployment outputs. |
| [`firewall`](#top-level-keys) | list of object ([firewallRule](#firewallrule)) | Windows Firewall rules added on install and removed on uninstall. |
| [`urlReservations`](#top-level-keys) | list of object ([urlReservation](#urlreservation)) | http.sys URL reservations. |
| [`scheduledTasks`](#top-level-keys) | list of object ([scheduledTask](#scheduledtask)) | Scheduled tasks registered from Task Scheduler XML files. |
| [`configEdits`](#top-level-keys) | list of object ([configEdit](#configedit)) | Values written into installed config files at install time. |
| [`permissions`](#top-level-keys) | list of object ([permission](#permission)) | Permissions granted on folders, registry keys or services. |
| [`pages`](#top-level-keys) | list of object ([page](#page)) | Custom wizard pages shown between the install folder page and the Ready page. Every field is a public property. |
| [`prerequisites`](#top-level-keys) | list of string or object | Runtimes installed by setup.exe before the MSI (catalog ids). A setup.exe is built next to the MSI when this list is not empty. |
| [`iis`](#top-level-keys) | object ([iis](#iis)) | IIS hosting for ASP.NET Core and classic sites (per-machine packages only): application pools, new sites, and applications or virtual directories below an existing site. IIS must be turned on before the install. Only objects this package created are removed on uninstall. |
| [`bundle`](#top-level-keys) | object | setup.exe (bootstrapper) settings. Only used when prerequisites exist. |

## Top-level keys

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `$schema` | string | no | - | - | Optional schema reference for editors. |
| `schemaVersion` | constant | no | `1` | `1` | Version of the YAML format. Only 1 exists today. |
| `product` | object ([product](#product)) | yes | - | - | Product identity and metadata. |
| `platform` | enum | no | `"x64"` | `x86`, `x64`, `arm64` | Target architecture. |
| `scope` | enum | no | `"perMachine"` | `perMachine`, `perUser`, `dual` | perMachine installs for all users (needs admin), perUser installs for the current user, dual lets the user choose. |
| `installDir` | string | no | `"[ProgramFiles]\[Manufacturer]\[ProductName]"` | - | Install directory template. MSI properties go in square brackets. |
| `files` | list of string or object ([fileSet](#fileset)) | yes | - | at least 1 item(s); items: min length 1 | Files to install. At least one entry. An entry can be just a source path. |
| `shortcuts` | list of object ([shortcut](#shortcut)) | no | - | - | Shortcuts to installed files. |
| `registry` | list of object ([registryValue](#registryvalue)) | no | - | - | Registry values to write. |
| `environment` | list of object ([environmentVariable](#environmentvariable)) | no | - | - | Environment variable changes. |
| `services` | list of object ([service](#service)) | no | - | - | Windows services to install. |
| `features` | list of object ([feature](#feature)) | no | - | - | Selectable features. When omitted, one implicit required feature named Main is used. |
| `upgrade` | object ([upgrade](#upgrade)) | no | - | - | Upgrade behaviour. |
| `properties` | map of text to string or number or boolean | no | - | - | Extra MSI properties (NAME: value). |
| `ui` | object ([ui](#ui)) | no | - | - | Installer UI settings. |
| `signing` | object ([signing](#signing)) | no | - | - | Code signing. Secrets are never written here, only environment variable names. |
| `outputs` | object ([outputs](#outputs)) | no | - | - | Extra deployment outputs. |
| `firewall` | list of object ([firewallRule](#firewallrule)) | no | - | - | Windows Firewall rules added on install and removed on uninstall. |
| `urlReservations` | list of object ([urlReservation](#urlreservation)) | no | - | - | http.sys URL reservations. |
| `scheduledTasks` | list of object ([scheduledTask](#scheduledtask)) | no | - | - | Scheduled tasks registered from Task Scheduler XML files. |
| `configEdits` | list of object ([configEdit](#configedit)) | no | - | - | Values written into installed config files at install time. |
| `permissions` | list of object ([permission](#permission)) | no | - | - | Permissions granted on folders, registry keys or services. |
| `pages` | list of object ([page](#page)) | no | - | - | Custom wizard pages shown between the install folder page and the Ready page. Every field is a public property. |
| `prerequisites` | list of string or object | no | - | items: `dotnet-runtime-8`, `dotnet-runtime-9`, `dotnet-runtime-10`, `dotnet-desktop-8`, `dotnet-desktop-9`, `dotnet-desktop-10`, `aspnetcore-8`, `aspnetcore-9`, `aspnetcore-10`, `vcredist-2015-2022`, `webview2`, `windows-app-sdk-2.7` | Runtimes installed by setup.exe before the MSI (catalog ids). A setup.exe is built next to the MSI when this list is not empty. |
| `iis` | object ([iis](#iis)) | no | - | - | IIS hosting for ASP.NET Core and classic sites (per-machine packages only): application pools, new sites, and applications or virtual directories below an existing site. IIS must be turned on before the install. Only objects this package created are removed on uninstall. |
| `bundle` | object | no | - | - | setup.exe (bootstrapper) settings. Only used when prerequisites exist. |

No other keys are allowed.

### prerequisites[] with `id`

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `id` | string | yes | - | `dotnet-runtime-8`, `dotnet-runtime-9`, `dotnet-runtime-10`, `dotnet-desktop-8`, `dotnet-desktop-9`, `dotnet-desktop-10`, `aspnetcore-8`, `aspnetcore-9`, `aspnetcore-10`, `vcredist-2015-2022`, `webview2`, `windows-app-sdk-2.7` |  |
| `optional` | boolean | no | `false` | - | The user may untick it on the prerequisites page. |
| `verifyAfterReboot` | boolean | no | `false` | - | When detection still fails after a restart-required result, warn and force a restart prompt instead of failing. |

No other keys are allowed.

### prerequisites[] with `name`

A custom prerequisite: exactly one of source, url (with sha256) or driver.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `name` | string | yes | - | min length 1 | Display name. |
| `source` | string | no | - | - | exe, msi or msu file embedded in setup.exe (relative to the project folder). |
| `url` | string | no | - | pattern `^https://` | https download link; needs sha256. Embedded instead when bundle.offline is true. |
| `sha256` | string | no | - | pattern `^[0-9a-fA-F]{64}$` |  |
| `type` | enum | no | - | `exe`, `msi`, `msu` | Installer kind; derived from the file name when omitted. |
| `driver` | string | no | - | pattern `\.[iI][nN][fF]$` | Driver .inf; its whole folder (inf, sys, cat) is embedded and installed with pnputil /add-driver /install. |
| `arguments` | string | no | - | - | Silent installer arguments. msi defaults to /qn /norestart. |
| `successCodes` | list of integer or string | no | - | - | Exit codes that mean success. |
| `rebootCodes` | list of integer or string | no | - | - | Success codes that mean a restart is needed (deferred to the end). |
| `detect` | list of object ([prerequisiteRule](#prerequisiterule)) or object | no | - | at least 1 item(s); items: at least 1 entry | Rules that tell whether it is installed (also used to verify after the install). A list means all must pass; use { any: [...] } for OR. |
| `optional` | boolean | no | `false` | - |  |
| `requiresAdmin` | boolean | no | `true` | - |  |
| `verifyAfterReboot` | boolean | no | `false` | - |  |

No other keys are allowed.

### prerequisites[].detect

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `all` | list of object ([prerequisiteRule](#prerequisiterule)) | no | - | at least 1 item(s); items: at least 1 entry |  |
| `any` | list of object ([prerequisiteRule](#prerequisiterule)) | no | - | at least 1 item(s); items: at least 1 entry |  |

No other keys are allowed.

### bundle

setup.exe (bootstrapper) settings. Only used when prerequisites exist.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `offline` | boolean | no | `false` | - | Embed every prerequisite so setup.exe works without internet. |
| `fileName` | string | no | - | pattern `^[^\\/:*?"<>\|]+\.[eE][xX][eE]$` | Output file name, default &lt;ProductName>-&lt;Version>-&lt;platform>-setup.exe. |
| `accent` | string | no | - | pattern `^#[0-9A-Fa-f]{6}$` | Accent color of the setup.exe window as #RRGGBB. Default: the Windows accent color. |

No other keys are allowed.

## product

Used by: `product`.

Product identity and metadata.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `name` | string | yes | - | min length 1 | Product display name. |
| `manufacturer` | string | yes | - | min length 1 | Company name. |
| `version` | string | yes | - | pattern `^(from-assembly\|\d{1,3}\.\d{1,3}\.\d{1,5}(\.\d{1,5})?)$` | major.minor.build[.revision] (major and minor up to 255, build and revision up to 65535), or 'from-assembly'. Upgrades ignore the 4th field. |
| `upgradeCode` | string | yes | - | pattern `^\{?[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}?$` | Stable GUID that identifies this product family across versions. Generate once, never change. |
| `description` | string | no | - | - | Short description. |
| `icon` | string | no | - | - | Path to the product icon, relative to this file. |
| `license` | string | no | - | - | Path to a .rtf or .md license, relative to this file. |
| `helpUrl` | string | no | - | - | Help link. |
| `supportUrl` | string | no | - | - | Support link. |
| `language` | integer | no | `1033` | - | Language LCID. |

No other keys are allowed.

## fileSet

Used by: `files`.

A folder, file or glob to install.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `source` | string | yes | - | min length 1 | Folder, file or glob, relative to this file. |
| `target` | string | no | `""` | - | Install subfolder relative to installDir. |
| `exclude` | string or list of string | no | - | - | Globs to leave out. |
| `feature` | string | no | - | - | Id of the feature that owns these files. |

No other keys are allowed.

## shortcut

Used by: `shortcuts`.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `name` | string | yes | - | min length 1 | Shortcut name. |
| `target` | string | yes | - | min length 1 | Relative path of an installed file. |
| `location` | enum | no | `"startMenu"` | `startMenu`, `desktop`, `startup` | Where to create the shortcut. |
| `arguments` | string | no | - | - | Command line arguments. |
| `description` | string | no | - | - | Tooltip text. |
| `icon` | string | no | - | - | Icon path. |
| `workingDirectory` | string | no | - | - | Start-in folder. |

No other keys are allowed.

## registryValue

Used by: `registry`.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `root` | enum | yes | - | `HKLM`, `HKCU`, `HKCR`, `HKU`, `HKMU`, `hklm`, `hkcu`, `hkcr`, `hku`, `hkmu` | Hive. HKMU means HKLM for per-machine installs and HKCU for per-user installs. |
| `key` | string | yes | - | min length 1 | Key path below the hive. |
| `name` | string | no | - | - | Value name. Omit for the default value. |
| `value` | string or number or boolean | yes | - | - | Value text. dword and qword take unsigned numbers, binary takes a hex string, multiString separates items with a newline. |
| `type` | enum | no | `"string"` | `string`, `expandString`, `dword`, `qword`, `multiString`, `binary` | Registry value type. |
| `feature` | string | no | - | - | Id of the owning feature. |

No other keys are allowed.

## environmentVariable

Used by: `environment`.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `name` | string | yes | - | min length 1 | Variable name. |
| `value` | string | yes | - | min length 1 | Value to set, append or prepend. |
| `action` | enum | no | `"set"` | `set`, `append`, `prepend` | How to apply the value. |
| `system` | boolean | no | - | - | True for the machine environment, false for the user environment. Defaults to true unless scope is perUser. |

No other keys are allowed.

## service

Used by: `services`.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `name` | string | yes | - | min length 1 | Service name. |
| `displayName` | string | no | - | - | Display name. |
| `description` | string | no | - | - | Service description. |
| `executable` | string | yes | - | min length 1 | Relative path of the installed service executable. |
| `arguments` | string | no | - | - | Command line arguments. |
| `account` | string | no | `"LocalService"` | - | Account to run as: LocalService, NetworkService, LocalSystem, a virtual account such as 'NT SERVICE\MyService', or DOMAIN\user. |
| `password` | string | no | - | - | Password for a user account (secret). |
| `start` | enum | no | `"auto"` | `auto`, `delayedAuto`, `manual`, `disabled` | Start type. |
| `dependencies` | string or list of string | no | - | - | Names of services this service depends on. |

No other keys are allowed.

## feature

Used by: `features`.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `id` | string | yes | - | pattern `^[A-Za-z_][A-Za-z0-9_.]{0,71}$` | Feature id (MSI identifier). |
| `title` | string | no | - | - | Title shown in the installer UI. Defaults to the id. |
| `description` | string | no | - | - | Description shown in the installer UI. |
| `default` | boolean | no | `true` | - | Selected by default. |
| `required` | boolean | no | `false` | - | Cannot be deselected. |

No other keys are allowed.

## upgrade

Used by: `upgrade`.

Upgrade behaviour.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `allowDowngrade` | boolean | no | `false` | - | Allow installing an older version over a newer one. |
| `allowSameVersionUpgrade` | boolean | no | `false` | - | Allow reinstalling the same version as an upgrade. |
| `baseline` | string | no | - | - | Previous released MSI (relative to this file) that the Upgrade Guard compares against. |

No other keys are allowed.

## ui

Used by: `ui`.

Installer UI settings.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `style` | enum | no | `"modern"` | `modern`, `classic`, `none` | modern is the embedded Direct2D UI (falls back to classic), classic is the standard dialogs, none shows only a progress bar. |
| `logo` | string | no | - | - | PNG shown by the modern UI, relative to this file. Ignored when style is none. |
| `launchAfterInstall` | string | no | - | - | Installed file (relative to INSTALLDIR) offered as 'Launch now' on the finish page. |

No other keys are allowed.

## signing

Used by: `signing`.

Code signing. Secrets are never written here, only environment variable names.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `provider` | enum | yes | - | `certificateStore`, `pfxFile`, `azureArtifactSigning`, `command` | Signing method. Each provider needs its own fields. |
| `thumbprint` | string | no | - | - | Certificate thumbprint (certificateStore, required). |
| `machineStore` | boolean | no | `false` | - | Use the machine certificate store instead of the user store (certificateStore). |
| `pfxFile` | string | no | - | - | PFX path relative to this file (pfxFile, required). |
| `pfxPasswordEnv` | string | no | - | - | Name of the environment variable that holds the PFX password (pfxFile, required). Never put the password itself in the file. |
| `endpoint` | string | no | - | - | Artifact Signing endpoint URL, for example https://eus.codesigning.azure.net (azureArtifactSigning, required). |
| `account` | string | no | - | - | Artifact Signing account name (azureArtifactSigning, required). |
| `certificateProfile` | string | no | - | - | Artifact Signing certificate profile name (azureArtifactSigning, required). |
| `command` | string | no | - | - | External signing command; must contain {file} (command, required). |
| `timestampUrl` | string | no | - | - | RFC 3161 timestamp server. Omit to use the provider default. |
| `signFiles` | boolean | no | `true` | - | Also sign unsigned binaries before they are packaged. |

No other keys are allowed.

## outputs

Used by: `outputs`.

Extra deployment outputs.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `intune` | boolean | no | `false` | - | Write a .intunewin package. |
| `winget` | boolean | no | `false` | - | Write winget manifests. Set wingetInstallerUrl too, otherwise the manifest gets a placeholder. |
| `wingetPackageId` | string | no | - | - | Override for the winget PackageIdentifier, for example Acme.Agent. |
| `wingetInstallerUrl` | string | no | - | - | Public download URL of the MSI for the winget manifest. |
| `guide` | boolean | no | `true` | - | Write the Markdown IT deployment guide. |

No other keys are allowed.

## firewallRule

Used by: `firewall`.

A firewall rule. Needs a program, a port, or both.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `name` | string | yes | - | min length 1 | Rule display name. |
| `program` | string | no | - | - | Installed program, relative to INSTALLDIR. |
| `port` | string or integer | no | - | - | Port (8080), range (5000-5010) or comma list (80,443). Not allowed with protocol any. |
| `protocol` | enum | no | `"tcp"` | `tcp`, `udp`, `any` | Protocol. |
| `direction` | enum | no | `"in"` | `in`, `out` | Traffic direction. |
| `profiles` | string | no | `"all"` | - | all, or a comma list of domain, private, public. |
| `remoteAddresses` | string | no | - | - | Remote scope, for example LocalSubnet. Omit for any. |
| `feature` | string | no | - | - | Id of the owning feature. |

No other keys are allowed.

## urlReservation

Used by: `urlReservations`.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `url` | string | yes | - | pattern `^https?://.*/$` | URL prefix starting with http:// or https:// and ending with '/', for example http://+:8080/. |
| `account` | string | no | - | - | Account allowed to listen. Defaults to the first service account. |

No other keys are allowed.

## scheduledTask

Used by: `scheduledTasks`.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `path` | string | yes | - | min length 1 | Task folder and name, for example \Acme\Updater. |
| `definition` | string | yes | - | min length 1 | Task Scheduler XML file, relative to this file. |

No other keys are allowed.

## configEdit

Used by: `configEdits`.

Sets a value in an installed JSON or XML file.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `file` | string | yes | - | min length 1 | Installed file relative to INSTALLDIR. |
| `format` | enum | no | - | `json`, `xml` | File format. Inferred from the extension when omitted (.json is JSON, .xml and .config are XML). |
| `path` | string | yes | - | min length 1 | JSON pointer starting with '/' (json) or an XPath 1.0 expression (xml). |
| `value` | string or number or boolean | no | - | - | New value. May reference properties such as [LOG_LEVEL]. Optional for type null. |
| `type` | enum | no | `"string"` | `string`, `number`, `boolean`, `null`, `raw` | JSON value type. |

No other keys are allowed.

## permission

Used by: `permissions`.

Grants rights on exactly one of path, registry or service, with either a grant map or a raw sddl string.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `path` | string | no | - | - | Folder or file relative to INSTALLDIR (or a [Property] path). |
| `registry` | string | no | - | - | Registry key such as HKLM\Software\Acme. |
| `service` | string | no | - | - | Name of a service installed by the package. |
| `grant` | map of text to [permissionRight](#permissionright) or list of [permissionRight](#permissionright) | no | - | at least 1 entry; values: see [permissionRight](#permissionright); at least 1 item(s); items: see [permissionRight](#permissionright) | Account to one right or a list of rights. |
| `sddl` | string | no | - | min length 1 | Raw SDDL written as is into MsiLockPermissionsEx. Mutually exclusive with grant. SYSTEM and Administrators are NOT added automatically: a protected DACL (D:P) without full control for SY and BA can lock out servicing. May contain [Property] references. |

Exactly one of these is required: `grant` or `sddl`.

No other keys are allowed.

## permissionRight

Used by: `permissions.grant`.

A simple level or a detailed right (case-insensitive). Generic and standard rights (genericAll, genericRead, genericWrite, genericExecute, delete, readPermissions, changePermissions, takeOwnership, synchronize) fit every target. Paths: read, modify, full, readData, listDirectory, writeData, createFiles, appendData, createSubdirectories, readExtendedAttributes, writeExtendedAttributes, execute, traverse, deleteChild, readAttributes, writeAttributes. Registry keys: read, modify, full, keyRead, keyWrite, keyAll, queryValue, setValue, createSubkeys, enumerateSubkeys, notify, createLink. Services: start-stop, full, serviceQueryConfig, serviceChangeConfig, serviceQueryStatus, serviceEnumerateDependents, serviceStart, serviceStop, servicePauseContinue, serviceInterrogate, serviceUserDefinedControl.

Allowed values:

`genericAll`, `genericRead`, `genericWrite`, `genericExecute`, `delete`, `readPermissions`, `changePermissions`, `takeOwnership`, `synchronize`, `read`, `modify`, `full`, `readData`, `listDirectory`, `writeData`, `createFiles`, `appendData`, `createSubdirectories`, `readExtendedAttributes`, `writeExtendedAttributes`, `execute`, `traverse`, `deleteChild`, `readAttributes`, `writeAttributes`, `keyRead`, `keyWrite`, `keyAll`, `queryValue`, `setValue`, `createSubkeys`, `enumerateSubkeys`, `notify`, `createLink`, `serviceQueryConfig`, `serviceChangeConfig`, `serviceQueryStatus`, `serviceEnumerateDependents`, `serviceStart`, `serviceStop`, `servicePauseContinue`, `serviceInterrogate`, `serviceUserDefinedControl`, `start-stop`

## page

Used by: `pages`.

A custom wizard page built from fields.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `id` | string | yes | - | pattern `^[A-Za-z_][A-Za-z0-9_]{0,71}$` | Page id (identifier, unique). |
| `title` | string | yes | - | min length 1 | Page title. |
| `description` | string | no | - | - | Text under the title. |
| `when` | string | no | - | min length 1 | MSI condition. The page is shown only when it holds, for example &Server=3 (feature selected) or DB_AUTH = "SQL". |
| `fields` | list of object ([pageField](#pagefield)) | yes | - | at least 1 item(s) |  |
| `actions` | list of object ([pageAction](#pageaction)) | no | - | - | Buttons that run a built-in check (modern UI only). |

No other keys are allowed.

## pageField

Used by: `pages.fields`.

One input. Its value is stored in the public property named by id.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `id` | string | yes | - | pattern `^[A-Z_][A-Z0-9_]{0,71}$` | Public property name (upper case), unique across all pages. |
| `label` | string | no | - | - | Label next to the input. Defaults to the id. |
| `type` | enum | no | `"text"` | `text`, `password`, `number`, `port`, `path`, `choice`, `checkbox`, `url`, `email` |  |
| `default` | string or number or boolean | no | - | - | Initial value. Ignored for password. For a checkbox use true or false. |
| `required` | boolean | no | `false` | - | The page cannot continue while the field is empty. |
| `when` | string | no | - | min length 1 | MSI condition. The field is shown only when it holds, for example DB_AUTH = "SQL". |
| `options` | list of string or number | no | - | at least 1 item(s) | Values of a choice field (radio buttons up to 4, otherwise a list). |
| `pattern` | string | no | - | - | .NET regular expression the value must match (modern UI only). |
| `min` | integer | no | - | - | Minimum of a number field (modern UI only). |
| `max` | integer | no | - | - | Maximum of a number field (modern UI only). |
| `hint` | string | no | - | - | Help text under the input. |

No other keys are allowed.

## pageAction

Used by: `pages.actions`.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `label` | string | yes | - | min length 1 | Button text. |
| `run` | enum | yes | - | `test-sql`, `test-port`, `test-http`, `test-path` | Built-in check to run. |
| `arguments` | string | no | - | - | Check arguments with [PROPERTY] references, for example Server=[DB_SERVER],[DB_PORT];User=[DB_USER];Password=[DB_PASS];Auth=[DB_AUTH]. |

No other keys are allowed.

## prerequisiteRule

Used by: `prerequisites.detect`, `prerequisites.detect.all`, `prerequisites.detect.any`.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `registry` | object | no | - | - |  |
| `file` | object | no | - | - |  |
| `msiProduct` | object | no | - | - |  |
| `service` | object | no | - | - |  |
| `driver` | object | no | - | - |  |

No other keys are allowed.

### prerequisiteRule.registry

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `key` | string | yes | - | pattern `^(HKLM\|HKCU\|HKEY_LOCAL_MACHINE\|HKEY_CURRENT_USER)\\` |  |
| `value` | string | no | - | - |  |
| `equals` | string | no | - | - |  |
| `minVersion` | string | no | - | pattern `^\d+(\.\d+){0,3}$` |  |
| `view` | enum | no | - | `32`, `64` |  |

No other keys are allowed.

### prerequisiteRule.file

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `path` | string | yes | - | - | May start with [ProgramFilesFolder], [ProgramFiles64Folder], [SystemFolder], [System64Folder], [WindowsFolder], [CommonAppDataFolder], [LocalAppDataFolder], [AppDataFolder] or use %ENV%. |
| `minVersion` | string | no | - | - |  |

No other keys are allowed.

### prerequisiteRule.msiProduct

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `productCode` | string | no | - | - |  |
| `upgradeCode` | string | no | - | - |  |
| `minVersion` | string | no | - | - |  |

No other keys are allowed.

### prerequisiteRule.service

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `name` | string | yes | - | - |  |
| `state` | enum | no | - | `exists`, `running` |  |

No other keys are allowed.

### prerequisiteRule.driver

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `inf` | string | yes | - | - | Original .inf file name, matched in the Driver Store. |
| `minVersion` | string | no | - | - |  |

No other keys are allowed.

## iis

Used by: `iis`.

IIS hosting for ASP.NET Core and classic sites (per-machine packages only): application pools, new sites, and applications or virtual directories below an existing site. IIS must be turned on before the install. Only objects this package created are removed on uninstall.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `appPools` | list of object ([iisAppPool](#iisapppool)) | no | - | - | Application pools. |
| `sites` | list of object ([iisSite](#iissite)) | no | - | - | New sites. The physical path is a folder below the install folder. |
| `applications` | list of object ([iisApplication](#iisapplication)) | no | - | - | Applications or virtual directories below a site (an existing site such as Default Web Site, or a site defined in this section). |

No other keys are allowed.

## iisAppPool

Used by: `iis.appPools`.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `name` | string | yes | - | pattern `^[A-Za-z0-9 ._-]{1,64}$` | Pool name (letters, digits, space, '.', '_' and '-'). |
| `managedRuntime` | enum | no | `"none"` | `none`, `v4.0` | none (no managed code, the right choice for ASP.NET Core) or v4.0 (classic ASP.NET 4.x). |
| `pipeline` | enum | no | `"integrated"` | `integrated`, `classic` | Managed pipeline mode. |
| `identity` | string | no | `"ApplicationPoolIdentity"` | - | ApplicationPoolIdentity, LocalService, NetworkService, LocalSystem, or an account written DOMAIN\user, .\user or user@domain (then 'password' is required). LocalSystem gives a warning. |
| `password` | string | no | - | pattern `^\[[A-Z_][A-Z0-9_.]*\]$` | Password of an account identity, written as a property such as "[POOL_PASSWORD]". The property is hidden (kept out of the log) and set on the msiexec command line. Never write the password itself. |
| `startMode` | enum | no | `"onDemand"` | `onDemand`, `alwaysRunning` | When the worker process starts. |
| `idleTimeoutMinutes` | integer | no | - | - | Minutes without requests before the worker process stops. 0 keeps it running. Omit for the IIS default (20). |
| `recycleMinutes` | integer | no | - | - | Periodic restart interval in minutes. 0 turns the interval off. Omit for the IIS default (1740). |
| `recycleAt` | list of string | no | - | items: pattern `^([01][0-9]\|2[0-3]):[0-5][0-9]$` | Daily restart times, HH:mm. When given without recycleMinutes the interval is turned off. |
| `existing` | enum | no | `"fail"` | `fail`, `reuse` | A pool with this name that exists before the install: fail stops the install with a clear message, reuse uses it as it is. A pool that existed is never removed on uninstall. |
| `feature` | string | no | - | - | Feature id; default is the main feature. |

No other keys are allowed.

## iisSite

Used by: `iis.sites`.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `name` | string | yes | - | pattern `^[A-Za-z0-9 ._-]{1,64}$` | Site name. |
| `path` | string | yes | - | - | Folder below the install folder, for example web or [INSTALLDIR]web. Use . for the install folder itself. The folder must contain installed files. |
| `appPool` | string | no | - | - | Application pool of the site (a pool of this section or an existing one). Omit for the IIS default. |
| `bindings` | list of object ([iisBinding](#iisbinding)) | yes | - | at least 1 item(s) | Bindings of the site. |
| `existing` | enum | no | `"fail"` | `fail`, `reuse` | A site with this name that exists before the install: fail stops the install, reuse uses it as it is (and never removes it). |
| `feature` | string | no | - | - | Feature id; default is the main feature. |

No other keys are allowed.

## iisBinding

Used by: `iis.sites.bindings`.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `protocol` | enum | no | `"http"` | `http`, `https` | Binding protocol. |
| `ip` | string | no | `"*"` | - | IP address, * for all. |
| `port` | integer or string | no | - | - | Port, or a property such as "[HTTPS_PORT]". Default 80 for http and 443 for https. |
| `host` | string | no | - | - | Host name such as www.example.com or *.example.com, or a property. Omit for any host. |
| `certificate` | string | no | - | - | https only (required): 40 digit SHA-1 thumbprint of a certificate in the computer store, or a property such as "[CERT_THUMBPRINT]". The certificate must be installed before this package. |
| `certificateStore` | enum | no | `"My"` | `My`, `WebHosting` | https only: the computer store that holds the certificate. |
| `requireSni` | boolean | no | `false` | - | https only: require Server Name Indication. Needs host. |

No other keys are allowed.

## iisApplication

Used by: `iis.applications`.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `site` | string | yes | - | - | Site name, for example Default Web Site. |
| `path` | string | yes | - | pattern `^(/[A-Za-z0-9._~ -]+)+$` | URL path such as /acme (no trailing slash). |
| `physicalPath` | string | yes | - | - | Folder below the install folder, for example web or [INSTALLDIR]web. Use . for the install folder itself. |
| `appPool` | string | no | - | - | Application pool (applications only). Omit to use the pool of the site. |
| `type` | enum | no | `"application"` | `application`, `virtualDirectory` | application, or a virtual directory below the root application of the site. |
| `existing` | enum | no | `"fail"` | `fail`, `reuse` | An application or virtual directory with this path that exists before the install: fail or reuse. |
| `feature` | string | no | - | - | Feature id; default is the main feature. |

No other keys are allowed.
