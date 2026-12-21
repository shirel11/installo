# Installo documentation

This is the map of the documentation. Pick the row that matches what you want to do.

If you have never built an MSI before, read in this order: [Getting started](getting-started.md), then [Concepts](concepts.md), then the [User guide](user-guide.md).

## Start here

| I want to... | Read |
|---|---|
| Build my first installer in about 10 minutes | [Getting started](getting-started.md) |
| Understand what Installo does for me, and why | [Concepts](concepts.md) |
| Use the visual editor, page by page | [User guide](user-guide.md) |
| Get a working YAML for my kind of app | [Templates](templates.md) and the [Cookbook](cookbook.md) |
| Let an AI assistant write the YAML from my description | [AI guide](ai-guide.md) (and the `installo-yaml` skill in `.claude/skills` for Claude Code) |
| Read this in Hebrew | [המדריך למשתמש](he/user-guide.md) and [תחילת עבודה](he/getting-started.md) |

## Guides by task

| Task | Read |
|---|---|
| Ship a new version without breaking upgrades | [Upgrades](upgrades.md) |
| Choose a language, or several, for the installer | [Installer languages](languages.md) |
| Use variables, files by name and translatable texts | [Variables, assets and texts](variables-and-texts.md) |
| Build one project for dev, staging and prod | [Profiles](profiles.md) |
| Stop the install when the computer does not fit | [Requirements](requirements.md) |
| Install .NET, VC++ or your own prerequisite first | [Cookbook: prerequisites](cookbook.md#prerequisites-net-and-vc) and [Drivers](drivers.md) |
| Ship several MSIs, patches or exes as one setup.exe | [Bundles](bundles.md) |
| Design the installer screens and the path between them | [User guide: installer screens](user-guide.md#installer-screens) and [Installer screens as blocks](ui-blocks.md) |
| Check a user's choice, copy a folder or run a program during the install | [Checks and steps](steps.md) |
| Run your own code: a native DLL function, a program or a C# method | [Custom actions](custom-actions.md) |
| Try the installer window before you build | [Try the installer](ui-blocks.md#try-the-installer) |
| Prove that install, repair and uninstall work | [Testing](testing.md) |
| Build in CI, MSBuild or Azure DevOps | [MSBuild](msbuild.md), [Cookbook: CI](cookbook.md), [Azure DevOps task](../ci/azure-devops/README.md) |
| Sign the package and the files in it | [Security](security.md#signing-order) |
| Let installed copies update themselves | [Built-in updates](updates.md) |
| Fix a failed install | [Cookbook: troubleshoot](cookbook.md#troubleshoot-a-failed-install-with-installo-log) |
| Give IT admins transforms and patches | [For IT admins](it-admins.md) |

## Moving from another tool

- [From WiX](migrating-from-wix.md)
- [From Inno Setup](migrating-from-inno.md)
- [From a Visual Studio setup project](migrating-from-vdproj.md)
- [Repackage an existing setup.exe](repackage.md)

## Reference

| Reference | What it lists |
|---|---|
| [YAML reference](yaml-reference.md) | Every key of `installo.yaml` (generated from the schema, do not edit by hand) |
| [CLI reference](cli.md) | Commands, options, exit codes, environment variables |
| [Diagnostics](diagnostics.md) | Every `INSxxxx` code with its meaning |
| [Studio host protocol](studio-host-protocol.md) | How Studio talks to VS Code, Visual Studio and the desktop app |
| [Server protocol](../src/Installo.Server/PROTOCOL.md) | The `installo serve` JSON-RPC methods |

## Feature guides

[Scripts](scripts.md), [Custom actions](custom-actions.md), [Checks and steps](steps.md), [COM registration](com.md), [IIS hosting](iis.md), [SQL scripts](sql.md), [Instrumentation](instrumentation.md), [Merge modules](merge-modules.md), [Multiple instances](instances.md), [MSIX](msix.md), [Explain an MSI](explain.md).

## Contributing and internals

| Read | For |
|---|---|
| [CONTRIBUTING](../CONTRIBUTING.md) | Build, test, coding rules, how to add a diagnostic, a YAML key, a Studio page or a UI language |
| [Architecture](architecture.md) | How the code is organized |
| [Studio design notes](STUDIO.md) | The original design of the visual editor (in Hebrew) |
| [Studio web UI README](../src/studio-web/README.md) | Layout and components of the editor front end |
| [Security policy](../SECURITY.md) | How to report a vulnerability |
