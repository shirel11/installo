# Discovery: the files and what the app needs

Look before you ask. Everything you can read from disk is a question you do not have to put to the user.

## 1. Find the files to package

The files can be anywhere. Ask where they are only when a search finds nothing or several candidates.

| Where | How to find it |
|---|---|
| .NET build output | `**/bin/Release/**/publish/`, `**/bin/Release/net*/` (a `*.runtimeconfig.json` or `*.deps.json` marks the app folder) |
| Native build output | `**/x64/Release/`, `**/Release/`, `out/`, `build/`, `dist/` with `.exe` and `.dll` files |
| Electron, Node, Python and other apps | `dist/`, `release/`, `build/`, a folder with the main `.exe` and its runtime |
| A folder the user names | Any local path, another drive, or a network share (`\\server\share\app\1.4`) |
| A CI artifact or a zip | Ask the user to extract it to a folder first; `files` reads folders and files, not archives |
| An existing installer (.msi) | `installo explain <msi>` lists what it installs; `installo import` converts WiX, Inno Setup and vdproj projects |

Before you use a folder, list it and check it:

- Leave out what must not ship: `*.pdb`, `*.xml` doc files (unless the app needs them), `*.log`, test assemblies, `appsettings.Development.json`, `.env`, keys and certificates (`*.pfx`, `*.key`), `obj/`, `.git/`.
- Note the main executable, services (`*Service*.exe`, `UseWindowsService`, `ServiceBase`), config files (`appsettings.json`, `*.config`, `*.ini`), web content (`web.config`, `wwwroot`), plugins, drivers (`*.inf`, `*.sys`, `*.cat`), fonts, certificates, scripts.
- Note the total size and the file count. A very large set may be better split into features.

## 2. Write `files` for any layout

`source` is relative to the folder of `installo.yaml`, or absolute. It may be a folder, a single file or a glob. `target` is a subfolder of `installDir` (relative, no drive letters, no `..`). Several sources may go to one target, as long as no two files land on the same path (error INS3003).

```yaml
variables:
  buildRoot: ${env:BUILD_ROOT}            # set on the build machine; --var buildRoot=... overrides it

files:
  - source: ../src/App/bin/Release/net10.0-windows/publish/   # relative to installo.yaml
    exclude: ["*.pdb", "appsettings.Development.json"]
  - source: D:\Builds\Contoso\Engine\x64\Release\Engine.dll   # absolute file
    target: bin
  - source: \\buildsrv\drops\Contoso\plugins\*.dll             # network share and a glob
    target: plugins
    feature: Plugins
  - source: ${buildRoot}/docs/                                  # a build variable
    target: docs
    feature: Docs
  - source: config/appsettings.json                             # a file kept next to the YAML
    target: config
```

- Use `variables` and `profiles` for paths that differ per machine or per build (dev, staging, prod), and `${env:NAME}` for CI. The YAML then stays the same everywhere.
- `version: from-assembly` reads the version from the main program at build time. `${git.version}` takes it from the git tag.
- Files that must live outside the install folder (for example `[CommonAppDataFolder]Contoso\data`) are not a `files` target. Install them under `installDir` and copy them with a `steps` copy (see [actions.md](actions.md)), or write them with `writeFile`.
- Building from MSBuild: see `docs/msbuild.md` (the `.installoproj` project and properties).

## 3. Learn what the app needs

| Look at | It tells you |
|---|---|
| `*.runtimeconfig.json` (`framework.name`, `version`) | .NET runtime and major version: `dotnet-runtime-N`, `dotnet-desktop-N` (Microsoft.WindowsDesktop.App) or `aspnetcore-N` (Microsoft.AspNetCore.App). A self-contained app needs none. |
| `.csproj` (`TargetFramework`, `UseWPF`, `UseWindowsForms`, `RuntimeIdentifier`, `SelfContained`, `WindowsPackageType`) | Kind of app, platform, prerequisite |
| `Program.cs` with `UseWindowsService`, a `ServiceBase` class, a worker template | A Windows service |
| `appsettings.json` (`Kestrel:Endpoints`, `Urls`), `launchSettings.json` | Ports for `urlReservations` and `firewall` |
| `web.config` with `aspNetCore` handler | IIS hosting (`iis` section, `aspnetcore-N` hosting bundle) |
| Connection strings | SQL Server: a database page, `configEdits`, maybe `sql` scripts |
| `vcruntime140.dll` imports, a C++ project | `vcredist-2015-2022` |
| `WebView2Loader.dll`, `Microsoft.Web.WebView2.*` | `webview2` |
| `Microsoft.WindowsAppRuntime*` | `windows-app-sdk-2.7` (match the SDK version) |
| `*.inf` + `*.sys` + `*.cat` | `drivers` (per machine, signed catalog) |
| COM registration code, `.tlb`, `regsvr32` in old scripts | `com` |
| Office add-in manifest (`*.vsto`) | `vsto` template (registry `Addins` key) |
| An old setup script (`.iss`, `.wxs`, `.vdproj`, batch files) | Everything it did: registry, shortcuts, services, file types. Port each item to its section. |

`installo suggest <folder>` does much of this for a .NET publish folder: prerequisites, services, firewall and URL reservations, license, main executable, icon, config edits and unsigned binaries.

## 4. Decide the layout

- `installDir`: the default `[ProgramFiles]\[Manufacturer]\[ProductName]` fits most products. `[ProgramFiles]` is the 64-bit Program Files for an x64 package and `%LocalAppData%\Programs` with `scope: perUser`. A per-user package must not contain HKLM values, services, machine environment variables or firewall rules (warning INS3016).
- Writable data (logs, caches, databases) does not belong in Program Files. Point the app to `[CommonAppDataFolder]` (all users) or `[LocalAppDataFolder]` (per user), create the folder with a step, and grant `permissions` only where the app writes.
- Split into `features` when parts are optional (plugins, docs, samples, a server and a client).
