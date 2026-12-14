# Diagnostics

Every message Installo prints has a stable code: `INS` followed by four digits. The first digit tells you the area. Codes never change meaning once released, so you can search for them, suppress nothing by accident and link to them from scripts. ICE codes come from Microsoft and are listed at the end.

In text mode a diagnostic looks like this, a format that Visual Studio, VS Code and CI systems understand:

```
installo.yaml(12,1): error INS1002: Unknown key 'shortcut' ... Did you mean 'shortcuts'? Valid keys: ...
```

(The message is abbreviated here.)

With `--format json` the same data is printed as an array with `code`, `severity`, `message`, `file`, `line` and `column`. Severities:

- **Error** fails the command (exit code 1).
- **Warning** is reported but does not fail it, unless you pass `--warnaserror` to `installo build`.
- **Info** is for your information only.

| Range | Area | Source |
|---|---|---|
| `INS1xxx` | Parsing and schema | the YAML parser |
| `INS2xxx` | Identifiers and versions | reserved, no codes yet |
| `INS3xxx` | MSI builder and permission lint | the package builder |
| `INS4xxx` | Upgrade Guard | comparison with the previous MSI |
| `INS5xxx` | Signing | signtool and the signing pipeline |
| `INS6xxx` | Outputs | Intune, winget, deployment guide |
| `INS7xxx` | Sandbox lifecycle test | `installo test` |
| `ICExx` | MSI validation | Microsoft's ICE rules |

## INS1xxx: parsing

| Code | Severity | Meaning |
|---|---|---|
| `INS1001` | Error | The text is not valid YAML (syntax error, duplicate key). |
| `INS1002` | Error | A key is not part of the format. |
| `INS1003` | Error | A required field is missing or empty. |
| `INS1004` | Error | A value has the wrong shape (for example a list where text is expected). |
| `INS1005` | Error | A value is not one of the allowed enum names. |
| `INS1006` | Error | A value is not a valid GUID. |
| `INS1007` | Error | A feature reference names a feature that is not declared. |
| `INS1008` | Error | Two features share the same id. |
| `INS1009` | Error | The product version is malformed or beyond MSI limits. |
| `INS1010` | Error | product.upgradeCode is missing (message contains a fresh GUID). |
| `INS1011` | Error | schemaVersion is not supported. |
| `INS1012` | Error | A value is well-formed YAML but not acceptable (bad number, bad identifier). |
| `INS1013` | Warning | The 4th version field is ignored by upgrades. |
| `INS1014` | Error | signing.command does not contain the {file} placeholder. |
| `INS1015` | Error | A literal secret was written where an environment variable name is required. |
| `INS1016` | Error | The config edit format is not given and cannot be inferred from the file extension. |
| `INS1017` | Error | A JSON pointer does not start with '/'. |
| `INS1018` | Error | A firewall rule has neither a program nor a port. |
| `INS1019` | Error | A firewall port is not a number, a range or a comma list. |
| `INS1020` | Error | A firewall rule uses protocol any together with a port. |
| `INS1021` | Error | Firewall profiles are not all or a comma list of domain, private, public. |
| `INS1022` | Error | A permission entry does not have exactly one of path, registry or service. |
| `INS1023` | Error | A permission right is not allowed for the target kind. |
| `INS1024` | Error | A URL reservation url is not an http:// or https:// prefix ending in '/'. |
| `INS1025` | Warning | Ui.logo is ignored because ui.style is none. |
| `INS1026` | Warning | Outputs.winget is on without wingetInstallerUrl, the manifest gets a placeholder. |
| `INS1027` | Error | A permission entry has both 'grant' and 'sddl'. |
| `INS1028` | Error | A raw permission SDDL string cannot be parsed. |

## INS2xxx: identifiers and versions

Reserved for deterministic identifiers and version rules. Problems with the version are currently reported as INS1009 (malformed version) and INS1013 (revision ignored).

## INS3xxx: building

| Code | Severity | Meaning |
|---|---|---|
| `INS3001` | Error | A file set source (file, folder or glob base) does not exist. |
| `INS3002` | Error | A file set matched no files. |
| `INS3003` | Error | Two items resolve to the same target path or name. |
| `INS3004` | Error | The install directory template is not usable. |
| `INS3005` | Error | A user property name is not a valid public property name, or collides with a reserved one. |
| `INS3006` | Error | A shortcut, service, icon or working directory refers to something that is not installed. |
| `INS3007` | Error | The version could not be read from an assembly or executable. |
| `INS3008` | Error | A registry value does not fit its declared type. |
| `INS3009` | Error | The registry value type cannot be written by Windows Installer (REG_QWORD). |
| `INS3010` | Error | An environment variable definition is not valid. |
| `INS3011` | Error | The cabinet could not be created. |
| `INS3012` | Error | The MSI database could not be written. |
| `INS3013` | Error | An icon file is missing or has an unsupported type. |
| `INS3014` | Error | A file is larger than Windows Installer supports (2 GB minus one). |
| `INS3015` | Warning | Text contains characters the database codepage cannot store. |
| `INS3016` | Warning | A per-user package contains something that needs administrator rights. |
| `INS3017` | Warning | A service password is stored in clear text in the MSI. |
| `INS3018` | Info | the version read from a file was shortened to three fields. |
| `INS3019` | Error | A file set target folder is not valid. |
| `INS3020` | Error | The product identity (name, manufacturer, upgrade code, features) is not usable. |
| `INS3021` | Warning | A value was longer than the MSI column allows and was shortened. |
| `INS3022` | Error | A service definition is not valid. |
| `INS3023` | Warning | A property with an empty value was not written. |
| `INS3024` | Error | A source file could not be read. |
| `INS3025` | Error | A shortcut definition is not valid. |
| `INS3026` | Error | The Embedded UI handler DLL for the package platform was not found. |
| `INS3027` | Warning | The modern UI is not available for this platform, so the classic dialogs are used. |
| `INS3028` | Error | The native custom action DLL for the package platform was not found. |
| `INS3029` | Error | The logo or license file is missing or not usable. |
| `INS3030` | Error | A firewall rule, URL reservation, scheduled task or config edit is not valid. |
| `INS3031` | Error | A permission entry is not valid or refers to something that is not packaged. |
| `INS3032` | Warning | Everyone is granted full control. |
| `INS3033` | Warning | Users can modify a Program Files folder that contains executables. |
| `INS3034` | Warning | A service runs as LocalSystem from a folder that ordinary users can write to. |
| `INS3035` | Warning | Users, Everyone or Authenticated Users can change permissions or take ownership. |
| `INS3036` | Warning | A protected raw SDDL DACL lacks full control for SYSTEM or Administrators. |
| `INS3099` | Error | Unexpected internal failure while building. |
| `INS3100` | Error | A version given by the caller (MSBuild `InstalloVersion` or the project `Version`) is not a valid product version. |
| `INS3101` | Error | MSBuild integration: building MSI packages needs Windows (msi.dll and cabinet.dll). |
| `INS3102` | Error | MSBuild integration: the packaged build host was not found or could not start (it needs the .NET 10 runtime). |

## INS4xxx: Upgrade Guard

These come from comparing the new MSI with the baseline (`installo build --baseline`, `installo diff`). The reasoning is explained in [upgrades](upgrades.md).

| Code | Severity | Meaning |
|---|---|---|
| `INS4001` | Error | The UpgradeCode changed. |
| `INS4002` | Error | The version did not increase in its first three fields. |
| `INS4003` | Error | Only the 4th version field changed. |
| `INS4004` | Error | The ProductCode is the same although the version changed. |
| `INS4005` | Error | The PackageCode is the same although the content differs. |
| `INS4006` | Warning | The platform (summary Template) changed. |
| `INS4007` | Error | The install scope changed. |
| `INS4008` | Error | A component GUID now has a different KeyPath. |
| `INS4009` | Error | A component GUID now installs to a different directory. |
| `INS4010` | Warning or Error | The same target file belongs to a component with a different GUID. |
| `INS4011` | Error | One component GUID is shared by two different components. |
| `INS4012` | Error | A file version went down. |
| `INS4013` | Warning | A versioned file changed but kept its version. |
| `INS4014` | Warning | The default install directory changed. |
| `INS4015` | Warning | A feature was removed or renamed. |
| `INS4016` | Warning | A service was removed or renamed. |
| `INS4017` | Warning | RemoveExistingProducts is missing. |
| `INS4018` | Warning | RemoveExistingProducts runs after InstallFinalize. |
| `INS4099` | Error | An MSI file could not be read. |

Severity of INS4010 depends on where `RemoveExistingProducts` is scheduled: a warning when it runs early (the supported setup Installo creates), an error otherwise.

## INS5xxx: signing

| Code | Severity | Meaning |
|---|---|---|
| `INS5001` | Error | `signtool.exe` was not found. Install the Windows SDK or set `INSTALLO_SIGNTOOL` to its full path. |
| `INS5002` | Error | The signing options are invalid or incomplete: unknown provider, a missing field for the chosen provider, an unset environment variable for the PFX password, or the Artifact Signing dlib was not found. |
| `INS5003` | Error | Signing failed. The tool output follows, with secrets removed. |
| `INS5004` | Error | The timestamp server failed after all retries (3 attempts with growing delays). |
| `INS5005` | Error | A file to sign was not found. |
| `INS5101` | Warning | A PE file (`.exe`, `.dll`, `.sys`, `.ocx`) that will be packaged has no Authenticode signature. Sign it so AppLocker, WDAC and SmartScreen trust it. |

## INS6xxx: outputs

| Code | Severity | Meaning |
|---|---|---|
| `INS6001` | Warning | `outputs.winget` is on but no installer URL is set, so the winget manifest contains a placeholder URL. Set `outputs.wingetInstallerUrl`. The parser reports the same situation earlier as INS1026. |

## INS7xxx: Sandbox lifecycle test

| Code | Severity | Meaning |
|---|---|---|
| `INS7001` | Error | A lifecycle step (baseline install, install, upgrade, repair or uninstall) failed. Exit codes 0 and 3010 (reboot required) count as success. The message names the step and its log file. |
| `INS7002` | Error | The test script inside the Sandbox failed. |
| `INS7003` | Warning | Something was left behind after uninstall that was not present before the first install (a file, a registry entry, a service and so on). |

## ICE codes

Validation uses Microsoft's own ICE rules (`darice.cub` from the Windows SDK), the same way Orca and `msival2` do. Messages keep their original names, such as `ICE03` or `ICE61`, and carry the severity and text that Microsoft defines. Their meaning is documented by Microsoft under "Windows Installer ICE reference". You can hide specific ones with `installo validate --suppress ICE03,ICE61`; suppress only after you understand the rule.
