# YAML reference

> This file is generated from [`schema/installo.schema.json`](../schema/installo.schema.json) by [`tools/generate-yaml-reference.ps1`](../tools/generate-yaml-reference.ps1). Do not edit it by hand: change the schema and run the script again.

Schema: Installo project file (installo.yaml), schema version 1. Describes an MSI package.

Add this line at the top of `installo.yaml` for completion and validation in editors that use the YAML language server:

```yaml
# yaml-language-server: $schema=https://raw.githubusercontent.com/shirel11/installo/main/schema/installo.schema.json
```

Paths in the file are relative to the folder that contains `installo.yaml`. Properties are written in square brackets, for example `[INSTALLDIR]`.

## Sections

| Section | Kind | Description |
|---|---|---|
| [`$schema`](#top-level-keys) | string | Optional schema reference for editors. |
| [`schemaVersion`](#top-level-keys) | constant | Version of the YAML format. Only 1 exists today. |
| [`variables`](#top-level-keys) | map of text to string | Build variables. Use them in any text value as ${name}. Built in and always available: ${git.tag}, ${git.version} (tag without a leading v), ${git.commit}, ${git.shortCommit}, ${git.branch} and ${env:NAME}. Files and texts have their own references: ${asset:name} and ${text:key} (see assets and texts). Write $${ for a literal ${. MSI [PROPERTY] formatting is not touched. |
| [`profiles`](#top-level-keys) | map of text to map of text to string | Build profiles, for example dev, staging and prod. Each profile maps variable names to values that override 'variables'. Select one with 'installo build --profile &lt;name>'. --var name=value wins over both. |
| [`assets`](#top-level-keys) | map of text to string or object | Named files of the project: icons, images, license texts or any other file. Give a path relative to the YAML file, or a mapping with 'path' and 'description'. Use the file anywhere a file path is accepted (product.icon, product.license, ui.logo, image blocks, shortcut icons) as ${asset:name}. A missing file is an error at the definition (INS1149); an unknown name is INS1137. |
| [`texts`](#top-level-keys) | map of text to string or map of text to string | Translatable texts by key. A key maps a language (as in ui.languages) to its text, or is a plain string that is the same in every language. Refer to a key as ${text:key} in any text of the installer UI: page and screen titles and descriptions, block texts, field labels and hints, action labels and feature titles. The modern UI picks the language at run time (falls back to the default language, then to the key name); the classic UI and the MSI tables use the default language. An unknown key is INS1138, a missing translation INS3128, an unused key INS3129. |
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
| [`fileAssociations`](#top-level-keys) | list of object ([fileAssociation](#fileassociation)) | File associations. Registered as Open with candidates and in Default apps; the user's default app choice is never overwritten. |
| [`protocols`](#top-level-keys) | list of object ([protocolHandler](#protocolhandler)) | URL protocol handlers such as acme://. |
| [`contextMenu`](#top-level-keys) | list of object ([contextMenuEntry](#contextmenuentry)) | Classic Explorer context menu entries. On Windows 11 they appear under Show more options. |
| [`scheduledTasks`](#top-level-keys) | list of object ([scheduledTask](#scheduledtask)) | Scheduled tasks registered from Task Scheduler XML files. |
| [`configEdits`](#top-level-keys) | list of object ([configEdit](#configedit)) | Values written into installed config files at install time. |
| [`permissions`](#top-level-keys) | list of object ([permission](#permission)) | Permissions granted on folders, registry keys or services. |
| [`mergeModules`](#top-level-keys) | list of object ([mergeModule](#mergemodule)) | Merge modules (.msm) merged into the package by Installo itself (mergemod.dll is not needed). The module components, files, registry values, custom actions and sequence entries become part of the MSI. Configurable modules get their values from configuration. |
| [`module`](#top-level-keys) | object | Build a merge module (.msm) instead of a product MSI. Product-only sections (product, features, upgrade, ui, pages, prerequisites, bundle, updates, instances, mergeModules, outputs, patch, transforms, checks) are not allowed with it. |
| [`patch`](#top-level-keys) | object | Build a patch (.msp) from earlier MSIs to the one this YAML builds. Needs PatchWiz.dll (Windows SDK). |
| [`transforms`](#top-level-keys) | list of object | Transforms (.mst) written next to the MSI, for administrators who customize the package. |
| [`fonts`](#top-level-keys) | list of object ([font](#font)) | Fonts (.ttf, .otf, .ttc) installed with the package. A per-machine package registers them in the Windows fonts folder; a per-user package installs them for the current user (Windows 10 1809 or later). Not supported by dual-purpose packages. |
| [`iniFiles`](#top-level-keys) | list of object ([iniFile](#inifile)) | Edits of INI files (Windows Installer IniFile and RemoveIniFile tables). Values may use formatted properties such as [DB_SERVER]. By default a written line is removed again on uninstall. |
| [`eventLogs`](#top-level-keys) | list of object ([eventLog](#eventlog)) | Event Log sources registered under HKLM\SYSTEM\CurrentControlSet\Services\EventLog. Per-machine packages only. Uninstall removes the source key, never the log. |
| [`scripts`](#top-level-keys) | list of object ([script](#script)) | PowerShell scripts and executables that run during install, uninstall or repair. Each one is a deferred custom action that runs an installed file, as LocalSystem unless impersonate is true. A failing script (without ignoreExitCode) rolls the install back; its own changes are undone only when it has a rollback file. |
| [`customActions`](#top-level-keys) | list of object ([customAction](#customaction)) | Your own custom actions: a function of a native DLL (dll), an executable stored in the package (exe), a .NET method (dotnet, run out of process by the Installo host; reference the Installo.ManagedActions package), or a property or directory setter. Deferred by default (setters are immediate). See docs/custom-actions.md. |
| [`checks`](#top-level-keys) | list of object ([check](#check)) | Validations of any value that change nothing on the machine. Each one runs when the user presses Next on the screen or page named by on (default ready), and again when the install starts. See docs/steps.md. |
| [`steps`](#top-level-keys) | list of object ([step](#step)) | Operations during the install: copy a file or folder, create a folder, write a file, run a script, close a program. Each step runs before the files are copied, after them, or at the end, in the kinds of setup listed in on. See docs/steps.md. |
| [`requirements`](#top-level-keys) | object ([requirements](#requirements)) | What the computer must have before the install starts. Every item becomes a launch condition with a message in the product language (English or Hebrew; write your own with message). A product that is already installed can still be repaired and removed when the computer no longer meets them. Each key is optional. |
| [`drivers`](#top-level-keys) | list of object ([driver](#driver)) | Device driver packages added to the Driver Store and installed on matching devices by the native driver action (DiInstallDriver, per-machine packages only). Each driver has a rollback, requests a restart when Windows needs one, and is removed again on uninstall (DiUninstallDriver); the published name (oem12.inf) is remembered under HKLM\SOFTWARE\Installo\Drivers. A major upgrade keeps the driver. The .inf, .sys and .cat files must be part of files, and the driver must be signed for the target Windows. See docs/drivers.md. |
| [`certificates`](#top-level-keys) | list of object ([certificate](#certificate)) | Certificates added to Windows certificate stores on install and removed on uninstall, only when this package added them. Prefer public certificates (.cer); a PFX stores the private key in the MSI. |
| [`pages`](#top-level-keys) | list of object ([page](#page)) | Custom wizard pages shown between the install folder page and the Ready page. Every field is a public property. |
| [`prerequisites`](#top-level-keys) | list of string or object | Runtimes installed by setup.exe before the MSI (catalog ids). A setup.exe is built next to the MSI when this list is not empty. |
| [`expect`](#top-level-keys) | list of object ([expectation](#expectation)) | Assertions that installo test evaluates inside Windows Sandbox after install (and optionally after repair or upgrade), and negates after uninstall. A failed assertion fails the test. |
| [`iis`](#top-level-keys) | object ([iis](#iis)) | IIS hosting for ASP.NET Core and classic sites (per-machine packages only): application pools, new sites, and applications or virtual directories below an existing site. IIS must be turned on before the install. Only objects this package created are removed on uninstall. |
| [`com`](#top-level-keys) | object ([com](#com)) | COM registration written as plain Registry rows (no SelfReg table, no regsvr32): classes, type libraries and interfaces. The rows belong to the component of the server file, so they are installed, repaired and removed with it. Per-machine packages write HKEY_CLASSES_ROOT, per-user packages HKCU\Software\Classes, dual-purpose packages HKMU\Software\Classes. A 64-bit package writes the 64-bit registry view, an x86 package the 32-bit view. |
| [`instrumentation`](#top-level-keys) | object ([instrumentation](#instrumentation)) | ETW provider manifests and performance counters, registered with the system tools (wevtutil.exe, lodctr.exe) by deferred LocalSystem custom actions. Each item has a rollback action: a failed install unregisters it, a failed uninstall registers it again. Uninstall actions run before the files are removed and are skipped when a major upgrade removes the old version, unless duringUpgrade is true. |
| [`instances`](#top-level-keys) | object ([instances](#instances)) | Several instances of the product on one machine. Each instance is an embedded transform (id.mst) that changes ProductCode, UpgradeCode, ProductName, the install folder names and every component GUID, and sets the instance property. Install an instance with: msiexec /i app.msi MSINEWINSTANCE=1 TRANSFORMS=:id.mst. Repair or remove it with its own ProductCode. |
| [`sql`](#top-level-keys) | object ([sql](#sql)) | SQL Server scripts run by the installer through ODBC (ODBC Driver 18 for SQL Server, then 17, then the old SQL Server driver). Scripts are split into batches at lines that contain only GO, and run in the order listed. The server must be reachable from the target computer during the install, and the ODBC driver must be installed (add it as a prerequisite). A script cannot be undone by a rollback. Passwords never go into the package: a connection names a hidden property, which is passed when installing (msiexec /i app.msi DB_PASSWORD=...). See docs/sql.md. |
| [`updates`](#top-level-keys) | object ([updates](#updates)) | Built-in updates. The product is installed together with a small updater (Installo.Updater.exe in the Updater folder of the install directory) that reads a JSON feed over https, verifies its signature with the public key given here, downloads the MSI of the newest version, verifies the SHA-256 (and the Authenticode signature when the product has a signing section) and runs it as a major upgrade. The application decides when to ask (checkOnStart is the setting for it); nothing runs by itself. Create and sign the feed with installo feed. See docs/updates.md. |
| [`bundle`](#top-level-keys) | object | setup.exe (bootstrapper) settings. A build makes only the MSI; a setup.exe is built only when prerequisites or a chain exist and bundle.enabled is true (or this section sets offline, fileName, accent or chain). |

## Top-level keys

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `$schema` | string | no | - | - | Optional schema reference for editors. |
| `schemaVersion` | constant | no | `1` | `1` | Version of the YAML format. Only 1 exists today. |
| `variables` | map of text to string | no | - | - | Build variables. Use them in any text value as ${name}. Built in and always available: ${git.tag}, ${git.version} (tag without a leading v), ${git.commit}, ${git.shortCommit}, ${git.branch} and ${env:NAME}. Files and texts have their own references: ${asset:name} and ${text:key} (see assets and texts). Write $${ for a literal ${. MSI [PROPERTY] formatting is not touched. |
| `profiles` | map of text to map of text to string | no | - | - | Build profiles, for example dev, staging and prod. Each profile maps variable names to values that override 'variables'. Select one with 'installo build --profile &lt;name>'. --var name=value wins over both. |
| `assets` | map of text to string or object | no | - | - | Named files of the project: icons, images, license texts or any other file. Give a path relative to the YAML file, or a mapping with 'path' and 'description'. Use the file anywhere a file path is accepted (product.icon, product.license, ui.logo, image blocks, shortcut icons) as ${asset:name}. A missing file is an error at the definition (INS1149); an unknown name is INS1137. |
| `texts` | map of text to string or map of text to string | no | - | - | Translatable texts by key. A key maps a language (as in ui.languages) to its text, or is a plain string that is the same in every language. Refer to a key as ${text:key} in any text of the installer UI: page and screen titles and descriptions, block texts, field labels and hints, action labels and feature titles. The modern UI picks the language at run time (falls back to the default language, then to the key name); the classic UI and the MSI tables use the default language. An unknown key is INS1138, a missing translation INS3128, an unused key INS3129. |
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
| `fileAssociations` | list of object ([fileAssociation](#fileassociation)) | no | - | - | File associations. Registered as Open with candidates and in Default apps; the user's default app choice is never overwritten. |
| `protocols` | list of object ([protocolHandler](#protocolhandler)) | no | - | - | URL protocol handlers such as acme://. |
| `contextMenu` | list of object ([contextMenuEntry](#contextmenuentry)) | no | - | - | Classic Explorer context menu entries. On Windows 11 they appear under Show more options. |
| `scheduledTasks` | list of object ([scheduledTask](#scheduledtask)) | no | - | - | Scheduled tasks registered from Task Scheduler XML files. |
| `configEdits` | list of object ([configEdit](#configedit)) | no | - | - | Values written into installed config files at install time. |
| `permissions` | list of object ([permission](#permission)) | no | - | - | Permissions granted on folders, registry keys or services. |
| `mergeModules` | list of object ([mergeModule](#mergemodule)) | no | - | - | Merge modules (.msm) merged into the package by Installo itself (mergemod.dll is not needed). The module components, files, registry values, custom actions and sequence entries become part of the MSI. Configurable modules get their values from configuration. |
| `module` | object | no | - | - | Build a merge module (.msm) instead of a product MSI. Product-only sections (product, features, upgrade, ui, pages, prerequisites, bundle, updates, instances, mergeModules, outputs, patch, transforms, checks) are not allowed with it. |
| `patch` | object | no | - | - | Build a patch (.msp) from earlier MSIs to the one this YAML builds. Needs PatchWiz.dll (Windows SDK). |
| `transforms` | list of object | no | - | - | Transforms (.mst) written next to the MSI, for administrators who customize the package. |
| `fonts` | list of object ([font](#font)) | no | - | - | Fonts (.ttf, .otf, .ttc) installed with the package. A per-machine package registers them in the Windows fonts folder; a per-user package installs them for the current user (Windows 10 1809 or later). Not supported by dual-purpose packages. |
| `iniFiles` | list of object ([iniFile](#inifile)) | no | - | - | Edits of INI files (Windows Installer IniFile and RemoveIniFile tables). Values may use formatted properties such as [DB_SERVER]. By default a written line is removed again on uninstall. |
| `eventLogs` | list of object ([eventLog](#eventlog)) | no | - | - | Event Log sources registered under HKLM\SYSTEM\CurrentControlSet\Services\EventLog. Per-machine packages only. Uninstall removes the source key, never the log. |
| `scripts` | list of object ([script](#script)) | no | - | - | PowerShell scripts and executables that run during install, uninstall or repair. Each one is a deferred custom action that runs an installed file, as LocalSystem unless impersonate is true. A failing script (without ignoreExitCode) rolls the install back; its own changes are undone only when it has a rollback file. |
| `customActions` | list of object ([customAction](#customaction)) | no | - | - | Your own custom actions: a function of a native DLL (dll), an executable stored in the package (exe), a .NET method (dotnet, run out of process by the Installo host; reference the Installo.ManagedActions package), or a property or directory setter. Deferred by default (setters are immediate). See docs/custom-actions.md. |
| `checks` | list of object ([check](#check)) | no | - | - | Validations of any value that change nothing on the machine. Each one runs when the user presses Next on the screen or page named by on (default ready), and again when the install starts. See docs/steps.md. |
| `steps` | list of object ([step](#step)) | no | - | - | Operations during the install: copy a file or folder, create a folder, write a file, run a script, close a program. Each step runs before the files are copied, after them, or at the end, in the kinds of setup listed in on. See docs/steps.md. |
| `requirements` | object ([requirements](#requirements)) | no | - | - | What the computer must have before the install starts. Every item becomes a launch condition with a message in the product language (English or Hebrew; write your own with message). A product that is already installed can still be repaired and removed when the computer no longer meets them. Each key is optional. |
| `drivers` | list of object ([driver](#driver)) | no | - | - | Device driver packages added to the Driver Store and installed on matching devices by the native driver action (DiInstallDriver, per-machine packages only). Each driver has a rollback, requests a restart when Windows needs one, and is removed again on uninstall (DiUninstallDriver); the published name (oem12.inf) is remembered under HKLM\SOFTWARE\Installo\Drivers. A major upgrade keeps the driver. The .inf, .sys and .cat files must be part of files, and the driver must be signed for the target Windows. See docs/drivers.md. |
| `certificates` | list of object ([certificate](#certificate)) | no | - | - | Certificates added to Windows certificate stores on install and removed on uninstall, only when this package added them. Prefer public certificates (.cer); a PFX stores the private key in the MSI. |
| `pages` | list of object ([page](#page)) | no | - | - | Custom wizard pages shown between the install folder page and the Ready page. Every field is a public property. |
| `prerequisites` | list of string or object | no | - | items: `dotnet-runtime-8`, `dotnet-runtime-9`, `dotnet-runtime-10`, `dotnet-desktop-8`, `dotnet-desktop-9`, `dotnet-desktop-10`, `aspnetcore-8`, `aspnetcore-9`, `aspnetcore-10`, `vcredist-2015-2022`, `webview2`, `windows-app-sdk-2.7` | Runtimes installed by setup.exe before the MSI (catalog ids). A setup.exe is built next to the MSI when this list is not empty. |
| `expect` | list of object ([expectation](#expectation)) | no | - | - | Assertions that installo test evaluates inside Windows Sandbox after install (and optionally after repair or upgrade), and negates after uninstall. A failed assertion fails the test. |
| `iis` | object ([iis](#iis)) | no | - | - | IIS hosting for ASP.NET Core and classic sites (per-machine packages only): application pools, new sites, and applications or virtual directories below an existing site. IIS must be turned on before the install. Only objects this package created are removed on uninstall. |
| `com` | object ([com](#com)) | no | - | - | COM registration written as plain Registry rows (no SelfReg table, no regsvr32): classes, type libraries and interfaces. The rows belong to the component of the server file, so they are installed, repaired and removed with it. Per-machine packages write HKEY_CLASSES_ROOT, per-user packages HKCU\Software\Classes, dual-purpose packages HKMU\Software\Classes. A 64-bit package writes the 64-bit registry view, an x86 package the 32-bit view. |
| `instrumentation` | object ([instrumentation](#instrumentation)) | no | - | - | ETW provider manifests and performance counters, registered with the system tools (wevtutil.exe, lodctr.exe) by deferred LocalSystem custom actions. Each item has a rollback action: a failed install unregisters it, a failed uninstall registers it again. Uninstall actions run before the files are removed and are skipped when a major upgrade removes the old version, unless duringUpgrade is true. |
| `instances` | object ([instances](#instances)) | no | - | - | Several instances of the product on one machine. Each instance is an embedded transform (id.mst) that changes ProductCode, UpgradeCode, ProductName, the install folder names and every component GUID, and sets the instance property. Install an instance with: msiexec /i app.msi MSINEWINSTANCE=1 TRANSFORMS=:id.mst. Repair or remove it with its own ProductCode. |
| `sql` | object ([sql](#sql)) | no | - | - | SQL Server scripts run by the installer through ODBC (ODBC Driver 18 for SQL Server, then 17, then the old SQL Server driver). Scripts are split into batches at lines that contain only GO, and run in the order listed. The server must be reachable from the target computer during the install, and the ODBC driver must be installed (add it as a prerequisite). A script cannot be undone by a rollback. Passwords never go into the package: a connection names a hidden property, which is passed when installing (msiexec /i app.msi DB_PASSWORD=...). See docs/sql.md. |
| `updates` | object ([updates](#updates)) | no | - | - | Built-in updates. The product is installed together with a small updater (Installo.Updater.exe in the Updater folder of the install directory) that reads a JSON feed over https, verifies its signature with the public key given here, downloads the MSI of the newest version, verifies the SHA-256 (and the Authenticode signature when the product has a signing section) and runs it as a major upgrade. The application decides when to ask (checkOnStart is the setting for it); nothing runs by itself. Create and sign the feed with installo feed. See docs/updates.md. |
| `bundle` | object | no | - | - | setup.exe (bootstrapper) settings. A build makes only the MSI; a setup.exe is built only when prerequisites or a chain exist and bundle.enabled is true (or this section sets offline, fileName, accent or chain). |

No other keys are allowed.

### module

Build a merge module (.msm) instead of a product MSI. Product-only sections (product, features, upgrade, ui, pages, prerequisites, bundle, updates, instances, mergeModules, outputs, patch, transforms, checks) are not allowed with it.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `id` | string | yes | - | - | Module identifier (an MSI identifier). |
| `guid` | string | yes | - | - | The module GUID: keep it the same for every version of the module. |
| `version` | string | yes | - | - |  |
| `manufacturer` | string | yes | - | - |  |
| `description` | string | no | - | - |  |
| `language` | integer | no | `0` | - | Module language (LCID). 0 is language neutral. |
| `dependencies` | list of object | no | - | - | Modules that must also be merged (ModuleDependency). |
| `exclusions` | list of object | no | - | - | Modules that must not be merged with this one (ModuleExclusion). |

No other keys are allowed.

### module.dependencies[]

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `id` | string | yes | - | - | Module id with its GUID suffix, for example Runtime.6F1E3D2A_1B2C_4D5E_8F90_A1B2C3D4E5F6. |
| `language` | integer | no | - | - |  |
| `minVersion` | string | no | - | - |  |
| `maxVersion` | string | no | - | - |  |

No other keys are allowed.

### module.exclusions[]

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `id` | string | yes | - | - | Module id with its GUID suffix, for example Runtime.6F1E3D2A_1B2C_4D5E_8F90_A1B2C3D4E5F6. |
| `language` | integer | no | - | - |  |
| `minVersion` | string | no | - | - |  |
| `maxVersion` | string | no | - | - |  |

No other keys are allowed.

### patch

Build a patch (.msp) from earlier MSIs to the one this YAML builds. Needs PatchWiz.dll (Windows SDK).

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `baselines` | list of string | yes | - | at least 1 item(s) | Earlier MSIs the patch updates, relative to the YAML file. |
| `output` | string | no | - | - | The .msp path. Next to the MSI, with the .msp extension, when omitted. |
| `family` | string | no | `"InstalloPatch"` | - |  |
| `sequence` | string | no | - | - | Patch sequence (a version) within the family. The product version when omitted. |
| `supersede` | boolean | no | `true` | - | The patch replaces earlier patches of the family. |
| `classification` | enum | no | `"Update"` | `Update`, `Hotfix`, `Security Update`, `Critical Update`, `Service Pack`, `Update Rollup` |  |
| `alignProductCode` | boolean | no | `false` | - | The baselines and the target share one ProductCode (a small update). |
| `allowRemoval` | boolean | no | `true` | - |  |
| `displayName` | string | no | - | - |  |
| `description` | string | no | - | - |  |
| `moreInfoUrl` | string | no | - | - |  |

No other keys are allowed.

### transforms[]

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `name` | string | yes | - | - | File name of the transform, without .mst. |
| `appliesTo` | enum | no | `"exact"` | `exact`, `family`, `any` |  |
| `properties` | map of text to string or integer or boolean | no | - | - | Public property values. |
| `features` | map of text to string or integer | no | - | - | Feature states by id: off or on, or an install level (0 to 32767). |
| `registry` | object | no | - | - |  |
| `shortcuts` | object | no | - | - |  |
| `files` | object | no | - | - |  |

No other keys are allowed.

### transforms[].registry

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `set` | list of object | no | - | - |  |
| `remove` | list of object | no | - | - |  |

No other keys are allowed.

### transforms[].registry.set[]

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `root` | enum | yes | - | `HKLM`, `HKCU`, `HKCR`, `HKU`, `HKMU` |  |
| `key` | string | yes | - | - |  |
| `name` | string | no | - | - |  |
| `value` | string or integer | no | - | - |  |

No other keys are allowed.

### transforms[].registry.remove[]

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `root` | enum | yes | - | `HKLM`, `HKCU`, `HKCR`, `HKU`, `HKMU` |  |
| `key` | string | yes | - | - |  |
| `name` | string | no | - | - |  |
| `value` | string or integer | no | - | - |  |

No other keys are allowed.

### transforms[].shortcuts

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `remove` | list of string | no | - | - |  |

No other keys are allowed.

### transforms[].files

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `disable` | list of string | no | - | - | Files not to install: a path below INSTALLDIR or a unique file name. |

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

setup.exe (bootstrapper) settings. A build makes only the MSI; a setup.exe is built only when prerequisites or a chain exist and bundle.enabled is true (or this section sets offline, fileName, accent or chain).

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `enabled` | boolean | no | `false` | - | Build a setup.exe that installs the prerequisites, next to the MSI. Default: off (MSI only), unless offline, fileName or accent is set. |
| `offline` | boolean | no | `false` | - | Embed every prerequisite so setup.exe works without internet. |
| `fileName` | string | no | - | pattern `^[^\\/:*?"<>\|]+\.[eE][xX][eE]$` | Output file name, default &lt;ProductName>-&lt;Version>-&lt;platform>-setup.exe. |
| `accent` | string | no | - | pattern `^#[0-9A-Fa-f]{6}$` | Accent color of the setup.exe window as #RRGGBB. Default: ui.accent, else the Windows accent color. |
| `upgradeCode` | string | no | - | pattern `^\{?[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}?$` | Identity of the chained bundle across versions (Apps & Features, upgrades, downgrade check). Default: derived from product.upgradeCode. |
| `chain` | list of constant or object ([chainPackage](#chainpackage)) | no | - | at least 1 item(s); items: `"product"` | Packages setup.exe installs in this order after the prerequisites: other .msi, .msp and .exe files, and product (the main MSI, last when not listed). With a chain, setup.exe has one Apps & Features entry, upgrades older versions, refuses a downgrade and rolls back this run when a vital package fails. See docs/bundles.md. |

No other keys are allowed.

## product

Used by: `product`.

Product identity and metadata.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `name` | string | yes | - | min length 1 | Product display name. |
| `manufacturer` | string | yes | - | min length 1 | Company name. |
| `version` | string | yes | - | pattern `^(from-assembly\|.*\$\{.*\|\d{1,3}\.\d{1,3}\.\d{1,5}(\.\d{1,5})?)$` | major.minor.build[.revision] (major and minor up to 255, build and revision up to 65535), or 'from-assembly'. May use a variable such as ${git.version}. Upgrades ignore the 4th field. |
| `upgradeCode` | string | yes | - | pattern `^\{?[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}?$` | Stable GUID that identifies this product family across versions. Generate once, never change. |
| `productCode` | string | no | `"auto"` | - | 'auto' (default): Installo derives a new ProductCode for every version, so each version is a major upgrade of the previous one. A GUID: the same ProductCode in every version, which makes upgrades minor upgrades or patches (same ProductCode, higher version, applied with 'installo patch' or 'msiexec /fvomus'). With a fixed ProductCode the major upgrade tables are not written. Windows Installer needs a new ProductCode when the .msi file name changes or a component is removed. Build later versions with --baseline so existing files keep their File.Sequence numbers. |
| `description` | string | no | - | - | Short description. |
| `icon` | string | no | - | - | Path to the product icon, relative to this file. |
| `license` | string | no | - | - | Path to a .rtf or .md license, relative to this file. |
| `helpUrl` | string | no | - | - | Help link. |
| `supportUrl` | string | no | - | - | Support link. |
| `language` | any | no | `1033` | - | Language of the package and of its default UI text: an LCID number (1031) or a culture name (de, pt-BR). See docs/languages.md. |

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
| `recovery` | object | no | - | - | What Windows does when the service fails (MsiServiceConfigFailureActions). Not set: the Windows default. |

No other keys are allowed.

### service.recovery

What Windows does when the service fails (MsiServiceConfigFailureActions). Not set: the Windows default.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `first` | enum | no | `"none"` | `none`, `restart`, `reboot`, `run` | Action after the first failure. |
| `second` | enum | no | `"none"` | `none`, `restart`, `reboot`, `run` | Action after the second failure. |
| `later` | enum | no | `"none"` | `none`, `restart`, `reboot`, `run` | Action after every later failure. |
| `restartDelaySeconds` | integer | no | `60` | - | Seconds Windows waits before the action runs. |
| `resetAfterDays` | integer | no | `1` | - | Days without a failure after which the failure count starts again. |
| `command` | string | no | - | - | Command line to run, needed when an action is run. May use [INSTALLDIR]. |

No other keys are allowed.

## feature

Used by: `features`, `features.features`.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `id` | string | yes | - | pattern `^[A-Za-z_][A-Za-z0-9_.]{0,71}$` | Feature id (MSI identifier). |
| `title` | string | no | - | - | Title shown in the installer UI. Defaults to the id. |
| `description` | string | no | - | - | Description shown in the installer UI. |
| `default` | boolean | no | `true` | - | Selected by default. |
| `required` | boolean | no | `false` | - | Cannot be deselected. A required feature inside a feature makes that feature required too. |
| `hidden` | boolean | no | `false` | - | Never shown in the installer UI. It follows its parent (a top level hidden feature uses 'default'). The features inside a hidden feature are hidden too. |
| `features` | list of object ([feature](#feature)) | no | - | at least 1 item(s) | Features inside this one (up to 4 levels). A feature inside another is installed only together with its parent, and a feature is selected by default only when its parent is. |

No other keys are allowed.

## upgrade

Used by: `upgrade`.

Upgrade behaviour.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `allowDowngrade` | boolean | no | `false` | - | Allow installing an older version over a newer one. |
| `allowSameVersionUpgrade` | boolean | no | `false` | - | Allow reinstalling the same version as an upgrade. |
| `baseline` | string | no | - | - | Previous released MSI (relative to this file) that the Upgrade Guard compares against. |
| `replace` | enum | no | `"all"` | `all`, `changed` | Which files an upgrade replaces. all: the old version is removed first and every file of the new version is installed (default). changed: the new version is installed over the old one and the old product is removed afterwards, so Windows Installer replaces only the files that differ and keeps the others untouched. Needs the same component GUIDs in both versions, which Installo guarantees. Not combinable with allowDowngrade or with a fixed productCode; uninstall scripts and instrumentation with duringUpgrade are not allowed. See docs/upgrades.md. |

No other keys are allowed.

## ui

Used by: `ui`.

Installer UI settings.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `style` | enum | no | `"modern"` | `modern`, `classic`, `none` | modern is the embedded Direct2D UI (falls back to classic), classic is the standard dialogs, none shows only a progress bar. |
| `logo` | string | no | - | - | Image shown by the modern UI, relative to this file: .png, .ico (largest frame), .jpg, .jpeg or .bmp. Converted to PNG at build time. Ignored when style is none. |
| `launchAfterInstall` | string or object | no | - | - | Installed file (relative to INSTALLDIR) offered as 'Launch now' on the finish page: a path, or an object with path, checked (default true), text and when. |
| `accent` | string | no | - | pattern `^#[0-9A-Fa-f]{6}$` | Accent color of the modern installer screens as #RRGGBB (buttons, progress bar, focus). Default: the Windows accent color. Adjusted for contrast on the light or dark surface and ignored in high contrast. setup.exe uses it too when bundle.accent is not set. |
| `languages` | list of enum | no | - | at least 1 item(s); items: `en`, `he`, `de`, `fr`, `es`, `it`, `pt-BR`, `ru`, `ar`, `ja`, `zh-CN` | Languages of the modern UI, the first is the default. The UI shows the language that matches the user's Windows display language and falls back to the default. The classic dialogs use the default language only. See docs/languages.md. |
| `strings` | map of text to map of text to string | no | - | - | Texts that replace built-in installer texts: language, then string key and text. Keys are listed in docs/languages.md; an unknown key is a warning. |
| `screens` | object | no | - | - | Edits of the standard screens of the modern UI. A screen that is not listed keeps its default look. |

No other keys are allowed.

### ui.launchAfterInstall with `path`

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `path` | string | yes | - | - | Installed file, relative to INSTALLDIR, for example bin\App.exe. |
| `checked` | boolean | no | `true` | - | Whether the checkbox starts ticked. false: the user has to tick it. |
| `text` | string | no | - | - | Text of the checkbox (may be ${text:key}). Default: Launch &lt;product>. |
| `when` | string | no | - | - | MSI condition: the checkbox is offered only when it holds. It may use the values of input fields on the finish screen. |

No other keys are allowed.

### ui.screens

Edits of the standard screens of the modern UI. A screen that is not listed keeps its default look.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `welcome` | object ([screen](#screen)) | no | - | - | Edits of one standard screen of the modern UI. |
| `license` | object ([screen](#screen)) | no | - | - | Edits of one standard screen of the modern UI. |
| `folder` | object ([screen](#screen)) | no | - | - | Edits of one standard screen of the modern UI. |
| `features` | object ([screen](#screen)) | no | - | - | Edits of one standard screen of the modern UI. |
| `ready` | object ([screen](#screen)) | no | - | - | Edits of one standard screen of the modern UI. |
| `progress` | object ([screen](#screen)) | no | - | - | Edits of one standard screen of the modern UI. |
| `finish` | object ([screen](#screen)) | no | - | - | Edits of one standard screen of the modern UI. |
| `maint` | object ([screen](#screen)) | no | - | - | Edits of one standard screen of the modern UI. |
| `fail` | object ([screen](#screen)) | no | - | - | Edits of one standard screen of the modern UI. |
| `cancel` | object ([screen](#screen)) | no | - | - | Edits of one standard screen of the modern UI. |

No other keys are allowed.

## screen

Used by: `ui.screens.welcome`, `ui.screens.license`, `ui.screens.folder`, `ui.screens.features`, `ui.screens.ready`, `ui.screens.progress`, `ui.screens.finish`, `ui.screens.maint`, `ui.screens.fail`, `ui.screens.cancel`.

Edits of one standard screen of the modern UI.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `title` | string | no | - | min length 1 | Replaces the screen title. |
| `description` | string | no | - | - | Replaces the text under the title. |
| `hidden` | boolean | no | `false` | - | Skips the screen (welcome, folder and ready only). |
| `flow` | enum | no | `"both"` | `both`, `install`, `upgrade` | welcome, license, folder, features and ready only: shown in a new install only, in an upgrade only, or in both. An error on progress, finish, fail, cancel and maint. See docs/ui-blocks.md, Flows. |
| `blocks` | list of object ([block](#block)) | no | - | at least 1 item(s) | Replaces the layout of the screen. Must keep the required parts of the screen. |
| `card` | boolean | no | - | - | Put the blocks on the bordered card. Default: true for license and features, false for the other screens. |
| `buttons` | list of object ([pageButton](#pagebutton)) | no | - | - | The footer buttons in visual order (leading side first). Absent or empty: the default set. See docs/ui-blocks.md, Buttons. |
| `actions` | list of object ([screenAction](#screenaction)) | no | - | - | Rules that run on a trigger (modern UI only). Not on the progress and features screens. See docs/ui-blocks.md, Actions. |

No other keys are allowed.

## block

Used by: `ui.screens.welcome.blocks`, `ui.screens.welcome.blocks.blocks`, `ui.screens.welcome.blocks.columns`, `pages.blocks`.

One piece of an installer screen. Exactly one of text, field, image, link, action, group, columns, spacer, part, button, divider, callout or list says what it is. Positions are automatic, so right to left, DPI scaling and screen readers keep working.

## blockId

Used by: `ui.screens.welcome.blocks.id`.

Id of a block: lower case letters, digits, _ and -, at most 32 characters, unique on its screen. The target of an actions rule with on: click. Required on a button.

## appearance

Used by: `ui.screens.welcome.blocks.appearance`, `ui.screens.welcome.blocks.field.appearance`.

Look of one block (docs/ui-blocks.md, Appearance). Every key is optional. Which keys apply to which kind of block is checked when the file is read: a key that does not apply is an error that names the key and the block.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `size` | number | no | - | - | Text size in points. |
| `weight` | enum | no | - | `normal`, `semibold`, `bold` |  |
| `italic` | boolean | no | - | - |  |
| `underline` | boolean | no | - | - |  |
| `color` | object ([color](#color)) | no | - | pattern `^(#[0-9A-Fa-f]{6}\|accent\|text\|dim\|success\|warning\|danger)$` | Text color (the line color of a divider). |
| `background` | object ([color](#color)) | no | - | pattern `^(#[0-9A-Fa-f]{6}\|accent\|text\|dim\|success\|warning\|danger)$` | #RRGGBB (fixed) or a theme color name that follows the light and the dark theme. |
| `border` | object ([color](#color)) | no | - | pattern `^(#[0-9A-Fa-f]{6}\|accent\|text\|dim\|success\|warning\|danger)$` | #RRGGBB (fixed) or a theme color name that follows the light and the dark theme. |
| `borderWidth` | integer | no | - | - |  |
| `radius` | integer | no | - | - |  |
| `padding` | integer | no | - | - |  |
| `align` | enum | no | - | `start`, `center`, `end` | start and end follow the reading direction. |
| `width` | integer | no | - | - | Percent of the column. |
| `spaceBefore` | integer | no | - | - | DIPs added to the standard 8 gap above. |
| `spaceAfter` | integer | no | - | - | DIPs added to the standard 8 gap below. |

No other keys are allowed.

## color

Used by: `ui.screens.welcome.blocks.appearance.color`, `ui.screens.welcome.blocks.appearance.background`, `ui.screens.welcome.blocks.appearance.border`.

#RRGGBB (fixed) or a theme color name that follows the light and the dark theme.

## pageField

Used by: `ui.screens.welcome.blocks.field`, `pages.fields`.

One input. Its value is stored in the public property named by id.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `id` | string | yes | - | pattern `^[A-Z_][A-Z0-9_]{0,71}$` | Public property name (upper case), unique across all pages. |
| `label` | string | no | - | - | Label next to the input. Defaults to the id. |
| `type` | enum | no | `"text"` | `text`, `password`, `number`, `port`, `path`, `choice`, `checkbox`, `url`, `email`, `multiline` |  |
| `default` | string or number or boolean | no | - | - | Initial value. Ignored for password. For a checkbox use true or false. |
| `required` | boolean | no | `false` | - | The page cannot continue while the field is empty. |
| `when` | string | no | - | min length 1 | MSI condition. The field is shown only when it holds, for example DB_AUTH = "SQL". |
| `options` | list of string or number | no | - | at least 1 item(s) | Values of a choice field (radio buttons up to 4, otherwise a list). |
| `pattern` | string | no | - | - | .NET regular expression the value must match (modern UI only). |
| `min` | integer | no | - | - | Minimum of a number field (modern UI only). |
| `max` | integer | no | - | - | Maximum of a number field (modern UI only). |
| `hint` | string | no | - | - | Help text under the input. |
| `rows` | integer | no | `3` | - | Visible lines of a multiline field. |
| `checks` | list of object ([check](#check)) | no | - | - | Validations of the value of this field, run when the user presses Next and again when the install starts. The value tested is the field (no value key). |
| `appearance` | object ([appearance](#appearance)) | no | - | - | Look of the label (blocks only, not on a page written with fields). |

No other keys are allowed.

## check

Used by: `ui.screens.welcome.blocks.field.checks`, `checks`.

A validation. Give exactly one kind: folderExists, fileExists, contains, notContains, empty, writable, freeSpaceMb, matches, equals, notEquals, portFree, reachable or script.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `id` | string | no | - | pattern `^[a-z0-9_-]{1,32}$` | Optional name, unique among the checks. |
| `message` | string | yes | - | - | Shown when the check fails. May be a ${text:key} reference and may use [PROPERTY]. |
| `when` | string | no | - | - | MSI condition; the check is skipped when it does not hold. |
| `severity` | enum | no | `"error"` | `error`, `warning` | A warning shows the message with Continue anyway and never fails a silent install. |
| `value` | string | no | - | - | Top-level checks only: the text that is tested, for example [INSTALLDIR]. |
| `on` | string | no | - | - | Top-level checks only: the screen (welcome, license, folder, features, ready) or the page id whose Next runs the check. Default ready. |
| `folderExists` | boolean | no | - | - | The value is (true) or is not (false) an existing folder. |
| `fileExists` | boolean | no | - | - | The value is (true) or is not (false) an existing file. |
| `contains` | string or array | no | - | - | Every listed relative path (wildcards allowed) exists inside the folder. |
| `notContains` | string or array | no | - | - | None of the listed relative paths exists inside the folder. |
| `empty` | boolean | no | - | - | The folder is (true) or is not (false) empty. |
| `writable` | constant | no | - | `true` | A file can be created in the folder. |
| `freeSpaceMb` | integer | no | - | - | The drive of the path has at least this many megabytes free. |
| `matches` | string | no | - | - | The value matches this regular expression. |
| `equals` | string | no | - | - | The value equals this text (case-insensitive, [PROPERTY] allowed). |
| `notEquals` | string | no | - | - | The value differs from this text (case-insensitive, [PROPERTY] allowed). |
| `portFree` | constant | no | - | `true` | The TCP port number in the value is free on this machine. |
| `reachable` | constant | no | - | `true` | An http(s) GET of the value answers below 400 within 5 seconds. |
| `script` | string | no | - | - | A PowerShell file (write ${asset:Name}); the check passes when it exits with 0. Its last output line replaces message when not empty. |
| `arguments` | string | no | - | - | Script only: arguments with [PROPERTY]; every space separated token becomes one quoted argument. Default: the value. |

No other keys are allowed.

## pageAction

Used by: `ui.screens.welcome.blocks.action`.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `label` | string | yes | - | min length 1 | Button text. |
| `run` | enum | yes | - | `test-sql`, `test-port`, `test-http`, `test-path` | Built-in check to run. |
| `arguments` | string | no | - | - | Check arguments with [PROPERTY] references, for example Server=[DB_SERVER],[DB_PORT];User=[DB_USER];Password=[DB_PASS];Auth=[DB_AUTH]. |

No other keys are allowed.

## pageButton

Used by: `ui.screens.welcome.buttons`, `pages.buttons`.

A footer button: a standard one (button: back, next or cancel) or a custom one (id, text, action).

## screenAction

Used by: `ui.screens.welcome.actions`.

One rule of an actions list: when the trigger happens (and when holds) the one action it names runs. Rules run in list order.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `on` | enum | yes | - | `enter`, `next`, `change`, `click` | enter: the screen is shown (also coming back with Back). next: the user leaves forward (Next, Install, or Finish), after validation. change: the value of the field in target changed (edit boxes: when they lose focus or Enter is pressed). click: the link in target was clicked. |
| `target` | string | no | - | min length 1 | change: the id of a field on this screen. click: the id of a link on this screen. Not allowed with enter and next. |
| `when` | string | no | - | min length 1 | MSI condition. The rule runs only when it holds (read right before the rule runs). |
| `open` | string | no | - | min length 1 | An https address, or (finish screen only, after a successful install) the path of an installed file relative to the install folder, for example docs/ReleaseNotes.html (the build checks that the package installs it). Or ${asset:Name}: a single file that the installer carries and opens from a temporary copy, on any screen and any trigger (documents only, not programs or scripts; over 5 MB is a warning). [PROPERTY] references are replaced. |
| `run` | string | no | - | min length 1 | A command started without a shell in the installer UI's user context (never elevated by Installo). Modern UI only. |
| `args` | string | no | - | - | Arguments of run; [PROPERTY] references are replaced. |
| `wait` | boolean | no | `false` | - | Wait for the command to end (the screen is busy meanwhile; a closing result screen closes after it). |
| `goto` | string | no | - | min length 1 | A custom page id or a standard screen (welcome, license, folder, features, ready). Ends the rules of that trigger; on next it replaces the normal next screen. Not on finish, fail, cancel and maint. |
| `copy` | string | no | - | min length 1 | Text put on the clipboard; [PROPERTY] references are replaced. |
| `set` | string | no | - | pattern `^[A-Z_][A-Z0-9_]{0,39}$` | A public property to write on the UI side. Every when and [PROPERTY] text sees it, the screen is laid out again, and it is passed to the install with the field values. |
| `value` | string | no | - | - | The value set writes (empty clears the property). [PROPERTY] references are replaced. |
| `message` | string | no | - | min length 1 | A message box owned by the installer window with one OK button. [PROPERTY] references are replaced. |
| `title` | string | no | - | - | Title of the message box (default: the product name). |
| `kind` | enum | no | `"info"` | `info`, `warning`, `error` | Icon of the message box. |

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
| `guide` | boolean or object | no | `true` | - | Write the Markdown IT deployment guide. Use true or false, or a mapping to also write a PDF of the same guide. The PDF uses standard fonts and is skipped (INS6340) when the text has characters they cannot show, such as Hebrew. |
| `sbom` | boolean | no | `false` | - | Write a software bill of materials (SBOM): the product, every installed file with SHA-256 and version, the prerequisites, and the NuGet libraries listed in installed .deps.json files. Deterministic; set SOURCE_DATE_EPOCH to add a timestamp. |
| `sbomFormat` | string | no | `"cycloneDx"` | `cycloneDx`, `spdx`, `both` | SBOM format: CycloneDX 1.5 JSON, SPDX 2.3 JSON, or both. |
| `psadt` | boolean | no | `false` | - | Write a PSAppDeployToolkit v4 template folder (Invoke-AppDeployToolkit.ps1, the MSI in Files, a README). It does not contain PSADT itself. |
| `answers` | boolean | no | `false` | - | Write an answer file (.properties) that documents every public property, plus a .ps1 and .cmd that pass it to msiexec. Secret properties stay empty. |
| `msix` | boolean or object | no | `false` | - | Also write an MSIX package (Desktop Bridge, full trust) next to the MSI, packed with makeappx.exe from the Windows SDK and signed with the signing section. Use true for the defaults, or a mapping. Files go below VFS in the folder of the install folder, every shortcut target .exe becomes an application, file associations and protocols, services (desktop6), COM servers and firewall rules are declared in the manifest, and HKLM and HKCU SOFTWARE values go into Registry.dat and User.dat. What an MSIX cannot do (drivers, environment variables, scripts, checks and steps, SQL, IIS, certificates, fonts, tasks, merge modules, prerequisites) is reported as INS64xx and listed in msix-report.md. Without makeappx.exe the unpacked package folder is left in the outputs folder. See docs/msix.md. |
| `admx` | object | no | - | - | Write Group Policy templates (admx\&lt;Product>.admx and admx\en-US\&lt;Product>.adml) for the settings of the application, so admins can configure them by GPO. The policies write registry values your application reads; Group Policy cannot set MSI properties. Values go under Software\Policies\&lt;Manufacturer>\&lt;Product> unless a key is given. |

No other keys are allowed.

### outputs.guide

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `pdf` | boolean | no | `false` | - | Also write the guide as a PDF (&lt;msi name>-deployment-guide.pdf). |

No other keys are allowed.

### outputs.msix with `publisher`

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `publisher` | string | yes | - | - | Publisher distinguished name, for example CN=Acme Ltd, O=Acme Ltd, C=US. It must equal the subject of the signing certificate, otherwise Windows rejects the signed package. With msix: true (or --msix and no section) CN=&lt;manufacturer> is used, with a warning (INS6401). |
| `identityName` | string | no | - | pattern `^[A-Za-z0-9][-.A-Za-z0-9]{1,48}[A-Za-z0-9]$` | Package identity name: 3 to 50 letters, digits, dots and hyphens. Default: &lt;Manufacturer>.&lt;Product> without other characters. |
| `publisherDisplayName` | string | no | - | - | Publisher name shown to users. Default: the manufacturer. |
| `capabilities` | list of string | no | `runFullTrust` | items: pattern `^[A-Za-z][A-Za-z0-9]*$` | Capability names, for example internetClient. runFullTrust is always added because every application runs with full trust. |
| `minVersion` | string | no | `"10.0.17763.0"` | pattern `^\d{1,5}\.\d{1,5}\.\d{1,5}\.\d{1,5}$` | Minimum Windows version (four parts). 10.0.17763.0 is Windows 10 1809. Raised to 10.0.19041.0 when the package declares services. |
| `layout` | string | no | `"vfs"` | `vfs`, `root` | vfs: the files go below VFS in the folder that matches the install folder (VFS\ProgramFilesX64\&lt;Manufacturer>\&lt;Product>), so the program finds them at its usual path. root: the files go to the package root. |
| `bundle` | list of string | no | - | - | Other .msix packages (paths relative to this file), built from the same project for other architectures, to put into one &lt;name>.msixbundle with this package. |
| `appInstaller` | object | no | - | - | Write &lt;name>.appinstaller next to the package (the bundle when there is one): Windows installs from it and checks it for updates when the app starts. |

No other keys are allowed.

### outputs.msix.appInstaller

Write &lt;name>.appinstaller next to the package (the bundle when there is one): Windows installs from it and checks it for updates when the app starts.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `uri` | string | yes | - | - | Where the .appinstaller file itself is published: an absolute https:// URL or a file:// share path. |
| `packageUri` | string | no | - | - | Where the package is published. Default: the package file name next to uri. |
| `hoursBetweenUpdateChecks` | integer | no | `24` | - | Hours between update checks when the app starts (0 checks at every start). |

No other keys are allowed.

### outputs.admx

Write Group Policy templates (admx\&lt;Product>.admx and admx\en-US\&lt;Product>.adml) for the settings of the application, so admins can configure them by GPO. The policies write registry values your application reads; Group Policy cannot set MSI properties. Values go under Software\Policies\&lt;Manufacturer>\&lt;Product> unless a key is given.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `policies` | list of object ([admxPolicy](#admxpolicy)) | yes | - | at least 1 item(s) | The policies. |
| `category` | string | no | - | - | Category name in the Group Policy editor. Default: the product name. |
| `key` | string | no | - | - | Registry key (below the hive) for policies without their own key. Default: Software\Policies\&lt;Manufacturer>\&lt;Product>. Keys outside Software\Policies give a warning (INS6330). |

No other keys are allowed.

## admxPolicy

Used by: `outputs.admx.policies`.

One Group Policy setting of the application (outputs.admx.policies).

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `name` | string | yes | - | pattern `^[A-Za-z_][A-Za-z0-9_]*$` | Policy id: letters, digits and underscores, starting with a letter or underscore, no double underscore. Unique in the file. |
| `registry` | string | yes | - | `HKLM`, `HKCU`, `both` | Hive: HKLM is a computer policy, HKCU a user policy, both is available for computers and users. |
| `key` | string | no | - | - | Registry key below the hive. Default: the admx key, or Software\Policies\&lt;Manufacturer>\&lt;Product>. |
| `value` | string | yes | - | min length 1 | Registry value name. |
| `type` | string | no | `"boolean"` | `boolean`, `text`, `number`, `enum` | boolean writes 1 (enabled) or 0 (disabled) as a DWORD; text writes a string; number writes a DWORD; enum writes the value of the chosen item. |
| `displayName` | string | no | - | - | Name shown in the Group Policy editor. Default: name. |
| `explain` | string | no | - | - | Help text shown in the Group Policy editor. |
| `default` | string | no | - | - | Default shown in the editor (text and number policies). |
| `min` | integer | no | - | - | Smallest allowed number (number policies). |
| `max` | integer | no | - | - | Largest allowed number (number policies). |
| `items` | list of object ([admxEnumItem](#admxenumitem)) | no | - | - | Choices of an enum policy. |

No other keys are allowed.

## admxEnumItem

Used by: `outputs.admx.policies.items`.

One choice of an enum policy.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `name` | string | yes | - | - | Text shown in the list. |
| `value` | string or integer | yes | - | - | Value written to the registry. A whole number is written as a DWORD, anything else as a string. |

No other keys are allowed.

## firewallRule

Used by: `firewall`.

A firewall rule. Needs a program, a port, a service, an ICMP protocol or remoteAddresses.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `name` | string | yes | - | min length 1 | Rule display name. |
| `program` | string | no | - | - | Installed program, relative to INSTALLDIR. |
| `port` | string or integer | no | - | - | Port (8080), range (5000-5010) or comma list (80,443). Needs protocol tcp or udp. |
| `protocol` | enum | no | `"tcp"` | `tcp`, `udp`, `any`, `icmpv4`, `icmpv6` | Protocol. A port needs tcp or udp. |
| `direction` | enum | no | `"in"` | `in`, `out` | Traffic direction. |
| `profiles` | string | no | `"all"` | - | all, or a comma list of domain, private, public. |
| `remoteAddresses` | string | no | - | - | Remote scope, for example LocalSubnet. Omit for any. |
| `feature` | string | no | - | - | Id of the owning feature. |
| `action` | enum | no | `"allow"` | `allow`, `block` | Allow or block the matching traffic. |
| `icmpTypes` | string | no | - | - | ICMP type:code pairs for protocol icmpv4 or icmpv6, for example "8:*" (echo request) or "3:4,11:*". Omit for all types. |
| `service` | string | no | - | - | Short name of a Windows service: the rule applies only to that service. |
| `localAddresses` | string | no | - | - | Local scope, for example 10.0.0.5 or LocalSubnet. Omit for any. |
| `interfaceTypes` | string | no | `"all"` | - | all, or a comma list of lan, wireless, remoteAccess. |
| `edgeTraversal` | boolean | no | `false` | - | Let inbound traffic through NAT edge devices (Teredo). Inbound allow rules only. |

No other keys are allowed.

## urlReservation

Used by: `urlReservations`.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `url` | string | yes | - | pattern `^https?://.*/$` | URL prefix starting with http:// or https:// and ending with '/', for example http://+:8080/. |
| `account` | string | no | - | - | Account allowed to listen. Defaults to the first service account. |

No other keys are allowed.

## fileAssociation

Used by: `fileAssociations`.

A ProgId opened by an installed program for one or more extensions. Written under Software\Classes of the install scope (HKCU for per-user, HKLM for per-machine).

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `extensions` | string or list of string | yes | - | at least 1 item(s) | Extension or list of extensions, each with the leading dot, for example [.acme, .acmex]. |
| `progId` | string | no | - | pattern `^[A-Za-z][A-Za-z0-9._-]{0,38}$` | ProgId, for example Acme.Document. Default: product name and first extension. |
| `description` | string | yes | - | min length 1 | File type description shown in Explorer, for example Acme document. |
| `program` | string | yes | - | min length 1 | Installed program that opens the files, relative to the install folder. Must be in files. |
| `arguments` | string | no | - | - | Arguments of the open command. %1 is the file. Default: %1 in double quotes. |
| `icon` | string | no | - | - | Installed file (.exe, .dll or .ico) that holds the file icon, relative to the install folder. Default: the program. |
| `iconIndex` | integer | no | `0` | - | Icon index inside the icon file. |
| `verbs` | list of object ([shellVerb](#shellverb)) | no | - | - | Additional verbs besides open. |
| `contentType` | string | no | - | - | MIME type, for example application/x-acme. |
| `setAsDefault` | boolean | no | `false` | - | Also write the extension's default value. Only effective for extensions that no app owns yet; never touches the user's choice. |
| `feature` | string | no | - | - | Id of the owning feature. Default: the feature of the program. |

No other keys are allowed.

## shellVerb

Used by: `fileAssociations.verbs`.

An extra verb of a file association, for example print.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `name` | string | yes | - | pattern `^[A-Za-z0-9_.-]{1,64}$` | Verb key, for example print. The verb open is the main command and cannot be listed here. |
| `label` | string | no | - | - | Menu text, for example &Print. Defaults to the verb name. |
| `arguments` | string | no | - | - | Command line arguments. %1 is the file. Default: %1 in double quotes. |

No other keys are allowed.

## protocolHandler

Used by: `protocols`.

A URL protocol handler. Windows and browser schemes such as http, https, file and mailto are refused.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `scheme` | string | yes | - | pattern `^[A-Za-z][A-Za-z0-9+.-]{0,63}$` | Scheme without the colon, for example acme. |
| `description` | string | no | - | - | Description. Default: URL:&lt;scheme> Protocol. |
| `program` | string | yes | - | min length 1 | Installed program that handles the URL, relative to the install folder. Must be in files. |
| `arguments` | string | no | - | - | Command line arguments. %1 is the full URL. Default: %1 in double quotes. |
| `icon` | string | no | - | - | Installed file that holds the icon. Default: the program. |
| `iconIndex` | integer | no | `0` | - | Icon index inside the icon file. |
| `feature` | string | no | - | - | Id of the owning feature. Default: the feature of the program. |

No other keys are allowed.

## contextMenuEntry

Used by: `contextMenu`.

A classic context menu verb. Needs on, extensions, or both.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `name` | string | yes | - | min length 1 | Menu text. |
| `id` | string | no | - | pattern `^[A-Za-z0-9_.-]{1,64}$` | Verb key. Default: the letters and digits of the name. |
| `program` | string | yes | - | min length 1 | Installed program to run, relative to the install folder. Must be in files. |
| `arguments` | string | no | - | - | Command line arguments. %1 is the item, %V the folder for the background. Default: %1 in double quotes, and %V in double quotes for the background. |
| `icon` | string | no | - | - | Installed file (.exe, .dll or .ico) that holds the menu icon. Default: no icon. |
| `iconIndex` | integer | no | `0` | - | Icon index inside the icon file. |
| `on` | [contextMenuTarget](#contextmenutarget) or list of [contextMenuTarget](#contextmenutarget) | no | - | see [contextMenuTarget](#contextmenutarget); at least 1 item(s); items: see [contextMenuTarget](#contextmenutarget) | Where the entry appears besides file types. |
| `extensions` | string or list of string | no | - | at least 1 item(s) | File types that get the entry, with the leading dot. Registered under SystemFileAssociations, so no app's default changes. |
| `feature` | string | no | - | - | Id of the owning feature. Default: the feature of the program. |

No other keys are allowed.

## contextMenuTarget

Used by: `contextMenu.on`.

allFiles: every file. folders: folders. background: the empty space inside an open folder.

Allowed values:

`allFiles`, `folders`, `background`

## scheduledTask

Used by: `scheduledTasks`.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `path` | string | yes | - | min length 1 | Task folder and name, for example \Acme\Updater. |
| `definition` | string | yes | - | min length 1 | Task Scheduler XML file, relative to this file. |

No other keys are allowed.

## configEdit

Used by: `configEdits`.

Changes an installed JSON or XML file: sets a value (default), ensures it exists, adds an array item or XML element, or removes a value.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `file` | string | yes | - | min length 1 | Installed file relative to INSTALLDIR. |
| `format` | enum | no | - | `json`, `xml` | File format. Inferred from the extension when omitted (.json is JSON, .xml and .config are XML). |
| `path` | string | yes | - | min length 1 | JSON pointer starting with '/' (json) or an XPath 1.0 expression (xml). |
| `value` | string or number or boolean | no | - | - | New value. May reference properties such as [LOG_LEVEL]. For an XML add edit, one XML element such as &lt;add key="Mode" value="Live" />. Optional for type null and for remove. |
| `type` | enum | no | `"string"` | `string`, `number`, `boolean`, `null`, `raw` | JSON value type. |
| `action` | enum | no | `"set"` | `set`, `ensure`, `add`, `remove` | set: writes the value (creates missing JSON objects; the XPath must match). ensure: writes the value only when the path is missing (XML: a simple absolute XPath such as /configuration/appSettings/add[@key='Mode']/@value); uninstall removes what it created. add: appends the value to the JSON array or XML element the path names, unless an equal item is already there; uninstall removes it. remove: removes the member, item, element or attribute; nothing happens when it is missing. Uninstall undoes add and ensure only while the file is still there (for example a permanent file); set and remove are not undone. |
| `namespaces` | map of text to string | no | - | values: min length 1 | XML only: prefixes used in the XPath (and in an add element), mapped to namespace URIs. Example: { p: urn:my-config }, then path /p:config/p:setting. |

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

## mergeModule

Used by: `mergeModules`.

A merge module (.msm) to merge into the package.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `file` | string | yes | - | pattern `\.[mM][sS][mM]$` | The .msm file, relative to the YAML file. |
| `feature` | string | no | - | - | Id of the feature that installs the module components. The first feature (the main feature) when omitted. |
| `directory` | string | no | - | - | Where the module root folder goes: INSTALLDIR (default) or a folder path below it, for example shared\lib. |
| `language` | integer | no | `0` | - | Language id (LCID) the module must have. 0 accepts the module language. |
| `configuration` | map of text to string or integer or boolean | no | - | - | Values for a configurable module (ModuleConfiguration), by item name. Items left out take their default value. |

No other keys are allowed.

## font

Used by: `fonts`.

A font file to install.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `file` | string | yes | - | - | Font file relative to the YAML file: .ttf, .otf or .ttc. The file name (not the extension) may contain * or ? to match several fonts in one folder. |
| `title` | string | no | - | - | Font title used for the registration. Read from the font file when omitted. Not allowed with a wildcard in file. |
| `feature` | string | no | - | - | Id of the owning feature. |

No other keys are allowed.

## iniFile

Used by: `iniFiles`.

One edit of a line in an INI file.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `file` | string | yes | - | - | INI file name relative to the folder (see folder), for example app.ini or config\app.ini. No drive and no '..'. |
| `section` | string | yes | - | - | Section name without brackets. May use formatted properties. At most 96 characters. |
| `key` | string | yes | - | - | Key name. May use formatted properties. At most 128 characters. |
| `value` | string | no | - | - | Value, or the tag for addTag and removeTag. May use formatted properties. Required for every action except remove. At most 255 characters, not empty. |
| `action` | string | no | `"set"` | `set`, `addLine`, `addTag`, `remove`, `removeTag` | set writes the value and replaces an existing one; addLine writes it only when the key does not exist yet (keeps a value the user changed); addTag adds the value to the comma-separated list of the key; remove deletes the line; removeTag deletes one tag from the list. |
| `folder` | string | no | `"installDir"` | `installDir`, `commonAppData`, `appData`, `localAppData`, `windows` | Folder that holds the file. appData and localAppData are the profile of the account that runs the installer. |
| `removeOnUninstall` | boolean | no | - | - | For set, addLine and addTag: also delete the line (or tag) when the product is uninstalled. Default: true, except false for addLine (the line may have been there before the install). |
| `feature` | string | no | - | - | Id of the owning feature. |

No other keys are allowed.

## eventLog

Used by: `eventLogs`.

An Event Log source.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `source` | string | yes | - | - | Event source name: at most 254 characters, no backslash. |
| `log` | string | no | `"Application"` | - | Log the source writes to: Application or a custom log name (created by Windows after the Event Log service restarts; its first 8 characters must be unique). Security is reserved. |
| `messageFile` | string | yes | - | - | Message file: an installed .dll or .exe relative to the install folder, a literal path such as %SystemRoot%\System32\EventCreate.exe, or the word dotnet for the .NET Framework EventLogMessages.dll. |
| `categoryCount` | integer | no | - | - | Number of event categories (1 to 65535). |
| `categoryMessageFile` | string | no | - | - | File with the category texts (same forms as messageFile). Defaults to messageFile. Needs categoryCount. |
| `feature` | string | no | - | - | Id of the owning feature. |

No other keys are allowed.

## script

Used by: `scripts`.

A script or executable to run at install, uninstall or repair.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `run` | string | yes | - | - | Installed file to run, relative to the install folder (it must be one of the installed files): .ps1 (Windows PowerShell with -NoProfile -NonInteractive -ExecutionPolicy Bypass -File), .exe (run directly), .cmd or .bat (cmd.exe /c). |
| `arguments` | string | no | - | - | Command line arguments. May use [PROPERTY] references. As LocalSystem a repair or uninstall uses the values of the first install; see docs/scripts.md. With impersonate the whole command line is at most 255 characters. |
| `when` | [scriptPhase](#scriptphase) or list of [scriptPhase](#scriptphase) | no | `"install"` | see [scriptPhase](#scriptphase); at least 1 item(s); items: see [scriptPhase](#scriptphase) | When it runs: install, upgrade, uninstall or repair, one value or a list. Default: install. upgrade runs only when this install replaces an older version (install also runs then, so use one or the other). Uninstall scripts are skipped when a major upgrade removes the old version, unless duringUpgrade is true. |
| `ignoreExitCode` | boolean | no | `false` | - | A non-zero exit code does not fail the install (custom action type 64). |
| `impersonate` | boolean | no | `false` | - | Run as the installing user instead of LocalSystem. |
| `duringUpgrade` | boolean | no | `false` | - | For uninstall scripts: also run when a major upgrade removes this version (UPGRADINGPRODUCTCODE is set). |
| `condition` | string | no | - | - | Extra MSI condition, combined with the condition of the phase using AND. |
| `rollback` | string | no | - | - | Installed file (.ps1, .exe, .cmd or .bat, relative to the install folder) that undoes the step when the install or uninstall fails later and rolls back. It becomes a rollback custom action scheduled right before the action it undoes, and its exit code is ignored. |
| `rollbackArguments` | string | no | - | - | Command line arguments of the rollback file. Default: the same as arguments. |
| `feature` | string | no | - | - | Id of a feature: install and repair run only when it is installed locally, uninstall only when it is removed. |

No other keys are allowed.

## scriptPhase

Used by: `scripts.when`.

Allowed values:

`install`, `upgrade`, `uninstall`, `repair`

## customAction

Used by: `customActions`.

A custom action. Set exactly one of dll, exe, dotnet, setProperty, setDirectory.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `id` | string | yes | - | pattern `^[A-Za-z_][A-Za-z0-9_.]{0,59}$` | Action name, unique, at most 60 characters. Other actions can be placed before or after it. Names starting with Installo are reserved. |
| `dll` | string | no | - | pattern `\.[dD][lL][lL]$` | Native DLL (path relative to the YAML file), stored in the package. It must match the package platform and export entry undecorated. |
| `exe` | string | no | - | pattern `\.[eE][xX][eE]$` | Executable (path relative to the YAML file), stored in the package and not installed. A non-zero exit code fails the install unless continueOnError. |
| `dotnet` | string | no | - | pattern `\.[dD][lL][lL]$` | .NET assembly (path relative to the YAML file, usually in bin\Release\net8.0). Its whole folder is packed (at most 16 MB). It runs in a separate dotnet process on .NET 8 or later. |
| `setProperty` | string | no | - | - | Property to set (immediate). |
| `setDirectory` | string | no | - | - | Directory id to set, for example INSTALLDIR (immediate). |
| `entry` | string | no | - | - | dll: exported function name. dotnet: Namespace.Type.Method of a 'public static ActionResult Method(Session session)'. |
| `arguments` | string | no | - | - | exe: command line arguments; [PROPERTY] references are expanded. |
| `value` | string | no | - | - | setProperty, setDirectory: the formatted value, for example [CommonAppDataFolder]Contoso\. |
| `execute` | string | no | - | `immediate`, `deferred`, `rollback`, `commit` | immediate: while the sequence runs, as the user; reads and sets properties, must not change the system. deferred (default for dll, exe, dotnet): in the install script with the rights of the install. rollback: only when the install fails and rolls back. commit: only after the install succeeded. |
| `sequence` | string | no | `"execute"` | `execute`, `ui`, `both` | Sequence table. ui and both are for immediate actions only; both runs the action once. |
| `before` | string | no | - | - | Run right before this action (a standard action such as InstallFiles, or the id of another custom action). |
| `after` | string | no | - | - | Run right after this action. Default: after CostFinalize (immediate), after PublishProduct (deferred), before RemoveFiles (deferred with when: uninstall). |
| `when` | string or list of string | no | - | `install`, `upgrade`, `uninstall`, `repair`; items: `install`, `upgrade`, `uninstall`, `repair` | Phases in which the action runs (one value or a list). Default: every time the sequence runs; use condition to narrow it. |
| `condition` | string | no | - | - | Extra MSI condition, combined with when using AND. |
| `feature` | string | no | - | - | With when: the phases refer to this feature (installed, removed). Without when: runs only when this feature is installed or being installed. |
| `impersonate` | boolean | no | `false` | - | Deferred, rollback and commit: run as the installing user instead of LocalSystem. |
| `continueOnError` | boolean | no | `false` | - | Do not fail the install when the action fails. |
| `data` | string | no | - | - | Deferred, rollback and commit: formatted text passed as CustomActionData, for example DIR=[INSTALLDIR];SERVER=[DB_SERVER]. In .NET read it with session.GetData("DIR"). Hidden from the log. |
| `duringUpgrade` | boolean | no | `false` | - | With when: uninstall, also run when a major upgrade removes the old version. |
| `dotnetVersion` | integer | no | - | - | dotnet: the .NET major version the code needs. Default: read from the assembly. |

Exactly one of these is required: `dll` and `entry` or `exe` or `dotnet` and `entry` or `setProperty` and `value` or `setDirectory` and `value`.

No other keys are allowed.

## step

Used by: `steps`.

An operation during the install. Give exactly one kind: copy, createFolder, delete, writeFile, run or closeApp.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `id` | string | yes | - | pattern `^[a-z0-9_-]{1,32}$` | Unique name; the manifest of what the step created is keyed by it. |
| `at` | enum | no | `"afterFiles"` | `beforeFiles`, `afterFiles`, `end` | Where the step runs. |
| `on` | [stepPhase](#stepphase) or list of [stepPhase](#stepphase) | no | - | see [stepPhase](#stepphase); at least 1 item(s); items: see [stepPhase](#stepphase) | The kinds of setup the step runs in: install (first install only), upgrade (an older version is replaced), repair, uninstall. One value or a list. Default install. |
| `when` | string | no | - | - | MSI condition. |
| `status` | string | no | - | - | Text on the progress screen. May be a ${text:key} reference. |
| `onError` | enum | no | `"fail"` | `fail`, `continue` | fail rolls the install back; continue logs the failure. |
| `copy` | string | no | - | - | A file or folder to copy (text with [PROPERTY]); needs to. |
| `createFolder` | string | no | - | - | A folder to create, with its parents. |
| `delete` | string | no | - | - | A file or the content of a folder to delete. Cannot be undone. |
| `writeFile` | string | no | - | - | A text file to write; needs content. |
| `run` | string | no | - | - | An installed file (.ps1, .exe, .cmd, .bat) or ${asset:Name} for a bundled .ps1. |
| `closeApp` | string | no | - | - | The file name of a running program to close, for example Mill.exe. |
| `to` | string | no | - | - | copy: the destination folder. A relative path is inside the install folder. |
| `include` | string or array | no | - | - | copy, delete: only entries that match one of these patterns. |
| `exclude` | string or array | no | - | - | copy, delete: skip entries that match one of these patterns. |
| `overwrite` | enum | no | `"always"` | `always`, `never`, `newer` | copy, writeFile: what to do with an existing file. |
| `onUninstall` | enum | no | `"remove"` | `remove`, `keep` | copy, createFolder, writeFile: remove what the step created when the product is removed, or keep it. |
| `content` | string | no | - | - | writeFile: the text, with [PROPERTY]. |
| `encoding` | enum | no | `"utf8"` | `utf8`, `utf8Bom`, `utf16`, `ansi` | writeFile: the encoding. |
| `arguments` | string | no | - | - | run: arguments; every space separated token becomes one quoted argument. |
| `rollback` | string | no | - | - | run: a file that undoes the step on rollback and uninstall. |
| `rollbackArguments` | string | no | - | - | run: arguments of the rollback file. |
| `asUser` | boolean | no | `false` | - | run: run as the installing user instead of LocalSystem. |

No other keys are allowed.

## stepPhase

Used by: `steps.on`.

Allowed values:

`install`, `upgrade`, `repair`, `uninstall`

## requirements

Used by: `requirements`.

What the computer must have before the install starts. Every item becomes a launch condition with a message in the product language (English or Hebrew; write your own with message). A product that is already installed can still be repaired and removed when the computer no longer meets them. Each key is optional.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `windows` | string | no | - | - | Minimum Windows: a version such as 10.0.17763 or 6.1, or an alias: 7, 8, 8.1, 10, 11, server2008r2, server2012, server2012r2, server2016, server2019, server2022, server2025. Checked with VersionNT and WindowsBuild. |
| `architecture` | string | no | - | `x64`, `arm64`, `x86` | Required processor architecture. x64: 64-bit Windows (ARM64 Windows runs x64 programs, so it passes). arm64: Windows on ARM64. x86: 32-bit Windows only. Default: no extra check (the package platform already decides). A 64-bit package cannot require x86 (INS3072). |
| `admin` | boolean | no | `false` | - | The installer must run elevated (property Privileged). Not for per-user packages (INS1086). |
| `memoryMb` | integer | no | - | - | Minimum physical memory in MB (property PhysicalMemory). |
| `installed` | list of object ([installedRequirement](#installedrequirement)) | no | - | - | Other products, runtimes or files that must (or must not) be present. Found by a search that runs before the launch conditions. |
| `custom` | list of object ([customRequirement](#customrequirement)) | no | - | - | Raw MSI conditions (advanced). Each must be true; the build wraps it as Installed OR (condition). |

No other keys are allowed.

## installedRequirement

Used by: `requirements.installed`.

A product, runtime or file that must be present (or absent). Use exactly one of registry, file and product.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `name` | string | yes | - | - | Friendly name used in the default message. |
| `registry` | string | no | - | - | Registry key or value, for example HKLM\Software\Contoso\Runtime@Version. Without @ValueName the key itself is checked. A 64-bit package searches the 64-bit registry view. |
| `file` | string | no | - | - | File path that starts with a [PROPERTY] or a drive letter, for example [ProgramFilesFolder]Contoso\tool.exe. |
| `product` | string | no | - | - | Upgrade code (GUID) of another installed product. |
| `minVersion` | string | no | - | - | Minimum version, up to four numbers (2.0 or 6.0.36). For registry it compares the text of the value, for file the file version, for product the product version. |
| `present` | boolean | no | `true` | - | true: it must exist. false: it must not exist (with minVersion: no version at or above it). |
| `message` | string | no | - | - | Message shown when the requirement fails. Default: generated, in the product language. |

No other keys are allowed.

## customRequirement

Used by: `requirements.custom`.

A raw MSI condition that must be true.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `condition` | string | yes | - | - | MSI condition, for example VersionNT64 AND NOT MsiNTProductType=1. |
| `message` | string | no | - | - | Message shown when the condition is false. Default: a generic one in the product language. |

No other keys are allowed.

## driver

Used by: `drivers`.

A device driver package.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `inf` | string | yes | - | - | Installed .inf file, relative to the install folder (it must be one of the installed files; its .sys and .cat files must be installed next to it). |
| `feature` | string | no | - | - | Id of a feature: the driver is added only when it is installed locally and removed when the feature is removed. Without it the driver follows its .inf file. |
| `force` | boolean | no | `false` | - | Install the driver on matching devices even when it is not a better match than their current driver (DIIRFLAG_FORCE_INF). |
| `stageOnly` | boolean | no | `false` | - | Only add the package to the Driver Store; Windows installs it when a matching device is connected. Cannot be combined with force. |

No other keys are allowed.

## certificate

Used by: `certificates`.

A certificate to add to a Windows certificate store. Adding to LocalMachine needs a per-machine package; LocalMachine\Root gives a security warning at build time.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `file` | string | yes | - | - | Certificate file relative to the YAML file: .cer, .crt, .pem or .der (public certificate), or .pfx or .p12 (certificate with private key). |
| `store` | enum | yes | - | `root`, `ca`, `my`, `trustedPeople`, `trustedPublisher` | Store: root (Trusted Root Certification Authorities), ca (Intermediate CAs), my (Personal), trustedPeople, trustedPublisher. |
| `location` | enum | no | `"localMachine"` | `localMachine`, `currentUser` | localMachine (needs a per-machine package, runs as SYSTEM) or currentUser (the user who runs the installer). |
| `passwordProperty` | string | no | `"CERT_PASSWORD"` | pattern `^[A-Z_][A-Z0-9_.]*$` | PFX only: name of the public property that holds the PFX password at install time (msiexec /i app.msi CERT_PASSWORD=...). The password is never written to the YAML file, the MSI or the log. |
| `feature` | string | no | - | - | Id of the owning feature. |

No other keys are allowed.

## page

Used by: `pages`.

A custom wizard page built from fields, or from blocks for a free layout. Give fields (and actions) or blocks, not both.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `id` | string | yes | - | pattern `^[A-Za-z_][A-Za-z0-9_]{0,71}$` | Page id (identifier, unique). |
| `title` | string | yes | - | min length 1 | Page title. |
| `description` | string | no | - | - | Text under the title. |
| `when` | string | no | - | min length 1 | MSI condition. The page is shown only when it holds, for example &Server=3 (feature selected) or DB_AUTH = "SQL". |
| `card` | boolean | no | `true` | - | Put the content on the bordered card. |
| `flow` | enum | no | `"both"` | `both`, `install`, `upgrade` | Shown in a new install only, in an upgrade only (an older version was found), or in both. The page is skipped in the other setup in both directions. The values of the fields of an install-only page are remembered for the upgrade (never passwords). See docs/ui-blocks.md, Flows. |
| `buttons` | list of object ([pageButton](#pagebutton)) | no | - | - | The footer buttons in visual order (leading side first). Absent or empty: the default set. See docs/ui-blocks.md, Buttons. |
| `fields` | list of object ([pageField](#pagefield)) | no | - | at least 1 item(s) |  |
| `actions` | list of any | no | - | - | On a page written with fields: buttons that run a built-in check (modern UI only). On a page written with blocks: the rules that run on a trigger (see docs/ui-blocks.md, Actions); the test buttons are then action blocks. |
| `blocks` | list of object ([block](#block)) | no | - | at least 1 item(s) | Layout of the page, top to bottom. Replaces fields and actions (use field and action blocks). See docs/ui-blocks.md. |

No other keys are allowed.

## prerequisiteRule

Used by: `prerequisites.detect`, `prerequisites.detect.all`, `prerequisites.detect.any`, `bundle.chain.detect`, `bundle.chain.detect.all`, `bundle.chain.detect.any`.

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

## expectation

Used by: `expect`.

One assertion checked by installo test inside Windows Sandbox. Exactly one of file, registry, service, run, http, port, shortcut or environment. Text values may contain [Property] references (for example [INSTALLDIR]) and [%ENVVAR]; they are resolved from the verbose install log.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `file` | string | no | - | min length 1 | File or folder that must exist. A relative path is relative to the install directory. |
| `minVersion` | string | no | - | pattern `^[0-9]{1,5}(\.[0-9]{1,5}){1,3}$` | With file: the file version must be at least this (two to four numeric fields). |
| `registry` | string | no | - | min length 1 | Registry key that must exist, such as HKLM\Software\Acme. Both the 64-bit and the 32-bit view are searched. |
| `name` | string | no | - | min length 1 | With registry: the value that must exist. Without it only the key is checked. |
| `equals` | string or number or boolean | no | - | - | With registry and name: the exact value (case sensitive; numbers are compared as text, multi strings use a newline between items). |
| `service` | string | no | - | min length 1 | Name of a service that must exist. |
| `status` | enum or integer | no | - | `running`, `stopped` | With service: running or stopped (the check waits up to timeoutSeconds). With http: the HTTP status code the answer must have (100 to 599, default 200). |
| `start` | enum | no | - | `auto`, `delayedAuto`, `manual`, `disabled` | With service: the required start type. |
| `run` | string | no | - | min length 1 | Program to start. A relative name is looked up in the install directory first, then in PATH. It must exit within timeoutSeconds. |
| `arguments` | string | no | - | - | With run: command line arguments. Passed to the program directly, not through a shell. |
| `exitCode` | integer | no | `0` | - | With run: the required exit code. |
| `outputContains` | string | no | - | min length 1 | With run: text the output (stdout and stderr) must contain, case insensitive. |
| `http` | string | no | - | pattern `^https?://(localhost\|127\.0\.0\.1\|\[::1\])` | URL of a GET request to this machine, for example http://localhost:8080/health. Redirects are not followed. The check retries until the status matches or timeoutSeconds pass. |
| `port` | integer | no | - | - | TCP port that must be listening (the check waits up to timeoutSeconds). |
| `shortcut` | string | no | - | min length 1 | Name of a shortcut (file name without .lnk) that must exist. |
| `location` | enum | no | - | `startMenu`, `desktop`, `startup` | With shortcut: where to look. Default: all locations. |
| `target` | string | no | - | min length 1 | With shortcut: the path the shortcut must point to. A relative path is relative to the install directory. |
| `environment` | string | no | - | min length 1 | Name of an environment variable (machine or user) that must be set. |
| `contains` | string | no | - | min length 1 | With environment: text the value must contain, case insensitive. A trailing backslash is optional. |
| `timeoutSeconds` | integer | no | `30` | - | For service, run, http and port: how long to wait. |
| `after` | enum or list of enum | no | - | `install`, `upgrade`, `repair`; at least 1 item(s); items: `install`, `upgrade`, `repair` | Steps after which the assertion is evaluated: install (with --baseline this is the upgrade step), upgrade (only with --baseline) and repair. A single value is accepted. Default: install. |
| `afterUninstall` | enum | no | `"absent"` | `absent`, `ignore` | absent: after uninstall the thing must be gone (file, key or value, service, shortcut, variable, listening port). Not available for run and http, which are never checked after uninstall. |

Exactly one of these is required: `file` or `registry` or `service` or `run` or `http` or `port` or `shortcut` or `environment`.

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
| `authentication` | object ([iisAuthentication](#iisauthentication)) | no | - | - | Authentication of the site or application (written into applicationHost.config). Omit a key to keep what IIS has. Uninstall puts back the value this package replaced, unless it was changed since. |
| `defaultDocuments` | list of string | no | - | items: min length 1 | Default documents, put in front of the inherited ones in this order, for example [index.html]. Uninstall removes them again. |
| `compression` | object ([iisCompression](#iiscompression)) | no | - | - | Compression of responses. Omit a key to keep what IIS has. |
| `requestLimits` | object ([iisRequestLimits](#iisrequestlimits)) | no | - | - | Request filtering limits. Omit a key to keep what IIS has. |
| `handlers` | list of object ([iisHandler](#iishandler)) | no | - | - | Handler mappings added (an existing one with the same name is left as it is). Uninstall removes the ones this package added. |
| `modules` | list of object ([iisModule](#iismodule)) | no | - | - | Managed modules added (an existing one with the same name is left as it is). Uninstall removes the ones this package added. |
| `rewriteRules` | list of object ([iisRewriteRule](#iisrewriterule)) | no | - | - | URL Rewrite rules added. Needs the IIS URL Rewrite module on the target computer (the install stops with a clear message without it). |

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

## iisAuthentication

Used by: `iis.sites.authentication`, `iis.applications.authentication`.

Authentication of the site or application (written into applicationHost.config). Omit a key to keep what IIS has. Uninstall puts back the value this package replaced, unless it was changed since.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `anonymous` | boolean | no | - | - | Anonymous authentication. |
| `windows` | boolean | no | - | - | Windows authentication (needs the IIS-WindowsAuthentication feature). |
| `basic` | boolean | no | - | - | Basic authentication (needs the IIS-BasicAuthentication feature; use it with https only). |

No other keys are allowed.

## iisCompression

Used by: `iis.sites.compression`, `iis.applications.compression`.

Compression of responses. Omit a key to keep what IIS has.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `static` | boolean | no | - | - | Compress static files (needs IIS-HttpCompressionStatic). |
| `dynamic` | boolean | no | - | - | Compress dynamic responses (needs IIS-HttpCompressionDynamic). |

No other keys are allowed.

## iisRequestLimits

Used by: `iis.sites.requestLimits`, `iis.applications.requestLimits`.

Request filtering limits. Omit a key to keep what IIS has.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `maxAllowedContentLength` | integer | no | - | - | Largest request body in bytes (IIS default 30000000). |
| `maxUrl` | integer | no | - | - | Longest URL (IIS default 4096). |
| `maxQueryString` | integer | no | - | - | Longest query string (IIS default 2048). |

No other keys are allowed.

## iisHandler

Used by: `iis.sites.handlers`, `iis.applications.handlers`.

A handler mapping. Needs type or modules.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `name` | string | yes | - | min length 1 | Unique name. |
| `path` | string | yes | - | min length 1 | Request path pattern such as *.acme. |
| `verb` | string | no | `"*"` | - | Verbs, * for all. |
| `type` | string | no | - | - | Managed handler type such as Acme.Handler, Acme. |
| `modules` | string | no | - | - | Native modules such as IsapiModule or FastCgiModule. |
| `scriptProcessor` | string | no | - | - | Script processor for IsapiModule or FastCgiModule. |
| `resourceType` | enum | no | - | `unspecified`, `file`, `directory`, `either` | What the path must be on disk. |
| `preCondition` | string | no | - | - | Precondition such as integratedMode. |

No other keys are allowed.

## iisModule

Used by: `iis.sites.modules`, `iis.applications.modules`.

A managed module.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `name` | string | yes | - | min length 1 | Unique name. |
| `type` | string | yes | - | min length 1 | Type such as Acme.Audit, Acme. |
| `preCondition` | string | no | - | - | Precondition such as managedHandler. |

No other keys are allowed.

## iisRewriteRule

Used by: `iis.sites.rewriteRules`, `iis.applications.rewriteRules`.

A URL Rewrite rule (inbound).

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `name` | string | yes | - | min length 1 | Unique name. |
| `url` | string | yes | - | min length 1 | Regular expression matched against the URL path, for example (.*). |
| `action` | enum | no | `"rewrite"` | `rewrite`, `redirect`, `abortRequest` | What a match does. |
| `to` | string | no | - | - | Target of a rewrite or redirect, for example https://{HTTP_HOST}/{R:1}. Not for abortRequest. |
| `redirectType` | enum | no | `"permanent"` | `permanent`, `found`, `seeOther`, `temporary` | Redirect only: the status code (301, 302, 303, 307). |
| `ignoreCase` | boolean | no | `true` | - | Match case-insensitively. |
| `appendQueryString` | boolean | no | `true` | - | Keep the query string on the target. |
| `stopProcessing` | boolean | no | `false` | - | Stop processing further rules when this one matches. |
| `conditions` | list of object | no | - | - | Conditions that must all match. |

No other keys are allowed.

### iisRewriteRule.conditions[]

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `input` | string | yes | - | - | Server variable such as {HTTPS}. |
| `pattern` | string | yes | - | - | Regular expression. |
| `negate` | boolean | no | `false` | - | Match when the pattern does not. |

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
| `authentication` | object ([iisAuthentication](#iisauthentication)) | no | - | - | Authentication of the site or application (written into applicationHost.config). Omit a key to keep what IIS has. Uninstall puts back the value this package replaced, unless it was changed since. |
| `defaultDocuments` | list of string | no | - | items: min length 1 | Default documents, put in front of the inherited ones in this order, for example [index.html]. Uninstall removes them again. |
| `compression` | object ([iisCompression](#iiscompression)) | no | - | - | Compression of responses. Omit a key to keep what IIS has. |
| `requestLimits` | object ([iisRequestLimits](#iisrequestlimits)) | no | - | - | Request filtering limits. Omit a key to keep what IIS has. |
| `handlers` | list of object ([iisHandler](#iishandler)) | no | - | - | Handler mappings added (an existing one with the same name is left as it is). Uninstall removes the ones this package added. |
| `modules` | list of object ([iisModule](#iismodule)) | no | - | - | Managed modules added (an existing one with the same name is left as it is). Uninstall removes the ones this package added. |
| `rewriteRules` | list of object ([iisRewriteRule](#iisrewriterule)) | no | - | - | URL Rewrite rules added. Needs the IIS URL Rewrite module on the target computer (the install stops with a clear message without it). |

No other keys are allowed.

## com

Used by: `com`.

COM registration written as plain Registry rows (no SelfReg table, no regsvr32): classes, type libraries and interfaces. The rows belong to the component of the server file, so they are installed, repaired and removed with it. Per-machine packages write HKEY_CLASSES_ROOT, per-user packages HKCU\Software\Classes, dual-purpose packages HKMU\Software\Classes. A 64-bit package writes the 64-bit registry view, an x86 package the 32-bit view.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `classes` | list of object ([comClass](#comclass)) | no | - | - | COM classes (CLSID keys with InprocServer32 or LocalServer32, ProgIds and the TypeLib link). |
| `typeLibs` | list of object ([comTypeLib](#comtypelib)) | no | - | - | Type libraries (TypeLib keys). |
| `interfaces` | list of object ([comInterface](#cominterface)) | no | - | - | Interfaces that need marshalling (Interface keys with ProxyStubClsid32 and TypeLib). |

No other keys are allowed.

## comClass

Used by: `com.classes`.

A COM class.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `clsid` | string | yes | - | - | Class id (GUID). Unique in the file. |
| `file` | string | yes | - | - | Installed server file, relative to the install folder (it must be one of the installed files): .dll or .ocx (in-process) or .exe (local server). |
| `type` | [comServerType](#comservertype) | no | - | see [comServerType](#comservertype) | Server kind. Default: inprocServer32 for .dll and .ocx, localServer32 for .exe. |
| `threadingModel` | [comThreadingModel](#comthreadingmodel) | no | `"apartment"` | see [comThreadingModel](#comthreadingmodel) | ThreadingModel of an in-process server. Default: Apartment. |
| `progId` | string | no | - | - | ProgId such as Acme.Widget.1: letters, digits, '_' and dots, at most 39 characters. Also writes the ProgId key with its CLSID subkey. |
| `versionIndependentProgId` | string | no | - | - | Version independent ProgId such as Acme.Widget. Needs progId; writes a CurVer key that points to progId. |
| `description` | string | no | - | - | Description: the default value of the CLSID key and of the ProgId keys. |
| `typeLib` | string | no | - | - | Id of a library declared in typeLibs; written as the TypeLib value of the class. |
| `dotnet` | boolean | no | `false` | - | A managed class, registered like regasm /codebase: InprocServer32 is mscoree.dll and the values Class, Assembly, RuntimeVersion and CodeBase are written. Needs assembly and class; in-process only. |
| `assembly` | string | no | - | - | Full assembly name of a .NET class, for example Acme.Widgets, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null. |
| `class` | string | no | - | - | Full type name of a .NET class, for example Acme.Widgets.Widget. |
| `runtimeVersion` | string | no | - | - | CLR version of a .NET class. Default: v4.0.30319. |

No other keys are allowed.

## comServerType

Used by: `com.classes.type`.

Allowed values:

`inprocServer32`, `localServer32`

## comThreadingModel

Used by: `com.classes.threadingModel`.

Allowed values:

`apartment`, `free`, `both`, `neutral`

## comTypeLib

Used by: `com.typeLibs`.

A type library.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `id` | string | yes | - | - | Library id (LIBID, GUID). Unique in the file. |
| `file` | string | yes | - | - | Installed file that holds the library: .tlb, .dll, .ocx or .exe, relative to the install folder (it must be one of the installed files). |
| `version` | string | yes | - | pattern `^[0-9]+\.[0-9]+$` | Version as major.minor, for example 1.0 (each number from 0 to 65535). |
| `language` | integer | no | `0` | - | Locale id (LCID) as a decimal number. 0 is neutral. |
| `description` | string | no | - | - | Description: the default value of the version key. |
| `helpDirectory` | string | no | - | - | Folder with the help files, relative to the install folder; written as HELPDIR. |

No other keys are allowed.

## comInterface

Used by: `com.interfaces`.

An interface registered for marshalling.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `iid` | string | yes | - | - | Interface id (GUID). Unique in the file. |
| `name` | string | yes | - | - | Interface name, for example IWidget. |
| `typeLib` | string | yes | - | - | Id of the library (declared in typeLibs) that describes the interface. Its version is written next to the TypeLib value. |
| `proxyStub` | string | no | - | - | Class id of the proxy and stub. Default: {00020424-0000-0000-C000-000000000046}, the OLE Automation marshaler. |

No other keys are allowed.

## instrumentation

Used by: `instrumentation`.

ETW provider manifests and performance counters, registered with the system tools (wevtutil.exe, lodctr.exe) by deferred LocalSystem custom actions. Each item has a rollback action: a failed install unregisters it, a failed uninstall registers it again. Uninstall actions run before the files are removed and are skipped when a major upgrade removes the old version, unless duringUpgrade is true.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `etwManifests` | list of object ([etwManifest](#etwmanifest)) | no | - | - | ETW provider manifests: wevtutil.exe im at install, wevtutil.exe um at uninstall. |
| `perfCounters` | list of object ([perfCounterManifest](#perfcountermanifest)) | no | - | - | Performance counter manifests: lodctr.exe /m at install, unlodctr.exe /m at uninstall. |

No other keys are allowed.

## etwManifest

Used by: `instrumentation.etwManifests`.

An ETW provider manifest.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `manifest` | string | yes | - | - | Installed manifest (.man or .xml), relative to the install folder (it must be one of the installed files). |
| `resourceFile` | string | no | - | - | Installed resource DLL with the message table (.dll or .exe), passed to wevtutil as /rf and /mf. Omit it to use the resourceFileName and messageFileName written in the manifest, which must then be the full paths of the installed file. |
| `feature` | string | no | - | - | Id of a feature: registered only when it is installed locally, unregistered when it is removed. |
| `duringUpgrade` | boolean | no | `false` | - | Also unregister when a major upgrade removes this version (UPGRADINGPRODUCTCODE is set). |

No other keys are allowed.

## perfCounterManifest

Used by: `instrumentation.perfCounters`.

A performance counter manifest.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `manifest` | string | yes | - | - | Installed manifest (.man or .xml) with a counters section, relative to the install folder (it must be one of the installed files). The install folder is passed to lodctr as the folder of the counter DLL. |
| `feature` | string | no | - | - | Id of a feature: registered only when it is installed locally, unregistered when it is removed. |
| `duringUpgrade` | boolean | no | `false` | - | Also unregister when a major upgrade removes this version (UPGRADINGPRODUCTCODE is set). |

No other keys are allowed.

## instances

Used by: `instances`.

Several instances of the product on one machine. Each instance is an embedded transform (id.mst) that changes ProductCode, UpgradeCode, ProductName, the install folder names and every component GUID, and sets the instance property. Install an instance with: msiexec /i app.msi MSINEWINSTANCE=1 TRANSFORMS=:id.mst. Repair or remove it with its own ProductCode.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `property` | string | yes | - | pattern `^[A-Z_][A-Z0-9_.]*$` | Public property the transform sets to the instance id, for example INSTANCEID. Service names and registry keys can use it as [INSTANCEID]. |
| `list` | list of object ([instance](#instance)) | yes | - | at least 1 item(s) | The extra instances. The default instance (no transform) always exists as well. |

No other keys are allowed.

## instance

Used by: `instances.list`.

One extra instance.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `id` | string | yes | - | pattern `^[A-Za-z][A-Za-z0-9_]{0,19}$` | Instance id (1 to 20 letters, digits or underscore, starting with a letter). It is the value of the instance property and names the transform id.mst. |
| `productName` | string | no | - | - | Product name of the instance (Add or remove programs, Start menu folder, [ProductName] in installDir). Default: the product name. |
| `installDir` | string | no | - | - | Install directory template of the instance. It must start with the same folder and have the same number of subfolders as the top level installDir. Default: the top level installDir (with the instance product name). |

No other keys are allowed.

## sql

Used by: `sql`.

SQL Server scripts run by the installer through ODBC (ODBC Driver 18 for SQL Server, then 17, then the old SQL Server driver). Scripts are split into batches at lines that contain only GO, and run in the order listed. The server must be reachable from the target computer during the install, and the ODBC driver must be installed (add it as a prerequisite). A script cannot be undone by a rollback. Passwords never go into the package: a connection names a hidden property, which is passed when installing (msiexec /i app.msi DB_PASSWORD=...). See docs/sql.md.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `connections` | list of object ([sqlConnection](#sqlconnection)) | no | - | - | SQL Server connections that scripts refer to by id. |
| `scripts` | list of object ([sqlScript](#sqlscript)) | no | - | - | Scripts, run in the order listed. |

No other keys are allowed.

## sqlConnection

Used by: `sql.connections`.

A SQL Server connection.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `id` | string | yes | - | pattern `^[A-Za-z][A-Za-z0-9_]{0,39}$` | Id that scripts use in their connection key (a letter followed by letters, digits and underscore, at most 40 characters). |
| `server` | string | yes | - | - | Server name or address, for example [DB_SERVER], .\SQLEXPRESS or tcp:db.example.com,1433. [PROPERTY] references are expanded at install time; the values are saved with the other install settings, so a repair or uninstall uses the same server. |
| `database` | string | yes | - | - | Database the scripts run in. [PROPERTY] references are expanded at install time. |
| `auth` | string | no | `"windows"` | `windows`, `sql` | windows: the installer service account connects (LocalSystem, which is the computer account on the network). sql: a SQL login given by userProperty and passwordProperty. |
| `userProperty` | string | no | - | pattern `^[A-Z_][A-Z0-9_.]*$` | auth: sql only. NAME of the public property that holds the login name, for example DB_USER (not the name itself and not in brackets). |
| `passwordProperty` | string | no | - | pattern `^[A-Z_][A-Z0-9_.]*$` | auth: sql only. NAME of the hidden public property that holds the password, for example DB_PASSWORD. It is passed on the msiexec command line, never saved and never logged, so uninstall and repair scripts need it again. Do not define it under properties. |
| `encrypt` | boolean | no | `true` | - | Require an encrypted connection. The old SQL Server ODBC driver cannot enforce this, so with encrypt: true it is refused. |
| `trustServerCertificate` | boolean | no | `false` | - | Do not validate the server certificate. The connection is still encrypted but does not prove that it reaches the right server. |
| `createDatabase` | boolean | no | `false` | - | Create the database before the scripts run when it does not exist (needs the permission to). It is never dropped on uninstall. A failed install drops it again only when this install created it and auth is windows (or a script has a rollback script, which carries the password). |
| `versionTable` | string | no | `"dbo.InstalloScriptVersions"` | pattern `^[A-Za-z_][A-Za-z0-9_]{0,127}(\.[A-Za-z_][A-Za-z0-9_]{0,127})?$` | Table (name or schema.name) that records which script versions ran, for scripts with a version. Created when missing. |

No other keys are allowed.

## sqlScript

Used by: `sql.scripts`.

A SQL script.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `connection` | string | yes | - | - | Id of a connection under sql.connections. |
| `file` | string | no | - | - | A .sql file next to the YAML file (path relative to it). It is stored inside the MSI (Binary table), so it need not be installed and cannot be changed after the install. Use this or installedFile. |
| `installedFile` | string | no | - | - | A .sql file that the package installs (path relative to the install folder, one of the installed files). It is read when the script runs, and refused when it is in a folder that ordinary users can write to. Use this or file. |
| `when` | list of string | no | `install` | items: `install`, `uninstall`, `repair` | When the script runs: install (first install of the component), uninstall (removal; not while a major upgrade replaces the product), repair (reinstall of an installed component, which includes minor upgrades and patches). A single text value is accepted. |
| `continueOnError` | boolean | no | `false` | - | Go on with the next batch after an error (the error is logged). Default: the install fails and is rolled back. For an uninstall or repair script it also lets the install go on when the password is not given. |
| `feature` | string | no | - | - | Id of a feature: install and repair run only when it is installed locally, uninstall only when it is removed. Default: the main feature. |
| `rollback` | string | no | - | - | A .sql file next to the YAML file, stored inside the MSI, that undoes this script. It runs (every batch, errors are logged) when the install fails after this script started. |
| `version` | string or integer | no | - | - | Run the script once per version: after it succeeds, its file name and this version are recorded in the versionTable of the connection, and a later install, repair or upgrade skips it while that row exists. Change the version to run it again. |
| `ifDatabaseExists` | boolean | no | `false` | - | Skip the script when the database does not exist (checked in master before createDatabase). |

No other keys are allowed.

## updates

Used by: `updates`.

Built-in updates. The product is installed together with a small updater (Installo.Updater.exe in the Updater folder of the install directory) that reads a JSON feed over https, verifies its signature with the public key given here, downloads the MSI of the newest version, verifies the SHA-256 (and the Authenticode signature when the product has a signing section) and runs it as a major upgrade. The application decides when to ask (checkOnStart is the setting for it); nothing runs by itself. Create and sign the feed with installo feed. See docs/updates.md.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `feed` | string | yes | - | pattern `^https://` | https address of the feed (JSON), for example https://example.com/acme/feed.json. The signature file is read from the same address plus .sig. Plain http is refused. |
| `channel` | string | no | `"stable"` | pattern `^[a-z0-9][a-z0-9._-]{0,31}$` | Release channel the product follows. The feed must be for the same channel. Use one feed file per channel. |
| `checkOnStart` | boolean | no | `true` | - | Tell the application that it should ask the updater at start (stored in the updater configuration, read through the Installo.Updates library). The updater never starts by itself. |
| `publicKey` | string | yes | - | - | Public key file (PEM, ECDSA P-256 or RSA of 2048 bits or more), relative to the YAML file. Its text is stored in the updater configuration and verifies the feed signature. A file with a private key is refused. Keep the private key outside the repository and pass it to installo feed with --key-env or --key-file. |

No other keys are allowed.

## chainPackage

Used by: `bundle.chain`.

A package: name plus exactly one of source or url (with sha256).

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `name` | string | yes | - | min length 1 | Name shown in the progress window. |
| `id` | string | no | - | pattern `^[A-Za-z0-9][A-Za-z0-9._-]{0,63}$` | Stable id (default: the name in lower case with dashes). Keep it across versions: an upgrade keeps the packages whose id is still in the chain. |
| `source` | string | no | - | - | .msi, .msp or .exe file embedded in setup.exe (relative to the project folder). |
| `url` | string | no | - | pattern `^https://` | https download link; needs sha256. Embedded instead when bundle.offline is true. |
| `sha256` | string | no | - | pattern `^[0-9a-fA-F]{64}$` |  |
| `type` | enum | no | - | `msi`, `msp`, `exe` | Package type (default: from the file extension). |
| `arguments` | string | no | - | - | exe: install arguments. msi and msp: extra msiexec arguments after /qn /norestart. |
| `uninstallArguments` | string | no | - | - | exe only: arguments that remove it (rollback and uninstall). Without them the exe stays installed. |
| `repairArguments` | string | no | - | - | exe only: arguments that repair it. Without them /repair skips it. |
| `properties` | map of text to string or number or boolean | no | - | - | msi and msp only: public properties for msiexec. |
| `successCodes` | list of integer or string | no | - | - | Exit codes that mean success (default 0, 3010, 1641). |
| `rebootCodes` | list of integer or string | no | - | - | Success codes that need a restart (default 3010, 1641). |
| `detect` | list of object ([prerequisiteRule](#prerequisiterule)) or object | no | - | at least 1 item(s); items: at least 1 entry | Rules that tell whether it is installed. Default: an msi by its ProductCode, an msp by its patch code; an exe without rules is always run. |
| `when` | object | no | - | - | Install only when every given condition holds. |
| `vital` | boolean | no | `true` | - | A failure stops setup and rolls back the packages this run installed. false: logged and setup goes on. |
| `visible` | boolean | no | `false` | - | msi only: keep its own Apps & Features entry. Default: it is hidden behind the bundle entry (ARPSYSTEMCOMPONENT=1). An exe registers itself as it always does. |

No other keys are allowed.

### chainPackage.detect

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `all` | list of object ([prerequisiteRule](#prerequisiterule)) | no | - | at least 1 item(s); items: at least 1 entry |  |
| `any` | list of object ([prerequisiteRule](#prerequisiterule)) | no | - | at least 1 item(s); items: at least 1 entry |  |

No other keys are allowed.

### chainPackage.when

Install only when every given condition holds.

| Key | Type | Required | Default | Allowed values | Description |
|---|---|---|---|---|---|
| `arch` | enum or list of enum | no | - | `x86`, `x64`, `arm64`; at least 1 item(s); items: `x86`, `x64`, `arm64` | Windows architecture. |
| `minOsBuild` | integer | no | - | - | Lowest Windows build number, for example 19041. |
| `property` | string | no | - | pattern `^[A-Z_][A-Z0-9_.]{0,71}(=.*)?$` | NAME (given and not empty) or NAME=value (ignoring case) on the setup.exe command line. |

No other keys are allowed.
