# Getting started

This guide takes you from nothing to a validated MSI in a few minutes.

## 1. Install the tool

```powershell
dotnet tool install -g Installo.Cli
installo version
```

Building from source (and the native DLLs that the modern UI and the firewall, service-right, URL reservation, scheduled task and config edit actions need) is described in the [README](../README.md#build-from-source).

You need Windows 10 or Windows Server 2016 or later and the .NET 10 runtime. For ICE validation and signing, install the Windows SDK; Installo locates `darice.cub` and `signtool.exe` on its own.

## 2. Publish your app

Installo packages files. Produce them with your normal build, for example:

```powershell
dotnet publish -c Release -r win-x64 --self-contained false -o publish
```

## 3. Create the project file

```powershell
installo init --name "Acme Agent" --manufacturer "Acme Ltd"
```

This writes a commented `installo.yaml` with a fresh `upgradeCode`. Open it and set the product name, the version and the files:

```yaml
# yaml-language-server: $schema=https://raw.githubusercontent.com/shirel11/installo/main/schema/installo.schema.json
schemaVersion: 1

product:
  name: Acme Agent
  manufacturer: Acme Ltd
  version: 1.0.0
  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93

platform: x64
scope: perMachine

files:
  - source: publish/
    exclude: ["*.pdb"]

shortcuts:
  - name: Acme Agent
    target: AcmeAgent.exe
    location: startMenu
```

Rules to remember from day one:

- **`upgradeCode` is generated once and never changes.** It is how Windows finds older versions to replace. See [upgrades](upgrades.md).
- **Use three version fields** (`1.0.0`). Windows Installer ignores the fourth one when it decides about upgrades.
- Paths are relative to the folder that contains `installo.yaml`.
- Add the `# yaml-language-server` line to get completion and validation in VS Code and other editors.

All keys are described in the [YAML reference](yaml-reference.md). The repository contains a fuller example in [`samples/basic/installo.yaml`](../samples/basic/installo.yaml).

## 4. Check, then build

```powershell
installo lint        # parse only, very fast
installo build       # the full pipeline
```

`installo build` runs eight steps and stops at the first step that produced errors:

1. Parse the YAML.
2. Read the signing settings.
3. Sign unsigned binaries (or warn about them).
4. Build the MSI and its cabinet.
5. Validate with ICE.
6. Upgrade Guard, when a baseline is given.
7. Sign the MSI.
8. Write the outputs (Intune, winget, deployment guide).

The MSI lands in `out\<name>-<version>-<platform>.msi` next to the YAML file. Use `-o` to choose another path.

Warnings do not fail the build. Add `--warnaserror` in CI if you want them to. Every message has a code such as `INS3016`; look it up in [diagnostics](diagnostics.md).

## 5. Try it

Install it from a normal prompt:

```powershell
msiexec /i "out\Acme Agent-1.0.0-x64.msi"
```

A silent install with a log:

```powershell
msiexec /i "out\Acme Agent-1.0.0-x64.msi" /qn /norestart /l*v install.log
```

Or, after building, let Installo run the whole lifecycle (install, repair, uninstall, and upgrade from a baseline) in a throwaway Windows Sandbox:

```powershell
installo test
```

## 6. Release the next version

1. Keep the released MSI, for example in a `releases` folder.
2. Raise `product.version` in `installo.yaml`.
3. Build with the baseline so the Upgrade Guard checks the change:

```powershell
installo build --baseline releases\Acme-Agent-1.0.0-x64.msi
```

Or set `upgrade.baseline` in the YAML once. See the [cookbook](cookbook.md#upgrade-with-a-baseline).

## Where to go next

- [Cookbook](cookbook.md): WPF apps, services, ASP.NET Core, per-user installs, signing and more.
- [CLI reference](cli.md)
- [Security](security.md)
- [Architecture](architecture.md)
