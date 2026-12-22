# Installo server protocol

`installo serve` is the backend of Installo Studio and of any editor extension. One process serves one editor.

- **Transport:** JSON-RPC 2.0 over stdin and stdout, with LSP `Content-Length` framing.
  Each message is `Content-Length: <bytes>\r\n\r\n` followed by that many bytes of UTF-8 JSON.
  A `Content-Type` header is accepted and ignored.
- **stdout carries only the protocol.** Logs go to stderr.
- **Lifetime:** the server stops on `exit`, or when stdin closes (exit code 0). `exit` without a prior
  `shutdown` returns exit code 1, as the LSP specification asks.
- **Positions:** zero-based `line` and `character`, where `character` counts UTF-16 code units. The server
  announces `positionEncoding: "utf-16"`. Lines end with LF, CRLF or a lone CR. A position past the end of a line
  means the end of that line.
- **Paths and URIs:** documents are identified by `file:` URIs. Operations also accept plain absolute paths.
- **Casing:** JSON property names are camelCase and enums are camelCase strings.

## Versioning

The protocol version is `major.minor` (`InstalloServer.ProtocolVersion`, currently `1.1`).

- A new optional field or method bumps the minor version. A removed or changed one bumps the major version.
- The client states its version in `initialize` (`initializationOptions.protocolVersion`) or in `installo/version`.
  A different **major** version is refused with error `-32001` (`VersionMismatch`). The error `data` holds
  `serverProtocolVersion` and `clientProtocolVersion`. A different minor version is accepted.
- `installo/version` works at any time, also before `initialize`.

## Errors

Every failure becomes a JSON-RPC error response, so a bad request never stops the server.

| Code | Meaning |
|---|---|
| -32700 | The message was not valid JSON (the response has `id: null`) |
| -32600 | Not a valid request (not an object, bad `id`), or the server is shutting down |
| -32601 | Unknown method |
| -32602 | Invalid or missing parameters (including a file that does not exist) |
| -32603 | Unexpected failure inside a handler |
| -32002 | Request before `initialize` |
| -32001 | Protocol major version mismatch |
| -32800 | The request was cancelled with `$/cancelRequest` (or superseded, for `installo/preview`) |
| -32010 | The operation could not run for a reason the user can fix. `message` is readable, `data.reason` is a stable key |

Known `data.reason` values: `previewDllMissing`, `previewExportMissing`, `previewTimeout`, `previewNoImage`,
`testUnavailable`, `testFailedToRun`, `msiMissing`.

Notifications with unknown names are ignored. Requests run concurrently, except that notifications (text changes)
are applied in order before the next message is read.

## Cancellation

`$/cancelRequest` with `{ "id": <request id> }` cancels a running request. The request answers with error `-32800`.
`installo/build` checks for cancellation between steps (a running step, such as the MSI write, completes first).
`installo/test` stops waiting for the Sandbox.

## Diagnostic object

Results of `installo/*` methods use this shape. LSP methods use the standard LSP `Diagnostic`.

```json
{
  "code": "INS1006",
  "severity": "error",
  "message": "...",
  "file": "C:\\proj\\installo.yaml",
  "line": 6,
  "column": 16,
  "range": { "start": { "line": 5, "character": 15 }, "end": { "line": 5, "character": 25 } },
  "href": "https://github.com/shirel11/installo/blob/main/docs/diagnostics.md#ins1006"
}
```

`severity` is `error`, `warning` or `info`. `line` and `column` are 1-based, as in the CLI output. `range` is the
zero-based UTF-16 LSP range and is present when the text of the document is known. `file`, `line`, `column` and
`range` are absent for diagnostics without a location (for example ICE findings).

## LSP subset

### `initialize`

Result: `capabilities` with `positionEncoding: "utf-16"`, `textDocumentSync` (open/close, full sync, save),
`hoverProvider`, `completionProvider` (trigger characters `:`, space, `/`, `\`, `-`) and
`documentSymbolProvider`; `serverInfo { name, version }`; and `installo { protocolVersion }`.
Optional `initializationOptions.protocolVersion` is checked as described under Versioning.

### `initialized`, `shutdown`, `exit`

As in LSP. `shutdown` answers `null`. After `shutdown` every other request fails with `-32600`.

### `textDocument/didOpen`, `didChange`, `didClose`, `didSave`

Full text sync (`change: 1`). Incremental changes (with `range`) are also applied if a client sends them.
The server keeps the text of open documents. `installo/model`, `installo/build` and `installo/test` use that text
(unsaved edits included) when you pass the `uri` of an open document.

### `textDocument/publishDiagnostics` (server to client)

Sent after `didOpen` and `didSave` at once, and after `didChange` once the document has been quiet for 250 ms
(later edits cancel the pending run). The list holds:

- parser diagnostics (`INS1xxx`) with their line and column,
- fast lint findings: the source file problems found by resolving the `files:` entries (missing folders, empty globs).
  Nothing is written and no binary is opened.

Each LSP diagnostic has `range` (the token that starts at the reported position), `severity`
(error 1, warning 2, information 3), `code` (`INS1002`), `source` (`installo`), `message`, and
`codeDescription.href` pointing to `docs/diagnostics.md#ins1002` in the repository. `didClose` publishes an empty list.

### `textDocument/hover`

Hover on a key shows the description, type, allowed values and default from `schema/installo.schema.json`
(embedded in the server), for example `product.upgradeCode`. Hover on an enum value also shows `Value <x>` with the
description of that value when the schema has one (`x-enumDescriptions` or `const` branches). Result: `Hover` or `null`.

### `textDocument/completion`

Result: `CompletionList` (`isIncomplete: false`). Items come from the text before the cursor:

- **Keys:** the properties valid in the mapping at the cursor, without keys that are already present. Inside an item
  of `services:` that offers `account`, `start`, and so on. Directly under a sequence key the items insert `- key: `.
  Required keys sort first.
- **Values:** the enum values of the key (`start: ` offers `auto`, `delayedAuto`, ...) and `true` and `false` for booleans.
- **Feature ids:** for `feature` and `features`, the `id` values of the `features:` list.
- **Files and folders:** for `source`, `target`, `program`, `file`, `icon`, `license`, `logo`, `baseline` and
  `pfxFile`, the entries of the folder named by the typed value, relative to the folder of the YAML file
  (folders end with `/`, at most 200 entries).

Completion works on half typed text because it reads the structure by indentation, not with the YAML parser.

### `textDocument/documentSymbol`

Result: hierarchical `DocumentSymbol[]`. Top-level keys (`product`, `files`, `services`, ...) are the roots.
Their children are the items of a sequence (named by `name`, `id`, `source`, ... of the item) or the fields of a
mapping. `range` covers the whole section.

## Installo methods

Operations that take a project accept `uri` (a document URI; the text of the open document is used when there is
one) or `path` (a file, or a folder that contains `installo.yaml`), and optionally `text` to override the content.
Relative paths inside the YAML resolve against the folder of the YAML file.

### `installo/version`

Params: `{ "protocolVersion": "1.0" }` (optional). Result:
`{ "protocolVersion": "1.0", "serverVersion": "...", "name": "installo-server" }`.
A different major version fails with `-32001`.

### `installo/model`

Params: project source. Result:

```json
{ "ok": true, "path": "C:\\proj\\installo.yaml", "model": { "...": "the parsed InstalloProject" }, "diagnostics": [] }
```

`model` is absent when parsing produced errors. `ok` is true when there is a model and no error diagnostic.
The model has the same property names as the C# record (`product`, `platform`, `scope`, `installDir`, `files`,
`shortcuts`, `registry`, `environment`, `services`, `features`, `upgrade`, `properties`, `ui`, `signing`,
`outputs`, `firewall`, `permissions`, ...) in camelCase, with enums as camelCase strings.

### `installo/build`

Runs the same pipeline as `installo build`: parse, signing options, sign or scan binaries, build, ICE, Upgrade Guard,
sign the MSI, outputs. Stops at the first step with errors.

Params: project source, plus optional `output`, `intermediate`, `baseline` (paths; a relative path resolves against the folder of the project file, not the server working folder), and booleans `noValidate`,
`noSign`, `noOutputs`, `warnAsError`.

Progress: before each of the 8 steps the server sends the notification `installo/progress`:

```json
{ "requestId": 7, "operation": "build", "step": 4, "total": 8, "message": "Building Acme-1.5.0-x64.msi" }
```

Result:

```json
{ "success": true, "msiPath": "C:\\proj\\out\\Acme-1.5.0-x64.msi", "bundlePath": null, "upgradeReportPath": null,
  "outputs": [], "diagnostics": [] }
```

`bundlePath` (the `setup.exe`) is present only when the project has `prerequisites`; it is built as part of step 7, so the steps still run 1 to 8. `success` is false (and `msiPath` absent) when any step produced errors; the diagnostics say why. A failed build
is a normal result, not a JSON-RPC error. Builds run one at a time. Cancellable.

### `installo/validate`

Params: `{ "msi": "...", "cub": "...", "suppress": ["ICE03"], "includeInfo": false }` (all but `msi` optional).
Result: `{ "success": true, "diagnostics": [] }` with the ICE findings.

### `installo/diff`

Params: `{ "previous": "old.msi", "current": "new.msi" }`. Result:
`{ "success": true, "diagnostics": [], "report": "# Upgrade report\n..." }`. The diagnostics are the Upgrade Guard
findings, `report` is the markdown report of `installo diff`.

### `installo/test`

Runs the install, repair and uninstall lifecycle in Windows Sandbox. Params: project source (the MSI is the default
build output of that project) or `{ "msi": "..." }`, plus optional `baseline`, `timeoutMinutes` (default 15) and
`keepOpen`, the booleans `modify` (remove the optional features and add them back after the install) and `rollback`
(an extra run with a forced late failure that must leave the machine clean; steps `modify-remove`, `modify-add` and
`rollback`, see [Testing](../../docs/testing.md#modify-and-rollback)) and `properties`, an object of MSI public property names (upper case, for example `PFX_PASSWORD`) to string
values that are passed to the install (and baseline install) step only. Invalid names or non-string values give
`-32602`. Values may be secrets: they are not echoed, and the host deletes its copy when the run ends; see
[Testing](../../docs/testing.md#passing-properties). Progress notifications have `operation: "test"` and 4 steps. Result:

```json
{ "started": true, "success": false, "logsFolder": "C:\\Temp\\installo-test-ab12cd34\\logs",
  "steps": [ { "name": "install", "exitCode": 0, "succeeded": true, "log": "install.log" } ],
  "leftovers": [], "error": "", "diagnostics": [] }
```

With `modify` the result also has `"modify": { "removed": ["Docs"], "filesGone": [], "stillPresent": [], "notRestored": [] }`,
with `rollback` it has `"rollback": { "triggered": true, "leftovers": [] }` (both `null` when not requested). The
`rollback` step has `succeeded: true` only for exit code 1603.

Diagnostics: `INS7001` failed step, `INS7002` script failure, `INS7003` leftover after uninstall, `INS7020` files of
removed features still present, `INS7021` files not restored by the add step, `INS7022` forced failure did not run,
`INS7023` leftover after the rolled back install. When the YAML has
parse errors the result is `{ "started": false, "success": false, "diagnostics": [...] }`.
Error `-32010` when Sandbox is not installed, is already running, the MSI is missing, or the wait timed out.
Cancellable (the server stops waiting; the Sandbox window is left to the user).

### `installo/tryUi`

Opens the interactive trial of the installer UI: the real native window (developer preview build of `InstalloEmbeddedUi.dll`, in a
separate `rundll32` process) with the project's pages, navigation, validation and rules. Nothing is installed and nothing on the
machine changes; the progress is simulated and a `run` only shows a notice. A new trial closes the previous trial window.

Params: `{ "uri" | "path" | "text": ..., "mode": "install", "language": "en", "theme": "light" }`. All optional except the document.
`mode` is `install` (default) or `upgrade`, `theme` is `light` or `dark` (default: follows Windows), `language` is one of the 11
built-in languages (default: the product language). A bad `mode` or `theme` gives `-32602`.

Result, after the window is on screen: `{ "started": true, "error": null }`. When it could not open (no document or the document
does not parse, the preview DLL is missing, the window ended early) the result is `{ "started": false, "error": "<text>" }`.

### `installo/preview`

Renders one page of the embedded installer UI to PNG with the developer preview build of `InstalloEmbeddedUi.dll`,
in a separate `rundll32` process (a crash of the DLL cannot take the server down).

Params: `{ "uri": "file:///.../installo.yaml", "page": "welcome", "lang": "en", "dark": false, "scale": 1.0,
"platform": "x64", "percent": 42, "upgradeFromOld": false, "shield": false }`.
`page` is one of `welcome`, `license`, `folder`, `features`, `ready`, `maint`, `progress`, `ok`, `fail`, `cancel`, or
`custom:<id>` for a page of the project's `pages:` list (the id must match `^[A-Za-z_][A-Za-z0-9_]{0,71}$` and exist
in the document, otherwise `-32602`). Only `page` is required. `lang` is one of the 11 built-in languages (`en`, `he`, `de`, `fr`, `es`, `it`, `pt-BR`, `ru`, `ar`, `ja`, `zh-CN`; another value gives `-32602`); when it is missing, the product
language of the document decides (falling back to `en`). `scale` is a factor from 0.5 to 4 (1 = 100 percent): the page is drawn at that DPI, so `scale: 2` gives an image twice as wide and high.

`uri` (or `path`, or `text`, resolved like the other `installo/*` methods: the open document wins over the file) selects the
project to draw. The page is drawn with the real data of that project, derived by the same code as the build: product
name, version, manufacturer, the default install folder, `ui.logo`, the license (`.rtf` as is, `.md` and `.txt` converted)
and the custom pages (the same `pages.json` the build embeds). The shield on the Ready page follows `scope` (`shield`
is used only when there is no project). Logo and license paths resolve against the folder of the YAML file and are used
only when the file exists with the expected extension (`.png`, `.rtf`, `.md`, `.txt`); otherwise they are left out and
named in `warnings`. When there is no document, or it does not parse, sample text is drawn instead and `usedSample` says so.

Result: `{ "mimeType": "image/png", "png": "<base64>", "width": 640, "height": 480, "cached": false,
"usedSample": false, "reason": null, "sampleParts": [], "style": "modern", "warnings": [] }`.

- `usedSample` is true when the whole page shows sample text; `reason` is then `noDocument` (no `uri`, `path` or `text`) or a
  short message such as `The document could not be parsed: ...`. `sampleParts` lists the parts that are sample text
  (`all`, or `license` when the project has no license file but the License page was asked for). A custom page cannot be
  drawn without a readable document (`-32602`).
- `style` is the `ui.style` of the project (`modern`, `classic` or `none`); the preview always draws the modern UI.
- Results are cached by a hash of all inputs: the page options, the DLL file (path, size, write time), and for a project
  the product fields, install folder, shield, the logo file (path, size, write time), and the contents of the license and of
  the page definition. An edit of the document that changes none of these is served from the cache.
- The project reaches the DLL in a scratch file (the DLL splits its command line at spaces), which is deleted after the render.
- A request waits 150 ms before it starts; a newer request with the same inputs replaces it and the older one
  answers `-32800`. Up to two renders run at the same time.
- A render that takes more than 10 seconds is killed (`-32010`, `data.reason` `previewTimeout`).
- If the DLL is not built, or was built without the preview export, the error `-32010` explains it and says to run
  `src\Native\EmbeddedUi\build-native.ps1` (it always builds the preview copy into `bin\<arch>\Preview`).
- The DLL is searched in the same places as the build (`INSTALLO_EMBEDDED_UI_DIR`, next to the tool, the repository
  `src\Native\EmbeddedUi\bin` folder).

### `installo/inspectProject`

Reads a solution or project file as plain XML (no MSBuild evaluation) and describes the projects in it. Params:
`{ "uri": "file:///.../installo.yaml", "path": "..\\App\\App.sln" }`. `path` is a `.sln`, `.slnx`, `.csproj`, `.vbproj` or
`.fsproj` file. A relative `path` resolves against the folder of the document `uri`, or the server's working folder
when there is no `uri`. All returned paths use forward slashes and are relative to that same folder.

Result (null fields are present as `null`):

```json
{ "kind": "solution", "main": 0,
  "projects": [ { "path": "src/App/App.csproj", "name": "App", "assemblyName": "App", "outputType": "winexe",
    "appKind": "desktop", "product": "My App", "company": "Acme", "version": "1.2.3", "description": null,
    "icon": "src/App/app.ico", "targetFramework": "net8.0-windows", "runtimeIdentifier": "win-x64",
    "selfContained": true, "publishDir": "src/App/bin/Release/net8.0-windows/win-x64/publish/",
    "publishDirExists": false, "exeName": "App.exe" } ] }
```

- `kind` is `solution` or `project`. `main` is the index of the best application project: desktop first, then console,
  then service and ASP.NET, then worker; test projects (`IsTestProject`, names ending `.Tests` or `.Test`, xunit,
  nunit or MSTest references) are skipped.
- `outputType` is `exe`, `winexe` or `library`. `appKind` is `desktop`, `console`, `service`, `aspnet`, `worker`
  or `library`. `exeName` is `AssemblyName + ".exe"` for `exe` and `winexe`, else `null`.
- Values come from the project plus every `Directory.Build.props` from the project folder up to the solution or
  repository root (the project wins). Property groups and properties with a `Condition` are ignored.
- With several `TargetFrameworks` the first windows one is used, else the first.
- `publishDir` is `PublishDir` when set, else `bin/Release/<tfm>/<rid>/publish/` (without `<rid>` when there is none).
- Error `-32602` for a missing file or an unsupported extension.

### `installo/scanFolder`

Looks inside a folder, for example a publish folder. Params: `{ "uri": "...", "folder": "bin/Release/publish" }`.
Relative `folder` resolves like `path` above.

Result:

```json
{ "exists": true, "fileCount": 120, "totalBytes": 48211003,
  "executables": [ { "path": "App.exe", "productName": "My App", "companyName": "Acme",
    "fileDescription": "My App", "fileVersion": "1.2.3.0", "hasIcon": true } ],
  "icons": [ "res/app.ico" ] }
```

- `path` and `icons` are relative to the folder. `executables` lists every `.exe` except `createdump.exe`; the most
  likely main application is first (name equal to the project folder name when the folder is a `bin/.../publish`
  folder, then the largest). The version fields are `null` when absent.
- `hasIcon` is true when the executable has an icon resource. The walk stops at 20000 files.
- A missing folder gives `{ "exists": false, "fileCount": 0, "totalBytes": 0, "executables": [], "icons": [] }`.

### `installo/resolveFiles`

Lists what a `files:` rule would include, with the same code as the build (folder, single file or glob, minus
excludes). Params: `{ "uri": "...", "source": "bin/Release/publish", "exclude": ["*.pdb"] }`. `source` is relative
to the folder of the document `uri` (the working folder without `uri`).

Result: `{ "files": [ { "path": "App.exe", "size": 1234 } ], "total": 120 }`. `path` is relative to the source folder
with forward slashes. `files` holds at most 2000 entries; `total` is the full count. A source that matches nothing
gives an empty list.

### `installo/readImage`

Reads an icon or logo for Studio, which cannot read files itself. Params: `{ "uri": "...", "path": "Resources/app.ico" }`,
with `path` relative to the folder of the document `uri`.

Result: `{ "mimeType": "image/x-icon", "data": "<base64>" }` for `.ico`, `.png`, `.jpg`, `.bmp` and `.gif` files up to
2 MB, and for `.exe` and `.dll` files (their first icon, as an .ico), else `null` (missing file, other type or too large).

### `installo/detectVersion`

The real version of a program, for the Product screen ("version from the program"). Params: `{ "path": "bin/App.exe", "uri"?: "..." }`, with `path` relative to the folder of the document `uri` (or absolute). It reads the Win32 FileVersion, then ProductVersion, then the assembly version; for a managed apphost (`App.exe` next to `App.dll`) it also reads the dll. A version of 0.0.0.0 counts as none.

Result: `{ "exists": true, "version": "1.2.3.0" | null, "source": "FileVersion" | "ProductVersion" | "Assembly" | null, "file": "<full path of the file it was read from>" | null }`. `version: null` means "no version resource": show a message, not 0.0.0.0. `installo/scanFolder` executables carry the same value in `fileVersion`.

### `installo/builtinTexts`

Every built-in installer text, grouped by screen, with the shipped value per language, for the Translations page. Params: `{ "languages"?: ["en", "he"] }` (culture names; omitted: every shipped language). Result: `{ "languages": [{ "culture", "name", "nativeName", "rtl" }], "groups": [{ "id": "welcome", "texts": [{ "key": "Eui.WelcomeTitle", "texts": { "en": "...", "he": "..." } }] }] }`. Group ids, in order: `buttons`, `welcome`, `license`, `folder`, `features`, `ready`, `maintenance`, `progress`, `done`, `error`, `filesInUse`, `disk`, `messages`. A `key` is the key of `ui.strings`; an edit is stored as `ui.strings.<culture>.<key>`.

### `installo/hashFile`

Computes the SHA-256 of a file, for the `sha256` of a custom required-software entry. Params: `{ "path": "redist/setup.exe", "uri"?: "..." }`,
with `path` relative to the folder of the document `uri` (or absolute).

Result: `{ "sha256": "<64 lowercase hex digits>", "size": 12345 }`. A missing file is `-32602`; a file that cannot be read is `-32010`.

### `installo/references`

The catalog of everything a field of the project can refer to, for the Studio's insert menus. Params: `{ "uri"?: "...", "path"?: "...", "text"?: "..." }`: the open document `uri` (its current text is used), or `path`, or just the YAML `text`. It reads the YAML tree, not the parsed model, so it works while the document has mistakes; empty or invalid YAML gives only the built-in groups.

Result:

```json
{
  "groups": [
    { "id": "variables", "title": "Variables", "items": [
      { "name": "env", "insert": "${env}", "kind": "variable", "type": "text", "description": "A variable of this project.", "value": "dev" } ] },
    { "id": "assets", "title": "Files (assets)", "items": [
      { "name": "logo", "insert": "${asset:logo}", "kind": "asset", "type": "image", "description": "The file assets/logo.png.", "value": "assets/logo.png" } ] },
    { "id": "texts", "title": "Translatable texts", "items": [
      { "name": "greeting", "insert": "${text:greeting}", "kind": "text", "type": "text", "description": "A text in: en, he.", "value": "Welcome" } ] },
    { "id": "fields", "title": "Answers from installer pages", "items": [
      { "name": "DB_SERVER", "insert": "[DB_SERVER]", "kind": "field", "type": "property", "description": "...", "value": "localhost", "page": "database", "label": "Server" } ] }
  ],
  "rules": { "propertyName": "^(?!INSTALLO_)[A-Z_][A-Z0-9_]{0,39}$", "propertyNameMaxLength": 40, "reservedPropertyNames": ["ADDLOCAL", "..."] }
}
```

Groups, always in this order (a group can be empty): `variables`, `assets`, `texts`, `builtin`, `fields`, `searches`, `features`, `services`, `accounts`.

| Item member | Meaning |
|---|---|
| `name` | Short name for a list. |
| `insert` | The exact text to put in the field. |
| `kind` | `variable`, `asset`, `text`, `builtin`, `field`, `search`, `feature`, `service` or `account`. |
| `type` | For filtering: `text`, `path`, `icon`, `image` (assets by extension: `.ico` icon; `.png`, `.jpg`, `.bmp`, `.gif`, `.svg` image; `.txt`, `.md`, `.rtf` text; else `other`), `property`, `feature`, `service`, `account`. |
| `description` | A friendly sentence. |
| `value` | Optional: the variable value, the asset path, the default-language text, a field default, the service account. |
| `page`, `label` | Only for `field` items: the page id (or `ui.screens.<name>`) and the label the end user sees. |

`builtin` lists `[INSTALLDIR]`, `[ProductName]`, `[ProductVersion]`, `[Manufacturer]`, `[ProgramFiles]` (installDir only) and the folders (`ProgramFilesFolder`, `ProgramFiles64Folder`, `CommonFilesFolder`, `CommonAppDataFolder`, `LocalAppDataFolder`, `AppDataFolder`, `WindowsFolder`, `SystemFolder`, `System64Folder`, `TempFolder`, `DesktopFolder` and more). `searches` lists `[INSTALLO_REQn]`, the property each `requirements.installed` search sets. `accounts` lists Users, Administrators, Everyone, SYSTEM, Local Service, Network Service, Authenticated Users and `NT SERVICE\<name>` for each defined service.

`rules.propertyName` is the rule for the id of a page field (a public property name); see `docs/ui-blocks.md`. Neither `uri`, `path` nor `text` is `-32602`.

## Tool methods (protocol 1.1)

These wrap the other commands of the command line tool. List results are objects with a named array. Path
parameters (`path`, `msi`, `output` and so on) are resolved against the folder of the project file named by `uri`
(`sign` and `outputs` also accept the project `path`), otherwise against the server's working directory.
Argument problems are `-32602`.
Operations that run an external step (`sign`, `outputs`, `patch`, `transform`) report `installo/progress`
(operation name equals the method name) and honor `$/cancelRequest`. Diagnostics use the diagnostic object above.

| Method | Params | Result |
|---|---|---|
| `installo/import` | `kind` (`wix`, `msi`, `inno`, `vdproj`), `path`, `output?` | `{success, yaml, report, diagnostics}` |
| `installo/templates` | none | `{templates: [{id, title, description}]}` (`blank` first) |
| `installo/init` | `template?`, `name?`, `manufacturer?`, `exe?` | `{yaml, upgradeCode}` |
| `installo/sign` | `uri`/`path`/`text`, `files?`, `profile?` | `{success, provider, signed[], diagnostics}` |
| `installo/outputs` | `uri`/`path`/`text`, `msi?`, `output?`, `sbom?`, `psadt?`, `answers?`, `pdf?`, `msix?`, `noSign?`, `profile?` | `{success, folder, files[], diagnostics}` |
| `installo/patch` | `baseline`, `target`, `output`, `displayName?`, `description?`, `moreInfoUrl?`, `classification?`, `alignProductCode?`, `noValidate?`, `patchwiz?` | `{success, outputPath, diagnostics}` |
| `installo/patchShow` | `msp` | patch info object |
| `installo/transform` | `msi`, `output`, `set?` (`{PROP: "value"}`), `disableFeatures?[]`, `from?`, `appliesTo?` (`exact`, `family`, `any`), `noIce?`, `cub?` | `{success, outputPath, diagnostics}` |
| `installo/transformShow` | `mst`, `msi` | `{info, changes[]}` |
| `installo/feed` | `msi`, `url` (https), exactly one of `keyEnv`/`keyFile`, `product?`, `channel?`, `version?`, `notes?`, `notesFile?`, `minimumVersion?`, `rollback?`, `output?` | `{success, feedPath, signaturePath, product, channel, version, sha256, size}` |
| `installo/analyzeLog` | `path` | log analysis object (`outcome`, `failingAction`, `primaryError`, `explanation`, ...) |
| `installo/doctor` | `product?` | `{kind: "environment", healthy, checks: [{id, title, status, detail, needed, fix}]}` or `{kind: "product", healthy, product}` |
| `installo/explain` | `code` or `msi` | `{kind: "code", found, code, severity, meaning, area, href}` or `{kind: "msi", explanation}` |
| `installo/quickFixes` | `uri`/`path`/`text` | `{fixes: [{code, title, diagnostic, edits: [{range, newText}]}]}` |
| `installo/suggest` | `publishDir`, `projectPath?`, `uri?` | `{suggestions: [{kind, title, reason, yaml, confidence, section}]}` |

`status` of a check is `ok`, `warning` or `info`. Suggestion `kind` is one of `prerequisite`, `service`,
`firewall`, `urlReservation`, `license`, `mainExecutable`, `icon`, `configFile`, `signing`, `files`;
`confidence` is `high`, `medium` or `low`; `yaml` is a snippet to merge into the `section` of the project file.
Quick fixes cover INS1002 (rename a mistyped key), INS1003 (add a missing key), INS1006 (new GUID) and INS1010
(add `upgradeCode`); edits use the same ranges as the diagnostic object.

Error `data.reason` values (code `-32010`): `importFailed`, `msiMissing`, `msiUnreadable`, `patchUnreadable`,
`transformUnreadable`, `feedInvalid`. Private keys are only read from an environment variable or a key file on
the server's machine and are never accepted in params or returned.
