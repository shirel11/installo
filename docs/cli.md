# CLI reference

```
installo <command> [arguments] [options]
```

Run `installo --help` for the built-in summary. Wherever a command takes `<installo.yaml or folder>`, you can pass the path of a YAML file or of a folder that contains `installo.yaml` (or `installo.yml`). When you omit it, the current folder is used.

## Global options

These work with every command.

| Option | Description |
|---|---|
| `--verbose` | Show exception details when something unexpected fails. |
| `--no-color` | Turn off colored output. Colors are also off when output is redirected, when the `NO_COLOR` environment variable is set, and with `--format json`. |
| `--format text\|json` | How diagnostics are printed. `text` (default) uses the form `path(line,col): error INS1002: message`. `json` prints one JSON array of objects with `code`, `severity`, `message`, `file`, `line` and `column`, and suppresses progress lines so stdout stays valid JSON. |
| `--version` | Print the tool version (same as `installo version`). |
| `-h`, `--help`, `help`, `/?` | Print the usage text. |

## Commands

### `installo init`

Writes a commented starter `installo.yaml` with a fresh `upgradeCode`.

```
installo init [--name <n>] [--manufacturer <m>] [--dir <folder>] [--force]
```

| Option | Description |
|---|---|
| `--name <n>` | Product name. Default: the name of the target folder. |
| `--manufacturer <m>` | Manufacturer. Default: `My Company`. |
| `--dir <folder>` | Folder to write into. Default: the current folder. |
| `--force` | Overwrite an existing `installo.yaml`. Without it the command fails instead. |

### `installo lint`

Parses the YAML and prints diagnostics (INS1xxx). Does not touch files or build anything.

```
installo lint [<installo.yaml or folder>]
```

### `installo build`

Runs the full pipeline and stops at the first step that produced errors:

1. Parse the YAML.
2. Map the signing settings.
3. Sign unsigned binaries before packaging (`signing.signFiles`, default on), or warn about unsigned ones (INS5101).
4. Build the MSI and cabinet.
5. ICE validation.
6. Upgrade Guard, when a baseline is known.
7. Sign the MSI.
8. Write outputs (Intune, winget, guide), after signing so hashes match the signed file.

```
installo build [<installo.yaml or folder>] [-o|--output <msi>] [--intermediate <dir>]
               [--no-validate] [--warnaserror] [--no-sign] [--no-outputs] [--baseline <old.msi>]
```

| Option | Description |
|---|---|
| `-o`, `--output <msi>` | Path of the MSI. Default: `out\<name>-<version>-<platform>.msi` next to the YAML file. |
| `--intermediate <dir>` | Folder for intermediate files. Default: `obj\installo` next to the YAML file. |
| `--no-validate` | Skip ICE validation. |
| `--warnaserror` | Treat warnings as errors, so the exit code is 1 when any warning remains. |
| `--no-sign` | Do not sign, even when the YAML has a `signing` section. |
| `--no-outputs` | Do not write the Intune, winget and guide outputs. |
| `--baseline <old.msi>` | Previous release for the Upgrade Guard. Overrides `upgrade.baseline`. Also writes `<msi>.upgrade-report.md`. |

Outputs go to an `outputs` folder next to the MSI.

### `installo validate`

Runs ICE validation on an existing MSI.

```
installo validate <msi> [--cub <path>] [--suppress ICE03,ICE61]
```

| Option | Description |
|---|---|
| `--cub <path>` | Path of `darice.cub`. Default: found automatically (see below). |
| `--suppress <list>` | Comma separated ICE names to hide, for example `ICE03,ICE61`. |

`darice.cub` is located through the `INSTALLO_DARICE_CUB` environment variable, the Windows SDK, a cache, or by extracting it from MsiVal2 without installing it.

### `installo diff`

Compares two MSIs with the Upgrade Guard (INS4xxx) and says whether an upgrade from the old one is safe.

```
installo diff <old.msi> <new.msi> [--report <md>]
```

| Option | Description |
|---|---|
| `--report <md>` | Also write the findings as a Markdown report. |

### `installo outputs`

Regenerates the Intune package, the winget manifests and the deployment guide for an existing MSI. All three are always written by this command.

```
installo outputs <msi> [<installo.yaml>] [-o|--output <dir>]
```

| Option | Description |
|---|---|
| `-o`, `--output <dir>` | Output folder. Default: `outputs` next to the MSI. |

Pass the YAML to get the description, the winget package id and the installer URL from `outputs:`. Without it, a minimal project is rebuilt from the facts stored in the MSI.

### `installo sign`

Signs files with the `signing` section of a project. Useful for files you ship next to the MSI, or to re-sign.

```
installo sign <file...> [<installo.yaml or folder>]
```

The last argument is taken as the YAML when it is a folder or ends in `.yaml` or `.yml`; otherwise the current folder is searched. Fails when the project has no `signing` section.

### `installo test`

Runs the MSI lifecycle in Windows Sandbox: install, upgrade from a baseline (when given), repair and uninstall. It then lists files, registry entries and other items that were left behind after uninstall.

```
installo test [<installo.yaml or msi>] [--baseline <old.msi>] [--keep-open] [--timeout <minutes>]
```

| Option | Description |
|---|---|
| `--baseline <old.msi>` | Install this version first, then upgrade. Default: `upgrade.baseline`. |
| `--keep-open` | Leave the Sandbox window open after the run so you can inspect the machine. |
| `--timeout <minutes>` | How long to wait for results. Default 15. |

Given a YAML file or folder, it tests the MSI at the default output path, so run `installo build` first. Needs Windows Sandbox (Windows Pro or Enterprise) and only one Sandbox can run at a time. Logs are written under a temporary `installo-test-*` folder that the command prints. With `--format json` the result (steps, exit codes, leftovers) is printed as JSON.

### `installo version`

Prints `installo <version>`.

## Exit codes

| Code | Meaning |
|---|---|
| `0` | Success. For `build`, `lint`, `validate`, `diff`, `outputs`, `sign` and `test` this means no errors (and no warnings with `--warnaserror`). |
| `1` | The command ran and found errors, or the arguments were wrong (unknown command or option, missing file, bad `--format`). Running `installo` with no arguments also prints the usage and returns 1. |
| `2` | Unexpected failure inside the tool. The message is printed to stderr; add `--verbose` for the stack trace. Please report it. |

`installo test` also returns 1 when any lifecycle step fails, when leftovers remain after uninstall, and when the Sandbox cannot be used or times out.

## Environment variables

| Variable | Used for |
|---|---|
| `INSTALLO_SIGNTOOL` | Full path of `signtool.exe` when it is not found in the Windows SDK. |
| `INSTALLO_ARTIFACT_SIGNING_DLIB` | Full path of the Azure Artifact Signing dlib. |
| `INSTALLO_DARICE_CUB` | Full path of `darice.cub` for ICE validation. |
| `INSTALLO_NATIVE_CA_DIR` | Folder with `x86`, `x64` and `arm64` subfolders holding `Installo.CustomActions.dll`. |
| `INSTALLO_EMBEDDED_UI_DIR` | Folder with `x86`, `x64` and `arm64` subfolders holding `InstalloEmbeddedUi.dll`. |
| `NO_COLOR` | Turns colors off. |
| The variable named by `signing.pfxPasswordEnv` | The PFX password. Never written to a file or log. |
