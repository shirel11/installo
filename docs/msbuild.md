# MSBuild and dotnet build

Installo can build the MSI as part of `dotnet build`, `dotnet publish` and Visual Studio builds. There are two ways to use it, both from NuGet and both without installing anything on the build machine except the .NET SDK. Building MSI packages needs Windows (the integration reports `INS3101` elsewhere).

| Package | Use it for |
|---|---|
| `Installo.Build` | An app project (`.csproj`) that builds its own MSI after `dotnet publish`. |
| `Installo.Sdk` | A dedicated `.installoproj` project that references the apps it packages. |

## 1. In an app project

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <Version>2.3.4</Version>
    <InstalloProject>installo.yaml</InstalloProject>
    <InstalloBuildOnPublish>true</InstalloBuildOnPublish>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Installo.Build" Version="1.0.0" PrivateAssets="all" />
  </ItemGroup>
</Project>
```

`dotnet publish -c Release` publishes the app and then builds the MSI into `bin\<Configuration>\<name>-<version>-<platform>.msi`. The build is opt-in (`InstalloBuildOnPublish`), so a normal `dotnet build` is unchanged.

- **Source root.** The publish folder is the source root: a relative `files` source such as `.` or `bin/*.dll` is looked up there first, and falls back to the folder of the YAML file when nothing exists in the publish folder. Absolute sources are never changed.
- **Version.** Precedence: `InstalloVersion` (always wins), then an explicit `product.version` in the YAML, then the project `Version`. The project `Version` (in a `.installoproj`: the `Version` of that file) is used when the YAML says `version: from-assembly`. A SemVer suffix (`1.2.3-beta+abc`) is dropped; MSI versions have three or four numeric fields.

## 2. In a .installoproj

```xml
<Project Sdk="Installo.Sdk/1.0.0">
  <ItemGroup>
    <ProjectReference Include="..\MyApp\MyApp.csproj" Publish="true" />
    <ProjectReference Include="..\MyService\MyService.csproj" Publish="true" RuntimeIdentifier="win-x64" />
  </ItemGroup>
</Project>
```

`dotnet build MySetup.installoproj` publishes every reference marked `Publish="true"` into `obj\installo\publish\<project name>\` (the source root), then builds the MSI from `installo.yaml` next to the project into `bin\<Configuration>\`. In the YAML, refer to the published folders by project name:

```yaml
files:
  - source: MyApp
  - source: MyService
    target: service
```

Metadata on the `ProjectReference`: `Publish` (true to publish), `RuntimeIdentifier` (overrides the default), `SelfContained`. References without `Publish` are only built. Their assemblies are never referenced. Set `InstalloPlatform` (`x86`, `x64`, `arm64`) to publish with `win-x86`, `win-x64` or `win-arm64` by default, or set `InstalloRuntimeIdentifier` directly.

## Incremental builds and clean

The MSI step runs only when an input changed: the YAML file, everything in the source root, the baseline MSI, extra `InstalloInput` items, the packaged tools (native DLLs, bootstrapper) and the settings that are not files (version, signing, flags). Otherwise MSBuild skips it, as for any target with `Inputs` and `Outputs`. `dotnet clean` removes the MSI, the bundle, the outputs and the upgrade report. If a produced file is deleted by hand, the next build recreates it.

## Properties

Set these in the project file or on the command line (`-p:Name=value`).

| Property | Default | Description |
|---|---|---|
| `InstalloProject` | none (`installo.yaml` in a `.installoproj`) | Path of the YAML file, relative to the project. Empty means the package does nothing. |
| `InstalloBuildOnPublish` | `false` | Build the MSI after `dotnet publish` (app project mode). |
| `InstalloSourceRoot` | publish folder | Folder that relative file sources resolve against first. |
| `InstalloVersion` | none | Product version that always wins over the YAML and the project `Version`. |
| `InstalloOutputDirectory` | `bin\<Configuration>\` | Folder of the MSI. The file is named `<name>-<version>-<platform>.msi`. |
| `InstalloOutputPath` | none | Full MSI path. Overrides `InstalloOutputDirectory`. |
| `InstalloSkipIce` | `false` | Skip ICE validation. |
| `InstalloOutputs` | `true` | Write the Intune, winget and guide outputs the YAML asks for. |
| `InstalloProfile` | none | Build profile: a name under `profiles` in the YAML. See [profiles](profiles.md). |
| `InstalloVariables` | none | Variable values that win over the profile, as `name=value` items separated by `;`. |
| `InstalloBaseline` | none | Previous release MSI for the Upgrade Guard. Overrides `upgrade.baseline`. |
| `InstalloSign` | `true` | `false` turns signing off even when the YAML has a `signing` section. |
| `InstalloSigningProvider` | YAML | `certificateStore`, `pfxFile`, `azureArtifactSigning` or `command`. |
| `InstalloCertificateThumbprint` | YAML | Certificate thumbprint (`certificateStore`). |
| `InstalloPfxFile` | YAML | PFX path (`pfxFile`). |
| `InstalloPfxPasswordEnvVar` | YAML | Name of the environment variable that holds the PFX password. A password itself is never accepted. |
| `InstalloTimestampUrl` | automatic | RFC 3161 timestamp server. |
| `InstalloTreatWarningsAsErrors` | `$(TreatWarningsAsErrors)` | Report every Installo warning as an error. |
| `InstalloWarningsAsErrors` | none | Semicolon separated Installo codes to report as errors, for example `INS5101;INS3032`. |
| `InstalloPlatform` | none | `x86`, `x64` or `arm64`: the default runtime identifier of published references. |
| `InstalloRuntimeIdentifier` | from `InstalloPlatform` | Runtime identifier used when a reference is published. |
| `InstalloPublishRoot` | `obj\installo\publish\` | Where `.installoproj` references are published. |
| `InstalloNativeDirectory` | packaged | Folder with `x86`, `x64` and `arm64` subfolders of native assets that replaces the packaged ones. |

The task also honors the standard `NoWarn`, `TreatWarningsAsErrors` and `WarningsAsErrors` properties, because every Installo warning is a normal MSBuild warning with a code.

Task outputs (target `InstalloBuildPackage`, which you can call yourself): `@(InstalloOutput)` lists the MSI, the bundle and the output files; `$(InstalloMsiPath)` is the MSI. The `InstalloBuild` task itself returns `MsiPath`, `BundlePath` and `OutputFiles`.

## Diagnostics

Every Installo diagnostic becomes an MSBuild error or warning with its file, line, column and code, so it is clickable in the Visual Studio Error List and prints in the standard form in `dotnet build`:

```
installo.yaml(7,1): error INS1002: Unknown key 'platfrom' in the top level. Did you mean 'platform'?
```

Unsigned binaries produce `INS5101` warnings. Silence them with `<NoWarn>INS5101</NoWarn>` or sign (see [security](security.md)).

## Native assets

The package carries the native pieces under `tools\host\native\<x86|x64|arm64>\`: the custom action DLL, the Embedded UI DLL and the bootstrapper `InstalloSetup.exe`. The build host finds them through the same locators the CLI uses, so nothing needs setting up. When the package was built without the native projects (for example a contributor build), the modern UI and native custom actions are not available: use `ui.style: classic`, or build `src\Native` first. `InstalloNativeRoot` (pack time) points the packer at another `src\Native` folder.

## How it loads (Visual Studio and dotnet build)

Visual Studio's MSBuild runs on .NET Framework, `dotnet build` runs on .NET, and Installo.Core targets `net10.0-windows`. The task assembly (`Installo.MsBuild.dll`) therefore targets `netstandard2.0` and has no dependency on Installo.Core. It starts the packaged build host (`tools\host\Installo.MsBuild.Host.exe`, a small .NET 10 program that runs the same `BuildPipeline` as `installo build`) as a child process, reads its diagnostics over a simple line protocol and logs them. One task assembly works in both MSBuild flavors, assemblies never conflict with MSBuild's own, and the pipeline has a single implementation. The .NET 10 runtime (or newer) must be installed, which is the case wherever the .NET 10 SDK is.

## Packaging the packages

```
dotnet pack src/Installo.MsBuild/Installo.MsBuild.csproj -c Release -o feed
dotnet pack src/Installo.MsBuild/Sdk/Installo.Sdk.csproj -c Release -o feed
```

Add the `feed` folder as a package source (a `nuget.config` next to your project) to try them locally. The `tests/Installo.MsBuild.Tests` project does exactly this in a temp folder, then runs `dotnet publish` and `dotnet build` (and Visual Studio's `MSBuild.exe` when present).
