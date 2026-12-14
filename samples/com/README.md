# COM registration sample

Per-machine package for a Windows Sandbox or test VM. Build: `installo build installo.yaml --output out\com.msi`.
`Widgets.dll` and `Widgets.tlb` are placeholder text files: the sample shows the registry rows, nothing loads the DLL.

## What to check

Install: `msiexec /i com.msi /l*v install.log`

1. `HKCR\CLSID\{6C0F7A1E-3D52-4B8A-9E14-0A7B5C2D8F31}` has the description `Installo Widget`; its `InprocServer32` default is `C:\Program Files\Installo Samples\Installo Com Demo\Widgets.dll` and `ThreadingModel` is `Both`.
2. `ProgID` is `Installo.Widget.1`, `VersionIndependentProgID` is `Installo.Widget`, and `HKCR\Installo.Widget.1\CLSID` and `HKCR\Installo.Widget\CurVer` exist.
3. `HKCR\TypeLib\{1B2C3D4E-5F60-4718-8A9B-0C1D2E3F4A5B}\1.0\0\win64` points to `Widgets.tlb`.
4. `HKCR\Interface\{2C3D4E5F-6071-4829-9BAC-1D2E3F4A5B6C}` has `ProxyStubClsid32` (the OLE Automation marshaler) and `TypeLib` with `Version` = `1.0`.
5. Uninstall: all of these keys are gone.

Automatic check: `installo test installo.yaml com.msi` (Windows Sandbox).
