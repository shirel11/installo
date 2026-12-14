# Fonts and certificates sample

Installs a tiny test font (`fonts/InstalloSample.ttf`, CC0) and test certificates. Meant for a Windows Sandbox or a test VM, never for your own machine.

## Build

```powershell
.\prepare-certs.ps1                 # makes .\certs\*.cer and *.pfx (self-signed, 30 days, never committed)
installo build installo.yaml --output out\certs-fonts.msi
```

The build prints two warnings on purpose: INS4123 (a PFX is stored in the MSI) and INS4121 (a CurrentUser certificate in a per-machine package).

## What to check in a Windows Sandbox

Install: `msiexec /i certs-fonts.msi SAMPLE_PFX_PASSWORD=InstalloSample1 /l*v install.log`

1. Font "Installo Sample Regular" appears in Settings > Fonts (and in `C:\Windows\Fonts`).
2. `certlm.msc`: `Installo Sample CA (test only)` under Trusted People; `Installo Sample User (test only)` under Personal, with a private key.
3. `certmgr.msc` (current user): the CA certificate under Trusted People.
4. `install.log` shows `SAMPLE_PFX_PASSWORD` as `**********` and never the password.
5. Repeat the install without `SAMPLE_PFX_PASSWORD`: the PFX is skipped on repair; note what a fresh install without it does (expected: a clear error, not a silent skip).
6. Pre-existing certificate: import `certs\installo-sample-ca.cer` into LocalMachine\TrustedPeople by hand, then install and uninstall. After uninstall it must still be there. Without the manual import it must be gone after uninstall.
7. Uninstall: the font, both LocalMachine certificates and the CurrentUser one are removed; `HKLM\SOFTWARE\Installo\Products\<ProductCode>\Certificates` is gone.
8. Rollback: install with a wrong password (`SAMPLE_PFX_PASSWORD=wrong`); the install fails and the CA certificate added earlier in the same run is removed again.

For per-user fonts (`scope: perUser`), check `%LOCALAPPDATA%\Microsoft\Windows\Fonts` and the value names under `HKCU\Software\Microsoft\Windows NT\CurrentVersion\Fonts` (Windows 10 1809 or later).
