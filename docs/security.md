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
| INS3038 | A config edit, firewall program or scheduled task command is in a folder that ordinary users can write to (see [elevated actions](#elevated-actions-config-edits-firewall-url-reservations-tasks)). |
| INS3039 | A raw `sddl` string lets a trustee that is not SYSTEM, Administrators or a service write, delete or change permissions. |

"Users" in these rules means every trustee that is not SYSTEM, Administrators, LocalService, NetworkService, Creator Owner or a service SID: Users, Everyone, Authenticated Users, Interactive, and any explicit user or group (`CONTOSO\ops` is as risky as Users). A raw `sddl` that contains `[` is an error (INS3031): property references are not supported there, because a property value must never decide who gets access.

INS3033 and INS3034 are the classic ways to let a low-privileged user plant a file that a privileged process then runs. Installo also warns (INS3016) when a per-user package contains something that needs administrator rights, and prefers virtual service accounts (`NT SERVICE\Name`) over LocalSystem. Treat these warnings as errors in CI with `installo build --warnaserror`.

## Elevated actions (config edits, firewall, URL reservations, tasks)

The native custom actions behind `configEdits`, `firewall`, `urlReservations`, `scheduledTasks` and the service logon right run as LocalSystem. This is the threat model they are built for: **a standard user can start a repair or modify of a per-machine product without a UAC prompt** (`msiexec /fa {product-code}`, or `msiexec /i {product-code} PROP=x REINSTALL=ALL`). Windows Installer passes the secure properties of that command line to the elevated server, and the deferred actions run again as SYSTEM. Everything below follows from that.

**Property values are saved at first install.** When a product is installed for the first time, the values of the properties that native rows refer to (for example `[HTTP_PORT]` in a config value) are written to `HKLM\SOFTWARE\Installo\Products\<ProductCode>\Properties`. The key has a protected DACL with SYSTEM and Administrators only, so a standard user can neither read nor change it. The key is removed on uninstall. In every later run of the same product (repair, modify, uninstall) the actions use the saved values and ignore the property values of the current command line. A user who passes `HTTP_PORT=1` to a repair changes nothing.

- **To change a setting after install**, uninstall and install again with the new values, or ship a new version (a major upgrade is a first install of the new product code, so it saves its own values). Reinstalling in place with `REINSTALLMODE` does not change the saved values on purpose: a standard user could ask for the same thing.
- A product installed by an older Installo build has no saved values. A repair or modify then stops with a clear error when a native row uses a property (rows that use no property are not affected), and an uninstall skips those rows (it logs which). Uninstall and install again once to save the values.
- Values are stored in clear text in the protected key. Do not put secrets into `configEdits`, firewall or URL values (see [Secrets handling](#secrets-handling)).

**Which columns expand properties.** Only columns that are meant to hold a value:

| Table | Expands `[PROPERTY]` | Copied unchanged (a reference there is an error, INS3037) |
|---|---|---|
| `configEdits` (JSON and XML) | `Value` | `File` (a `[#FileKey]` reference, generated by the build), `Pointer`, `XPath`, `Namespaces` |
| `firewall` | `Description`, `RemoteAddresses` | `Name`, `Program` (a `[#FileKey]` reference), `Port` |
| `urlReservations` | `Url`, `Account` | `Sddl` |
| service logon right | `Account` | |
| `scheduledTasks` | | `TaskPath`, `Definition` (task XML) |

`Url` and `Account` stay expandable because a package legitimately builds them from properties (`http://+:[HTTP_PORT]/`, `[SERVICEACCOUNT]`); the saved values keep a repair from changing them. A literal `[` or `]` in an XPath, a JSON pointer, raw JSON or task XML is just text (`//add[@key='Port']/@value` works). Property references are never expanded inside task XML, so a property value cannot add elements to a task or change its principal. Other MSI references (`[#FileKey]`, `[$Component]`, `[%ENV]`) still work in `Value`.

**The data channel is closed.** The scheduler hands its rows to the elevated action as `CustomActionData`. A property value that contains U+001E, U+001F or another control character below U+0020 (tab, carriage return and line feed are fine) fails the install with a clear message instead of being passed on, because such a character could add a key such as a different `Token` or `File`. The native parser also fails on a repeated key, requires the journal token to be 32 upper case hex digits and the item number to be decimal, and builds journal paths only from those parts (canonicalized, and checked to stay inside the journal folder).

**Config edits cannot be redirected.** `configEdits` open the target once, without following links, and do everything through that one handle:

- no junction, symbolic link or mount point on any component of the path, and the opened file's final path must equal the requested one;
- the file must have exactly one hard link;
- the original bytes are saved to the journal, then the file is rewritten through the same handle (XML is loaded from, and saved to, memory). Rollback writes the saved bytes back through a handle opened with the same checks;
- the file is **not edited when its folder grants write, modify or full control to Users, Everyone, Authenticated Users or Interactive** (the folder DACL is checked). The install fails with a message that names the folder. There is no opt-in. Files below Program Files pass. Sub folders of `ProgramData` do not, because they inherit write access for Users by default: restrict the folder first, or install config below Program Files. The build warns about the known cases (INS3038).
- MSXML runs with DTDs prohibited, `document()` and XSLT script off, no external resolution, no validation on parse and a limited element depth. JSON text with an unpaired `\u` surrogate is rejected.

**Firewall rules** the package adds carry the group `Installo <ProductCode>`. Only rules with that group are replaced or removed. A rule with the same name but another owner is left alone: install adds the package rule next to it and logs this, and uninstall or rollback does not remove the package rule while a foreign rule shares its name (the firewall API removes by name, so that could delete the wrong one).

**Scheduled tasks** are registered with the security descriptor `D:P(A;;FA;;;SY)(A;;FA;;;BA)`: only SYSTEM and Administrators can change or delete them. Give the principal enough rights in the XML itself.

**The service logon right is not revoked on uninstall.** A user account that runs a service gets "Log on as a service" at install. The right may be shared with other services, so it stays. Rollback removes it only when this install added it. Remove it in the local security policy when you no longer need it.

**The rollback journal** (`%CommonProgramFiles%\Installo\Journal`) is created with a protected DACL (SYSTEM and Administrators only, also re-applied when the folder already exists). Each rollback action deletes the journal files of its token at the end, and the commit action deletes them after a successful install.

**Logs.** The `CustomActionData` properties of the deferred, rollback and commit actions (`Installo*Exec`, `Installo*Rollback`, `InstalloCommit`) are added to `MsiHiddenProperties`, and the actions use the hide-target type bit (0x2000), so their values and targets are not written to the Windows Installer log.

**Secure properties.** Every `properties:` key and every wizard field is a secure property (public, accepted from the command line of an elevated install), as before. With the saved values this no longer lets a standard user change what the elevated actions apply. Password fields are also hidden properties and have no default.

## DLL hijacking and planting

What Installo does and does not do about it:

- The lint rules above catch the root cause: a privileged process that runs from a folder an unprivileged user can write to.
- The native code that runs during installation (the custom action DLL and the Embedded UI handler) is stored inside the MSI (the `Binary` and `MsiEmbeddedUI` tables). Windows Installer extracts and runs it from its own protected location, not from a folder next to the MSI.
- Both native DLLs link the C runtime statically, so they do not load a runtime DLL from a searched directory, and they are built with Control Flow Guard (the Embedded UI also with CET shadow stack compatibility).
- Installo signs the binaries you ship (see above), which lets AppLocker and WDAC enforce publisher rules.
- Known limit: the native code of the MSI (custom actions and Embedded UI) resolves a few Windows system DLLs by name (for example the rich edit control). Restricting that search to `System32` explicitly is planned hardening, not done yet. The `setup.exe` bootstrapper already does it (see below).

For your own application, install to a protected folder (the default is Program Files), do not make it writable by Users, and load your dependencies from the application folder with safe search flags.

## setup.exe (bootstrapper)

A project with `prerequisites` also gets a `setup.exe` that downloads and runs other vendors' installers, often elevated. That is a classic place for planting and tampering attacks, so it is built defensively:

- **It is signed after the payload is added.** The container (manifest, MSI, embedded prerequisites) is appended to the unsigned native stub first, and the finished file is signed, so the signature covers the payload. A stub that is already signed is refused (INS3041), because appending to it would break the signature. The embedded MSI is the one signed in step 7 of the build.
- **No DLL planting.** The first thing `setup.exe` does is restrict DLL loading to `System32`, so a DLL left next to it (in Downloads, for example) is never loaded. System tools (`msiexec`, `wusa`, `pnputil`) are started by full path from the system folder, never found through `PATH`; on 64-bit Windows a 32-bit `setup.exe` reaches the native `wusa` and `pnputil`.
- **A protected work folder.** Payloads are extracted below `%TEMP%` into a randomly named folder whose ACL allows only the current user, SYSTEM and Administrators, with no inherited rights, so another user or process cannot swap a file between the check and the run. Files are created exclusively (never over an existing file or link), and the folder is deleted at the end without following junctions or symbolic links.
- **Every payload is verified before it runs.** Each entry of the container carries a SHA-256 that is checked on extraction. A prerequisite that is downloaded must match its pinned SHA-256 (always required for custom `url` entries, INS3061), or, for the evergreen Microsoft links of the catalog, carry a valid Authenticode signature whose signer is Microsoft Corporation. A file that fails is deleted and never started. An offline build does the same checks at build time (INS3045, INS3046), so a bad download never gets embedded.
- **Driver packages** are extracted file by file with strict path rules (no drive, no `..`, no empty parts). The `.cat` catalog must exist (INS3063) and is checked at build time; an unsigned catalog is a warning (INS3064) because Windows will reject the driver on Secure Boot machines.
- **https only.** Downloads use WinHTTP with TLS 1.2 and 1.3, follow redirects (the aka.ms links) but never from https to http, and a link that is not https is rejected (INS1044 for custom entries).
- **Least privilege.** `setup.exe` runs as the invoking user (`asInvoker`). Only when a missing prerequisite needs administrator rights does it start one elevated copy of itself, with the same arguments plus the user's selection.
- **Post-install verification.** An installer that returns "success" is not trusted blindly: the detection rules run again, and setup stops with exit code 20701 when the product is not there (see `verifyAfterReboot` in the [cookbook](cookbook.md#a-custom-prerequisite-with-detection)).
- **Secrets stay out of the log.** Values of properties whose name contains `pass`, `pwd`, `secret`, `token`, `key` or `cred` are written as `***` in the setup log, and property values given to `msiexec` are quoted so a value cannot add options.

Limits to know about:

- The signature check of downloaded files does not query revocation servers online, so a revoked but otherwise valid Microsoft certificate would still be accepted. Pinned hashes do not have this gap, but they must be updated whenever the vendor replaces the file.
- A custom `source` is hashed when you build, so it protects against changes after the build, not against a bad file that you put in the project. Sign your own installers.
- The prerequisite installers themselves run with their own privileges and behavior. Review the `arguments` you give them.

## Secrets handling

- **No secrets in `installo.yaml`.** The `signing` section only takes the *name* of an environment variable (`pfxPasswordEnv`). Writing a literal `pfxPassword` is an error (INS1015).
- **Redaction.** Installo echoes signtool command lines for diagnostics with the PFX password replaced, and removes it from tool output before printing.
- **CI.** Store the PFX and its password as CI secrets and give them to the build as environment variables. The GitHub Action in this repository takes them through `signing-env`. Prefer Azure Artifact Signing with a short-lived identity over long-lived PFX files.
- **Service passwords.** Avoid passwords altogether with a virtual account or a gMSA. If a service must run as a user, set `password: "[SERVICE_PASSWORD]"` and pass it on the `msiexec` command line. The property is added to `MsiHiddenProperties` and treated as a secure property, so it is not written to the log. A literal password in the YAML works but is stored in the MSI in clear text and raises INS3017.
- **Logs.** Windows Installer logs can contain property values. Keep hidden properties for secrets, and review logs before sharing them in an issue. `installo log` masks properties with secret-looking names and everything in `MsiHiddenProperties`, in its text and JSON output.
- **Wizard pages.** A `password` field is a hidden property and cannot have a default (INS1058). Other fields are ordinary properties and show up in the log.
- **Config edits and properties** are not secret stores. Do not put credentials into `configEdits` values or ordinary `properties`.

## Supply chain

This repository pins every third-party GitHub Action to a full commit SHA, publishes a software bill of materials (SBOM) with each release and runs with the minimum `permissions` the workflows need. The NuGet package is published only when a `NUGET_API_KEY` secret exists.
