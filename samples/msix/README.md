# MSIX sample

One `installo.yaml` gives an MSI and an MSIX. See [docs/msix.md](../../docs/msix.md).

1. Put a program at `app/Notes.exe`. The sample ships only a placeholder text file, so `makeappx` packs it but it does not run.
2. `installo build samples/msix/installo.yaml` (the MSI needs the native custom action DLL for the firewall rule).
3. Look at `outputs/msix-report.md`: the files are under `VFS\ProgramFilesX64\Installo Samples\Installo Notes`, the registry values are in `Registry.dat` and `User.dat`, the service and the firewall rule are declared in `AppxManifest.xml`, and `Installo Notes.appinstaller` points to the package.
4. To bundle another architecture, build a copy with `platform: arm64` first and list its `.msix` under `bundle`.

Windows installs only signed packages whose publisher equals the certificate subject; add a `signing:` section for a real release. A package with a service needs an administrator to install.
