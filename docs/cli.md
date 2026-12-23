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
| `-h`, `--help`, `help`, `/?` | Print the usage text and exit 0. `-h` and `--help` also work after a command. |
| `--` | End of options: everything after it is a plain argument. |

An option that needs a value does not take another option as the value (`-o --no-sign` is a usage error). Write `--name=value` for a value that starts with `--`; `repackage --args` accepts such a value directly. `build` and `lint` take at most one path.

## Commands

### `installo init`

Writes a commented starter `installo.yaml` with a fresh `upgradeCode`. With `--template` it starts from a template for a kind of app (see [templates](templates.md)).

```
installo init [--name <n>] [--manufacturer <m>] [--dir <folder>] [--template <t>] [--exe <file>] [--force]
installo init --list-templates
```

| Option | Description |
|---|---|
| `--name <n>` | Product name. Default: the name of the target folder. |
| `--manufacturer <m>` | Manufacturer. Default: `My Company`. |
| `--dir <folder>` | Folder to write into. Default: the current folder. |
| `--template <t>` | Start from a template: `wpf`, `winforms`, `winui3`, `service`, `aspnetcore-iis`, `aspnetcore-kestrel`, `worker`, `console`, `vsto`, `cpp`. |
| `--exe <file>` | Executable name written into the template. Default: the product name without spaces, plus `.exe`. |
| `--list-templates` | Print the template names and exit. |
| `--force` | Overwrite an existing `installo.yaml`. Without it the command fails instead. |

### `installo lint`

Parses the YAML (INS1xxx) and runs the checks of the build (INS3xxx and INS4xxx, including the permission security rules INS3032 to INS3036) without writing an MSI. It reads file names and sizes, not their content, and does not run ICE validation, signing or the Upgrade Guard.

When a `files` source does not exist yet (the program is not published), lint still reports warnings and the errors that do not depend on the installed files, and adds INS4183. The remaining errors come from `installo build`.

```
installo lint [<installo.yaml or folder>] [--profile <name>] [--var name=value]...
```

`--profile` and `--var` are described under [`installo build`](#installo-build).

### `installo build`

Runs the full pipeline and stops at the first step that produced errors:

1. Parse the YAML.
2. Map the signing settings.
3. Sign unsigned binaries before packaging (`signing.signFiles`, default on), or warn about unsigned ones (INS5101).
4. Build the MSI and cabinet.
5. ICE validation.
6. Upgrade Guard, when a baseline is known.
7. Sign the MSI.
8. Build `setup.exe` when the project has `prerequisites` (it embeds the signed MSI, so it comes after step 7, and it is signed last), then write outputs (Intune, winget, guide, and the PDF guide, SBOM, PSADT template, answer file and ADMX templates when enabled), after signing so hashes match the signed file.

```
installo build [<installo.yaml or folder>] [-o|--output <msi>] [--intermediate <dir>]
               [--no-validate] [--warnaserror] [--no-sign] [--no-outputs] [--baseline <old.msi>]
               [--profile <name>] [--var name=value]...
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
| `--profile <name>` | Build profile: a name under `profiles` in the YAML. Its values override `variables` for `${name}` references. See [profiles](profiles.md) (INS1130 to INS1136). |
| `--var name=value` | Sets a variable; wins over the profile and `variables`. Repeat for several. `outputs`, `sign`, `test` and `lint` accept `--profile` and `--var` too. |

Outputs go to an `outputs` folder next to the MSI. The setup bundle, when there is one, is written next to the MSI (`<name>-<version>-<platform>-setup.exe` or `bundle.fileName`); see [setup.exe](#setupexe-the-bundle) below. Building it needs the native bootstrapper, which is looked up like the other native DLLs (INS3040 when it is missing).

### `installo validate`

Runs ICE validation on an existing MSI.

```
installo validate <msi> [--cub <path>] [--suppress ICE03,ICE61]
```

| Option | Description |
|---|---|
| `--cub <path>` | Path of `darice.cub`. Default: found automatically (see below). |
| `--suppress <list>` | Comma separated ICE names to hide, for example `ICE03,ICE61`. |

`darice.cub` is located through the `INSTALLO_DARICE_CUB` environment variable, the Windows SDK, a cache, or by extracting it from MsiVal2 without installing it. When it is not found, `installo validate` fails, and `installo build` still builds but warns with INS3187.

### `installo diff`

Compares two MSIs with the Upgrade Guard (INS4xxx) and says whether an upgrade from the old one is safe.

```
installo diff <old.msi> <new.msi> [--report <md>]
```

| Option | Description |
|---|---|
| `--report <md>` | Also write the findings as a Markdown report. |

### `installo outputs`

Regenerates the Intune package, the winget manifests and the deployment guide for an existing MSI. These three are always written by this command. The PDF guide, the SBOM, the PSADT template, the answer file and the MSIX are written when `outputs:` in the YAML enables them, or when you pass the matching flag. The ADMX/ADML templates (`outputs.admx`) are written when the YAML has them.

```
installo outputs <msi> [<installo.yaml>] [-o|--output <dir>] [--sbom] [--psadt] [--answers] [--pdf] [--msix] [--no-sign]
```

| Option | Description |
|---|---|
| `-o`, `--output <dir>` | Output folder. Default: `outputs` next to the MSI. |
| `--sbom` | Also write the SBOM (`outputs.sbomFormat` decides the format). |
| `--psadt` | Also write the PSAppDeployToolkit v4 template. |
| `--answers` | Also write the answer file and the install scripts. |
| `--pdf` | Also write the deployment guide as a PDF (`outputs.guide.pdf`). Skipped with INS6340 when the text has non-Latin characters. |
| `--msix` | Also write an `.msix` next to the MSI (`outputs.msix`), packed with `makeappx.exe` and signed with the `signing` section. Needs the YAML. See [msix.md](msix.md). |
| `--no-sign` | Do not sign the MSIX. |

Pass the YAML to get the description, the winget package id, the installer URL and the MSIX settings from `outputs:`. Without it, a minimal project is rebuilt from the facts stored in the MSI.

### `installo sign`

Signs files with the `signing` section of a project. Useful for files you ship next to the MSI, or to re-sign.

```
installo sign <file...> [<installo.yaml or folder>]
```

The last argument is taken as the YAML when it is a folder or ends in `.yaml` or `.yml`; otherwise the current folder is searched. Fails when the project has no `signing` section.

### `installo try`

Opens the real installer window for a project, so you can click through it before you build the MSI: your pages, navigation, validation and rules. Nothing is installed and nothing on the machine changes. It waits until you close the window.

```
installo try [<installo.yaml or folder>] [--mode install|upgrade] [--language <culture>] [--theme light|dark] [--profile <name>] [--var name=value]...
```

`--mode upgrade` plays an upgrade (the upgrade notice, `flow: upgrade` screens, `INSTALLO_OLDER_FOUND`). `--language` is one of the installer languages. The progress is simulated, a `run` only shows a notice. It needs the preview build of the embedded UI (`src\Native\EmbeddedUi\build-native.ps1`). See [UI blocks, Try the installer](ui-blocks.md#try-the-installer).

### `installo test`

Runs the MSI lifecycle in Windows Sandbox: install, upgrade from a baseline (when given), repair and uninstall. It then lists files, registry entries and other items that were left behind after uninstall.

```
installo test [<installo.yaml or msi>] [--baseline <old.msi>] [--keep-open] [--timeout <minutes>] [--modify] [--rollback] [--property NAME=VALUE]...
```

| Option | Description |
|---|---|
| `--baseline <old.msi>` | Install this version first, then upgrade. Default: `upgrade.baseline`. |
| `--keep-open` | Leave the Sandbox window open after the run so you can inspect the machine. |
| `--timeout <minutes>` | How long to wait for results. Default 15, plus 10 with `--modify` and 5 with `--rollback`. |
| `--modify` | After the install, remove the optional features (`msiexec /i <msi> REMOVE=<ids>`) and add them back (`ADDLOCAL=<ids>`). Needs a package with more than one feature and at least one that is not required; otherwise it is skipped with a warning. |
| `--rollback` | Add a run that forces a failure late in the install and checks that the machine is clean afterwards (see [Testing](testing.md#modify-and-rollback)). |
| `--property NAME=VALUE` | Pass an MSI public property to `msiexec` on the install (or upgrade) step. Repeat for more. `NAME` must be a public property: upper case letters, digits, `_` and `.`, starting with a letter or `_`, at most 72 characters. The value may contain anything. |

Given a YAML file or folder, it tests the MSI at the default output path, so run `installo build` first. Needs Windows Sandbox (Windows Pro or Enterprise) and only one Sandbox can run at a time.

Everything is written under a temporary `installo-test-*` folder that the command prints. Its `logs` subfolder holds:

| File | Content |
|---|---|
| `install.log` (`upgrade.log` with a baseline), `baseline-install.log`, `modify-remove.log`, `modify-add.log`, `repair.log`, `uninstall.log`, `rollback.log` | The verbose `msiexec` log of each step. Analyze one with [`installo log`](#installo-log). |
| `script.log` | A PowerShell transcript of the test script that ran inside the Sandbox. Read it first when a step is missing or the test reports INS7002. |
| `results.json` | The steps with their exit codes and log names, the leftovers, the assertion results and any script error. This is what the command reads. |
| `modify.json`, `rollback.mst` (next to the logs folder) | Written only with `--modify` and `--rollback`: the features to remove, and the transform that forces the failure. |
| `expect.json` (next to the logs folder) | The `expect` assertions as data, written by the command and read by the script. Values from the YAML are never pasted into the script text. |

Properties given with `--property` are added to the install, upgrade and baseline-install command lines as `NAME="value"` (double quotes inside the value are doubled). Repair and uninstall get none, because the installed product already has its properties. Example: `installo test --property PFX_PASSWORD=s3cret --property INSTALLLEVEL=3`. See [Testing](testing.md#passing-properties) for how the values are handled.

With `--format json` the result (steps, exit codes, leftovers, assertions and, when used, the `modify` and `rollback` sections) is printed as JSON.

Assertions from the project's `expect` list are evaluated inside the Sandbox and printed as PASS, FAIL, ERROR or SKIP lines with what was found. Any FAIL or ERROR (INS7010, INS7011) fails the test. See [Testing](testing.md) for the `expect` keys.

### `installo import`

Turns an existing installer source into an `installo.yaml` and an `import-report.md` (what mapped cleanly, what was approximated, what could not be mapped).

```
installo import wix <Product.wxs | folder> [-o installo.yaml]
installo import msi <file.msi>             [-o installo.yaml]
installo import inno <script.iss | folder>   [-o installo.yaml]
installo import vdproj <Setup.vdproj | folder> [-o installo.yaml]
```

| Option | Description |
|---|---|
| `-o <installo.yaml>` | Where to write the YAML. The report is written next to it. Default: `installo.yaml` in the folder of the input. |

`inno` and `vdproj` are best-effort importers: see [Migrating from Inno Setup](migrating-from-inno.md) and [Migrating from a Visual Studio setup project](migrating-from-vdproj.md). `wix` and `msi` are described in [Migrating from WiX](migrating-from-wix.md). The UpgradeCode is kept when the source has one; a generated one is marked with a loud comment at the top of the YAML.

### `installo repackage`

Turns a setup program (or an MSI you did not build) into an Installo project by capturing what it changes. It runs only inside Windows Sandbox, so nothing is installed on your machine.

```
installo repackage <setup.exe|installer.msi> [--args "<silent args>"] [--output <folder>]
                   [--timeout <minutes>] [--keep-open]
```

| Option | Description |
|---|---|
| `--args "<silent args>"` | Silent arguments for the installer, for example `/S` or `/VERYSILENT /SUPPRESSMSGBOXES`. Without it an `.exe` runs with no arguments and an `.msi` runs with `/qn /norestart`. The arguments are passed to the Sandbox as data and are never printed or written to the project (they can hold license keys). |
| `-o`, `--output <folder>` | Folder for `installo.yaml`, `files/` and `repackage-report.md`. Default: `<installer name>-installo` in the current folder. It must be empty or missing. |
| `--timeout <minutes>` | How long to wait for the installer and its child processes (default 20). The command waits 25 minutes more for the Sandbox to start and for the snapshots. |
| `--keep-open` | Leave the Sandbox running after the capture, for troubleshooting. |

The folder of the installer is mapped read-only into the Sandbox, so setup programs that need files next to them work. Exit code `0` when the project was written (also with warnings), `1` on failure or timeout. See [Repackage](repackage.md) for what is captured, how it is mapped and the limits (INS95xx in [diagnostics](diagnostics.md#ins95xx-repackage)).

### `installo log`

Analyzes a verbose Windows Installer log (`msiexec /l*v`) and says in plain language why it failed. It only reads the file.

```
installo log <msi-log> [--format json] [--verbose]
```

It prints the product and version, the result (succeeded, succeeded with a restart required, failed, or unknown when the log is cut off), and for a failure:

- the action that failed and its line in the log, with the custom action and its DLL or program when one is involved,
- the most likely error and what it means, with a suggested fix (a table of well known Windows Installer codes),
- the meaning of the exit code when it adds something (1603, 1618, 1638 and so on),
- files that were in use, a pending restart, and the slowest actions.

With `--verbose` it also prints the client and server phases, every error found, the last lines before the failure and the final property values. Properties that look secret (names with `pass`, `pwd`, `secret`, `token`, `key`, `cred`) and everything in `MsiHiddenProperties` are shown as `********`, in the text and in the JSON. UTF-16, UTF-8 and ANSI logs are read. With `--format json` the whole analysis is printed as one JSON object, including `diagnostics` with INS8001 to INS8004 (see [diagnostics](diagnostics.md#ins8xxx-log-analysis-and-installed-product-check)).

Exit code `0` when the logged operation succeeded (a restart-required result counts as success), `1` when it failed or the result is unknown, or when the file is missing or the argument is wrong.

### `installo suggest`

Looks at a publish folder and proposes project settings as YAML snippets: prerequisites, services, firewall and URL reservations for web apps, license, main executable and icon, config edits and signing of unsigned binaries. Read only.

```
installo suggest <publish folder> [--project <csproj>] [--yaml-dir <folder>] [--format json]
```

### `installo doctor`

Checks a product that is installed on this machine. Read only: it never changes the system.

```
installo doctor [<productCode|upgradeCode|name>] [--format json] [--verbose]
```

Without an argument it checks this machine instead: Windows Installer, signtool, ICE, PatchWiz, makeappx, the embedded UI, bootstrapper, updater and the Sandbox, each with a fix hint.

The argument is a product code GUID, an UpgradeCode GUID, or part of the product name. Per-user products of other users are not visible. It checks:

- the install state, and the cached MSI under `C:\Windows\Installer` (without it, repair and uninstall fail),
- the components: how many were checked and which have a missing or broken key path,
- other installed products that share the UpgradeCode (a sign of a broken upgrade),
- the Add/Remove Programs entry,
- a pending restart (pending file renames, Component Based Servicing, Windows Update).

Findings are INS81xx diagnostics. Exit code `0` when no error was found (warnings and infos do not count), `1` when the product is not installed, a check found an error, or the argument is wrong. With `--format json` the full report is printed.

### `installo explain`

Describes any MSI in plain language for IT people. It reads the file only and works on MSIs that Installo did not build.

```
installo explain <msi> [--format json] [--verbose]
```

It prints the product, version, manufacturer, ProductCode and UpgradeCode, whether it installs per-user or per-machine, the platform, the install folder, features, file count and total size, shortcuts, services installed and controlled, registry writes by hive, environment changes, custom actions grouped by risk, launch conditions, upgrade behavior, restart hints, whether it is signed, the public properties you can set, and a suggested silent install and uninstall command line. See [explain](explain.md) for what each part means. With `--verbose` the lists are not shortened and custom action targets are shown. With `--format json` the whole report is printed as one JSON object.

Exit code `0` when the MSI was read, `1` when the file is missing or is not a readable MSI.

### `installo feed`

Writes and signs the update feed for a built MSI. Full guide: [updates.md](updates.md).

```
installo feed <msi> --url <https msi url> (--key-env <NAME> | --key-file <pem>) [--channel stable] [--product <name>] [--version <v>]
              [--notes <text> | --notes-file <file>] [--minimum-version <v>] [--rollback] [-o|--output <feed.json>]
```

| Option | Description |
|---|---|
| `--url` | **Required.** The https address where the MSI will be published. `http` is refused. |
| `--key-env` | Name of an environment variable that holds the PEM **private** key (ECDSA P-256 or RSA, 2048 bits or more). Use this in CI. |
| `--key-file` | Path of a PEM private key file. Exactly one of `--key-env` and `--key-file` is required. The key is never stored, copied or printed. |
| `--channel` | Channel written to the feed (default `stable`). |
| `--product`, `--version` | Default to the product name and version of the MSI. |
| `--notes`, `--notes-file` | Release notes (text, or the text of a file). |
| `--minimum-version` | Lowest installed version that may update directly. |
| `--rollback` | Allow this release to replace a newer installed version. |
| `-o`, `--output` | Feed file to write. Default: `feed.json` next to the MSI. The signature goes to the same name plus `.sig`. |

The SHA-256 and the size are computed from the MSI. Exit code `0` on success, `1` on any error (nothing is written then).

### `installo serve`

Runs the language and automation server that [Installo Studio](STUDIO.md) and editor extensions use.

```
installo serve [--stdio]
```

It speaks JSON-RPC 2.0 over standard input and output with LSP framing (`Content-Length` headers). Standard output carries only the protocol; logs go to standard error. `--stdio` is accepted for clients that always pass it and changes nothing. One process serves one editor, and it stops when the editor sends `exit` or closes the pipe.

It offers the usual language features for `installo.yaml` (diagnostics, hover, completion, document symbols) and `installo/*` methods that run the same operations as the CLI: `installo/model`, `installo/build`, `installo/validate`, `installo/diff`, `installo/test` `installo/preview` and `installo/tryUi`. Each diagnostic carries an `href` to its row in [diagnostics](diagnostics.md). The full message reference, errors, versioning and cancellation rules are in [`src/Installo.Server/PROTOCOL.md`](../src/Installo.Server/PROTOCOL.md).

Exit code `0` when the editor closes the pipe or sends `shutdown` then `exit`, `1` when it sends `exit` without `shutdown` (as the LSP specification asks).

### setup.exe (the bundle)

When a project has `prerequisites`, `installo build` also writes a small native installer, `setup.exe`, next to the MSI. It checks which prerequisites are missing, installs them in order, then runs the MSI. The MSI is still the product; `setup.exe` is the entry point for people. Intune and winget keep using the MSI. How to describe prerequisites is in the [cookbook](cookbook.md#prerequisites-net-and-vc), the protections are in [security](security.md#setupexe-bootstrapper).

```
setup.exe [/quiet | /passive] [/norestart] [/log <file>] [/layout <dir>] [PROPERTY=value ...]
```

| Option | Description |
|---|---|
| `/quiet` (`/q`, `/qn`) | No UI. Prerequisites and the MSI run silently. |
| `/passive` | Shows only the progress page and starts at once, without asking. |
| `/norestart` | Hides the "Restart now" button on the last page. `setup.exe` never restarts the machine by itself (it only offers the button), and the exit code is 3010 when a restart is needed. |
| `/log <file>` | Where to write the setup log. Default: `%TEMP%\<Product>-setup-<timestamp>.log`. The MSI log is written next to it as `<name>-msi.log` (`msiexec /l*v`), ready for [`installo log`](#installo-log). |
| `/layout <dir>` | Does not install. Copies the MSI, every prerequisite payload (downloaded and verified when it is not embedded) and `setup.exe` into the folder, so it can be installed later without internet. |
| `PROPERTY=value` | Passed on to `msiexec`, for example `INSTALLDIR="D:\Acme" DB_SERVER=sql01`. Values of properties whose name contains `pass`, `pwd`, `secret`, `token`, `key` or `cred` are not written to the setup log. |

`setup.exe` starts without elevation (`asInvoker`) and starts a second, elevated copy of itself only when a missing prerequisite needs administrator rights. In `/quiet` mode that means a UAC prompt unless it is already elevated. A prerequisite that is already installed (its detection rules pass), or that was unticked on the prerequisites page when it is `optional`, is skipped.

Exit codes of `setup.exe`:

| Code | Meaning |
|---|---|
| `0` | Everything installed. |
| `3010` | Installed, but a restart is needed (from the MSI or from a prerequisite that said so). |
| `1602` | The user cancelled, or declined the UAC prompt. |
| `1603` | A step failed that has no better code, for example the work folder or the payload could not be prepared. |
| `1639` | Bad command line. |
| `20701` | A prerequisite installer reported success, but its detection rules still do not find it afterwards (see `verifyAfterReboot` in the cookbook). This code is specific to Installo. |
| other | The exit code of the first prerequisite that failed, or the `msiexec` exit code. |

### `installo transform` and `installo patch`

Transforms (MST) and patches (MSP) for IT admins. Full guide: [it-admins.md](it-admins.md).

```
installo transform <product.msi> -o <custom.mst> [--set PROP=value]... [--disable-feature <f>]... [--from <edited.msi>]
                   [--applies-to exact|family|any] [--no-ice] [--cub <path>]
installo transform show <custom.mst> --msi <product.msi>
installo patch --baseline <v1.msi> --target <v1.1.msi> -o <update.msp> [--align-product-code] [--no-validate]   (not needed when both builds share a fixed product.productCode)
               [--display-name <t>] [--description <t>] [--classification <c>] [--more-info-url <u>] [--patchwiz <path>]
installo patch show <update.msp>
```

### `installo version`

Prints `installo <version>`.

## Exit codes

| Code | Meaning |
|---|---|
| `0` | Success. For `build`, `lint`, `validate`, `diff`, `outputs`, `sign` and `test` this means no errors (and no warnings with `--warnaserror`). |
| `1` | The command ran and found errors, or the arguments were wrong (unknown command or option, missing file, bad `--format`). Running `installo` with no arguments also prints the usage and returns 1. |
| `2` | Unexpected failure inside the tool. The message is printed to stderr; add `--verbose` for the stack trace. Please report it. |

`installo explain` returns 1 when the file is missing or not an MSI. `installo log` returns 1 for a failed or unknown result and `installo doctor` returns 1 when it found an error. `installo serve` has its own rules, described above. `installo test` also returns 1 when any lifecycle step fails (the `--rollback` step must end with exit code 1603), when files of removed features stay behind or the machine is not clean after the forced rollback, when leftovers remain after uninstall, and when the Sandbox cannot be used or times out.

## Environment variables

| Variable | Used for |
|---|---|
| `INSTALLO_SIGNTOOL` | Full path of `signtool.exe` when it is not found in the Windows SDK. |
| `INSTALLO_ARTIFACT_SIGNING_DLIB` | Full path of the Azure Artifact Signing dlib. |
| `INSTALLO_DARICE_CUB` | Full path of `darice.cub` for ICE validation. |
| `INSTALLO_NATIVE_CA_DIR` | Folder with `x86`, `x64` and `arm64` subfolders holding `Installo.CustomActions.dll`. |
| `INSTALLO_EMBEDDED_UI_DIR` | Folder with `x86`, `x64` and `arm64` subfolders holding `InstalloEmbeddedUi.dll`. |
| `INSTALLO_BOOTSTRAPPER_DIR` | Folder with `x86`, `x64` and `arm64` subfolders holding `InstalloSetup.exe`, the bootstrapper that becomes `setup.exe`. |
| `NO_COLOR` | Turns colors off. |
| The variable named by `signing.pfxPasswordEnv` | The PFX password. Never written to a file or log. |
