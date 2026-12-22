# Installo build task for Azure Pipelines

Builds an MSI from an `installo.yaml` file on a Windows agent. It mirrors the GitHub Action in `.github/actions/installo-build`: it installs the `Installo.Cli` dotnet tool, uses the native DLLs inside it, runs `installo build` (optionally `lint` and `validate` too) and fails the job on any error.

## Pipeline example

```yaml
pool:
  vmImage: windows-latest

steps:
  - task: UseDotNet@2
    inputs:
      version: 10.x

  - script: dotnet publish src/MyApp -c Release -o publish
    displayName: Publish the app

  - task: InstalloBuild@1
    name: installo
    inputs:
      project: installer/installo.yaml
      lint: true
      validate: true
      warnaserror: true
      noSign: false
      signingEnv: |
        SIGNING_PFX_PASSWORD=$(PfxPassword)

  - publish: $(installo.msiPath)
    artifact: msi
```

## Inputs

| Input | Default | Description |
|---|---|---|
| `project` | `.` | Path of installo.yaml, or of the folder that contains it. |
| `output` | | MSI path. Default: the out folder next to installo.yaml. |
| `baseline` | | Previously released MSI for the Upgrade Guard. |
| `lint` | `false` | Run `installo lint` before the build. |
| `validate` | `false` | Run `installo validate` (ICE) on the built MSI. |
| `noSign` | `false` | Skip signing. |
| `warnaserror` | `false` | Treat warnings as errors. |
| `extraArgs` | | Extra arguments for `installo build`. |
| `signingEnv` | | `NAME=VALUE` lines set for the build only and masked in the log. |
| `toolVersion` | latest | Version of the `Installo.Cli` tool. |
| `toolSource` | | NuGet source to install the tool from. |
| `nativeDir` | | Folder with the native DLLs (x86, x64, arm64). Otherwise the ones packed into the tool are used (a tool without them gets the installo-native zip of a release). |
| `nativeRepo` | `shirel11/installo` | Repository whose release has the native zip. |
| `nativeTag` | tool version | Release tag of the native zip, only for a tool without its own native DLLs. |
| `githubToken` | | Optional token for the download (secret variable). |

Output variables (use a step `name`): `msiPath` and `outputsDir`.

## Package the extension

The extension is not published from this repository. To build the `.vsix` yourself:

The PowerShell3 handler loads the `VstsTaskSdk` module from the task folder, so add it before packaging:

```powershell
Save-Module -Name VstsTaskSdk -Path ci\azure-devops\InstalloBuildV1\ps_modules
# The handler wants ps_modules\VstsTaskSdk\VstsTaskSdk.psd1: move the files up out of the version folder.
$m = "ci\azure-devops\InstalloBuildV1\ps_modules\VstsTaskSdk"
Get-ChildItem $m -Directory | ForEach-Object { Move-Item "$($_.FullName)\*" $m; Remove-Item $_.FullName }
```

```
npm install -g tfx-cli
cd ci/azure-devops
tfx extension create --manifest-globs vss-extension.json
```

Set your own `publisher` in `vss-extension.json` first. The agent needs the .NET 10 SDK (use `UseDotNet@2`) and internet access to NuGet.org and, for a tool version without native DLLs, GitHub, unless you set `nativeDir`.
