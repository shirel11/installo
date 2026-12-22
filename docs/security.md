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

"Users" in these rules means every trustee that is not SYSTEM, Administrators, LocalService, NetworkService, Creator Owner or a service SID: Users, Everyone, Authenticated Users, Interactive, and any explicit user or group (`CONTOSO\ops` is as risky as Users). A raw `sddl` that contains `[` is an error (INS3031): property references are not supported there, because a property value must never decide who gets access. The same applies to the account of a `grant` (`"[APP_ADMINS]": full` is an error, INS1028 when parsing and INS3031 when building): Windows Installer would resolve it from the live secure property on every repair, so a standard user could pass `APP_ADMINS=me REINSTALL=ALL` and grant himself rights. Use a fixed account name.

**Only the native custom action values are pinned.** The saved install-time values (below) protect the rows of the native actions (`configEdits`, firewall, URL reservations, scheduled tasks, service logon right). `Registry` and `ServiceInstall` rows (and anything else Windows Installer formats itself) that use a `[PROPERTY]` are resolved live by Windows Installer, from the secure properties of whoever starts the repair. Do not let a property decide something security relevant there (an account, a path that is executed or secured).

INS3033 and INS3034 are the classic ways to let a low-privileged user plant a file that a privileged process then runs. Installo also warns (INS3016) when a per-user package contains something that needs administrator rights, and prefers virtual service accounts (`NT SERVICE\Name`) over LocalSystem. Treat these warnings as errors in CI with `installo build --warnaserror`.

## Elevated actions (config edits, firewall, URL reservations, tasks)

The native custom actions behind `configEdits`, `firewall`, `urlReservations`, `scheduledTasks` and the service logon right run as LocalSystem. This is the threat model they are built for: **a standard user can start a repair or modify of a per-machine product without a UAC prompt** (`msiexec /fa {product-code}`, or `msiexec /i {product-code} PROP=x REINSTALL=ALL`). Windows Installer passes the secure properties of that command line to the elevated server, and the deferred actions run again as SYSTEM. Everything below follows from that.

**Property values are saved at first install.** When a product is installed for the first time, the values of the properties that native rows refer to (for example `[HTTP_PORT]` in a config value) are written to `HKLM\SOFTWARE\Installo\Products\<ProductCode>\Properties`. The key has a protected DACL with SYSTEM and Administrators only, so a standard user can neither read nor change it. The deferred action itself writes the key (a commit action is not used, because it does not run when rollback is disabled), and the rollback action deletes it again when a first install is rolled back; a failure to write it fails the install. The key is removed on uninstall (best effort). In every later run of the same product (repair, modify, uninstall) the actions use the saved values and ignore the property values of the current command line. A user who passes `HTTP_PORT=1` to a repair changes nothing.

- **To change a setting after install**, uninstall and install again with the new values, or ship a new version (a major upgrade is a first install of the new product code, so it saves its own values). Reinstalling in place with `REINSTALLMODE` does not change the saved values on purpose: a standard user could ask for the same thing.
- A property that a minor upgrade or patch (same product code) starts to use is not in the saved values. In maintenance the action then takes the default the package was authored with (the Property table, never the live command-line value) and adds it to the saved values. The same default is used when no values were saved at all (for example a product installed by an older Installo build), so such a repair applies the package defaults, not the values chosen at install. An uninstall does not depend on the saved values: it works even when the key is missing or unreadable.
- `scripts` that run as LocalSystem and the `data` of deferred `dotnet` custom actions use the same saved values, except hidden properties, which are not saved for them. `dll` and `exe` custom actions do not: see [custom actions](custom-actions.md#values-from-the-user) (INS4172).
- As SYSTEM an action does not trust the scheduler's word that this is a first install: when the product is registered, saved values win and are never replaced. A missing `INSTALLDIR` is taken from the product's InstallLocation in `HKLM`; an empty one is never saved.
- **Known limit.** The immediate schedulers run in a process under the account of the user who started the installer. A user who takes over that process can change the rest of the data it hands to the deferred actions: the author's part of a command line, a file name, the content of a config edit or the assembly of a `dotnet` action. This applies to all native features, steps, scripts and `dotnet` actions. A script file must still be a protected file below the saved install folder.
- Values are stored in clear text in the protected key. Do not put secrets into `configEdits`, firewall or URL values (see [Secrets handling](#secrets-handling)).

**Which columns expand properties.** Only columns that are meant to hold a value:

| Table | Expands `[PROPERTY]` | Copied unchanged (a reference there is an error, INS3037) |
|---|---|---|
| `configEdits` (JSON and XML) | `Value` | `File` (a `[#FileKey]` reference, generated by the build), `Pointer`, `XPath`, `Namespaces` |
| `firewall` | `Description`, `RemoteAddresses` | `Name`, `Program` (a `[#FileKey]` reference), `Port` |
| `urlReservations` | `Url`, `Account` | `Sddl` |
| service logon right | `Account` | |
| `scheduledTasks` | | `TaskPath`, `Definition` (task XML) |
| `iis` | `PhysicalPath` (always `[INSTALLDIR]` plus a packaged folder), `Bindings` (port, host and certificate thumbprint), `Account` | `Name`, `Path`, `AppPool`, the pool settings, `PasswordProperty` (the property name, never the password) |

`Url` and `Account` stay expandable because a package legitimately builds them from properties (`http://+:[HTTP_PORT]/`, `[SERVICEACCOUNT]`); the saved values keep a repair from changing them. A literal `[` or `]` in an XPath, a JSON pointer, raw JSON or task XML is just text (`//add[@key='Port']/@value` works). Property references are never expanded inside task XML, so a property value cannot add elements to a task or change its principal. Other MSI references (`[#FileKey]`, `[$Component]`) still work in `Value`. Environment references (`[%NAME]`) are an error (INS3037) and stay literal text in the native action: they would be resolved again, live, during a repair started by a standard user.

**The data channel is closed.** The scheduler hands its rows to the elevated action as `CustomActionData`. A property value that contains U+001E, U+001F or another control character below U+0020 (tab, carriage return and line feed are fine) fails the install with a clear message instead of being passed on, because such a character could add a key such as a different `Token` or `File`. The native parser also fails on a repeated key, requires the journal token to be 32 upper case hex digits and the item number to be decimal, and builds journal paths only from those parts (canonicalized, and checked to stay inside the journal folder).

**Config edits cannot be redirected.** `configEdits` open the target once, without following links, and do everything through that one handle:

- no junction, symbolic link or mount point on any component of the path, and the opened file's final path must equal the requested one;
- the file must have exactly one hard link;
- the original bytes are saved to the journal, then the file is rewritten through the same handle (XML is loaded from, and saved to, memory). Rollback writes the saved bytes back through a handle opened with the same checks;
- the file is **not edited when its folder grants write, modify or full control to any trustee other than SYSTEM, Administrators and TrustedInstaller** (the folder DACL is checked; Users, Everyone, Authenticated Users, a domain group or a single user all count, and CREATOR OWNER or OWNER RIGHTS count unless the owner is an administrator). A file on a `subst` drive or in a mounted folder is refused too (a drive path with a reparse point on any component is never edited). The install fails with a message that names the folder. There is no opt-in. Files below Program Files pass. Sub folders of `ProgramData` do not, because they inherit write access for Users by default: restrict the folder first, or install config below Program Files. The build warns about the known cases (INS3038).
- XML configs that contain a `DOCTYPE` are refused (MSXML runs with `ProhibitDTD`); a config with a DTD cannot be edited. MSXML also runs with `document()` and XSLT script off, no external resolution, no validation on parse and a limited element depth. JSON text with an unpaired `\u` surrogate is rejected.

**Programs that setup runs as LocalSystem** (`scripts`, and `run` of `steps` with an installed file) must be out of reach of ordinary users: on a local drive, no link on the path, and the file and its folder not writable, and no folder above it replaceable, by an account other than SYSTEM, Administrators and TrustedInstaller. Otherwise an install or repair fails and an uninstall skips the program. The build warns about the known cases (INS3038).

**Firewall rules** the package adds carry the group `Installo <ProductCode>`. Only rules with that group are replaced or removed. A rule with the same name but another owner is never touched: install adds the package rule next to it and logs this. The firewall API removes by name, so when a foreign rule shares the name, uninstall and rollback first rename the package rule to a unique temporary name and remove that name, so the package rule never outlives the product and the foreign rule is never deleted.

**Scheduled tasks** are registered with the security descriptor `D:P(A;;FA;;;SY)(A;;FA;;;BA)`: only SYSTEM and Administrators can change or delete them. Give the principal enough rights in the XML itself.

**IIS objects** (`iis`, see [IIS hosting](iis.md)) are written through the IIS configuration API in process, never through a command line. The package records what it created in a protected registry value (SYSTEM and Administrators only) and removes only those objects; something that existed before the install makes the install fail unless `existing: reuse` is set, and is never removed. Bindings are checked again when they run (a property value that adds a separator changes the field count and is refused, a certificate thumbprint must be found in the computer store). The password of an account identity is the only secret in the feature: it is read from a hidden, secure property at the first install only, travels in the data of the one deferred action that creates the pool, and is not saved for repairs, not part of the rollback data and never logged (the properties are in `MsiHiddenProperties` and the actions hide their target).

**SQL scripts** (`sql`, see [SQL scripts](sql.md)) run through ODBC in the deferred LocalSystem action; no process is started and no command line is built. An embedded script lives in the MSI and cannot be changed after the build; an installed script is read through a verified handle and refused in a folder that ordinary users can write to. The server, database and user are expanded from the values saved at the first install (a standard user cannot redirect a repair). The SQL password is the only secret: it is read from a hidden, secure property each time a script runs (it is never saved), travels in the data of the one deferred action that needs it, and is not part of the rollback data (neither is the script text) and never logged (`MsiHiddenProperties`, hidden action targets). Connections are encrypted by default, and a password property that is also listed under `properties` is a build error because it would be written into the MSI.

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

## Files that custom actions run

Checks with a `script` and .NET custom actions are unpacked to a new folder and run from there. When the installer process is elevated (SYSTEM, or an installer started by an elevated administrator), that folder is `%CommonProgramFiles%\Installo\Checks\<random>` or `...\Managed\<random>`, created with the owner Administrators and a protected ACL for SYSTEM and Administrators only. A parent folder that already exists is used only when it is a real folder (no link) owned by administrators, and its ACL is applied again; an existing run folder is never used. The user's `%TEMP%` would not do: the unelevated programs of the same user can write there. A process that is not elevated uses `%TEMP%`, because there is no boundary to protect.

A .NET action that does not call its `Session` for 60 minutes counts as hung: it is stopped and the action fails with a message. No C++ exception leaves the native custom action DLL; it becomes a failed action.

Limit: an elevated `dotnet` or PowerShell process still reads the environment variables of the user (for example `DOTNET_STARTUP_HOOKS`), as every elevated program does.

## setup.exe (bootstrapper)

A project with `prerequisites` also gets a `setup.exe` that downloads and runs other vendors' installers, often elevated. That is a classic place for planting and tampering attacks, so it is built defensively:

- **It is signed after the payload is added.** The container (manifest, MSI, embedded prerequisites) is appended to the unsigned native stub first, and the finished file is signed, so the signature covers the payload. A stub that is already signed is refused (INS3041), because appending to it would break the signature. The embedded MSI is the one signed in step 7 of the build.
- **No DLL planting.** The first thing `setup.exe` does is restrict DLL loading to `System32`, so a DLL left next to it (in Downloads, for example) is never loaded. System tools (`msiexec`, `wusa`, `pnputil`) are started by full path from the system folder, never found through `PATH`; on 64-bit Windows a 32-bit `setup.exe` reaches the native `wusa` and `pnputil`.
- **A protected work folder.** When `setup.exe` runs elevated, the work folder is created below `%windir%\Temp` with the ACL `D:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)` plus a high integrity label (`S:(ML;OICI;NWNRNX;;;HI)`): only SYSTEM and Administrators, no entry for the user at all and nothing inherited. This matters because the elevated copy runs as the same user as the unelevated one: a folder with a user entry (the usual `%TEMP%` folder) could be changed by malware running as that user, between the check and the run. `%windir%\Temp` was chosen over `%ProgramData%` because a standard user may create `%ProgramData%\Installo` first and so own the parent of the work folder, while in `%windir%\Temp` users can create folders but cannot list, rename or delete the folders of others. The folder itself is also held open without delete or write sharing. A run that is not elevated has no privilege boundary to protect and keeps the old ACL (current user, SYSTEM, Administrators) below the user's `%TEMP%`. Files are created exclusively (never over an existing file or link), and the folder is deleted at the end without following junctions or symbolic links.
- **What is checked is what runs.** Each payload (the MSI, a prerequisite, each file of a driver package) is opened with read sharing only right after extraction or download, hashed and signature checked through that open handle, hashed again through the same handle immediately before the process is created, and released only when that process has ended. Nobody can write, replace, rename or delete it in between. The end matters: `msiexec` reads the package only after the user answered the UAC prompt, long after its process was created. The bundle itself (`setup.exe` as it was started) is held the same way for the whole run, and at start `setup.exe` checks that the file it reads is the image its own process runs (volume and file id compared with the mapped image), so replacing or renaming the file after start does not change which payload is used. The unelevated copy passes nothing to the elevated one except the command line you approve in the UAC prompt (plus a random name for the log folder, see below).
- **Every payload is verified before it runs.** Each entry of the container carries a SHA-256 that is checked on extraction. A prerequisite that is downloaded must match its pinned SHA-256 (always required for custom `url` entries, INS3061), or, for the evergreen Microsoft links of the catalog, pass all of these: a valid Authenticode signature checked with whole-chain revocation, the signer's common name equals `Microsoft Corporation` (exact, never a substring), the chain ends at a Microsoft root certificate, and the version resource names the expected product (`expectedProduct` of the catalog entry, recorded in the manifest). A file that fails is deleted and never started. An offline build does the same signer check at build time (INS3045, INS3046; the signer is compared by its exact CN, not by substring), so a bad download never gets embedded, and a catalog entry without pinned hash must name signers and `expectedProduct` (INS3065). `setup.exe` also refuses a manifest with a download that has neither a SHA-256 nor accepted signers. The `expectedProduct` texts of the catalog are alternatives matched against ProductName, FileDescription, InternalName and OriginalFilename; they were written from how Microsoft names these installers and are not verified against every release, so if the check rejects a genuine installer, adjust that catalog entry.
- **No planted prerequisite from the download folder.** A file next to `setup.exe` is used instead of a download only if it has a pinned SHA-256, or if `setup.exe` is run from a folder made by `/layout`: that writes a marker file (`installo-layout.txt`) with the manifest hash of this bundle and the SHA-256 of each payload it stored, and a file is used only when it matches the marker. The copy is made into the work folder and verified there. The marker is an integrity check, not proof of origin (it says the files match the bundle that wrote the marker, not who made the layout): someone who can write both the file and the marker still has to pass the signer, Microsoft root and product checks above.
- **Revocation.** Signatures are checked with `WTD_REVOKE_WHOLECHAIN`. When a file did not come from the network in this run (a local copy or an embedded payload) only cached revocation data is used, and a result that only says revocation cannot be checked (`CERT_E_REVOCATION_FAILURE`, `CRYPT_E_REVOCATION_OFFLINE`, `CRYPT_E_NO_REVOCATION_CHECK`) is accepted, so an offline install does not fail for that reason alone. For a file that was just downloaded those results fail the check.
- **Download size.** A download may not exceed the size in the manifest when known, else the announced `Content-Length`, and never 2 GB.
- **Driver packages** are extracted file by file with strict path rules (no drive, no `..`, no empty parts). The `.cat` catalog must exist (INS3063) and is checked at build time; an unsigned catalog is a warning (INS3064) because Windows will reject the driver on Secure Boot machines.
- **https only.** Downloads use WinHTTP with TLS 1.2 and 1.3, follow redirects (the aka.ms links) but never from https to http, and a link that is not https is rejected (INS1044 for custom entries).
- **No program from the user's profile runs elevated.** A bundle with a chain keeps a copy of `setup.exe` that a later version runs to remove the older one. Per machine the copy is below `%ProgramFiles%`. Per user the copy is in `%LocalAppData%` and its path is in HKCU, both writable by the user, so an instance that was elevated through UAC (for a prerequisite) never runs it: the unelevated copy that started it does, as the user, when the elevated one succeeded. When there is no unelevated copy (setup was started from an elevated prompt), the older version keeps its Apps & Features entry until setup runs again without administrator rights, and the log says so.
- **No administrator rights in the user's profile.** The cache and the Apps & Features entry of a per user bundle are in `%LocalAppData%` and HKCU, where a planted junction could redirect a write or a delete. An elevated `setup.exe` creates and removes them with the rights of the plain user: the thread runs with a copy of its token without the administrators group and privileges, at medium integrity, so a link leads nowhere the user could not write anyway. If the rights cannot be dropped, nothing is written there. A cache that is still in use is removed at the next sign-in as the user, never by the restart list of SYSTEM, and a folder tree is never deleted through a link.
- **What an elevated `setup.exe` still takes from HKCU.** Entries of a per user bundle without a GUID key or with a malformed version are ignored. The version of a well formed entry can say that a newer bundle is installed, which only stops setup, and its package list can name packages of this same bundle that an uninstall removes. A program of the user can fake both; it cannot add a program, a path or a package that is not in the bundle.
- **Least privilege.** `setup.exe` runs as the invoking user (`asInvoker`). Only when a missing prerequisite needs administrator rights does it start one elevated copy of itself, with the same arguments plus the user's selection.
- **Post-install verification.** An installer that returns "success" is not trusted blindly: the detection rules run again, and setup stops with exit code 20701 when the product is not there (see `verifyAfterReboot` in the [cookbook](cookbook.md#a-custom-prerequisite-with-detection)).
- **Secrets stay out of the log.** `setup.exe` never writes property values into its log: the command line is logged with every `PROPERTY=value` argument masked as `PROPERTY=***`, and the properties passed to `msiexec` are listed by name only. Property values given to `msiexec` are quoted so a value cannot add options. Be aware that the `msiexec` command line itself (visible to other processes while it runs) and the verbose MSI log (`/l*v`, kept because it explains failed installs) can contain the values; hide secrets from the MSI log with `MsiHiddenProperties` (see below).
- **The elevated log cannot be redirected.** The elevated copy ignores any `/log` path from the unelevated side (which could point it at a file or link of its choice) and writes its log and the `msiexec` log into a folder it creates itself, `%windir%\Temp\Installo-log-<random>` (SYSTEM and Administrators full control; the interactive user may read and delete only). When it ends, the unelevated copy, which waits for it, appends that log to the log you asked for and copies the `msiexec` log next to it (`<log>-msi.log`) as the user, then deletes the folder. Logs are opened with `CREATE_NEW` and without following reparse points; when the file already exists, an elevated `setup.exe` uses a new name, and an unelevated one appends to it (never through a link). The random name comes from the system random number generator, and `setup.exe` stops if that fails.

Limits to know about:

- Evergreen links are, by design, not pinned: a genuine Microsoft installer of the right product and any version passes, so an older vulnerable release put next to `setup.exe` together with a layout marker would be accepted. Pinned hashes do not have this gap, but they must be updated whenever the vendor replaces the file.
- When `setup.exe` is not elevated and runs `msiexec` itself, Windows Installer asks for elevation on its own for a per-machine MSI, and the MSI is then read from the user's `%TEMP%`. It is held open without write or delete sharing until `msiexec` ends, so it cannot be swapped while the prompt is shown. Elevating `setup.exe` first (it does that only when a selected prerequisite needs administrator rights) would use the protected folder.
- A custom `source` is hashed when you build, so it protects against changes after the build, not against a bad file that you put in the project. Sign your own installers.
- The prerequisite installers themselves run with their own privileges and behavior. Review the `arguments` you give them.

## Embedded UI wizard pages (test buttons)

The Embedded UI can show test buttons (`test-sql`, `test-port`, `test-http`, `test-path`). They run what the user typed, with the user's rights:

- **`test-sql` validates the server certificate.** It connects with `Encrypt=yes;TrustServerCertificate=no`, so a network attacker cannot read the login by presenting its own certificate. A test server with a self-signed certificate needs an explicit opt in by the page author: `"trustServerCertificate": true` on the action in `pages.json`. The YAML front end does not offer that key yet, so it is a native default only (no opt in is possible from `installo.yaml` today). With SQL authentication (a password) the check never falls back to the old `SQL Server` ODBC driver, which cannot encrypt; the user sees a message asking for `ODBC Driver 18 for SQL Server` instead.
- **Regular expressions are bounded.** A field `pattern` is only matched against values up to 1024 characters (patterns up to 512), because `std::wregex` recurses and a very long input can overflow the stack. A longer value does not match. A pattern the engine cannot compile is ignored, as before.
- **`pages.json` is parsed strictly.** An unpaired UTF-16 surrogate in a `\u` escape makes the whole file invalid.
- **Known limit: UNC paths and remote hosts.** `test-path` and `test-http` follow whatever the user typed. A `\\host\share` path or a URL to a remote host makes Windows contact that host and possibly send NTLM credentials of the user. This is the user's own input in their own session, so it is documented rather than blocked; do not point test buttons at paths from untrusted sources.

## Actions that open or run things

Screen `actions` rules (see [UI blocks](ui-blocks.md#actions)) can open a file and start a program from the Embedded UI, so they are restricted:

- **Never in the preview, never in a silent install.** The editor preview does nothing. With a silent or reduced UI no rule runs.
- **Opening an installed file is allowed on the finish screen only, after a successful install.** The path must be relative (checked when the YAML is read and again by the UI). The UI canonicalizes it with links followed (a junction or symbolic link cannot lead out), requires the result to lie inside the install folder and to be an existing file, and refuses folders. When the installer runs elevated, the file is started through the user's Explorer, so it opens with the user's rights, not elevated.
- **A bundled file (`open: ${asset:Name}`) is a document.** The build refuses a program, script, installer or shortcut type, and the UI refuses it again. The list: `exe com scr bat cmd ps1 psm1 vbs vbe js jse wsf wsh hta msi msp msix appx lnk url pif cpl reg dll sys jar msc gadget application appref-ms`. The file is copied to a temporary folder and opened with the default program for its type, not elevated. Only a file name of the form `doc0.ext` that the build wrote can be named, never a path.
- **A finish screen `run` or `open` of an installed file is checked at build time** against the files the package installs (INS3147), so a typo is an error and not a silent no-op. A program that is started after the install is started as the signed-in user, never elevated, also when the installer is elevated (through the user's Explorer); if that is not possible it is not started.
- **The trial window never changes the machine** (`installo try`): no install, no program is started (a notice shows what would start), and files are opened from the source folder of the project.
- **`https` only for addresses.** Other schemes (`http`, `file`, and so on) are rejected when the YAML is read and when `pages.json` is loaded.
- **`run` uses the user's rights.** The command is started without a shell (no `cmd /c`, no expansion of `&` or `|`), and Installo never elevates it. `[PROPERTY]` values typed by the end user are inserted into `args` as plain text; do not hand them to a program that treats them as commands.
- **`set` writes only public properties** that the page author names; the values are passed to the install with the other field values (and are listed in `SecureCustomProperties`). Do not use them for secrets: use a `password` field, which is hidden.
- **Limits:** at most 64 rules per screen or page, and a `goto` chain of at most 8 screens on entering, so a loop of rules cannot hang the installer.

## Certificates and PFX files

- **Prefer `.cer`.** A public certificate in the MSI holds nothing secret. A `.pfx` puts the private key in the package, protected only by the PFX password, so anyone who has the MSI can attack it offline (INS4123).
- **The PFX password is given at install time**, as a public property (`msiexec /i app.msi CERT_PASSWORD=...`). It is never read from the YAML or an environment variable at build time, and `password` or `pfxPassword` keys in the YAML are refused (INS1015). The property is added to `MsiHiddenProperties` and `SecureCustomProperties`, and it is not saved in the property store that other values use, so it is not written to the registry, the journal or the log.
- **LocalMachine\Root** trusts a certificate authority for every user and service (INS4120). Use it only for an authority you control.
- **Only certificates this package added are removed.** The native action records the thumbprints it added; a certificate that was there before is never removed, and rollback restores the previous state.
- Limits: the private key of a PFX that an uninstall removes cannot be restored if that uninstall is rolled back. `CurrentUser\Root` shows a Windows confirmation prompt.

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

**Built-in updates** (`updates`, see [Built-in updates](updates.md)): the updater verifies everything before it runs anything. The feed is accepted only with a valid detached signature (ECDSA P-256 or RSA) made with the private key that matches the public key stored in the product; the MSI must match the SHA-256 (and size) of that feed and, when the product has a `signing` section, carry a valid Authenticode signature. The package is held open by the updater while it is verified and while the installer starts, so it cannot be swapped in between. Only https is used, redirects that leave https are refused, and a lower version is refused unless the feed explicitly allows a rollback. The private key is only ever passed to `installo feed` (environment variable or file) and is never stored.

## Checks and steps

The `steps` run elevated (LocalSystem) on the end user's computer, and the values come from the person who runs the setup.

- **Links.** A junction, symbolic link or mount point is never followed. A source entry that is a link is skipped; a destination (or a parent folder of it) that is a link stops the step. Deleting never enters a link.
- **Refused roots.** `delete`, the destination of `copy`, `createFolder` and `writeFile` refuse a drive root, the Windows folder (and everything below it), the Program Files roots, the Users folder and a user profile root. A written out path is a build error (`INS3232`); a path from a property is checked again when the step runs, after it is expanded.
- **Source.** The folder a `copy` reads is read as the user signed in at the computer, then written as the system. Without such a user the system reads it. Copying a folder that other people can change is a decision of the author: the content ends up in a place where it may be used by the product.
- **Command lines.** Arguments are separated first and every argument is quoted (the rules of `CommandLineToArgvW`); a value is never pasted into a command line. A `.cmd` or `.bat` file is refused an argument with `& | < > ^ % !` or a quote. The deferred action receives its data only through `CustomActionData`.
- **Bundled scripts.** A script of a `run` step or a `script` check is limited to 64 KB. A step script is written to the rollback journal folder (administrators and SYSTEM only), run from there and deleted. A check script runs as the installing user from a new file in that user's temp folder. `asUser` is not allowed for a bundled script.
- **Manifest.** What each step created is recorded in `%CommonProgramFiles%\Installo\Steps` (protected DACL), so a standard user cannot add a path that uninstall would delete.
- **Checks** change nothing on the computer. `writable` creates a temporary file and removes it. `reachable` and `script` make network calls and run code: write them as you would a script.

