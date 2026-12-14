# Repackage a setup.exe

`installo repackage` turns a setup program (or an MSI you did not build) into an Installo project. It installs the program inside Windows Sandbox, compares the machine before and after, and writes what changed as `installo.yaml` plus the files. It is meant for IT: you get a reviewable project instead of an opaque `setup.exe`.

Nothing is installed on your machine. The command needs Windows Pro or Enterprise with Windows Sandbox enabled (see [testing](testing.md)). Only one Sandbox can run at a time.

## Usage

```
installo repackage <setup.exe|installer.msi> [--args "<silent args>"] [--output <folder>] [--timeout <minutes>] [--keep-open]
```

Example:

```
installo repackage .\widget-setup.exe --args "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART" --output .\widget
installo build .\widget
installo test .\widget
```

- The silent arguments depend on the setup technology (`/S` for NSIS, `/VERYSILENT` for Inno Setup, `/qn` for MSI, `/quiet` for many bootstrappers). Without `--args` an `.exe` runs with no arguments (it may show a wizard and wait forever) and an `.msi` runs with `/qn /norestart`.
- The arguments can contain license keys. They are passed to the Sandbox in a data file, never printed, never written to the project or report, and the data file is deleted from the host when the run ends.
- The folder of the installer is mapped read-only into the Sandbox (as `C:\src`), so a setup program that needs files next to it works. The Sandbox has no network.
- `--timeout` is how long the installer and its child processes may run (default 20 minutes). The command waits 25 minutes more for the Sandbox to start and for the snapshots. The script waits for child processes too (for example `msiexec` started by a bootstrapper). A program that starts itself after the install keeps running until the timeout: choose silent arguments that do not launch it.

## What is captured

Inside the Sandbox a script takes a snapshot, runs the installer, takes a second snapshot and exports the differences:

| Captured | How it ends up in the project |
|---|---|
| Files under Program Files, Program Files (x86), ProgramData, the Public Desktop, the Start menu and the AppData of the sandbox user | The folder with most files below Program Files becomes `installDir`; its files are copied to `files/` and listed as one `files:` entry. Platform is x64 for Program Files and x86 for Program Files (x86). |
| Shortcuts (`.lnk`), resolved with the Windows Script Host (target, arguments, working folder, icon) | `shortcuts:` for the desktop, the Start menu and Startup. Only shortcuts that point to an installed file are mapped. |
| Registry values below `HKLM\SOFTWARE` (both the 64-bit and the WOW6432Node view) and `HKCU\Software`: name, type and data | `registry:`. Paths below the install folder become `[INSTALLDIR]`. |
| Services | `services:` (executable, arguments, account, start type, dependencies). Passwords are not captured. |
| Scheduled tasks outside `\Microsoft\` | `scheduledTasks:` with the exported XML in `tasks/`. |
| Firewall rules | `firewall:` for allow rules with a program below the install folder or a port. |
| Machine and user environment variables | `environment:`. A longer `Path` becomes an `append` or `prepend`. |
| Product name, manufacturer and version | From the uninstall entry the installer wrote. When there is none, they are guessed from the install folder and the report says so. |

The `upgradeCode` is generated from the name and manufacturer. Replace it with the one your deployment uses if the new package must upgrade an installed copy.

## Noise that is filtered out

Windows changes files and keys by itself while an installer runs. These are removed from the project and counted in the report ("Filtered out as noise"): Windows Update, Windows Defender, Prefetch, MUI cache, UserAssist, TableTextService (input methods), Explorer state, Windows Error Reporting, temp folders, the package cache, Microsoft Edge data, the uninstall entry of the setup program (the new MSI writes its own), the uninstaller of the setup program (`unins000.exe` and similar), logs of the installer itself, and Windows services and firewall rules.

If something real is missing from the project, look at the noise table in the report first.

## The report

`repackage-report.md` is written next to `installo.yaml`, in the same shape as the import report: mapped cleanly, approximated, could not be mapped, plus the noise table. The usual "could not be mapped" items:

- **Drivers and kernel components.** Installo cannot register a driver in a project. Install the `.inf` with a prerequisite that has a `driver` entry.
- **COM registration.** The registry values are written as plain values without self-registration. Prefer the `com` section.
- **Files outside the install folder.** Installo installs below the install folder only. ProgramData files, Common Files and other Program Files folders are copied to `extras/` so you can see them, but they are not part of the project. Install them with a script or let the application create them.
- **Per-user data.** Files below the AppData of the sandbox user and values below HKCU belong to that user. A per-machine package writes HKCU values only for the user who runs the install.
- **Reboot pending (INS9520).** The installer scheduled work for the next boot.
- Services and shortcuts that point outside the install folder, block rules in the firewall.

## Limits

- Only what Windows Sandbox captured. Changes in Windows folders (System32, Fonts), other registry hives, drivers and anything the snapshot does not cover are missed.
- Licensing and activation: a key typed into the installer or activated online is not part of the capture. Pass keys through the silent arguments if the installer supports it, and check the result.
- Custom actions of the installer: only their results are captured. A condition such as "only if SQL Server exists" became the one path that ran in the Sandbox.
- Per-user data of the sandbox user (see above).
- A capture is a snapshot of one run. Run the project through `installo build` and `installo test` before you deploy it, and read the report.

## Diagnostics

`INS9501`, `INS9502`, `INS9520`, `INS9521`, `INS9522` and `INS9530`, plus `INS9010` and `INS9011` for approximated and unmapped items. See [diagnostics](diagnostics.md#ins95xx-repackage).
