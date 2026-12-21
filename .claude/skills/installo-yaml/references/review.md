# Final review

Go through every line before you hand over. Fix what fails; explain what you leave.

## Builds

- [ ] `installo lint` has no errors.
- [ ] `installo build --no-sign` succeeds. Every warning left is explained (for example INS5101 unsigned files when there is no certificate yet).
- [ ] Every path in `files` exists and lists only what should ship (no `.pdb`, secrets, logs, development configs).

## Upgrades

- [ ] `upgradeCode`: new for a new product, unchanged for an existing one (compare with the old installer: `installo explain old.msi`).
- [ ] The version is higher than the last release, or comes from `from-assembly` or `${git.version}`.
- [ ] `productCode` is left out (auto) unless minor upgrades or patches are wanted.
- [ ] With an earlier release at hand: `upgrade.baseline` or `installo build --baseline old.msi` runs the Upgrade Guard.
- [ ] User data and settings are not lost on upgrade (data outside the install folder, `overwrite: never`, `onUninstall: keep` where needed).

## Silent install

- [ ] Every page field has a `default` or `required: true`.
- [ ] The report lists the silent command line with every public property: `msiexec /i <msi> SERVICE_PORT=5000 DB_SERVER=sql01 /qn`.
- [ ] Nothing depends on a screen being shown (a `set` action or a `goto` rule changes only the wizard path).

## Security

- [ ] No password, key or certificate in the YAML; `signing` uses environment variable names.
- [ ] Services run with the least account that works (`NT SERVICE\<name>`, LocalService, NetworkService), not LocalSystem without a reason.
- [ ] Firewall rules are narrow: a program or port, `profiles: domain,private`, `remoteAddresses` when known.
- [ ] Writable folders are outside Program Files, or `permissions` grant only what the app writes.
- [ ] Scripts and custom actions that run as LocalSystem only read files from the install folder or the package.

## Uninstall

- [ ] Everything the product adds has a counterpart that removes it (sections do this; steps with `onUninstall: remove`; scripts and custom actions need an uninstall entry).
- [ ] What must survive uninstall is kept on purpose and the user knows (data, logs).
- [ ] A per-user package has no machine-wide items (INS3016).

## Test

- [ ] `expect:` covers the main file, the service state, a port or URL, a registry value or config edit, and a shortcut.
- [ ] With Windows Sandbox: `installo test` passes install, repair and uninstall with no leftovers. Without it, say so.

## Report to the user

1. What the installer does, in a short list.
2. The defaults you chose and why.
3. The silent install and uninstall command lines.
4. Warnings left, and what is not verified (for example: built, not installed; screens not opened with `installo try`).
