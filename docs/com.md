# COM registration

The `com:` section registers COM classes, type libraries and interfaces for files that the package installs. It writes plain Registry rows, the way WiX `heat` does: there is no SelfReg table and nothing runs `regsvr32` or `regasm` at install time. The rows belong to the component of the server file, so they are installed, repaired and removed together with the file, and `[#fileKey]` always points to the installed file.

```yaml
files:
  - source: app/            # holds Widgets.dll, Widgets.tlb, help\widgets.chm and WidgetHost.exe

com:
  typeLibs:
    - id: 1B2C3D4E-5F60-4718-8A9B-0C1D2E3F4A5B
      file: Widgets.tlb
      version: "1.0"
      description: Acme Widgets 1.0 Type Library
      helpDirectory: help
  classes:
    - clsid: 6C0F7A1E-3D52-4B8A-9E14-0A7B5C2D8F31
      file: Widgets.dll              # type: inprocServer32 (default for .dll and .ocx)
      threadingModel: both           # apartment (default), free, both, neutral
      progId: Acme.Widget.1
      versionIndependentProgId: Acme.Widget
      description: Acme Widget
      typeLib: 1B2C3D4E-5F60-4718-8A9B-0C1D2E3F4A5B
    - clsid: 7D1A8B2F-4E63-4C9B-AF25-1B8C6D3E9A42
      file: WidgetHost.exe           # localServer32 (default for .exe)
  interfaces:
    - iid: 2C3D4E5F-6071-4829-9BAC-1D2E3F4A5B6C
      name: IWidget
      typeLib: 1B2C3D4E-5F60-4718-8A9B-0C1D2E3F4A5B
```

## Classes

| Field | Meaning |
|---|---|
| `clsid` | Required. Class id (GUID), unique in the list (INS1142). |
| `file` | Required. Installed server file, relative to the install folder (INS1140, INS3170). |
| `type` | `inprocServer32` (default for `.dll` and `.ocx`) or `localServer32` (default for `.exe`). Must fit the extension (INS1147). |
| `threadingModel` | `apartment` (default), `free`, `both` or `neutral`. In-process servers only (INS1148). |
| `progId`, `versionIndependentProgId` | `Component.Name`, at most 39 characters (INS1141). The second needs the first and also writes `CurVer`. Each can name one class (INS3171). |
| `description` | Default value of the CLSID and ProgId keys. |
| `typeLib` | Id of a library in `typeLibs` (INS1145); written as the `TypeLib` value of the class. |
| `dotnet`, `assembly`, `class`, `runtimeVersion` | A managed class, see below (INS1143). |

Rows written for an in-process class (the key `CLSID\{clsid}` is under `HKCR`, see the scope table below):

| Key | Value |
|---|---|
| `CLSID\{clsid}` | `@` = description |
| `CLSID\{clsid}\InprocServer32` | `@` = `[#fileKey]`, `ThreadingModel` |
| `CLSID\{clsid}\TypeLib` | `@` = `{libid}` |
| `CLSID\{clsid}\ProgID`, `VersionIndependentProgID` | the ProgIds |
| `<progId>\CLSID` | `@` = `{clsid}` |
| `<versionIndependentProgId>\CLSID`, `\CurVer` | `{clsid}`, the ProgId |

A local server writes `CLSID\{clsid}\LocalServer32` with `@` = `"[#fileKey]"` (quoted) instead.

## .NET classes

`dotnet: true` registers the class like `regasm /codebase`. Installo does not read the assembly, so you give the names:

```yaml
classes:
  - clsid: 6C0F7A1E-3D52-4B8A-9E14-0A7B5C2D8F31
    file: Acme.Widgets.dll
    dotnet: true
    assembly: Acme.Widgets, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null
    class: Acme.Widgets.Widget
    progId: Acme.Widgets.Widget
```

`InprocServer32` is `mscoree.dll` with the values `ThreadingModel`, `Class`, `Assembly`, `RuntimeVersion` (default `v4.0.30319`) and `CodeBase` (`file:///[#fileKey]`), and the class gets the `Implemented Categories` key of managed classes. The type must be `[ComVisible(true)]` and the names must match the assembly exactly (INS4171). A .NET class is always in process.

## Type libraries and interfaces

| Field | Meaning |
|---|---|
| `typeLibs[].id`, `file`, `version` | Required. `file` is a `.tlb`, `.dll`, `.ocx` or `.exe` that the package installs. `version` is `major.minor` (INS1144); the registry keys are hexadecimal, so `2.10` becomes `2.A`. |
| `typeLibs[].language` | LCID as a decimal number, default 0 (neutral). |
| `typeLibs[].description`, `helpDirectory` | Version key text, and the `HELPDIR` folder below the install folder. |
| `interfaces[].iid`, `name`, `typeLib` | Required. Writes `Interface\{iid}` with `ProxyStubClsid`, `ProxyStubClsid32` and `TypeLib` (with `Version`). |
| `interfaces[].proxyStub` | Class id of the proxy and stub. Default `{00020424-0000-0000-C000-000000000046}`, the OLE Automation marshaler (it reads the type library). |

The rows of a type library belong to the component of its `file`; the rows of an interface to the component of its type library's file.

## Scope and bitness

| Package | Registry root | Notes |
|---|---|---|
| `perMachine` | `HKEY_CLASSES_ROOT` | Needs administrator rights, visible to every user. |
| `perUser` | `HKCU\Software\Classes` | Only the installing user sees it; services and other accounts do not (INS4170). |
| `dual` | `HKMU\Software\Classes` | Follows `ALLUSERS`: machine-wide when elevated, per-user otherwise (INS4170). |

A 64-bit package (`x64`, `arm64`) has 64-bit components, writes the 64-bit registry view and `win64` type library keys. An `x86` package writes the 32-bit view (on 64-bit Windows: `Wow6432Node`) and `win32` keys, so only 32-bit clients find the classes. To serve both kinds of clients, ship a 32-bit and a 64-bit server in separate packages.

## Not covered yet

- Registration-free COM (side-by-side manifests) is planned for later.
- `installo import` and harvesting of existing registrations (like `heat`) are not part of this section.
- Other COM keys (`AppID`, `DefaultIcon`, `Control`, `Insertable`, DCOM security) can be written with the `registry:` section.

## Sample

`samples/com` registers a class, a type library and an interface that point to a placeholder DLL, with an `expect:` block for `installo test`.
