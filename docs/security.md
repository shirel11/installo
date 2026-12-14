# Security

How Installo helps you ship a package that is safe to deploy, and what it does with secrets. To report a vulnerability in Installo itself, see [SECURITY.md](../SECURITY.md).

## Signing order

Signing rewrites a file, so anything computed from a file before it is signed is wrong afterwards. `installo build` therefore signs in this order:

1. **Sign every PE file inside the package** (`.exe`, `.dll`, `.sys`, `.ocx`) before it is compressed into the cabinet. Files that already carry a signature, such as third-party binaries, are left alone. Controlled by `signing.signFiles` (default `true`).
2. **Build the MSI** from the signed files.
3. **Validate** with ICE and the Upgrade Guard.
4. **Sign the MSI.**
5. **Only now compute hashes and write outputs**: the SHA-256 for winget, the Intune package and the deployment guide.

Without a `signing` section the build still works, and warns (INS5101) about every unsigned PE file it packages, because AppLocker, WDAC and SmartScreen trust signed binaries.

Providers: `azureArtifactSigning` (key in the cloud, recommended for CI), `pfxFile`, `certificateStore` and `command`. Timestamping is on by default (RFC 3161, with retries); a timestamped signature stays valid after the certificate expires. Details and CI examples are in the [cookbook](cookbook.md#signing-with-azure-artifact-signing).

## Permission linting

Permissions are declared as friendly rights (`read`, `modify`, `full`, or detailed lists) and translated to SDDL. Installo adds full control for SYSTEM and Administrators to every `grant`, so servicing keeps working, and does not break inheritance. It then lints the result:

| Code | Warning when |
|---|---|
| INS3032 | Everyone is granted full control. |
| INS3033 | Users can modify a Program Files folder that contains executables. |
| INS3034 | A service runs as LocalSystem from a folder that ordinary users can write to. |
| INS3035 | Users, Everyone or Authenticated Users can change permissions or take ownership. |
| INS3036 | A raw `sddl` string is a protected DACL without full control for SYSTEM or Administrators (it can lock out servicing). |

INS3033 and INS3034 are the classic ways to let a low-privileged user plant a file that a privileged process then runs. Installo also warns (INS3016) when a per-user package contains something that needs administrator rights, and prefers virtual service accounts (`NT SERVICE\Name`) over LocalSystem. Treat these warnings as errors in CI with `installo build --warnaserror`.

## DLL hijacking and planting

What Installo does and does not do about it:

- The lint rules above catch the root cause: a privileged process that runs from a folder an unprivileged user can write to.
- The native code that runs during installation (the custom action DLL and the Embedded UI handler) is stored inside the MSI (the `Binary` and `MsiEmbeddedUI` tables). Windows Installer extracts and runs it from its own protected location, not from a folder next to the MSI.
- Both native DLLs link the C runtime statically, so they do not load a runtime DLL from a searched directory, and they are built with Control Flow Guard (the Embedded UI also with CET shadow stack compatibility).
- Installo signs the binaries you ship (see above), which lets AppLocker and WDAC enforce publisher rules.
- Known limit: the native code resolves a few Windows system DLLs by name (for example the rich edit control). Restricting that search to `System32` explicitly is planned hardening, not done yet.

For your own application, install to a protected folder (the default is Program Files), do not make it writable by Users, and load your dependencies from the application folder with safe search flags.

## Secrets handling

- **No secrets in `installo.yaml`.** The `signing` section only takes the *name* of an environment variable (`pfxPasswordEnv`). Writing a literal `pfxPassword` is an error (INS1015).
- **Redaction.** Installo echoes signtool command lines for diagnostics with the PFX password replaced, and removes it from tool output before printing.
- **CI.** Store the PFX and its password as CI secrets and give them to the build as environment variables. The GitHub Action in this repository takes them through `signing-env`. Prefer Azure Artifact Signing with a short-lived identity over long-lived PFX files.
- **Service passwords.** Avoid passwords altogether with a virtual account or a gMSA. If a service must run as a user, set `password: "[SERVICE_PASSWORD]"` and pass it on the `msiexec` command line. The property is added to `MsiHiddenProperties` and treated as a secure property, so it is not written to the log. A literal password in the YAML works but is stored in the MSI in clear text and raises INS3017.
- **Logs.** Windows Installer logs can contain property values. Keep hidden properties for secrets, and review logs before sharing them in an issue.
- **Config edits and properties** are not secret stores. Do not put credentials into `configEdits` values or ordinary `properties`.

## Supply chain

This repository pins every third-party GitHub Action to a full commit SHA, publishes a software bill of materials (SBOM) with each release and runs with the minimum `permissions` the workflows need. The NuGet package is published only when a `NUGET_API_KEY` secret exists.
