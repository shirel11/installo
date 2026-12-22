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
| `INS1xxx` | Parsing and schema (including `pages`, `prerequisites` and `bundle`) | the YAML parser |
| `INS2xxx` | Identifiers and versions | INS2050 |
| `INS3xxx` | MSI builder, permission lint, custom pages, setup.exe bundle | the package builder |
| `INS4xxx` | Upgrade Guard | comparison with the previous MSI |
| `INS5xxx` | Signing | signtool and the signing pipeline |
| `INS6xxx` | Outputs | Intune, winget, deployment guide, SBOM, PSADT, answer file, MSIX |
| `INS7xxx` | Sandbox lifecycle test | `installo test` |
| `INS8xxx` | Log analysis, installed product check and MSI explanation | `installo log`, `installo doctor`, `installo explain` |
| `ICExx` | MSI validation | Microsoft's ICE rules |

## INS1xxx: parsing

| Code | Severity | Meaning |
|---|---|---|
| <a id="ins1001"></a>`INS1001` | Error | The text is not valid YAML (syntax error, duplicate key). |
| <a id="ins1002"></a>`INS1002` | Error | A key is not part of the format. |
| <a id="ins1003"></a>`INS1003` | Error | A required field is missing or empty. |
| <a id="ins1004"></a>`INS1004` | Error | A value has the wrong shape (for example a list where text is expected). |
| <a id="ins1005"></a>`INS1005` | Error | A value is not one of the allowed enum names. |
| <a id="ins1006"></a>`INS1006` | Error | A value is not a valid GUID. |
| <a id="ins1007"></a>`INS1007` | Error | A feature reference names a feature that is not declared. |
| <a id="ins1008"></a>`INS1008` | Error | Two features share the same id. |
| <a id="ins1009"></a>`INS1009` | Error | The product version is malformed or beyond MSI limits. |
| <a id="ins1010"></a>`INS1010` | Error | product.upgradeCode is missing (message contains a fresh GUID). |
| <a id="ins1011"></a>`INS1011` | Error | schemaVersion is not supported. |
| <a id="ins1012"></a>`INS1012` | Error | A value is well-formed YAML but not acceptable (bad number, bad identifier). |
| <a id="ins1013"></a>`INS1013` | Warning | The 4th version field is ignored by upgrades. |
| <a id="ins1014"></a>`INS1014` | Error | signing.command does not contain the {file} placeholder. |
| <a id="ins1015"></a>`INS1015` | Error | A literal secret was written where an environment variable name is required. |
| <a id="ins1016"></a>`INS1016` | Error | The config edit format is not given and cannot be inferred from the file extension. |
| <a id="ins1017"></a>`INS1017` | Error | A JSON pointer does not start with '/'. |
| <a id="ins1018"></a>`INS1018` | Error | A firewall rule has no program, port, service, ICMP protocol or remote addresses. |
| <a id="ins1019"></a>`INS1019` | Error | A firewall port is not a number, a range or a comma list. |
| <a id="ins1020"></a>`INS1020` | Error | A firewall rule sets a port with a protocol other than tcp or udp. |
| <a id="ins1021"></a>`INS1021` | Error | Firewall profiles are not all or a comma list of domain, private, public. |
| <a id="ins1022"></a>`INS1022` | Error | A permission entry does not have exactly one of path, registry or service. |
| <a id="ins1023"></a>`INS1023` | Error | A permission right is not allowed for the target kind. |
| <a id="ins1024"></a>`INS1024` | Error | A URL reservation url is not an http:// or https:// prefix ending in '/'. |
| <a id="ins1025"></a>`INS1025` | Warning | Ui.logo is ignored because ui.style is none. |
| <a id="ins1026"></a>`INS1026` | Warning | Outputs.winget is on without wingetInstallerUrl, the manifest gets a placeholder. |
| <a id="ins1027"></a>`INS1027` | Error | A permission entry has both 'grant' and 'sddl'. |
| <a id="ins1028"></a>`INS1028` | Error | A raw permission SDDL string cannot be parsed. |
| <a id="ins1040"></a>`INS1040` | Error | A prerequisite id is not in the catalog. The message suggests the closest id and lists the valid ones. |
| <a id="ins1041"></a>`INS1041` | Error | The same prerequisite is listed twice. |
| <a id="ins1042"></a>`INS1042` | Error | `bundle.fileName` is not a plain file name ending in `.exe`. |
| <a id="ins1043"></a>`INS1043` | Warning | A `bundle` section exists but there are no `prerequisites` and no `chain`, so no `setup.exe` is built. |
| <a id="ins1044"></a>`INS1044` | Error | A custom prerequisite is malformed: it needs exactly one of `source`, `url` (with `sha256`) or `driver`; `sha256` must be 64 hex digits; `url` must be https; `type` must be `exe`, `msi` or `msu`; `driver` must be an `.inf`; the exit codes must be numbers. |
| <a id="ins1045"></a>`INS1045` | Error | A detect rule of a custom prerequisite is malformed (unknown kind, missing `key`, `minVersion` and `equals` together, an `msiProduct` rule without exactly one GUID, `all` and `any` together, and so on). |
| <a id="ins1046"></a>`INS1046` | Error | `bundle.accent` is not a color in the form `#RRGGBB`. |
| <a id="ins1270"></a>`INS1270` | Error | A `bundle.chain` item is not valid: no `name`, not exactly one of `source` or `url`, a `url` without `sha256`, an unknown type, `uninstallArguments` or `repairArguments` on an msi or msp, `properties` on an exe, a bad `when` or property name, or a `bundle.upgradeCode` that is not a GUID. See [Bundles](bundles.md). |
| <a id="ins1271"></a>`INS1271` | Error | Two `bundle.chain` items have the same id, or `product` is listed twice. |
| <a id="ins1090"></a>`INS1090` | Error | An `iis.appPools` entry is not valid: bad name, `managedRuntime`, `pipeline`, `startMode` or `identity`, a recycle time that is not `HH:mm`, or a minutes value that is too large. |
| <a id="ins1091"></a>`INS1091` | Error | An application pool password problem: an account identity without `password`, a password that is not a `[PROPERTY]` reference (never write the password in the file), or a password on a built-in identity. |
| <a id="ins1092"></a>`INS1092` | Error | An `iis.sites` or `iis.applications` entry is not valid: bad site name, URL path or physical path (it must be a folder below the install folder), or an application pool on a virtual directory. |
| <a id="ins1093"></a>`INS1093` | Error | A site binding is not valid: no binding at all, bad protocol, address, port or host name, an https binding without `certificate`, or a certificate or SNI setting on an http binding. |
| <a id="ins1094"></a>`INS1094` | Error | An application pool, site, or application or virtual directory is defined twice (names are compared ignoring case). |
| <a id="ins1095"></a>`INS1095` | Warning | An application pool runs as LocalSystem, which has full control of the computer. |
| <a id="ins1096"></a>`INS1096` | Error | Features are nested more than 4 levels deep (`features[].features`). |
| <a id="ins1097"></a>`INS1097` | Info | A required feature sits inside a feature that is not required, so the parent was made required too. |
| <a id="ins1050"></a>`INS1050` | Error | A page id is not a valid identifier (letters, digits and `_`, at most 72 characters). |
| <a id="ins1051"></a>`INS1051` | Error | Two pages share the same id. |
| <a id="ins1052"></a>`INS1052` | Error | A field id is not a public property name (upper case letters, digits and `_`). |
| <a id="ins1053"></a>`INS1053` | Error | Two fields share the same id. Field ids are property names and must be unique across all pages. |
| <a id="ins1054"></a>`INS1054` | Error | A `choice` field has no options, duplicate options, an option with `|`, `[` or `]`, or a default that is not one of the options. |
| <a id="ins1055"></a>`INS1055` | Error | A `number` field has `min` greater than `max`. |
| <a id="ins1056"></a>`INS1056` | Error | A `pattern` is not a valid .NET regular expression. |
| <a id="ins1057"></a>`INS1057` | Error | An action `run` is not one of `test-sql`, `test-port`, `test-http`, `test-path`. |
| <a id="ins1058"></a>`INS1058` | Warning | A `password` field has a default value. It is ignored because it would be stored in the MSI in clear text. |
| <a id="ins1059"></a>`INS1059` | Error | A `when` condition is not well formed. The message names the first syntax error and its position (unclosed quote or parenthesis, a missing operand, an operator in the wrong place). |
| <a id="ins1060"></a>`INS1060` | Error | A page has neither `fields` nor `blocks`. |
| <a id="ins1061"></a>`INS1061` | Error | A default value does not fit the field type (for example a port outside 1 to 65535, or a checkbox default that is not true or false). |
| <a id="ins1062"></a>`INS1062` | Warning | A field option (`options`, `min`, `max`) does not apply to the field type and is ignored. |
| <a id="ins1063"></a>`INS1063` | Error | A custom page gives `blocks` together with `fields`, or with old test buttons in `actions`. Use one of them (put fields and test buttons inside `blocks`; `actions` of a page with blocks holds rules). |
| <a id="ins1064"></a>`INS1064` | Error | `columns` inside `columns`, a `columns` block without 2 or 3 columns, or blocks nested deeper than 4 levels of `group` and `columns`. |
| <a id="ins1065"></a>`INS1065` | Error | A `part` is used on a custom page, on a standard screen it does not belong to, or twice on the same screen. |
| <a id="ins1066"></a>`INS1066` | Error | A standard screen with `blocks` lacks a required part (`licenseText` and `licenseAccept`, `folderPicker`, `progressBar`, `maintenanceOptions`), or a required part has a `when`. |
| <a id="ins1067"></a>`INS1067` | Error | `hidden` on a standard screen that cannot be hidden. Only `welcome`, `folder` and `ready` can. |
| <a id="ins1068"></a>`INS1068` | Error | A `field` block on the `progress` or `features` screen (nobody can type while setup runs, the features screen is a list), or an `action` block on a screen other than `welcome`, `license`, `folder`, `ready` and custom pages. Fields fit on `welcome`, `license`, `folder`, `ready`, `maint`, `finish`, `fail`, `cancel` and custom pages. |
| <a id="ins1069"></a>`INS1069` | Error | An `image` block is not an existing image file (`.png`, `.ico`, `.jpg`, `.jpeg` or `.bmp`), a `link` `url` or a button `open` address is not an `https://` address. |
| <a id="ins1070"></a>`INS1070` | Error | A file extension in `fileAssociations` or `contextMenu` does not start with a dot, or contains a space or one of `\ / : * ? " < > | [ ] %`. |
| <a id="ins1071"></a>`INS1071` | Error | A `progId` is not 1 to 39 characters of letters, digits, `.`, `_` or `-` starting with a letter, or two associations use the same ProgId. |
| <a id="ins1072"></a>`INS1072` | Error | A protocol `scheme` is not letters, digits, `+`, `-` or `.`, starting with a letter. |
| <a id="ins1073"></a>`INS1073` | Error | A protocol `scheme` belongs to Windows or a browser (`http`, `https`, `file`, `ftp`, `mailto` and similar) and cannot be registered. |
| <a id="ins1074"></a>`INS1074` | Error | A file association has no `extensions`, or a context menu entry has neither `on` nor `extensions`. |
| <a id="ins1075"></a>`INS1075` | Error | An extension, scheme, verb or context menu id is defined more than once. |
| <a id="ins1076"></a>`INS1076` | Error | A verb name or context menu `id` is not a valid key name (letters, digits, `.`, `_`, `-`), or a file association lists the verb `open` (use `program` and `arguments`). |
| <a id="ins1100"></a>`INS1100` | Error | An `expect` entry does not have exactly one assertion kind: `file`, `registry`, `service`, `run`, `http`, `port`, `shortcut` or `environment`. The message suggests the closest kind. |
| <a id="ins1101"></a>`INS1101` | Error | `expect[].after` names a step that is not `install`, `upgrade` or `repair`. |
| <a id="ins1102"></a>`INS1102` | Error | A number in an `expect` entry is out of range: `timeoutSeconds` (1 to 600), `status` of an `http` entry (100 to 599) or `port` (1 to 65535). |
| <a id="ins1103"></a>`INS1103` | Error | `expect[].http` is not an `http://` or `https://` URL to `localhost`, `127.0.0.1` or `[::1]`. The Sandbox test only reaches the machine itself. |
| <a id="ins1104"></a>`INS1104` | Error | `expect[].registry` does not start with `HKLM`, `HKCU`, `HKCR` or `HKU` followed by a key path. |
| <a id="ins1105"></a>`INS1105` | Error | `expect[].minVersion` is not a version with two to four numeric fields, for example `1.4.0`. |
| <a id="ins1106"></a>`INS1106` | Error | A language is not known: `product.language`, an entry of `ui.languages` or a key of `ui.strings` is neither an LCID number nor a culture name that Installo has texts for (en, he, de, fr, es, it, pt-BR, ru, ar, ja, zh-CN). The message suggests the closest name. |
| <a id="ins1107"></a>`INS1107` | Error | `ui.languages` is empty or lists a language twice. |
| <a id="ins1108"></a>`INS1108` | Warning | `product.language` is not the first entry of `ui.languages` (`product.language` stays the default language), or `ui.strings` has texts for a language that is not the product language or listed in `ui.languages`. |
| <a id="ins1109"></a>`INS1109` | Warning | `ui.strings` uses a key the installer UI does not have. The text is ignored and the message suggests the closest key. |
| <a id="ins1080"></a>`INS1080` | Error | A font file in `fonts` is not a `.ttf`, `.otf` or `.ttc` file (the extension cannot contain a wildcard). |
| <a id="ins1081"></a>`INS1081` | Error | A certificate file in `certificates` is not a `.cer`, `.crt`, `.pem`, `.der`, `.pfx` or `.p12` file. |
| <a id="ins1082"></a>`INS1082` | Error | `certificates[].passwordProperty` is not a valid public property name (UPPER CASE letters, digits, `_` and `.`). |
| <a id="ins1083"></a>`INS1083` | Error | `certificates[].passwordProperty` is set for a file that is not a PFX. |
| <a id="ins1077"></a>`INS1077` | Error | `requirements.windows` is not a version such as `10.0.17763` or `6.1`, or one of the aliases `7`, `8`, `8.1`, `10`, `11`, `server2008r2`, `server2012`, `server2012r2`, `server2016`, `server2019`, `server2022`, `server2025`. |
| <a id="ins1078"></a>`INS1078` | Error | `requirements.memoryMb` is not a whole number from 1 to 4194304. |
| <a id="ins1079"></a>`INS1079` | Error | A `requirements.installed` entry does not name exactly one of `registry`, `file` and `product`. |
| <a id="ins1084"></a>`INS1084` | Error | The `registry` path (`HKLM\Software\Vendor\Product@Value`), the `file` path (a `[PROPERTY]` or drive letter, a folder and a file name) or the `product` upgrade code (a GUID) of a `requirements.installed` entry is malformed. |
| <a id="ins1085"></a>`INS1085` | Error | A `requirements.installed[].minVersion` is not up to four numbers separated by dots. |
| <a id="ins1086"></a>`INS1086` | Error | `requirements.admin` is true in a package with `scope: perUser`, which never runs elevated. |
| <a id="ins1087"></a>`INS1087` | Error | A `requirements.custom` entry has no `condition`, or the condition is not well formed. |
| <a id="ins1088"></a>`INS1088` | Error | A driver `inf` is not a `.inf` file given as a path relative to the install folder (no drive, no `..`, none of `: * ? " < > \| [ ]`). |
| <a id="ins1089"></a>`INS1089` | Error | `drivers` is used in a package that is not `scope: perMachine`: installing a driver needs administrator rights. |
| <a id="ins1300"></a>`INS1300` | Error | A driver sets both `force` and `stageOnly`: `force` only matters when the driver is installed on devices. |
| <a id="ins1110"></a>`INS1110` | Error | An `iniFiles` section or key name is blank or contains a line break. |
| <a id="ins1111"></a>`INS1111` | Error or warning | An `iniFiles` entry has no `value` although its action needs one (error: Windows Installer cannot write an empty value), or has a `value` with `action: remove`, which ignores it (warning). |
| <a id="ins1112"></a>`INS1112` | Error | `iniFiles[].file` is not a relative file name: it has a drive, a leading or trailing backslash, `..`, or characters Windows does not allow. |
| <a id="ins1113"></a>`INS1113` | Error | Two `iniFiles` entries address the same file, section and key. Tags of the same key may repeat when their values differ. |
| <a id="ins1114"></a>`INS1114` | Error | `eventLogs[].source` is longer than 254 characters, has a backslash, a control character, or leading or trailing spaces. |
| <a id="ins1115"></a>`INS1115` | Error | `eventLogs[].log` is invalid or reserved by Windows (`Security`, `AppEvent`, `SecEvent`, `SysEvent`). |
| <a id="ins1116"></a>`INS1116` | Error | `eventLogs[].categoryCount` is not a number from 1 to 65535, or `categoryMessageFile` is set without `categoryCount`. |
| <a id="ins1117"></a>`INS1117` | Error | The same event source is registered twice in the same log. |
| <a id="ins1118"></a>`INS1118` | Error | `ui.accent` is not a color in the form `#RRGGBB`. |
| <a id="ins1119"></a>`INS1119` | Error or warning | A `services[].recovery` entry is not valid: an action is `run` but there is no `command` (error), a number is too large (error), or `command` is set while no action is `run` (warning, the command is ignored). |
| <a id="ins1120"></a>`INS1120` | Error | `scripts[].run` is not a relative file path: it has a drive, a leading or trailing backslash, `..`, or characters Windows does not allow. |
| <a id="ins1121"></a>`INS1121` | Error | `scripts[].run` is not a `.ps1`, `.exe`, `.cmd` or `.bat` file. |
| <a id="ins1122"></a>`INS1122` | Error | `scripts[].when` has a value other than `install`, `upgrade`, `uninstall` or `repair`, is an empty list, repeats a value, or lists both `install` and `upgrade` (`install` also runs when an older version is replaced). A `rollback` or `run` path reuses INS1120 and INS1121. |
| <a id="ins1123"></a>`INS1123` | Error | `scripts[].condition` is not a well formed MSI condition (unbalanced quotes or parentheses, or a dangling operator). |
| <a id="ins1124"></a>`INS1124` | Error | `scripts[].arguments` contains a line break or another control character. |
| <a id="ins1130"></a>`INS1130` | Error | A `${name}` reference names a variable that is not declared under `variables`, in the selected profile or with `--var`. The message suggests the closest name. See [profiles](profiles.md). |
| <a id="ins1131"></a>`INS1131` | Error | `--profile` (or `InstalloProfile`) names a profile that is not declared under `profiles`. The message lists the declared profiles. |
| <a id="ins1132"></a>`INS1132` | Error | A `${git.*}` variable is used but Git is not installed, the YAML folder is not in a Git repository, or there is no tag for `git.tag` and `git.version`. Files that do not use Git variables never need Git. |
| <a id="ins1140"></a>`INS1140` | Error | A `com` `file` or `helpDirectory` is not a relative path: it has a drive, a leading or trailing backslash, `..`, or characters Windows does not allow. |
| <a id="ins1141"></a>`INS1141` | Error | A `com.classes[].progId` or `versionIndependentProgId` is not `Component.Name` (letters, digits, `_` and dots, starting with a letter, at most 39 characters), or a version independent ProgId has no `progId`. |
| <a id="ins1142"></a>`INS1142` | Error | A `com` class id, library id or interface id is not a GUID, or is used twice in its list. |
| <a id="ins1143"></a>`INS1143` | Error | The .NET fields of a COM class do not fit: `dotnet: true` needs `assembly` and `class` and an in-process server; `assembly`, `class` and `runtimeVersion` need `dotnet: true`. |
| <a id="ins1144"></a>`INS1144` | Error | A `com.typeLibs[].version` is not `major.minor` (two numbers from 0 to 65535), or `language` is above 65535. |
| <a id="ins1145"></a>`INS1145` | Error | A COM class or interface names a `typeLib` that is not declared in `com.typeLibs`. |
| <a id="ins1146"></a>`INS1146` | Error | A COM interface has no `typeLib`, or its `name` contains a control character. |
| <a id="ins1147"></a>`INS1147` | Error | The `type` of a COM class does not fit its file (`inprocServer32` needs `.dll` or `.ocx`, `localServer32` needs `.exe`), or it cannot be derived from the extension. |
| <a id="ins1148"></a>`INS1148` | Error | `threadingModel` is set for a `localServer32` class, which has none. |
| <a id="ins1150"></a>`INS1150` | Error | An `instrumentation` `manifest` or `resourceFile` is not a relative path: it has a drive, a leading or trailing backslash, `..`, or characters Windows does not allow. |
| <a id="ins1151"></a>`INS1151` | Error | An `instrumentation` `manifest` is not a `.man` or `.xml` file, or a `resourceFile` is not a `.dll` or `.exe` file. |
| <a id="ins1152"></a>`INS1152` | Error | The same manifest is listed twice in `etwManifests` or twice in `perfCounters`. |
| <a id="ins1153"></a>`INS1153` | Error | A standard button (back, next, cancel) or a custom button id is listed twice in the `buttons` of one screen or page. |
| <a id="ins1160"></a>`INS1160` | Error | `instances.property` is missing, is not an UPPER CASE public property name, is reserved (for example `INSTALLDIR`, `MSINEWINSTANCE`, `TRANSFORMS`), or is also defined under `properties`. |
| <a id="ins1161"></a>`INS1161` | Error | An instance `id` is missing or not valid: 1 to 20 letters, digits or `_`, starting with a letter. |
| <a id="ins1162"></a>`INS1162` | Error | The same instance `id` is listed twice (compared without regard to case). |
| <a id="ins1163"></a>`INS1163` | Error | `instances` has no `list`, or the list is empty. |
| <a id="ins1164"></a>`INS1164` | Error | An instance `productName` is blank or longer than 255 characters, or an `installDir` is blank. |
| <a id="ins1165"></a>`INS1165` | Error | An item of `buttons` has the wrong shape: neither `button` nor `id`, both, an unknown standard button name, an invalid custom id, a missing or too long `text`, or a key that does not belong. |
| <a id="ins1166"></a>`INS1166` | Error | The `action` of a custom button is missing, has none or more than one of `open`, `run`, `goto`, `copy`, or has an unknown key. |
| <a id="ins1167"></a>`INS1167` | Error | The standard `next` button of a screen or page has `hidden: true`: it is the only way forward. Change its `text` instead. |
| <a id="ins1168"></a>`INS1168` | Error | A `goto` target is neither a page id nor a standard screen before the install (welcome, license, folder, features, ready). |
| <a id="ins1169"></a>`INS1169` | Error | The `run` command of a button is empty, or it or its `args` have control characters. |
| <a id="ins1133"></a>`INS1133` | Error | A `variables` or `profiles` section is malformed: a name with other characters than letters, digits, `_`, `-` and `.`, a reserved name (`git.*`, `env:*`) or a value that is not text. |
| <a id="ins1134"></a>`INS1134` | Error | Variables refer to each other in a circle. |
| <a id="ins1135"></a>`INS1135` | Error | A `${` reference is not closed or has no name. Write `$${` for a literal `${`. |
| <a id="ins1136"></a>`INS1136` | Error | A `${env:NAME}` reference names an environment variable that is not set. |
| <a id="ins1137"></a>`INS1137` | Error | A `${asset:name}` reference names an asset that is not declared under `assets`. The message suggests the closest name. See [variables and texts](variables-and-texts.md). |
| <a id="ins1138"></a>`INS1138` | Error | A `${text:key}` reference names a text that is not declared under `texts`. The message suggests the closest key. See [variables and texts](variables-and-texts.md). |
| <a id="ins1139"></a>`INS1139` | Error | An `assets` or `texts` section is malformed: a name with other characters than letters, digits, `_`, `-` and `.`, a value of the wrong shape, an empty text, the same language twice, or an asset or text that refers to another asset or text. |
| <a id="ins1149"></a>`INS1149` | Error | The file of an asset does not exist. The message points at the asset definition. Paths are relative to the YAML file. |
| <a id="ins1190"></a>`INS1190` | Error | An `outputs.admx` policy name is not a valid id: use letters, digits and underscores, start with a letter or underscore, no double underscore. |
| <a id="ins1191"></a>`INS1191` | Error | Two `outputs.admx` policies have the same name. |
| <a id="ins1192"></a>`INS1192` | Error | `outputs.admx` has no policies, an enum policy has no `items`, `items` is given for another type, or `min` is larger than `max`. |
| <a id="ins1193"></a>`INS1193` | Error | An `outputs.admx` registry location is invalid: the hive is not HKLM, HKCU or both, or a key is empty, starts or ends with a backslash, or has a double backslash. |
| <a id="ins1194"></a>`INS1194` | Error | `outputs.msix.identityName` is not a valid package name: use 3 to 50 letters, digits, dots and hyphens. |
| <a id="ins1195"></a>`INS1195` | Error | `outputs.msix.publisher` is not a distinguished name such as `CN=Acme Ltd`. |
| <a id="ins1196"></a>`INS1196` | Error | An `outputs.msix.capabilities` entry is not a capability name (letters and digits, starting with a letter). |
| <a id="ins1197"></a>`INS1197` | Error | `outputs.msix.minVersion` is not four numbers such as `10.0.17763.0`. |
| <a id="ins1301"></a>`INS1301` | Error | `outputs.msix.appInstaller` has a `uri` or `packageUri` that is not an absolute `https`, `http` or `file` URI, or `hoursBetweenUpdateChecks` outside 0 to 255. |
| <a id="ins1198"></a>`INS1198` | Error | A rule in `actions` of a screen or page has no `on`, or an `on` that is not `enter`, `next`, `change` or `click`. |
| <a id="ins1199"></a>`INS1199` | Error | The `target` of a rule is wrong: `change` needs the id of a field and `click` the id of a link on the same screen; `enter` and `next` take no `target`. |
| <a id="ins1200"></a>`INS1200` | Error | A rule has none or more than one action key (`open`, `run`, `goto`, `copy`, `set`, `message`), or a key that belongs to another action (`args` and `wait` need `run`, `value` needs `set`, `title` and `kind` need `message`). |
| <a id="ins1201"></a>`INS1201` | Error | A rule is not allowed here: `actions` on the progress or features screen, `on: next` on the maintenance screen, `goto` on the finish, fail, cancel or maintenance screen, or `open` of an installed file anywhere but the finish screen. |
| <a id="ins1202"></a>`INS1202` | Error | A rule (an item with `on`) is on a page written with `fields`. There `actions` are the old test buttons; use `blocks` for rules. |
| <a id="ins1203"></a>`INS1203` | Error | The `set` of a rule is not the name of a public property (upper case letters, digits and `_`, at most 40 characters) or is a reserved name. |
| <a id="ins1204"></a>`INS1204` | Error | A block `id` is not lower case letters, digits, `_` and `-`, at most 32 characters. |
| <a id="ins1205"></a>`INS1205` | Error | Two blocks of the same screen have the same `id`. |
| <a id="ins1206"></a>`INS1206` | Error | The `open` value of a rule is a file path that is not a clean path relative to the install folder (no drive, no leading slash, no `..`, no empty parts, no wildcards). |
| <a id="ins1207"></a>`INS1207` | Error | A key of an `appearance` map does not apply to that kind of block (for example `size` on a divider, or `background` on a field). The message names the key, the kind and the keys that apply. |
| <a id="ins1208"></a>`INS1208` | Error | A value of an `appearance` map is not valid: `size` outside 8 to 48, `borderWidth` outside 0 to 4, `radius` outside 0 to 24, `padding` outside 0 to 32, `width` outside 10 to 100, `spaceBefore` or `spaceAfter` outside 0 to 64, a `weight` that is not `normal`, `semibold` or `bold`, an `align` that is not `start`, `center` or `end`, or a color that is neither `#RRGGBB` nor `accent`, `text`, `dim`, `success`, `warning` or `danger`. |
| <a id="ins1209"></a>`INS1209` | Error | A `button` block has no `id`. A click rule can only name a button by its `id`. |
| <a id="ins1210"></a>`INS1210` | Warning | A `button` block has no `click` rule that targets it, so pressing it does nothing. |
| <a id="ins1211"></a>`INS1211` | Error | `rows` of a `multiline` field is not a whole number from 2 to 8. |
| <a id="ins1212"></a>`INS1212` | Error | The content of a `list`, `divider` or `callout` block is not valid: a `list` needs at least one non-empty item, a `divider` is written `divider: true`. |
| <a id="ins1213"></a>`INS1213` | Error | `open: ${asset:Name}` names a file that the installer cannot open safely: it has no extension, or it is a program, script, installer or shortcut type (`.exe`, `.bat`, `.ps1`, `.msi`, `.lnk` and similar; see docs/security.md). Bundled files are documents (pdf, html, txt, images and so on). |
| <a id="ins1214"></a>`INS1214` | Error | `flow` is written on a screen that is shown in every setup (`progress`, `finish`, `fail`, `cancel`, `maint`). Only `welcome`, `license`, `folder`, `features`, `ready` and custom pages can be limited to a new install or an upgrade. |
| <a id="ins1215"></a>`INS1215` | Error | A check has no kind, or more than one (give exactly one of `folderExists`, `fileExists`, `contains`, `notContains`, `empty`, `writable`, `freeSpaceMb`, `matches`, `equals`, `notEquals`, `portFree`, `reachable`, `script`). |
| <a id="ins1216"></a>`INS1216` | Error | A top-level check has no `value`, or a check on a field has one (its value is the field). |
| <a id="ins1217"></a>`INS1217` | Error | A check `id` is not 1 to 32 lower case letters, digits, `_` or `-`, or is used twice. |
| <a id="ins1218"></a>`INS1218` | Error | The `on` of a top-level check is not a screen (welcome, license, folder, features, ready) or a page id. |
| <a id="ins1219"></a>`INS1219` | Error | The regular expression of a `matches` check is not valid or is longer than 512 characters. |
| <a id="ins1220"></a>`INS1220` | Error | The `script` of a check is not a `.ps1` file (write `${asset:Name}`). |
| <a id="ins1221"></a>`INS1221` | Error | The `when` of a check is not a well formed condition. |
| <a id="ins1222"></a>`INS1222` | Error | A `contains` or `notContains` list is empty, or an entry is not a relative path (no drive, no `..`, none of `: " < > | [ ]`). |
| <a id="ins1223"></a>`INS1223` | Error | The value of a check kind has the wrong form, for example `writable: false` or a `freeSpaceMb` below 1. |
| <a id="ins1224"></a>`INS1224` | Error | The `arguments` of a check contain a control character, or are used with a kind other than `script`. |
| <a id="ins1230"></a>`INS1230` | Error | A step `id` is missing or is not 1 to 32 lower case letters, digits, `_` or `-`. |
| <a id="ins1231"></a>`INS1231` | Error | A step `id` is used more than once. |
| <a id="ins1232"></a>`INS1232` | Error | A step has no kind, or more than one (give exactly one of `copy`, `createFolder`, `delete`, `writeFile`, `run`, `closeApp`). |
| <a id="ins1233"></a>`INS1233` | Error | The `on` of a step is empty, repeats a value, or has a value other than install, upgrade, repair, uninstall. |
| <a id="ins1234"></a>`INS1234` | Error | A step lacks a key its kind needs (`copy` needs `to`, `writeFile` needs `content`). |
| <a id="ins1235"></a>`INS1235` | Warning | A step key is not used by the kind of the step and is ignored. |
| <a id="ins1236"></a>`INS1236` | Error | The `when` of a step is not a well formed condition. |
| <a id="ins1237"></a>`INS1237` | Error | The `run` or `rollback` file of a step is not a relative installed path or an `${asset:Name}`, or is not a `.ps1`, `.exe`, `.cmd` or `.bat` file (a bundled script must be `.ps1`). |
| <a id="ins1238"></a>`INS1238` | Error | An `include` or `exclude` pattern of a step is not a relative pattern such as `*.dll`. |
| <a id="ins1239"></a>`INS1239` | Error | The `status`, `arguments`, `content` or a path of a step contains a control character the installer cannot pass on. |
| <a id="ins1240"></a>`INS1240` | Error | The `closeApp` value is not a plain program file name such as `Mill.exe`. |
| <a id="ins1241"></a>`INS1241` | Error | `rollbackArguments` is given without `rollback`, or `asUser` is used with a bundled script. |
| <a id="ins1174"></a>`INS1174` | Warning | A condition (`when`, a script `condition` or a custom requirement) reads a property that nothing defines (not a Windows Installer property, not under `properties`, not a page field). An unknown property is empty, so the condition does not work as written. The message suggests a close name. |
| <a id="ins1170"></a>`INS1170` | Error | A `mergeModules` file does not have the `.msm` extension. |
| <a id="ins1171"></a>`INS1171` | Error | `mergeModules[].language` is not a language id from 0 to 65535. |
| <a id="ins1172"></a>`INS1172` | Error | `mergeModules[].directory` is not `INSTALLDIR` or a relative folder path (no `..`, drive letter or invalid characters). |
| <a id="ins1173"></a>`INS1173` | Error | The same merge module file is listed twice in `mergeModules`. |
| <a id="ins1180"></a>`INS1180` | Error | A `sql.connections` entry has a missing or invalid `id` (a letter followed by letters, digits and `_`, at most 40 characters), `server` or `database`, or a control character in a value. |
| <a id="ins1181"></a>`INS1181` | Error | The same `sql` connection `id` is listed twice (compared without regard to case). |
| <a id="ins1182"></a>`INS1182` | Error | `auth` is not `windows` or `sql`, a connection with `auth: sql` lacks `userProperty` or `passwordProperty`, or a Windows connection has them. |
| <a id="ins1183"></a>`INS1183` | Error | `userProperty` or `passwordProperty` is not the NAME of an UPPER CASE public property (for example `DB_PASSWORD`): a value, a name in brackets or lower case. |
| <a id="ins1184"></a>`INS1184` | Error | A `sql` script uses a `connection` that is not declared under `sql.connections`. |
| <a id="ins1185"></a>`INS1185` | Error | A `sql` script needs exactly one of `file` and `installedFile`, and it must be a `.sql` file; an `installedFile` must be a relative path with no drive, no `..` and none of the characters Windows does not allow. |
| <a id="ins1186"></a>`INS1186` | Error | A `sql` script has a `when` value other than `install`, `uninstall` or `repair`. |
| <a id="ins1187"></a>`INS1187` | Warning | A `sql` connection is not used by any script. |
| <a id="ins1380"></a>`INS1380` | Error | A product-only section (`product`, `features`, `upgrade`, `ui`, `pages`, `prerequisites`, `bundle`, `updates`, `instances`, `mergeModules`, `outputs`, `patch`, `transforms`, `checks`) is next to `module:`. |
| <a id="ins1381"></a>`INS1381` | Error | `module:` has a missing or invalid `id` (an MSI identifier, at most 34 characters), `guid`, `version`, `manufacturer` or `language`. |
| <a id="ins1382"></a>`INS1382` | Error | A `module.dependencies` or `module.exclusions` entry has an invalid `id`, `language` or version. |
| <a id="ins1383"></a>`INS1383` | Error | `mergeModules[].configuration` is not a map of item names to values. |
| <a id="ins1385"></a>`INS1385` | Error | `patch:` has no `baselines`, or an invalid `family`, `sequence` (a version) or `classification`. |
| <a id="ins1386"></a>`INS1386` | Error | A `transforms` entry has a missing, invalid or repeated `name`, an unknown `appliesTo`, a private property, an invalid feature state or registry root, or changes nothing. |
| <a id="ins1387"></a>`INS1387` | Error | The project file is larger than 5 MB. |
| <a id="ins1388"></a>`INS1388` | Error | The YAML is too complex to read: lists and maps nested more than 100 levels deep, an alias that refers to the list or map that contains it, or aliases that expand to more than 1,000,000 values. |
| <a id="ins1250"></a>`INS1250` | Error | `updates.feed` is missing or is not an absolute https URL without a user name or password (plain `http` is refused). |
| <a id="ins1251"></a>`INS1251` | Error | `updates.channel` is not made of lower case letters, digits, `.`, `_` and `-` (at most 32 characters). |
| <a id="ins1252"></a>`INS1252` | Error | `updates.publicKey` is not a usable file path. |
| <a id="ins1360"></a>`INS1360` | Error | A `customActions` entry does not set exactly one of `dll`, `exe`, `dotnet`, `setProperty`, `setDirectory`. |
| <a id="ins1361"></a>`INS1361` | Error | A custom action `id` is missing, not a valid action name, longer than 60 characters, starts with the reserved `Installo`, or is used twice. Also an invalid `setProperty` or `setDirectory` name. |
| <a id="ins1362"></a>`INS1362` | Error | A key does not fit the kind: `dll` and `dotnet` need `entry`, the setters need `value`, `exe` takes `arguments`; or `arguments` has a control character. |
| <a id="ins1363"></a>`INS1363` | Error | `setProperty` and `setDirectory` actions are always immediate. |
| <a id="ins1364"></a>`INS1364` | Error | `sequence: ui` or `both` on an action that is not immediate. |
| <a id="ins1365"></a>`INS1365` | Error | `before` and `after` are both set, name an invalid action, the action itself, an action that is not in the sequence table, or put a deferred action outside InstallInitialize to InstallFinalize. Also a `setDirectory` of an unknown directory. |
| <a id="ins1366"></a>`INS1366` | Error | `customActions[].when` is empty, repeats a value, has an unknown value, or lists both `install` and `upgrade`. |
| <a id="ins1367"></a>`INS1367` | Error | `customActions[].condition` is not a well formed MSI condition. |
| <a id="ins1368"></a>`INS1368` | Error | `entry` is not a valid export name (`dll`) or not `Namespace.Type.Method` (`dotnet`). |
| <a id="ins1369"></a>`INS1369` | Error | `data` or `impersonate` on an immediate action: they are for deferred, rollback and commit actions. |
| <a id="ins1370"></a>`INS1370` | Error | The file of a `dll`, `exe` or `dotnet` action has an invalid path or the wrong extension. |
| <a id="ins1371"></a>`INS1371` | Error | `dotnetVersion` on an action that is not `dotnet`, or lower than 8. |
| <a id="ins1188"></a>`INS1188` | Error | A `sql` script `version` is empty, longer than 64 characters or has a line break, or a connection `versionTable` is not `name` or `schema.name`. |
| <a id="ins1189"></a>`INS1189` | Error | A `sql` script `rollback` is not a `.sql` file. |
| <a id="ins1250"></a>`INS1250` | Error | `updates.feed` is missing or is not an absolute https URL without a user name or password (plain `http` is refused). |
| <a id="ins1251"></a>`INS1251` | Error | `updates.channel` is not made of lower case letters, digits, `.`, `_` and `-` (at most 32 characters). |
| <a id="ins1252"></a>`INS1252` | Error | `updates.publicKey` is not a usable file path. |
| <a id="ins1290"></a>`INS1290` | Error | A firewall rule has `icmpTypes` without protocol icmpv4 or icmpv6, or the list is not type:code pairs such as `8:*`. |
| <a id="ins1291"></a>`INS1291` | Error | A firewall rule has `interfaceTypes` other than `all` or a comma list of lan, wireless, remoteAccess. |
| <a id="ins1292"></a>`INS1292` | Error | A firewall rule sets `edgeTraversal` but is not an inbound allow rule. |
| <a id="ins1293"></a>`INS1293` | Error | A config edit has `namespaces` on a JSON file, or a prefix or URI that is not valid. |
| <a id="ins1294"></a>`INS1294` | Error | A config edit's `action` does not fit its path or value: a JSON pointer ending in `-` outside a set edit, an XML ensure edit whose XPath is not a simple absolute path, or an XML add edit whose value is not one element. |
| <a id="ins1295"></a>`INS1295` | Error | A setting of an IIS site or application is not valid (authentication, default documents, compression, request limits, handlers or modules), or is listed twice. |
| <a id="ins1296"></a>`INS1296` | Error | A URL Rewrite rule is not valid: a rewrite or redirect without `to`, an abortRequest with `to`, or `redirectType` on a rule that does not redirect. |

Every code has an anchor, so a link such as `docs/diagnostics.md#ins1023` goes straight to its row. `installo serve` puts this link in the `href` of each diagnostic it sends to an editor.

## INS2xxx: identifiers and versions

Deterministic identifiers and version rules. Problems with the version are reported as INS1009 (malformed version) and INS1013 (revision ignored).

| Code | Severity | Meaning |
|---|---|---|
| <a id="ins2050"></a>`INS2050` | Error | `product.productCode` is the same GUID as `product.upgradeCode`. Use two different GUIDs. |

## INS3xxx: building

| Code | Severity | Meaning |
|---|---|---|
| <a id="ins3001"></a>`INS3001` | Error | A file set source (file, folder or glob base) does not exist. |
| <a id="ins3002"></a>`INS3002` | Error | A file set matched no files. |
| <a id="ins3003"></a>`INS3003` | Error | Two items resolve to the same target path or name. |
| <a id="ins3004"></a>`INS3004` | Error | The install directory template is not usable. |
| <a id="ins3005"></a>`INS3005` | Error | A user property name is not a valid public property name, or collides with a reserved one. |
| <a id="ins3006"></a>`INS3006` | Error | A shortcut, service, icon or working directory refers to something that is not installed. |
| <a id="ins3007"></a>`INS3007` | Error | The version could not be read from an assembly or executable. |
| <a id="ins3008"></a>`INS3008` | Error | A registry value does not fit its declared type. |
| <a id="ins3009"></a>`INS3009` | Error | The registry value type cannot be written by Windows Installer (REG_QWORD). |
| <a id="ins3010"></a>`INS3010` | Error | An environment variable definition is not valid. |
| <a id="ins3011"></a>`INS3011` | Error | The cabinet could not be created. |
| <a id="ins3012"></a>`INS3012` | Error | The MSI database could not be written. |
| <a id="ins3013"></a>`INS3013` | Error | An icon file is missing or has an unsupported type. |
| <a id="ins3014"></a>`INS3014` | Error | A file is larger than Windows Installer supports (2 GB minus one). |
| <a id="ins3015"></a>`INS3015` | Warning | Text contains characters the database codepage cannot store. |
| <a id="ins3016"></a>`INS3016` | Warning | A per-user package contains something that needs administrator rights. |
| <a id="ins3017"></a>`INS3017` | Warning | A service password is stored in clear text in the MSI. |
| <a id="ins3018"></a>`INS3018` | Info | the version read from a file has a 4th field, which upgrades ignore. |
| <a id="ins3019"></a>`INS3019` | Error | A file set target folder is not valid. |
| <a id="ins3020"></a>`INS3020` | Error | The product identity (name, manufacturer, upgrade code, features) is not usable. |
| <a id="ins3021"></a>`INS3021` | Warning | A value was longer than the MSI column allows and was shortened. |
| <a id="ins3022"></a>`INS3022` | Error | A service definition is not valid. |
| <a id="ins3023"></a>`INS3023` | Warning | A property with an empty value was not written. |
| <a id="ins3024"></a>`INS3024` | Error | A source file could not be read. |
| <a id="ins3025"></a>`INS3025` | Error | A shortcut definition is not valid. |
| <a id="ins3026"></a>`INS3026` | Error | The Embedded UI handler DLL for the package platform was not found. |
| <a id="ins3027"></a>`INS3027` | Warning | The modern UI is not available for this platform, so the classic dialogs are used. |
| <a id="ins3028"></a>`INS3028` | Error | The native custom action DLL for the package platform was not found. |
| <a id="ins3029"></a>`INS3029` | Error | The logo, an image of a block or the license file is missing, of an unsupported type (images: .png, .ico, .jpg, .jpeg, .bmp) or not usable. |
| <a id="ins3030"></a>`INS3030` | Error | A firewall rule, URL reservation, scheduled task or config edit is not valid. |
| <a id="ins3031"></a>`INS3031` | Error | A permission entry is not valid or refers to something that is not packaged. |
| <a id="ins3032"></a>`INS3032` | Warning | Everyone is granted full control. |
| <a id="ins3033"></a>`INS3033` | Warning | Users can modify a Program Files folder that contains executables. |
| <a id="ins3034"></a>`INS3034` | Warning | A service runs as LocalSystem from a folder that ordinary users can write to. |
| <a id="ins3035"></a>`INS3035` | Warning | Users, Everyone or Authenticated Users can change permissions or take ownership. |
| <a id="ins3036"></a>`INS3036` | Warning | A protected raw SDDL DACL lacks full control for SYSTEM or Administrators. |
| <a id="ins3037"></a>`INS3037` | Error | A native action text has a `[PROPERTY]` reference in a column that is never expanded, a bad file or program path, a control character, or an environment reference (`[%NAME]`), also in the arguments of a script that runs as LocalSystem and the `data` of a `dotnet` action. |
| <a id="ins3038"></a>`INS3038` | Warning | A config edit, firewall program or scheduled task command is in a folder that ordinary users can write to (the elevated edit is refused there), or a script or a `run` step runs as LocalSystem from such a folder (setup refuses to run it). |
| <a id="ins3039"></a>`INS3039` | Warning | A raw SDDL lets a trustee other than SYSTEM, Administrators or a service write, delete or change permissions. |
| <a id="ins3040"></a>`INS3040` | Error | The native bootstrapper (`InstalloSetup.exe`) for the package platform was not found. Run `src\Native\Bootstrapper\build-native.ps1` or set `INSTALLO_BOOTSTRAPPER_DIR`. |
| <a id="ins3041"></a>`INS3041` | Error | The bootstrapper stub is not a PE file, or is already signed. The payload must be appended before signing. |
| <a id="ins3042"></a>`INS3042` | Error | A prerequisite id is not in the catalog (found while building; the parser reports the same mistake earlier as INS1040). |
| <a id="ins3043"></a>`INS3043` | Error | A catalog prerequisite has no download for the project platform. |
| <a id="ins3044"></a>`INS3044` | Error | Downloading a prerequisite payload failed (offline bundles download at build time). |
| <a id="ins3045"></a>`INS3045` | Error | A downloaded payload does not match its pinned SHA-256. |
| <a id="ins3046"></a>`INS3046` | Error | A downloaded payload without a pinned hash is not signed by an accepted publisher. |
| <a id="ins3047"></a>`INS3047` | Error | The MSI to embed in `setup.exe` does not exist. |
| <a id="ins3048"></a>`INS3048` | Error | Writing `setup.exe` failed. |
| <a id="ins3049"></a>`INS3049` | Warning | A custom prerequisite has no `detect` rules, so setup.exe cannot tell whether it is installed or verify the install, and always installs it. |
| <a id="ins3050"></a>`INS3050` | Error | A page or field cannot be used: its id is too long, is reserved by Windows Installer or Installo, or is also defined in `properties`. |
| <a id="ins3051"></a>`INS3051` | Error | The fields of a page do not fit in the classic dialog. Split the page. |
| <a id="ins3052"></a>`INS3052` | Error | The `when` conditions of the pages are too long to chain into the wizard navigation (a Windows Installer condition has at most 255 characters). |
| <a id="ins3053"></a>`INS3053` | Warning | The pages are not shown (`ui.style: none`), or the test buttons are not shown (`ui.style: classic`, buttons run only in the modern UI). |
| <a id="ins3054"></a>`INS3054` | Warning | The `arguments` of a page action refer to a `[PROPERTY]` that no field defines. |
| <a id="ins3055"></a>`INS3055` | Error | The page definition for the modern UI (`pages.json`) could not be written. |
| <a id="ins3060"></a>`INS3060` | Error | The `source` file of a custom prerequisite does not exist. |
| <a id="ins3061"></a>`INS3061` | Error | A custom prerequisite has a `url` but no `sha256`. Pin the hash of the file. |
| <a id="ins3062"></a>`INS3062` | Error | The `.inf` of a driver prerequisite does not exist. |
| <a id="ins3063"></a>`INS3063` | Error | A driver prerequisite has no `.cat` catalog file next to the `.inf`. Windows refuses a driver package without a signed catalog. |
| <a id="ins3064"></a>`INS3064` | Warning | The driver catalog is not Authenticode signed. The driver fails to install on machines with Secure Boot or driver signature enforcement. |
| <a id="ins3065"></a>`INS3065` | Error | A catalog prerequisite download has no pinned SHA-256 and also no accepted signers or expected product, so `setup.exe` could not verify it. |
| <a id="ins3270"></a>`INS3270` | Error | The `source` file of a `bundle.chain` package does not exist. |
| <a id="ins3271"></a>`INS3271` | Error | The ProductCode of a chain msi or of the main MSI, or the patch code of a chain msp, cannot be read. |
| <a id="ins3272"></a>`INS3272` | Warning | An exe chain package has no `detect` rules, so it runs on every install and is never seen as installed. |
| <a id="ins3273"></a>`INS3273` | Warning | An exe chain package has no `uninstallArguments`, so a rollback or an uninstall of the bundle leaves it on the machine. |
| <a id="ins3274"></a>`INS3274` | Warning | A chain msi has the same UpgradeCode as the main product, so installing one removes the other. |
| <a id="ins3275"></a>`INS3275` | Warning | A chain msp names no target ProductCode and has no `detect` rules, so it is applied on every run. |
| <a id="ins3070"></a>`INS3070` | Info | The `blocks` of the standard screens (`ui.screens`) are used only by the modern UI. The classic dialogs, which are the fallback, apply only `hidden` (folder screen). |
| <a id="ins3071"></a>`INS3071` | Info | A page with `blocks` is too tall for one classic dialog, so the classic UI (the fallback) shows it split into several dialogs (titles with " (2)", " (3)"). The modern UI scrolls and is not affected. |
| <a id="ins3072"></a>`INS3072` | Error | `requirements.architecture` contradicts `platform`: a package built for x64 or arm64 cannot require 32-bit Windows, and an arm64 package cannot require x64. |
| <a id="ins3073"></a>`INS3073` | Error | A requirement produces a launch condition longer than 255 characters (the text of `Installed OR (...)` counts), or its message is longer than 255 characters. |
| <a id="ins3074"></a>`INS3074` | Error | Two requirements produce the same launch condition. |
| <a id="ins3075"></a>`INS3075` | Error | The `inf` file of a `drivers` entry is not among the installed files. |
| <a id="ins3076"></a>`INS3076` | Warning | A script uses `when: upgrade`, but `product.productCode` is fixed (minor upgrade or patch mode), so there is no major upgrade and the script never runs. |
| <a id="ins3078"></a>`INS3078` | Info | Drivers are added to the Driver Store as LocalSystem: the `.inf`, `.sys` and `.cat` files must be installed with the package, and the driver must be signed for the target Windows. A driver still used by a device when the product is removed stays on the computer. |
| <a id="ins3090"></a>`INS3090` | Info | `ui.screens.features` is set, but no feature is both optional and visible (not `required`, not `hidden`), so the features screen is never shown. |
| <a id="ins3099"></a>`INS3099` | Error | Unexpected internal failure while building. |
| <a id="ins3100"></a>`INS3100` | Error | A version given by the caller (MSBuild `InstalloVersion` or the project `Version`) is not a valid product version. |
| <a id="ins3101"></a>`INS3101` | Error | MSBuild integration: building MSI packages needs Windows (msi.dll and cabinet.dll). |
| <a id="ins3102"></a>`INS3102` | Error | MSBuild integration: the packaged build host was not found or could not start (it needs the .NET 10 runtime). |
| <a id="ins3103"></a>`INS3103` | Warning | A `ui.strings` text has other placeholders (`[ProductName]`, `%PRODUCT%`, `[1]` ...) than the built-in text it replaces, so the value may not show. |
| <a id="ins3104"></a>`INS3104` | Warning | `ui.languages` lists several languages, but the classic dialogs (`ui.style: classic`, or a modern UI that could not be used) show the default language only. |
| <a id="ins3105"></a>`INS3105` | Warning | The product language has no installer texts of its own, so the dialogs use English. The database codepage still follows the language. |
| <a id="ins3110"></a>`INS3110` | Error | The `program` of a file association, protocol or context menu entry is not among the installed files. |
| <a id="ins3111"></a>`INS3111` | Error | The `icon` of a file association, protocol or context menu entry is not among the installed files. |
| <a id="ins3112"></a>`INS3112` | Error | A shell entry produces a registry key longer than 255 characters, or the derived ProgId is not valid. Set `progId` explicitly. |
| <a id="ins3113"></a>`INS3113` | Error | Two shell entries write the same registry key (same ProgId, extension, scheme or menu id). |
| <a id="ins3120"></a>`INS3120` | Error | A font file is missing, unreadable, matched no files, or is not a valid font. |
| <a id="ins3121"></a>`INS3121` | Error | Fonts cannot be installed by a dual-purpose package. Use `scope: perMachine` or `scope: perUser`. |
| <a id="ins3122"></a>`INS3122` | Error | Two fonts would be installed with the same file name. |
| <a id="ins3123"></a>`INS3123` | Error | A certificate file is missing, unreadable, not a certificate, or not a valid PFX (PKCS#12) file. |
| <a id="ins3124"></a>`INS3124` | Error | A `localMachine` certificate needs a per-machine package (`scope: perMachine`). |
| <a id="ins3125"></a>`INS3125` | Error | The same certificate is listed twice for the same store and location. |
| <a id="ins3126"></a>`INS3126` | Error | The PFX password property is also defined in `properties` (that would store the password in the MSI) or is reserved. |
| <a id="ins3127"></a>`INS3127` | Error | A certificate entry could not be turned into installer rows. |
| <a id="ins3128"></a>`INS3128` | Warning | A text under `texts` has no translation for a language of `ui.languages` (and is not a plain string). The default language text is shown for that language, or the key name when the default language has none. Reported by the parser, at the text. |
| <a id="ins3129"></a>`INS3129` | Info | A text under `texts` is never referenced as `${text:key}`. Reported by the parser, at the text. |
| <a id="ins3130"></a>`INS3130` | Error | The `iis` section cannot be used: the package is not per-machine, or an account identity has no password property. |
| <a id="ins3131"></a>`INS3131` | Error | The physical path of an IIS site, application or virtual directory is not a folder of the package. |
| <a id="ins3132"></a>`INS3132` | Info | A launch condition was added: the install stops with a clear message when IIS is not turned on. |
| <a id="ins3133"></a>`INS3133` | Warning | The package is 32-bit. On 64-bit Windows a 32-bit installer cannot reach the IIS configuration; use `platform: x64`. |
| <a id="ins3140"></a>`INS3140` | Warning | The baseline MSI could not be read, so the File.Sequence numbers of existing files were not kept. |
| <a id="ins3141"></a>`INS3141` | Info | File.Sequence numbers were kept from the baseline; new files were numbered after the highest one. |
| <a id="ins3142"></a>`INS3142` | Info | A page or standard screen has custom footer `buttons` that the classic dialogs (the fallback) cannot show: `open`, `run` and `copy` buttons, a `goto` to a screen the classic wizard does not have, or more than two. They are used only by the modern UI. One per screen or page. |
| <a id="ins3143"></a>`INS3143` | Error | A file that `open: ${asset:Name}` carries is missing, or is a folder. Only a single file can be bundled. |
| <a id="ins3144"></a>`INS3144` | Warning | A bundled file (`open: ${asset:Name}`) is larger than 5 MB. It is stored inside the MSI and extracted for every install, so prefer a link to a download for big documents. |
| <a id="ins3145"></a>`INS3145` | Info | A page or screen has `actions` rules that the classic dialogs (MSI Dialog tables) cannot run. They work only in the modern UI, and never in a silent install or the editor preview. |
| <a id="ins3146"></a>`INS3146` | Info | A page or screen has a `button`, `divider`, `callout` or `list` block, a `multiline` field or an `appearance`. The classic dialogs (MSI Dialog tables) show a callout and a list as plain text, a multiline field as a one line edit box, leave out buttons and dividers, and ignore the appearance. |
| <a id="ins3147"></a>`INS3147` | Error | A rule of the finish screen opens or runs a file below the install folder (a relative path) that the package does not install, so it would silently do nothing. The message names the closest installed file. Use a full path, a `[PROPERTY]` or a URL for anything outside the package, or `${asset:Name}` for a document the installer carries. |
| <a id="ins3148"></a>`INS3148` | Warning | `ui.launchAfterInstall` and a finish screen rule start the same file, so the application would start twice. Keep one of them: the rule (a checkbox field plus `on: next, when: FIELD = "1", run: App.exe`) or the old key. |
| <a id="ins3149"></a>`INS3149` | Info | A standard screen has a `flow`. The classic dialogs (the fallback) ignore it and show the screen in every setup; custom pages keep their `flow` there as a condition on `INSTALLO_OLDER_FOUND`. One per project. |
| <a id="ins3150"></a>`INS3150` | Error | The `messageFile` (or `categoryMessageFile`) of an event source is not among the installed files and is not a literal path (`%SystemRoot%\...`) or `dotnet`. |
| <a id="ins3151"></a>`INS3151` | Error | Event sources are written under `HKLM`, so `eventLogs` needs `scope: perMachine` (per-user and dual-purpose packages are refused). |
| <a id="ins3152"></a>`INS3152` | Error | An INI section, key or value is longer than the IniFile table allows (96, 128 and 255 characters). |
| <a id="ins3153"></a>`INS3153` | Warning | A page that is shown in a new install only (`flow: install`) has a `password` field. Passwords are never remembered, so an upgrade, which skips the page, uses the default or the value given on the command line. |
| <a id="ins3154"></a>`INS3154` | Error | An event source registry key (`SYSTEM\CurrentControlSet\Services\EventLog\<log>\<source>`) is longer than 255 characters. |
| <a id="ins3160"></a>`INS3160` | Error | The `run` file of a `scripts` entry is not among the installed files. |
| <a id="ins3161"></a>`INS3161` | Error | The command line of a script with `impersonate: true` is longer than 255 characters (CustomAction table), or its sequence condition is (InstallExecuteSequence table). |
| <a id="ins3162"></a>`INS3162` | Error | Too many scripts: at most 90 uninstall and 180 install or repair actions fit the sequence numbers Installo reserves for them. |
| <a id="ins3170"></a>`INS3170` | Error | The `file` of a COM class or type library is not among the installed files. |
| <a id="ins3171"></a>`INS3171` | Error | A ProgId or version independent ProgId is registered by more than one COM class. |
| <a id="ins3180"></a>`INS3180` | Error | An `instrumentation` manifest is not among the installed files. |
| <a id="ins3181"></a>`INS3181` | Error | The `resourceFile` of an ETW manifest is not among the installed files. |
| <a id="ins3182"></a>`INS3182` | Error | The command line of an `instrumentation` item is longer than the 255 characters the CustomAction table allows. |
| <a id="ins3183"></a>`INS3183` | Error | Too many `instrumentation` manifests: at most 45 fit the sequence numbers Installo reserves (6010 to 6099 install, 1910 to 1999 uninstall). |
| <a id="ins3184"></a>`INS3184` | Warning | A junction or symbolic link inside a file set source was not followed, so what it points to is not packaged. To package it, name it as its own source. |
| <a id="ins3185"></a>`INS3185` | Warning | A file set source resolves outside the project folder (an absolute path or `..`). The message names the resolved path. |
| <a id="ins3186"></a>`INS3186` | Error | The payload does not fit in one cabinet: more than 65535 files, or about 2 GB (2147483647 bytes) before compression. Splitting into several cabinets is not supported yet. |
| <a id="ins3187"></a>`INS3187` | Warning | ICE validation was skipped because `darice.cub` (`mergemod.cub` for a merge module) was not found. Install the Windows SDK component "MSI Tools", or set `INSTALLO_DARICE_CUB` (`INSTALLO_MERGEMOD_CUB`). |
| <a id="ins3200"></a>`INS3200` | Error | A merge module is missing, cannot be opened, or has no `ModuleSignature` table (it is not a merge module). |
| <a id="ins3201"></a>`INS3201` | Error / Warning | The platform or language of a merge module does not match: a 64-bit module in a 32-bit package, or a language other than `mergeModules[].language` (errors); a 32-bit module in a 64-bit package (warning). |
| <a id="ins3202"></a>`INS3202` | Error | A `ModuleSubstitution` row of a configurable module targets a row or column that Installo does not merge. |
| <a id="ins3203"></a>`INS3203` | Error | A module needs another module (`ModuleDependency`) that is not in `mergeModules`, or whose version is too low. |
| <a id="ins3204"></a>`INS3204` | Error | A module excludes (`ModuleExclusion`) another module that is merged. |
| <a id="ins3205"></a>`INS3205` | Error | A module row has the same key as an existing row with different data, a file key is already in use, or the same module is merged twice. |
| <a id="ins3206"></a>`INS3206` | Error | A module table is not supported (no definition, not listed in `ModuleIgnoreTable`), has an unexpected layout, or holds an invalid row. |
| <a id="ins3207"></a>`INS3207` | Error | The `MergeModule.CABinet` of a module is missing, cannot be extracted, or lacks a file of the `File` table. |
| <a id="ins3208"></a>`INS3208` | Error | A module sequence action cannot be placed: unknown `BaseAction`, no free sequence number, a fixed number already in use, or the action name already exists. |
| <a id="ins3209"></a>`INS3209` | Warning | A property of a merge module was not merged because the package already defines it with another value. |
| <a id="ins3380"></a>`INS3380` | Error | A section cannot be part of a merge module (`module:`), for example a user interface or a table that only a product can carry. The product that merges the module can add it. |
| <a id="ins3381"></a>`INS3381` | Error | `mergeModules[].configuration` names an item the module does not have (`ModuleConfiguration`). |
| <a id="ins3382"></a>`INS3382` | Error | A configurable module item is required and has no value, or a value is not an integer for an integer or bitfield item, or empties a column that cannot be empty. |
| <a id="ins3190"></a>`INS3190` | Error | The `installDir` of an instance is not valid, or starts with another folder or has another number of subfolders than the top level `installDir` (the instance transform only renames folders). |
| <a id="ins3191"></a>`INS3191` | Error | An instance transform could not be created or embedded in the MSI. |
| <a id="ins3192"></a>`INS3192` | Warning | An instance installs into the same folder as the default instance or another instance, so they overwrite each other's files. |
| <a id="ins3193"></a>`INS3193` | Warning | An instance has the same product name as the default instance or another instance, so Add or remove programs shows identical entries. |
| <a id="ins3194"></a>`INS3194` | Warning | The product has a fixed `productCode` (minor upgrade mode) and `instances`: instance product codes stay the same in every version, so instances cannot be upgraded by a major upgrade. |
| <a id="ins3195"></a>`INS3195` | Info | The commands that install each instance (`MSINEWINSTANCE=1 TRANSFORMS=:id.mst`) and the ProductCode of each. |
| <a id="ins3210"></a>`INS3210` | Error | A `sql` script `file` could not be read (the path is relative to the YAML file). |
| <a id="ins3211"></a>`INS3211` | Error | The user or password property of a `sql` connection is reserved, or the password property is also defined under `properties` (which would write the password into the MSI). |
| <a id="ins3212"></a>`INS3212` | Error | The `installedFile` of a `sql` script is not among the installed files. Use `file` to embed a script from the build machine instead. |
| <a id="ins3213"></a>`INS3213` | Error | A `sql` script is empty or white space only, or contains a control character (other than tab, carriage return and line feed) or U+E000 or U+E001, which the installer cannot carry to the custom action. |
| <a id="ins3214"></a>`INS3214` | Warning | The package is per-user, but the `sql` actions run as LocalSystem and need administrator rights. |
| <a id="ins3215"></a>`INS3215` | Error | The `script` file of a check was not found, is a folder, or is larger than 64 KB (it is carried in the installer). |
| <a id="ins3218"></a>`INS3218` | Error | More than 200 checks. |
| <a id="ins3219"></a>`INS3219` | Info | The checks run when the user presses Next (modern UI) and again when the install starts, also in a silent install. |
| <a id="ins3230"></a>`INS3230` | Error | The `run` or `rollback` file of a step is not among the installed files. |
| <a id="ins3231"></a>`INS3231` | Error | A step runs an installed file in the stage `beforeFiles`, when the product files are not copied yet. |
| <a id="ins3232"></a>`INS3232` | Error | A step works on a drive root or a system or profile folder (Program Files, Windows, a user profile ...). Setup refuses this. |
| <a id="ins3233"></a>`INS3233` | Error | A bundled script of a step was not found, is a folder, or is larger than 64 KB. |
| <a id="ins3235"></a>`INS3235` | Error | More than 200 steps. |
| <a id="ins3236"></a>`INS3236` | Warning | A step has `on: upgrade`, but `product.productCode` is fixed (minor upgrade or patch mode), so no major upgrade happens. |
| <a id="ins3239"></a>`INS3239` | Info | `ui.style` is none, so the progress text of the steps is not shown. |
| <a id="ins3250"></a>`INS3250` | Error | The `updates.publicKey` file cannot be read, is not an ECDSA P-256 or RSA (2048 bits or more) PEM public key, or is a private key. |
| <a id="ins3251"></a>`INS3251` | Error | `Installo.Updater.exe` was not found. Build `src\Installo.Updater` or set `INSTALLO_UPDATER_DIR` (see [updates](updates.md)). |
| <a id="ins3252"></a>`INS3252` | Error | The updater files could not be copied or the updater configuration could not be written. |
| <a id="ins3260"></a>`INS3260` | Warning | `upgrade.replace: changed` has no effect because `product.productCode` is a fixed GUID (no major upgrade is built). |
| <a id="ins3261"></a>`INS3261` | Error | `upgrade.replace: changed` is combined with `upgrade.allowDowngrade`: Windows Installer keeps files with a higher version than the package, so a downgrade would leave the newer files. |
| <a id="ins3262"></a>`INS3262` | Error | `upgrade.replace: changed` with an uninstall script that has `duringUpgrade: true`: the old product is removed after the new version is installed, so the script would run after the new files exist. |
| <a id="ins3263"></a>`INS3263` | Error | `upgrade.replace: changed` with an `instrumentation` item that has `duringUpgrade: true`: the old product would unregister what the new version just registered. |
| <a id="ins3264"></a>`INS3264` | Warning | The native custom action DLL was not found, so an upgrade installs into the default folder in classic dialogs and silent installs instead of the folder of the installed version (the modern UI is not affected). |
| <a id="ins3360"></a>`INS3360` | Error | The file of a `dll`, `exe` or `dotnet` custom action does not exist. |
| <a id="ins3361"></a>`INS3361` | Error | A `dll` custom action is not a valid native DLL, is a .NET assembly (use `dotnet`), has another architecture than the package, or does not export `entry`. |
| <a id="ins3362"></a>`INS3362` | Error | A `dotnet` custom action needs the native custom action DLL or the managed host `Installo.ManagedActions.dll`, and one of them was not found. |
| <a id="ins3363"></a>`INS3363` | Error | A custom action value, arguments or condition is longer than the 255 characters the MSI tables allow. |
| <a id="ins3364"></a>`INS3364` | Error | More than 32 immediate `dotnet` custom actions. |
| <a id="ins3365"></a>`INS3365` | Error | A `dotnet` custom action is not a .NET assembly, targets .NET Framework, or has an invalid `.runtimeconfig.json`. |
| <a id="ins3366"></a>`INS3366` | Error | The folder of a `dotnet` custom action packs to more than 16 MB. |
| <a id="ins3367"></a>`INS3367` | Error | The `before`/`after` references of custom actions form a cycle, or there is no free sequence number next to the neighbour. |
| <a id="ins3290"></a>`INS3290` | Error | Two `sql` scripts of one connection have the same file name and `version`, so the version table cannot tell them apart. |

## INS4xxx: Upgrade Guard

These come from comparing the new MSI with the baseline (`installo build --baseline`, `installo diff`). The reasoning is explained in [upgrades](upgrades.md).

| Code | Severity | Meaning |
|---|---|---|
| <a id="ins4001"></a>`INS4001` | Error | The UpgradeCode changed. |
| <a id="ins4002"></a>`INS4002` | Error | The version did not increase in its first three fields. |
| <a id="ins4003"></a>`INS4003` | Error | Only the 4th version field changed. |
| <a id="ins4004"></a>`INS4004` | Error | The ProductCode is the same although the version changed. |
| <a id="ins4005"></a>`INS4005` | Error | The PackageCode is the same although the content differs. |
| <a id="ins4006"></a>`INS4006` | Warning | The platform (summary Template) changed. |
| <a id="ins4007"></a>`INS4007` | Error | The install scope changed. |
| <a id="ins4008"></a>`INS4008` | Error | A component GUID now has a different KeyPath. |
| <a id="ins4009"></a>`INS4009` | Error | A component GUID now installs to a different directory. |
| <a id="ins4010"></a>`INS4010` | Warning or Error | The same target file belongs to a component with a different GUID. |
| <a id="ins4011"></a>`INS4011` | Error | One component GUID is shared by two different components. |
| <a id="ins4012"></a>`INS4012` | Error | A file version went down. |
| <a id="ins4013"></a>`INS4013` | Warning | A versioned file changed but kept its version. |
| <a id="ins4014"></a>`INS4014` | Warning | The default install directory changed. |
| <a id="ins4015"></a>`INS4015` | Warning | A feature was removed or renamed. |
| <a id="ins4016"></a>`INS4016` | Warning | A service was removed or renamed. |
| <a id="ins4140"></a>`INS4140` | Warning | A fixed `product.productCode` is combined with a setting that means a new product per version (`upgrade.allowSameVersionUpgrade`), or with one that only applies to major upgrades (`upgrade.allowDowngrade`). |
| <a id="ins4141"></a>`INS4141` | Info | A fixed `product.productCode` but no baseline MSI, so File.Sequence numbers cannot be kept. Build later versions with `--baseline`. |
| <a id="ins4142"></a>`INS4142` | Warning | Fixed ProductCode, but the .msi file name differs from the baseline. Windows Installer needs a new ProductCode when the file name changes. Use the same name for every version (`-o`). |
| <a id="ins4143"></a>`INS4143` | Error | Fixed ProductCode, but a component of the baseline is missing. Windows Installer needs a new ProductCode when a component is removed. |
| <a id="ins4017"></a>`INS4017` | Warning | RemoveExistingProducts is missing. |
| <a id="ins4018"></a>`INS4018` | Warning | RemoveExistingProducts runs after InstallFinalize. |
| <a id="ins4130"></a>`INS4130` | Info | A site looks like an ASP.NET Core app. IIS needs the ASP.NET Core Hosting Bundle (the ASP.NET Core Module) on the target computer. The prerequisite catalog has the runtime only, so add the bundle as a custom prerequisite (see [IIS hosting](iis.md)). |
| <a id="ins4131"></a>`INS4131` | Info | IIS must be turned on before the package is installed. The message lists the DISM feature names. |
| <a id="ins4132"></a>`INS4132` | Warning | An ASP.NET Core site uses an application pool with a managed runtime. Use `managedRuntime: none`. |
| <a id="ins4133"></a>`INS4133` | Info | URL Rewrite rules need the IIS URL Rewrite module on the target computer. |
| <a id="ins4099"></a>`INS4099` | Error | An MSI file could not be read. |
| <a id="ins4120"></a>`INS4120` | Warning | A certificate is added to `LocalMachine\Root`: every user and service on the machine trusts everything it issues. |
| <a id="ins4121"></a>`INS4121` | Warning | A `currentUser` certificate in a per-machine package is added only for the account that runs the installer. |
| <a id="ins4122"></a>`INS4122` | Warning | A certificate is added to `CurrentUser\Root`: Windows asks the user to confirm, so the install is not silent. |
| <a id="ins4123"></a>`INS4123` | Warning | A PFX is stored inside the MSI: the private key is protected only by the PFX password. |
| <a id="ins4150"></a>`INS4150` | Warning | An INI file is in the Windows folder (`folder: windows`), which every program on the machine shares. |
| <a id="ins4151"></a>`INS4151` | Warning | The INI folder does not match the package scope: a machine folder (`windows`, `commonAppData`) in a per-user package, or a profile folder (`appData`, `localAppData`) in a per-machine package, where it is the profile of the installing account. |
| <a id="ins4152"></a>`INS4152` | Warning | An event source is registered in a built-in log other than Application (for example `System`), which Windows components write to as well. |
| <a id="ins4153"></a>`INS4153` | Info | A custom event log is only created when the Event Log service next reads the new source key, so events written before a restart can be lost. Its first 8 characters must differ from every other log. |
| <a id="ins4160"></a>`INS4160` | Info | Scripts run as LocalSystem unless `impersonate: true`: full rights on the machine, but no access to the user's profile or mapped drives. |
| <a id="ins4161"></a>`INS4161` | Info | An install or repair script has `ignoreExitCode: true`, so a failing script does not stop the install. |
| <a id="ins4162"></a>`INS4162` | Warning | A script runs as LocalSystem (no `impersonate`) in a per-user package, which has no administrator rights. |
| <a id="ins4170"></a>`INS4170` | Info | A per-user (or dual-purpose) package registers COM under `HKCU\Software\Classes`: only the installing user can create the objects; services and other users do not see them. |
| <a id="ins4171"></a>`INS4171` | Info | A .NET COM class is registered through `mscoree.dll` with a CodeBase: the type must be COM visible and `assembly` and `class` must match the assembly. |
| <a id="ins4172"></a>`INS4172` | Warning | A `dll` or `exe` custom action runs as LocalSystem in a repair or uninstall and its `data` or `arguments` use a property a user can set on the command line of that run. Limit it with `when: [install]`, set `impersonate: true`, or use a `dotnet` action or a step. |
| <a id="ins4173"></a>`INS4173` | Warning | The arguments of a script that runs as LocalSystem, or the `data` of a deferred `dotnet` action, have a property reference inside braces. The braces are passed as written and do not make the text optional. |
| <a id="ins4174"></a>`INS4174` | Warning | The arguments of a script that runs as LocalSystem, the `data` of a deferred `dotnet` action, or the texts of a step, use a property that describes one run of the installer (`PATCH`, `LogonUser`, ...). A repair or uninstall gets the value of the first install. |
| <a id="ins4175"></a>`INS4175` | Warning | A step that runs in a repair or uninstall (or its `rollback` file, which also runs when the product is removed) uses a secret: a `password` field or another hidden property. Secrets are never saved, so the step fails in a repair and is skipped in an uninstall or rollback. |
| <a id="ins4176"></a>`INS4176` | Error | A `writeFile` step with `on: repair` writes a secret and replaces the file. A repair does not have the secret. Remove `repair` from `on`, or use `overwrite: never`. |
| <a id="ins4180"></a>`INS4180` | Info | An ETW manifest has no `resourceFile`, so `wevtutil` uses the `resourceFileName` and `messageFileName` written in the manifest: they must be the full paths of the installed file. |
| <a id="ins4181"></a>`INS4181` | Info | Performance counters are registered machine-wide with `lodctr.exe`; the counter DLL must stay in the install folder while they are registered. |
| <a id="ins4182"></a>`INS4182` | Warning | `instrumentation` is registered by LocalSystem commands that need administrator rights, but the package is per-user. |
| <a id="ins4183"></a>`INS4183` | Info | `installo lint`: a `files` source is not there, so errors that depend on the installed files were not checked. |
| <a id="ins4200"></a>`INS4200` | Warning | A merge module writes to `HKEY_LOCAL_MACHINE` but the package is per-user. |
| <a id="ins4201"></a>`INS4201` | Info | A merge module has custom actions, which run code during install and uninstall. Review them. |
| <a id="ins4202"></a>`INS4202` | Info | The language of a merge module differs from `product.language`. |
| <a id="ins4190"></a>`INS4190` | Warning | A service name does not contain the instance property (for example `[INSTANCEID]`), so a second instance cannot install a service with the same name. |
| <a id="ins4191"></a>`INS4191` | Warning | A firewall rule name is the same in every instance: removing one instance removes the rule of all of them. |
| <a id="ins4192"></a>`INS4192` | Warning | A registry key does not contain the instance property, so instances overwrite each other's values. |
| <a id="ins4193"></a>`INS4193` | Warning | A scheduled task, URL reservation or Event Log source is machine-wide and the same in every instance. |
| <a id="ins4194"></a>`INS4194` | Warning | An IIS application pool or site has the same name in every instance. |
| <a id="ins4195"></a>`INS4195` | Warning | A file association or URL protocol is registered by every instance; the last one installed wins. |
| <a id="ins4196"></a>`INS4196` | Warning | A machine environment variable is changed by every instance. |
| <a id="ins4197"></a>`INS4197` | Warning | Shortcuts have the same names in every instance and an instance without `productName` uses the same Start menu folder. |
| <a id="ins4210"></a>`INS4210` | Info | The `sql` scripts run during the install: the SQL Server must be reachable from the target computer then, and an ODBC driver must be installed there. Add ODBC Driver 18 for SQL Server as a prerequisite (see [SQL scripts](sql.md)). |
| <a id="ins4211"></a>`INS4211` | Warning | A `sql` connection with `auth: sql` has scripts for uninstall or repair. The password is never saved, so it must be passed again then; an uninstall from Apps and features cannot, and fails when such a script runs (unless `continueOnError` is true). |
| <a id="ins4212"></a>`INS4212` | Warning | A `sql` script is larger than 1 MB. A script travels inside an installer property while it runs; consider splitting it. |
| <a id="ins4213"></a>`INS4213` | Info | A `sql` connection uses Windows authentication: the scripts run as LocalSystem, which connects as the computer account to a remote server and as `NT AUTHORITY\SYSTEM` to the local one. That login needs the rights the scripts use. |
| <a id="ins4214"></a>`INS4214` | Warning | A `sql` connection has `trustServerCertificate: true`: the connection is encrypted but does not prove that it reaches the right server. |
| <a id="ins4215"></a>`INS4215` | Info | A database created by `createDatabase` is never dropped on uninstall. A failed install drops it only when this install created it and the login is a Windows one. |
| <a id="ins4216"></a>`INS4216` | Warning | A `sql` connection has `encrypt: false`: data and the SQL login are sent without protection. |
| <a id="ins4217"></a>`INS4217` | Warning | A `sql` connection has `createDatabase: true`, but none of its scripts runs on install or repair, so the database is never created. |
| <a id="ins4218"></a>`INS4218` | Info | Checks run only when the install starts: the classic UI and a silent install have no Next-time validation. |
| <a id="ins4219"></a>`INS4219` | Info | A `delete` step cannot be undone by a rollback or an uninstall. |
| <a id="ins4220"></a>`INS4220` | Info | Steps with `on: install` only are not repeated or undone by an upgrade: what they created stays and the new version takes ownership. |
| <a id="ins4221"></a>`INS4221` | Info | A step that creates files or folders is removed on uninstall automatically; `on: uninstall` on it only repeats it during removal. |
| <a id="ins4250"></a>`INS4250` | Warning | The product has `updates` but no `signing` section, so the updater cannot check the Authenticode signature of the downloaded MSI. Only the feed signature and the SHA-256 protect it. |
| <a id="ins4251"></a>`INS4251` | Warning | The updater files are packaged as found; this build does not sign them. Ship a signed updater build. |
| <a id="ins4252"></a>`INS4252` | Warning | The package can be installed per user, so the updater and its configuration sit in a folder the user can write to. |
| <a id="ins4360"></a>`INS4360` | Info | The prerequisite for the .NET runtime that `dotnet` custom actions need was added to the bundle. |
| <a id="ins4361"></a>`INS4361` | Warning | A deferred custom action runs as LocalSystem in a per-user package. Set `impersonate: true`. |
| <a id="ins4363"></a>`INS4363` | Info | A deferred custom action has no rollback action in the package, so its changes stay when a later step fails. |
| <a id="ins4364"></a>`INS4364` | Warning | `dotnet` custom actions need the .NET runtime, but no bundle is built, so nothing installs it. |

Severity of INS4010 depends on where `RemoveExistingProducts` is scheduled: a warning when it runs early (the supported setup Installo creates), an error otherwise, and always an error for a minor upgrade or patch (fixed `productCode`).

## INS5xxx: signing

| Code | Severity | Meaning |
|---|---|---|
| <a id="ins5001"></a>`INS5001` | Error | `signtool.exe` was not found. Install the Windows SDK or set `INSTALLO_SIGNTOOL` to its full path. |
| <a id="ins5002"></a>`INS5002` | Error | The signing options are invalid or incomplete: unknown provider, a missing field for the chosen provider, an unset environment variable for the PFX password, or the Artifact Signing dlib was not found. |
| <a id="ins5003"></a>`INS5003` | Error | Signing failed. The tool output follows, with secrets removed. |
| <a id="ins5004"></a>`INS5004` | Error | The timestamp server failed after all retries (3 attempts with growing delays). |
| <a id="ins5005"></a>`INS5005` | Error | A file to sign was not found. |
| <a id="ins5101"></a>`INS5101` | Warning | A PE file (`.exe`, `.dll`, `.sys`, `.ocx`) that will be packaged has no Authenticode signature. Sign it so AppLocker, WDAC and SmartScreen trust it. |

## INS6xxx: outputs

| Code | Severity | Meaning |
|---|---|---|
| <a id="ins6001"></a>`INS6001` | Warning | `outputs.winget` is on but no installer URL is set, so the winget manifest contains a placeholder URL. Set `outputs.wingetInstallerUrl`. The parser reports the same situation earlier as INS1026. |

SBOM, PSADT template, answer file, ADMX templates and PDF guide (`outputs.sbom`, `outputs.psadt`, `outputs.answers`, `outputs.admx`, `outputs.guide.pdf`):

| Code | Severity | Meaning |
|---|---|---|
| <a id="ins6301"></a>`INS6301` | Warning | Installed files could not be listed or hashed for the SBOM (missing source, unreadable file). Those files are not in the SBOM. |
| <a id="ins6302"></a>`INS6302` | Info | The SBOM was written without a project file (`installo outputs <msi>` without a YAML), so it has no installed files. Pass the `installo.yaml`. |
| <a id="ins6303"></a>`INS6303` | Warning | An installed `.deps.json` could not be read; its libraries are not in the SBOM. |
| <a id="ins6304"></a>`INS6304` | Warning | `SOURCE_DATE_EPOCH` is not a number of seconds and was ignored. |
| <a id="ins6310"></a>`INS6310` | Warning | The MSI could not be copied into the PSADT `Files` folder. Copy it by hand. |
| <a id="ins6311"></a>`INS6311` | Info | A secret property is not set by the PSADT script; supply it from a secure source. |
| <a id="ins6320"></a>`INS6320` | Info | A secret property is left empty in the answer file; set an environment variable with its name or pass it on the command line. |
| <a id="ins6330"></a>`INS6330` | Warning | An `outputs.admx` policy writes to a key outside `Software\Policies` (or `Software\Microsoft\Windows\CurrentVersion\Policies`). Windows does not remove such a value when the policy is removed. |
| <a id="ins6340"></a>`INS6340` | Info | The PDF deployment guide (`outputs.guide.pdf`, `--pdf`) was not written because the text has a character the standard PDF fonts cannot show (for example Hebrew). The Markdown guide has the full text. |

### INS64xx: MSIX

The MSIX output (`outputs.msix`, `installo outputs --msix`). See [msix.md](msix.md).

| Code | Severity | Meaning |
|---|---|---|
| <a id="ins6401"></a>`INS6401` | Warning | No `outputs.msix.publisher`, so `CN=<manufacturer>` is used. The publisher must equal the subject of the signing certificate. |
| <a id="ins6402"></a>`INS6402` | Info | `makeappx.exe` was not found (Windows SDK, or `INSTALLO_MAKEAPPX`). The MSIX was not packed; the unpacked folder `msix-layout` is left in the outputs folder. |
| <a id="ins6403"></a>`INS6403` | Error | `makeappx.exe` failed; its output follows. |
| <a id="ins6404"></a>`INS6404` | Info | The MSIX is not signed (no `signing` section, or `--no-sign`). Windows installs only signed packages. |
| <a id="ins6405"></a>`INS6405` | Error | The package has no `.exe`, so no application can be declared. |
| <a id="ins6406"></a>`INS6406` | Error | The MSIX needs the project file: pass the `installo.yaml` to `installo outputs`. |
| <a id="ins6407"></a>`INS6407` | Error | The package folder could not be written. |
| <a id="ins6409"></a>`INS6409` | Warning | A file uses a name the MSIX reserves (`AppxManifest.xml`, `AppxBlockMap.xml`, `[Content_Types].xml`, `Assets\Square44x44Logo.png` and the other generated logos) and is left out. |
| <a id="ins6410"></a>`INS6410` | Info | `product.icon` is not set or not a usable `.ico`, so the logos are a plain colored square. |
| <a id="ins6412"></a>`INS6412` | Info | Files are placed at the package root, not under `VFS` (`layout: root`). |
| <a id="ins6413"></a>`INS6413` | Info | The install scope is not used: an MSIX installs per user. |
| <a id="ins6414"></a>`INS6414` | Info | An MSIX has no features; the files of all features are included. |
| <a id="ins6415"></a>`INS6415` | Info | A program that only serves a file association or protocol became an application without a Start menu entry. |
| <a id="ins6420"></a>`INS6420` | Info | A shortcut was not converted: its target is not an installed `.exe`, it is a desktop or startup shortcut, or it has arguments or a start-in folder. |
| <a id="ins6423"></a>`INS6423` | Info | Extra verbs, arguments and icons of file associations and protocols are not converted. |
| <a id="ins6430"></a>`INS6430` | Warning | A service is not declared (its account is not LocalSystem, LocalService or NetworkService, or its executable is not in the package), or is declared without its arguments, dependencies, recovery or delayed start. |
| <a id="ins6431"></a>`INS6431` | Warning | Registry values are not in the package: not below `SOFTWARE`, not HKLM or HKCU, with an installer reference such as `[INSTALLDIR]`, or not a valid value of their type. |
| <a id="ins6432"></a>`INS6432` | Warning | `environment` changes are not applied. |
| <a id="ins6433"></a>`INS6433` | Warning | `scripts` do not run. |
| <a id="ins6434"></a>`INS6434` | Warning | `iis` is not applied. |
| <a id="ins6435"></a>`INS6435` | Warning | `certificates` are not added to the stores. |
| <a id="ins6436"></a>`INS6436` | Warning | `fonts` are not registered. |
| <a id="ins6437"></a>`INS6437` | Warning | A COM class is not declared (a .NET class, or its server is not in the package), or type libraries and interfaces are not registered. |
| <a id="ins6438"></a>`INS6438` | Warning | ETW providers and performance counters (`instrumentation`) are not registered. |
| <a id="ins6439"></a>`INS6439` | Warning | A firewall rule is not declared (no program, the program is not in the package, or it limits remote addresses), or `urlReservations` are not created. |
| <a id="ins6440"></a>`INS6440` | Warning | `scheduledTasks` are not created. |
| <a id="ins6441"></a>`INS6441` | Warning | `permissions` are not applied. |
| <a id="ins6442"></a>`INS6442` | Warning | `configEdits` and `iniFiles` are not applied. |
| <a id="ins6443"></a>`INS6443` | Warning | `eventLogs` sources are not registered. |
| <a id="ins6444"></a>`INS6444` | Warning | `contextMenu` entries are not created. |
| <a id="ins6445"></a>`INS6445` | Warning | `mergeModules` are not merged. |
| <a id="ins6446"></a>`INS6446` | Warning | `prerequisites` are not installed. |
| <a id="ins6447"></a>`INS6447` | Warning | `instances` are not supported. |
| <a id="ins6448"></a>`INS6448` | Info | The installer UI, properties, features and upgrade settings do not exist in an MSIX. |
| <a id="ins6450"></a>`INS6450` | Warning | `drivers` are not installed: an MSIX cannot contain drivers. |
| <a id="ins6451"></a>`INS6451` | Warning | `sql` scripts do not run. |
| <a id="ins6452"></a>`INS6452` | Warning | `checks` and `steps` do not run: an MSIX has no custom actions. |
| <a id="ins6453"></a>`INS6453` | Info | Services (`desktop6:Service`), COM servers (`com:ComServer`) or firewall rules (`desktop2:FirewallRules`) are declared in the manifest. Services add the `packagedServices` capability (and `localSystemServices`), raise the minimum Windows version to 10.0.19041.0, and need an administrator to install the package. |
| <a id="ins6454"></a>`INS6454` | Info | Registry values are in the package: HKLM in `Registry.dat`, HKCU in `User.dat`. |
| <a id="ins6455"></a>`INS6455` | Error | The `.msixbundle` was not written: a package listed in `bundle` does not exist, or `makeappx bundle` failed. |
| <a id="ins6456"></a>`INS6456` | Info | The `.appinstaller` file was written. |

Signing the MSIX uses the same codes as the MSI (INS5001 to INS5005). A publisher that differs from the certificate subject shows up as INS5003 with the `signtool` message.

Transforms (`installo transform`):

| Code | Severity | Meaning |
|---|---|---|
| `INS6101` | Error | A property name is not public (it has lower case letters). Only upper case names can be set from outside the package. |
| `INS6102` | Warning | The property is used by a custom action but is not in `SecureCustomProperties`, so elevated installs ignore the value. |
| `INS6103` | Warning | The property is not defined in the MSI; the transform adds it, but it only matters if something reads it. |
| `INS6105` | Error | The feature to disable does not exist. |
| `INS6106` | Error | The modified database has no differences, so no transform was written. |
| `INS6107` | Error | An MSI or MST could not be read or written. |
| `INS6108` | Error | The transform could not be applied to the MSI. |
| `INS6109` | Warning | ICE validation of the transformed package was skipped (no `darice.cub`). |
| `INS6110` | Error | Nothing to change was requested. |
| `INS6111` | Info | An empty value removes the property. |
| `INS6150` | Error | A YAML transform removes a registry value that is not in the MSI. |
| `INS6151` | Error | A YAML transform removes a shortcut that is not in the MSI. |
| `INS6152` | Error | A YAML transform disables a file that is not in the MSI, or a file name that is not unique. |
| `INS6153` | Warning | A disabled file shares its component with other files, so those are not installed either. |

Patches (`installo patch`):

| Code | Severity | Meaning |
|---|---|---|
| `INS6201` | Error | Baseline and target have different ProductCodes (set `product.productCode` to one GUID in the YAML, or use `--align-product-code`). |
| `INS6202` | Error | Different UpgradeCodes. |
| `INS6203` | Error | The version did not increase in the first three fields. |
| `INS6204` | Error | A component of the baseline is missing from the target. |
| `INS6205` | Error | A component key path changed. |
| `INS6206` | Error | A file moved to another component. |
| `INS6207` | Error | A new file has a sequence number that is not after all baseline files. |
| `INS6208` | Error | An existing file has a different sequence number in the target. |
| `INS6209` | Error | The platform differs. |
| `INS6210` | Error | `PatchWiz.dll` was not found (Windows SDK, component "MSI Tools"). |
| `INS6211` | Error | PatchWiz failed; the message carries its error code and log. |
| `INS6212` | Error | An MSI or MSP could not be read. |
| `INS6213` | Info | The target ProductCode was rewritten to the baseline one in a temporary copy. |
| `INS6220` | Error | The patch could not be applied to an administrative image of the baseline. |
| `INS6221` | Error | The patched administrative image differs from an image of the target. |
| `INS6222` | Warning | Offline patch validation could not run. |
| `INS6250` | Error | `patch.alignProductCode` is set but the baselines have different ProductCodes. |

## INS7xxx: Sandbox lifecycle test

| Code | Severity | Meaning |
|---|---|---|
| <a id="ins7001"></a>`INS7001` | Error | A lifecycle step (baseline install, install, upgrade, modify-remove, modify-add, repair, uninstall or rollback) failed. Exit codes 0 and 3010 (reboot required) count as success; the rollback step must end with 1603. The message names the step and its log file. |
| <a id="ins7002"></a>`INS7002` | Error | The test script inside the Sandbox failed. |
| <a id="ins7003"></a>`INS7003` | Warning | Something was left behind after uninstall that was not present before the first install (a file, a registry entry, a service and so on). |
| <a id="ins7010"></a>`INS7010` | Error | An `expect` assertion did not hold. The message names the step, the assertion and what was found. After uninstall it means the thing is still there. The test fails. |
| <a id="ins7011"></a>`INS7011` | Error | An `expect` assertion could not be evaluated, for example a `[Property]` that is not in the install log. The test fails. |
| <a id="ins7012"></a>`INS7012` | Warning | An `expect` assertion was skipped: its step failed, or it is bound to `upgrade` and no baseline MSI was given. |
| <a id="ins7020"></a>`INS7020` | Error | `installo test --modify`: a file that only the removed optional features install was still present after `REMOVE`. |
| <a id="ins7021"></a>`INS7021` | Error | `installo test --modify`: a file that the remove step deleted was not brought back by `ADDLOCAL`. |
| <a id="ins7022"></a>`INS7022` | Error | `installo test --rollback`: the forced failure did not run, so the rollback was not tested. Read `rollback.log`. |
| <a id="ins7023"></a>`INS7023` | Error | `installo test --rollback`: something was left behind by the rolled back install (a file, a registry entry, a service and so on). |

## INS8xxx: log analysis and installed product check

These come from `installo log` and `installo doctor`, which inspect a finished install instead of a project. See the [CLI reference](cli.md#installo-log) and the [troubleshooting recipe](cookbook.md#troubleshoot-a-failed-install-with-installo-log).

| Code | Severity | Meaning |
|---|---|---|
| <a id="ins8001"></a>`INS8001` | Error | `installo log`: the logged operation failed. The message names the failing action, the exit code and a suggested fix. |
| <a id="ins8002"></a>`INS8002` | Warning | `installo log`: the log has no final result. It may be cut off or not a verbose log (use `msiexec /l*v`). |
| <a id="ins8003"></a>`INS8003` | Warning | `installo log`: the operation succeeded but a restart is required (exit code 3010 is not a failure). |
| <a id="ins8004"></a>`INS8004` | Warning | `installo log`: files were in use. Close the application or allow Restart Manager to restart it. |
| <a id="ins8101"></a>`INS8101` | Error | `installo doctor`: no installed product matches the product code, UpgradeCode or name. Per-user products of other users are not visible. |
| <a id="ins8102"></a>`INS8102` | Error | `installo doctor`: the install state is not `DEFAULT`, so the product is partly installed or advertised only. |
| <a id="ins8103"></a>`INS8103` | Error | `installo doctor`: the cached MSI under `C:\Windows\Installer` is missing or not registered. Repair and uninstall fail until the original MSI is available. |
| <a id="ins8104"></a>`INS8104` | Error | `installo doctor`: one or more components have a missing or broken key path. The next repair restores them. |
| <a id="ins8105"></a>`INS8105` | Warning | `installo doctor`: a restart is pending (file rename operations, Component Based Servicing or Windows Update). Install and uninstall can fail until the machine restarts. |
| <a id="ins8106"></a>`INS8106` | Warning | `installo doctor`: no Add/Remove Programs entry was found. |
| <a id="ins8107"></a>`INS8107` | Info | `installo doctor`: other installed products share the UpgradeCode. Side-by-side versions usually mean a broken upgrade. |
| <a id="ins8108"></a>`INS8108` | Info | `installo doctor`: more than one product matched the query; the first is inspected and the others are listed. |
| <a id="ins8109"></a>`INS8109` | Warning | `installo doctor`: the cached package could not be read. |
| <a id="ins8201"></a>`INS8201` | Info | `installo explain`: custom actions run code as SYSTEM (deferred, no impersonation). Review them before deploying. |
| <a id="ins8202"></a>`INS8202` | Info | `installo explain`: the MSI is not digitally signed. |
| <a id="ins8203"></a>`INS8203` | Info | `installo explain`: the package can request a restart (ScheduleReboot, ForceReboot or a REBOOT default). |

## INS9xxx: import

Codes of `installo import` (WiX, MSI, Inno Setup and Visual Studio setup projects).

| Code | Severity | Meaning |
|---|---|---|
| <a id="ins9001"></a>`INS9001` | Error | The source file or folder does not exist, or holds no WiX source. (A warning when one file of a multi-file source is missing.) |
| <a id="ins9002"></a>`INS9002` | Error | A WiX source file is not well-formed XML. |
| <a id="ins9003"></a>`INS9003` | Warning | A preprocessor variable could not be resolved and was left as written. |
| <a id="ins9004"></a>`INS9004` | Warning | A preprocessor include or conditional could not be processed exactly. |
| <a id="ins9010"></a>`INS9010` | Warning | Something was imported approximately. Check the import report. |
| <a id="ins9011"></a>`INS9011` | Warning | Something could not be mapped to Installo. Check the import report. |
| <a id="ins9012"></a>`INS9012` | Warning | Required information was missing in the source and a value was generated. |
| <a id="ins9020"></a>`INS9020` | Error | A table or stream of the MSI could not be read. |
| <a id="ins9021"></a>`INS9021` | Warning | A file of the MSI could not be extracted from its cabinet or source folder. |
| <a id="ins9022"></a>`INS9022` | Warning | The UpgradeCode of the MSI was kept. Changing it would break upgrades of installed copies. |
| <a id="ins9030"></a>`INS9030` | Error | The generated YAML does not parse. This is a bug in the importer; please report it. |
| <a id="ins9040"></a>`INS9040` | Error | The source holds no product, package or bundle that can be imported (for example a merge module). |
| <a id="ins9050"></a>`INS9050` | Error | The source file is not a valid Inno Setup script or Visual Studio setup project (for example unbalanced braces). |
| <a id="ins9051"></a>`INS9051` | Warning | The UpgradeCode was taken from the Inno Setup AppId. Installed Inno copies are not upgraded by the MSI. |

## INS95xx: repackage

Codes of `installo repackage`. The generic import codes `INS9010` (approximated) and `INS9011` (not mapped) are also used; their messages name the area of the report.

| Code | Severity | Meaning |
|---|---|---|
| <a id="ins9501"></a>`INS9501` | Error | The capture file (`capture.json`) is missing or is not valid JSON, or a captured file could not be copied into the output folder (then a warning). |
| <a id="ins9502"></a>`INS9502` | Error | The capture holds no installed files that can be packaged (nothing under Program Files, ProgramData or the user profile after noise was removed). Check the silent arguments. |
| <a id="ins9520"></a>`INS9520` | Warning | The installer asked for a restart (exit code 3010 or 1641, or pending-restart markers appeared). Changes that Windows applies at the next boot are missing from the capture. |
| <a id="ins9521"></a>`INS9521` | Warning | The installer ended with an exit code other than 0, 1641 or 3010, or the capture script reported an error. The capture may be incomplete. |
| <a id="ins9522"></a>`INS9522` | Warning | The installer or a child process was still running at the timeout. The capture may be incomplete. |
| <a id="ins9530"></a>`INS9530` | Error | The generated YAML does not parse. This is a bug in the converter; please report it. |

## ICE codes

Validation uses Microsoft's own ICE rules (`darice.cub` from the Windows SDK), the same way Orca and `msival2` do. Messages keep their original names, such as `ICE03` or `ICE61`, and carry the severity and text that Microsoft defines. Their meaning is documented by Microsoft under "Windows Installer ICE reference". You can hide specific ones with `installo validate --suppress ICE03,ICE61`; suppress only after you understand the rule.
