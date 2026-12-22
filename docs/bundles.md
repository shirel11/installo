# Bundles: one setup.exe for several packages

`setup.exe` (the bootstrapper) installs the [prerequisites](cookbook.md#prerequisites-net-and-vc) and then your MSI. With `bundle.chain` it installs more packages too: other MSIs, patches (.msp) and installers (.exe), in the order you list them, with your MSI at the place you choose.

A chained setup.exe behaves like one product:

- **One entry in Apps & Features.** The bundle registers itself; the MSIs of the chain are hidden behind it unless you set `visible: true`.
- **Uninstall** from Apps & Features removes the chain in reverse order: only the packages the bundle installed itself. A package that was already on the machine before the bundle stays, since other software may use it.
- **Upgrade.** A newer setup.exe finds the older version (same bundle UpgradeCode), installs the new chain, then lets the old version remove what the new chain no longer has.
- **No downgrade.** When a newer version is installed, setup.exe stops with exit code 1638 and a clear message.
- **Rollback.** When a vital package fails, the packages installed by this run are removed again, newest first.

## Example

```yaml
product:
  name: Contoso Suite
  manufacturer: Contoso
  version: 2.1.0
  upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93

prerequisites:
  - dotnet-desktop-10

bundle:
  chain:
    - name: Contoso Agent
      source: packages/ContosoAgent.msi
      properties: { AGENT_MODE: server }
      when: { arch: [x64, arm64] }
    - product                          # your MSI; last when you leave it out
    - name: Contoso Viewer
      url: https://downloads.contoso.com/viewer/2.1/ViewerSetup.exe
      sha256: 9f2c...                  # 64 hex digits
      arguments: /S
      uninstallArguments: /S /uninstall
      detect:
        - registry: { key: "HKLM\\SOFTWARE\\Contoso\\Viewer", value: Version, minVersion: "2.1" }
      vital: false
```

A runnable sample is in [samples/bundle-chain](../samples/bundle-chain/README.md).

## Chain items

| Key | Meaning |
|---|---|
| `product` | The MSI this project builds. Write it as a plain list item. Without it, the product goes last. |
| `name` | Name in the progress window ("Installing Contoso Agent"). Required. |
| `id` | Stable id, default the name in lower case with dashes. Keep it the same across versions: an upgrade keeps every package whose id is still in the new chain. |
| `source` or `url` + `sha256` | The file: embedded in setup.exe, or downloaded over https and checked against the SHA-256. `bundle.offline: true` embeds downloads too. |
| `type` | `msi`, `msp` or `exe`. Default: the file extension. |
| `arguments` | exe: the install arguments. msi and msp: extra msiexec arguments after `/qn /norestart`. |
| `uninstallArguments`, `repairArguments` | exe only. Without uninstall arguments an exe is never removed (not by rollback, not by uninstall). |
| `properties` | msi and msp only: public properties, for example `{ AGENT_MODE: server }`. Values are masked in the log. |
| `detect` | The same rules as for [prerequisites](yaml-reference.md#prerequisitesdetect). Default: an msi by its ProductCode, an msp by its patch code. An exe without rules runs on every install (warning INS3272). |
| `when` | Install only when it holds: `arch` (x86, x64, arm64), `minOsBuild` (for example 19041), `property` (`NAME` or `NAME=value` given on the setup.exe command line). |
| `vital` | Default true: a failure stops setup and rolls back. false: the failure is logged and setup goes on. |
| `visible` | msi only: keep its own Apps & Features entry. |

`bundle.upgradeCode` sets the identity of the bundle. Leave it out and Installo derives a stable one from `product.upgradeCode`. Change it only when you want a new, separate product.

## How it runs

1. setup.exe looks for an installed version of the bundle. A newer one stops the run (1638).
2. It installs the missing prerequisites (they are shared runtimes and are never removed).
3. It walks the chain in order. A package whose `when` does not hold, or that is already detected, is skipped. Every msi and msp runs silently and writes its own log next to the setup log (`<log>-msi-<id>.log`). Your MSI shows its own screens unless setup runs with `/quiet` or `/passive`.
4. After each install it checks the `detect` rules again; a package that reports success but is not found counts as failed.
5. It copies itself into a cache (`%ProgramFiles%\Installo\Bundles\{id}` per machine, `%LocalAppData%\Installo\Bundles\{id}` per user) and writes the Apps & Features entry.
6. On an upgrade it runs the cached setup.exe of the older version with `/uninstall /keep=<ids>`: the old version removes only the packages the new chain does not have, and its own entry. For a per user bundle this step always runs without administrator rights, also when a prerequisite needed them (see [security](security.md#setupexe-bootstrapper)).

Restart codes (3010, 1641) are collected and setup.exe asks for one restart at the end.

## Command line

| Command | What it does |
|---|---|
| `setup.exe` | Install or upgrade (the window). |
| `setup.exe /quiet` or `/passive` | Install without questions or with progress only. |
| `setup.exe /repair` | Repair every installed msi, run `repairArguments` of the exes, install what is missing. |
| `setup.exe /uninstall` | Remove the chain in reverse order and the Apps & Features entry. |
| `setup.exe /layout <dir>` | Write every payload next to a copy of setup.exe for offline use. |
| `PROPERTY=value` | Passed to your MSI, and used by `when.property`. |

Exit codes: 0 success, 3010 success with a restart pending, 1602 cancelled, 1638 a newer version is installed, otherwise the exit code of the package that failed.

## Notes and limits

- A per machine bundle (`scope: perMachine`) asks for administrator permission once, for the whole chain. A per user bundle runs without elevation, so every package in it must install per user.
- msp packages are applied with `msiexec /update` and removed from each target product with `MSIPATCHREMOVE`. Repair skips them (repairing the product covers the patch).
- An exe package is rolled back only when it has `uninstallArguments`. Before the uninstall the file is checked against its SHA-256 again.
- The prerequisites stay installed on uninstall and rollback; other software may use them.
- A cached setup.exe that is running while it uninstalls itself is deleted at the next restart (per machine) or sign-in (per user).
- The classic bundle (prerequisites and the MSI, no `chain`) is unchanged: it has no Apps & Features entry of its own.

## Diagnostics

| Code | Meaning |
|---|---|
| INS1270 | A chain item is invalid (missing name or file, unknown type, `uninstallArguments` on an msi, bad `when` or property name). |
| INS1271 | Two chain items have the same id, or `product` is listed twice. |
| INS3270 | The `source` of a chain package does not exist. |
| INS3271 | The ProductCode of an msi (or the main MSI), or the patch code of an msp, cannot be read. |
| INS3272 | Warning: an exe package has no `detect` rules. |
| INS3273 | Warning: an exe package has no `uninstallArguments`. |
| INS3274 | Warning: a chain msi has the UpgradeCode of the main product. |
| INS3275 | Warning: an msp names no target product and has no `detect` rules. |
