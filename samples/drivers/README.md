# Drivers sample

Adds a device driver package to the Windows Driver Store with the native driver action (no script custom action). See [docs/drivers.md](../../docs/drivers.md).

1. Put your signed driver package into `drv/`: the `.inf`, its `.sys` and its `.cat`. The `device.inf` here is a placeholder and does not install.
2. Build the native custom action DLL once: `src\Native\CustomActions\build-native.ps1`.
3. `installo build samples/drivers/installo.yaml`
4. Install in Windows Sandbox or a test VM, never on your own machine: `msiexec /i "Installo Driver Demo.msi" /l*v install.log`. The log shows `driver: drivers/device.inf published as oemNN.inf`, and `pnputil /enum-drivers` lists the package.
5. Uninstall removes the package again; `HKLM\SOFTWARE\Installo\Drivers\{UpgradeCode}` remembers the published name until then.

Options per driver: `force: true` installs even when the package is not a better match than the current driver, `stageOnly: true` only adds it to the Driver Store.
