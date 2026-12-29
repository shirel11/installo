# Getting started

This guide takes you from nothing to a validated MSI in about 10 minutes. You do not need to know anything about Windows Installer.

An MSI is the file Windows uses to install, repair, upgrade and remove software. Installo builds one from a short YAML file called `installo.yaml`. You can write that file by hand, or let the visual editor, Installo Studio, write it for you.

## 1. What you need

| You need | Why |
|---|---|
| Windows 10 or Windows Server 2016 or later | Installo and the packages it builds are Windows only |
| The .NET 10 SDK | To build and run Installo |
| Git | To get the source |
| Visual Studio with the "Desktop development with C++" workload | Only for the native parts: the modern installer UI, the firewall, service and config actions, and `setup.exe`. Skip this and `installo build` reports INS3026 or INS3028 for projects that need them |
| The Windows SDK | ICE validation (`darice.cub`) and signing (`signtool.exe`). Installo finds them on its own |
| Node.js and npm | Only if you want to build Installo Studio from source |
| Windows Pro or Enterprise with Windows Sandbox | Only for `installo test`, the safe way to try an installer |

## 2. Get Installo

Download Installo Studio, the editor extensions or the command line package from [Releases](https://github.com/shirel11/installo/releases) (see the [status](../README.md#status)), or build it from source. These commands match the CI workflow in `.github/workflows/ci.yml`.

```powershell
git clone https://github.com/shirel11/installo.git
cd installo

# Native parts: run once, and again when native sources change
./src/Native/CustomActions/build-native.ps1
./src/Native/EmbeddedUi/build-native.ps1
./src/Native/Bootstrapper/build-native.ps1   # only for projects with prerequisites (setup.exe)

dotnet build Installo.slnx
dotnet test Installo.slnx                    # optional
```

`dotnet build` does not build the C++ code, which is why the `build-native.ps1` scripts exist. The scripts skip a platform whose C++ tools are not installed.

The command line tool is now at `src\Installo.Cli\bin\Debug\net10.0-windows\installo.exe`. Either put that folder on your PATH, or run it through `dotnet`:

```powershell
dotnet run --project src/Installo.Cli -- version
```

The rest of this guide writes `installo ...`. Use whichever form you prefer.

## 3. Publish your app

Installo packages files. Produce them with your normal build, for example:

```powershell
dotnet publish -c Release -r win-x64 --self-contained false -o publish
```

## 4a. Your first installer with Installo Studio

Studio is the visual editor. It is available as a desktop app, a VS Code extension and a Visual Studio extension. To try the desktop app from source:

```powershell
cd src/studio-web
npm ci
npm run build          # makes src/studio-web/dist
cd ../..
dotnet build src/Installo.Cli
dotnet build src/hosts/desktop
```

Then start `src\hosts\desktop\bin\Debug\net10.0-windows\Installo Studio.exe`. Studio finds `installo` next to the app, then on your PATH, then in the repository build you just made. The build, preview and test buttons need it.

1. Choose **New** and pick a place for `installo.yaml`. On the Start page you can start from a template (Desktop app, Windows service, ASP.NET Core service, Command-line tool), from a Visual Studio project, or open an existing file.
2. Follow the **New installer** wizard: Source, Product, Files, Shortcuts, Installer screens, Summary. Point it at your `publish` folder and pick the main program. Every step can be skipped.
3. On **Overview**, read the checklist. Anything marked "To do" or "Needs attention" opens the page that fixes it.
4. Choose **Build MSI** at the top. The result appears on **Build results**.

The [User guide](user-guide.md) explains every page.

## 4b. Your first installer from the command line

```powershell
installo init --name "Acme Agent" --manufacturer "Acme Ltd"
```

This writes a commented `installo.yaml` with a fresh `upgradeCode`. For a typical app, start from a template instead (`installo init --list-templates` lists them; see [Templates](templates.md)). Then edit the file:

```yaml
# yaml-language-server: $schema=https://raw.githubusercontent.com/shirel11/installo/main/schema/installo.schema.json
schemaVersion: 1

product:
  name: Acme Agent
  manufacturer: Acme Ltd
  version: 1.0.0
  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93   # generated once, never changes

files:
  - source: publish/
    exclude: ["*.pdb"]

shortcuts:
  - name: Acme Agent
    target: AcmeAgent.exe
    location: startMenu
```

Three rules to remember from day one:

- **`upgradeCode` is generated once and never changes.** It is how Windows finds older versions to replace. See [Upgrades](upgrades.md).
- **Use three version fields** (`1.0.0`). Windows Installer ignores the fourth when it decides about upgrades.
- Paths are relative to the folder that contains `installo.yaml`.

The `# yaml-language-server` line gives you completion and validation in VS Code and other editors. All keys are in the [YAML reference](yaml-reference.md).

Check, then build:

```powershell
installo lint        # parse only, very fast
installo build       # the full pipeline
```

## 5. What you get

`installo build` runs eight steps and stops at the first step with errors:

1. Parse the YAML.
2. Read the signing settings.
3. Sign unsigned binaries (or warn about them).
4. Build the MSI and its cabinet.
5. Validate with ICE (Microsoft's rules for correct MSI files).
6. Upgrade Guard, when you give it the previous release.
7. Sign the MSI.
8. Write the outputs.

The files appear next to `installo.yaml`:

| File | What it is |
|---|---|
| `out\Acme Agent-1.0.0-x64.msi` | The installer. Use `-o` to choose another path |
| `out\outputs\...-deployment-guide.md` | A Markdown guide for the IT team (silent install commands, properties) |
| `out\outputs\` (more files) | The Intune package (`.intunewin`) and winget manifests, unless turned off |
| `...-setup.exe` | Only when the project lists `prerequisites` and sets `bundle.enabled: true` (a build makes just the MSI by default): a small program that installs them first, then runs the MSI |

Warnings do not fail the build. Add `--warnaserror` in CI if you want them to. Every message has a code such as `INS3016`; look it up in [Diagnostics](diagnostics.md).

## 6. Try it safely

An installer changes your computer, so try it somewhere you can throw away.

- **Windows Sandbox (best).** `installo test` installs, repairs and uninstalls the MSI inside a throwaway copy of Windows and lists anything left behind. Nothing touches your machine. In Studio it is the **Test in Windows Sandbox** button on **Build results**. See [Testing](testing.md).
- **A virtual machine.** Use a snapshot and revert after the test.
- **Your own computer.** Only for per-user packages (`scope: perUser`), and always with a log:

```powershell
msiexec /i "out\Acme Agent-1.0.0-x64.msi" /l*v install.log
msiexec /x "out\Acme Agent-1.0.0-x64.msi" /l*v uninstall.log
```

If the install fails, run `installo log install.log` to get the failing step in plain words.

## 7. Release the next version

1. Keep the released MSI, for example in a `releases` folder.
2. Raise `product.version`.
3. Build with the baseline so the Upgrade Guard checks that upgrades still work:

```powershell
installo build --baseline releases\Acme-Agent-1.0.0-x64.msi
```

Or set `upgrade.baseline` once in the YAML. See [Upgrades](upgrades.md).

## Where to go next

- [Concepts](concepts.md): what Installo generates for you.
- [User guide](user-guide.md): every page of Studio.
- [Cookbook](cookbook.md): WPF apps, services, ASP.NET Core, per-user installs, signing and more.
- [CLI reference](cli.md)
