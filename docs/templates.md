# Templates

`installo init --template <name>` writes an `installo.yaml` for a common kind of app. Every template parses without errors; edit the paths to match your publish output, then run `installo lint` and `installo build`.

```
installo init --list-templates
installo init --template service --name "Acme Agent" --manufacturer "Acme" --exe AcmeAgent.exe
```

`--name` sets the product name (default: the folder name), `--manufacturer` the company, `--exe` the executable name (default: the product name without spaces plus `.exe`). A fresh `upgradeCode` is generated each time.

| Template | For | Main sections |
|---|---|---|
| `wpf` | WPF app | `files`, `shortcuts`, `prerequisites` (.NET Desktop Runtime) |
| `winforms` | Windows Forms app | `files`, `shortcuts`, `prerequisites` (.NET Desktop Runtime) |
| `winui3` | Unpackaged WinUI 3 app | `prerequisites` (`windows-app-sdk-2.7`; match your SDK version) |
| `service` | Windows service | `services`, optional `firewall` |
| `aspnetcore-iis` | ASP.NET Core in IIS | `iis` (pool and site), `prerequisites` (`aspnetcore-10`) |
| `aspnetcore-kestrel` | ASP.NET Core as a service | `services`, `urlReservations`, `firewall` |
| `worker` | .NET worker service | `services`, `prerequisites` (.NET runtime) |
| `console` | Command line tool | `environment` (adds the install folder to PATH) |
| `vsto` | VSTO / Office add-in | `registry` (Office `Addins` key, `LoadBehavior`, `Manifest`) |
| `cpp` | Native C++ app | `prerequisites` (`vcredist-2015-2022`) |

Notes:

- Prerequisites are only listed; a `setup.exe` is built next to the MSI only when you add `bundle: { enabled: true }`. Remove the section when you publish self-contained or link statically.
- The ASP.NET Core Hosting Bundle and IIS itself must be on the server for `aspnetcore-iis` (see [iis.md](iis.md)).
- The VSTO runtime is not in the prerequisite catalog. Add a custom prerequisite or rely on Office. The template registers the add-in for Excel; change `Excel` in the key for Word, Outlook or PowerPoint.
