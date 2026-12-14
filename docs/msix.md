# MSIX output

From the same `installo.yaml` Installo can also write an `.msix` package next to the `.msi`. It is a Desktop Bridge package: your normal desktop program, running with full trust, installed and updated the MSIX way (per user, clean uninstall, no installer code).

```yaml
signing:
  provider: pfxFile
  pfxFile: certs/acme.pfx
  pfxPasswordEnv: ACME_PFX_PASSWORD

outputs:
  msix:
    publisher: CN=Acme Ltd, O=Acme Ltd, C=US   # must equal the signing certificate subject
    # identityName: Acme.Notes                 # default: Acme.Notes from manufacturer and product
    # publisherDisplayName: Acme Ltd           # default: the manufacturer
    # capabilities: [internetClient]           # runFullTrust is always included
    # minVersion: 10.0.17763.0                 # default (Windows 10 1809)
```

`outputs.msix: true` uses the defaults. The package is written when you run `installo build` (after the MSI is signed) or `installo outputs <msi> <installo.yaml> --msix`.

## Result

| File | Where |
|---|---|
| `<name>.msix` | Next to the MSI. |
| `msix-report.md` | In the `outputs` folder: package facts and everything the MSIX cannot do. |
| `msix-layout\` | In the `outputs` folder, only when the package could not be packed (see below). |

## What is converted

| MSI side | MSIX side |
|---|---|
| `product.version` (3 parts) | Four-part version `major.minor.build.0`. The fourth part is always 0 because the Microsoft Store reserves it. A part above 65535 is capped. |
| `files` | Copied to the **package root** with the same relative paths (the harvester is the same as for the MSI, with the same excludes). They are not placed under `VFS`, so a program that reads its folder from the registry or from a fixed `Program Files` path will not find its files. |
| `shortcuts` to an installed `.exe` | One `Application` per executable (`EntryPoint="Windows.FullTrustApplication"`), named after the shortcut, with a Start menu entry. |
| `fileAssociations` | `windows.fileTypeAssociation` extension with the extensions and the description. |
| `protocols` | `windows.protocol` extension. |
| A program that only a file association or protocol uses | An application with `AppListEntry="none"` (no Start menu entry), reported as INS6415. |
| `product.icon` (an `.ico`) | `Assets\Square44x44Logo.png`, `Square150x150Logo.png` and `StoreLogo.png`, scaled from the largest image in the icon. Without a usable icon you get a plain colored square (INS6410): replace the three files for a real release. |
| `product.language` | The package resource language. |
| `platform` | `ProcessorArchitecture` (`x86`, `x64`, `arm64`). |
| `signing:` | The package is signed with the same provider, certificate settings and timestamp server as the MSI (`signtool`, only the names of environment variables are stored). |

When a project has no shortcut, the executable with the shortest path becomes the single application.

## What is not converted

Everything below is reported as a warning or info in the build output and in `msix-report.md`; the package is still written. The codes are in [diagnostics](diagnostics.md#ins64xx-msix).

| Area | Why |
|---|---|
| Windows services | A packaged service needs the `desktop6` service extension and elevated capabilities. Add it by hand or keep the MSI. |
| Registry values | No writes to HKLM. Registry content in a package needs a `Registry.dat` from the MSIX Packaging Tool. HKCU writes of the program at run time are virtualized. |
| Environment variables | The user or machine environment cannot be changed. |
| `scripts`, custom actions | An MSIX has no install-time code. Move the work to the first run of the program. |
| IIS, certificates, fonts, COM, ETW and performance counters, Event Log sources | Machine-wide registrations. Some have manifest extensions (for example `windows.comServer`) that you can add by hand. |
| Firewall rules, URL reservations, scheduled tasks, permissions, config and INI edits | Machine changes at install time. |
| Context menu entries | Packaged apps can add menu items only with an `IExplorerCommand` COM server. |
| Merge modules, prerequisites, instances | Not part of the package. An MSIX depends on framework packages instead of installers. |
| Desktop and startup shortcuts, shortcut arguments | The Start menu entry is the only shortcut. A startup entry can be added as a `startupTask`. |
| File association verbs, arguments and icons | Windows passes the file to the program and uses the application logo. |
| Scope, UI, properties, features, upgrade settings | An MSIX installs per user, has no installer UI, no properties and no features (the files of all features are included). Windows upgrades when the version is higher. An admin can provision for all users with DISM. |

## Publisher and signing

Windows installs only **signed** MSIX packages, and the `Publisher` in the manifest must equal the **subject of the signing certificate** exactly (for example `CN=Acme Ltd, O=Acme Ltd, C=US`, same order and spelling). If they differ, `signtool` fails with "the publisher name in the manifest does not match the signing certificate" and you get INS5003 with that text.

- Read the subject of your certificate with `(Get-PfxCertificate acme.pfx).Subject` or, for a store certificate, `(Get-Item Cert:\CurrentUser\My\<thumbprint>).Subject`.
- Without `outputs.msix.publisher` Installo uses `CN=<manufacturer>` and warns (INS6401).
- Without a `signing:` section the package is written unsigned (INS6404). Sign it later with `installo sign <file.msix> <installo.yaml>`.
- A certificate from a public CA is trusted everywhere. A self-signed certificate must first be trusted on the target machine (see sideloading).

## Packing

The package is packed with `makeappx.exe` from the Windows SDK. Installo looks for it like it looks for `signtool.exe`: the `INSTALLO_MAKEAPPX` environment variable first, then the newest `Windows Kits\10\bin\<version>\x64`. Without it, you get INS6402 (info), the MSIX is not written and the unpacked package folder `outputs\msix-layout` stays, ready for `makeappx pack /d msix-layout /p app.msix`.

## Sideloading

For testing, on a machine where you may change trust:

1. Sign the package with a certificate whose subject equals the manifest publisher.
2. For a self-signed certificate: import the `.cer` into `Cert:\LocalMachine\TrustedPeople` (administrator).
3. Install with `Add-AppxPackage .\app.msix` (current user). Developer mode is not needed when the certificate is trusted.
4. Remove with `Get-AppxPackage <identityName> | Remove-AppxPackage`.

Installo never installs the package itself.

## Command line

```
installo outputs <msi> <installo.yaml> --msix [--no-sign]
```

`--msix` needs the YAML because the files come from it (INS6406 without it). `--no-sign` writes the MSIX unsigned.
