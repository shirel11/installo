# Custom actions

The `customActions:` section adds your own Windows Installer custom actions: a function of a native DLL, a program stored in the package, a C# method, or a property or directory setter. Prefer the dedicated sections (`registry`, `services`, `iis`, `sql`, `steps`, `scripts`, ...) when one fits: they are declarative and undone automatically. Use a custom action for logic that only code can express, such as a license check, a data migration or a call to your own API.

```yaml
customActions:
  # A C# method, run as LocalSystem in the install script, after the files are in place.
  - id: MigrateDatabase
    dotnet: setup-actions\bin\Release\net8.0\Contoso.Setup.Actions.dll
    entry: Contoso.Setup.Actions.Database.Migrate
    data: "DIR=[INSTALLDIR];SERVER=[DB_SERVER]"
    when: install          # also runs when a newer version replaces an older one

  # Undo it if a later step fails.
  - id: MigrateDatabaseUndo
    dotnet: setup-actions\bin\Release\net8.0\Contoso.Setup.Actions.dll
    entry: Contoso.Setup.Actions.Database.Undo
    execute: rollback
    before: MigrateDatabase
    data: "SERVER=[DB_SERVER]"

  # A C# method that reads and sets properties while the screens are shown.
  - id: CheckLicense
    dotnet: setup-actions\bin\Release\net8.0\Contoso.Setup.Actions.dll
    entry: Contoso.Setup.Actions.License.Check
    execute: immediate
    sequence: both

  # A native export, a stored program, and two setters.
  - id: ReadHardwareId
    dll: native\Contoso.Native.dll
    entry: ReadHardwareId
    execute: immediate
  - id: Prepare
    exe: tools\prepare.exe
    arguments: --quiet --target "[INSTALLDIR]"
  - id: SetServiceUrl
    setProperty: SERVICE_URL
    value: "https://[HOST]:[PORT]/"
    after: AppSearch
  - id: SetLogFolder
    setDirectory: LOGDIR
    value: "[CommonAppDataFolder]Contoso\\Logs\\"
```

## Kinds

| Key | What runs | Companion keys |
|---|---|---|
| `dll` | An exported function of a native DLL, stored in the package (type 1). It must match the package platform and be exported undecorated (`extern "C"` and a `.def` file). | `entry` (required) |
| `exe` | A program stored in the package and not installed (type 2). A non-zero exit code fails the install. To run an installed file, use `scripts`. | `arguments` |
| `dotnet` | A C# method, run out of process (see below). | `entry` (required): `Namespace.Type.Method` |
| `setProperty` | Sets a property to a formatted value (type 51). Always immediate. | `value` (required) |
| `setDirectory` | Sets a directory to a formatted path (type 35). Always immediate. | `value` (required) |

## When and where it runs

| Key | Meaning |
|---|---|
| `execute` | `immediate`: while the sequence runs, as the installing user; it can read and set properties but must not change the system. `deferred` (default for `dll`, `exe`, `dotnet`): in the install script, as LocalSystem unless `impersonate: true`. `rollback`: only when the install fails after this point. `commit`: only after the install succeeded. |
| `before`, `after` | The neighbour: a standard action (`InstallFiles`, `CostFinalize`, `RemoveFiles`, ...) or the `id` of another custom action. Several actions next to the same neighbour keep their YAML order. Defaults: immediate after `CostFinalize`; deferred after `PublishProduct` (files, registry and services exist); deferred with `when: uninstall` only, before `RemoveFiles`. A deferred action must stay between `InstallInitialize` and `InstallFinalize` (INS1365). |
| `sequence` | `execute` (default), `ui` (only with a user interface) or `both` (runs once). `ui` and `both` are for immediate actions. |
| `when` | `install`, `upgrade`, `uninstall`, `repair`, one value or a list. Default: every time the sequence runs. Same meaning as in [scripts](scripts.md). |
| `condition` | Extra MSI condition, combined with `when` using AND. |
| `feature` | The phases refer to this feature. |
| `data` | Deferred actions cannot read properties. `data` is formatted before the install script starts and passed as `CustomActionData`; it is hidden from the log. See [Values from the user](#values-from-the-user). |
| `impersonate` | Deferred actions run as LocalSystem by default; `true` runs them as the installing user. |
| `continueOnError` | A failure does not stop the install. |
| `duringUpgrade` | With `when: uninstall`: also run when a major upgrade removes the old version. |

## Values from the user

A standard user may be able to start a repair of a per-machine product and pass any public property (an upper case name, `INSTALLDIR` included). What an action that runs as LocalSystem gets then depends on its kind:

| Kind | `[PROPERTY]` in `data` or `arguments` |
|---|---|
| `dotnet` | A repair or uninstall uses the values saved at first install, never those of its command line (hidden properties are not saved: they get the default of the package). `session.GetData` returns each value as one text, even when it contains `;` or `=`, so a value cannot add a key. An environment reference (`[%NAME]`) is an error (INS3037), and braces are passed as written (INS4173). Properties of the current run are live, as for [scripts](scripts.md#security). |
| `dll`, `exe` | Windows Installer formats the text in every run, with the live values and without any encoding: a value `x;B=1` in `A=[INPUT]` looks like a second key. The build warns (INS4172) when such an action can run in a repair or uninstall. Use `when: [install]`, `impersonate: true`, a `dotnet` action or a [step](steps.md), and check the values in your code. |

## C# custom actions

Create a class library that targets .NET 8 or later and reference `Installo.ManagedActions.dll`, which ships next to `installo.exe` (or the `src/Installo.ManagedActions` project when you build Installo from source):

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
  </PropertyGroup>
  <ItemGroup>
    <Reference Include="Installo.ManagedActions" HintPath="$(InstalloDir)\Installo.ManagedActions.dll" />
  </ItemGroup>
</Project>
```

At build time Installo packs its own copy of `Installo.ManagedActions.dll`, so the version you reference only needs to be the same or older.

```csharp
using Installo.ManagedActions;

namespace Contoso.Setup.Actions;

public static class Database
{
    public static ActionResult Migrate(Session session)
    {
        var folder = session.GetData("DIR");        // from data: "DIR=[INSTALLDIR];SERVER=[DB_SERVER]"
        var server = session.GetData("SERVER");
        session.Log($"Migrating {server}");
        // ... your code ...
        return ActionResult.Success;
    }
}

public static class License
{
    public static ActionResult Check(Session session)
    {
        var key = session["LICENSE_KEY"];
        session["LICENSE_VALID"] = IsValid(key) ? "1" : "";
        return ActionResult.Success;
    }

    private static bool IsValid(string key) => key.Length == 29;
}
```

The method is `public static ActionResult Name(Session session)` (or `void`). An exception fails the action and its full text goes to the install log. `Session` offers properties (`session["NAME"]`), `CustomActionData` and `GetData`, `Log`, `Message` (with progress and user prompts), `Format`, `EvaluateCondition`, `GetMode`/`SetMode` (for example a reboot request), target paths and feature and component states.

### How it runs

The .NET runtime never loads into the Windows Installer process. At build time Installo packs the assembly's folder (its dependencies included, at most 16 MB) with its own small host into the package. At install time the native Installo custom action:

1. unpacks the folder into a new directory. When the installer runs elevated (LocalSystem, or started by an elevated administrator), the directory is below `%CommonProgramFiles%\Installo\Managed`, which only administrators and SYSTEM can write;
2. starts `dotnet Installo.ManagedActions.dll` there;
3. answers the host's session calls over a private named pipe (random name, local only, only this account, only the process it started);
4. returns the method's result and deletes the directory.

So each action starts a short-lived process. Different actions can use different .NET versions, and a crash in your code cannot take the installer down.

### The .NET runtime

The action needs the .NET runtime it was built for (read from the assembly, or set `dotnetVersion`). Newer major versions are accepted. With `bundle.enabled: true`, Installo adds the matching prerequisite (`dotnet-runtime-8`, `dotnet-desktop-8` or `aspnetcore-8`) unless one you listed already provides it (INS4360). Without a bundle it warns (INS4364), and an install on a machine without the runtime fails with a clear message.

## Limits

- At most 32 immediate `dotnet` actions per package (deferred ones are not limited).
- A deferred `dotnet` action carries its packed folder in `CustomActionData`; keep the action project small.
- A `dotnet` action that does not call its `Session` for 60 minutes is stopped and fails. A longer action must call it from time to time, for example `session.Log`.
- Native `dll` actions run in the Windows Installer custom action server of the package platform: build the DLL for that platform (INS3361).
- WiX DTF assemblies cannot be used as they are: move the method body to a `public static ActionResult M(Session session)` with `Installo.ManagedActions`. The API is close to DTF's (`session["X"]`, `session.Log`, `ActionResult`).
