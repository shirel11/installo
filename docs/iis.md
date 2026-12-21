# IIS hosting

The `iis:` section creates IIS application pools and sites, or adds an application or virtual directory below an existing site, when the package is installed. It works for ASP.NET Core apps (through the ASP.NET Core Module) and for classic sites. It is for per-machine packages only, because IIS configuration is machine wide.

```yaml
platform: x64
scope: perMachine

files:
  - source: publish/
    target: web

iis:
  appPools:
    - name: AcmePool
      managedRuntime: none           # none (ASP.NET Core) or v4.0 (classic ASP.NET)
      pipeline: integrated           # integrated or classic
      identity: ApplicationPoolIdentity
      startMode: onDemand            # onDemand or alwaysRunning
      idleTimeoutMinutes: 0          # 0 keeps the worker process running
      recycleMinutes: 1740           # periodic restart, 0 turns it off
      recycleAt: ["03:00"]           # daily restart times
  sites:
    - name: Acme
      path: web                      # folder below the install folder
      appPool: AcmePool
      bindings:
        - { protocol: http, port: 80, host: acme.example.com }
        - { protocol: https, port: 443, host: acme.example.com, certificate: "[CERT_THUMBPRINT]", requireSni: true }
  applications:
    - site: Default Web Site         # an existing site (or a site of this section)
      path: /acme
      physicalPath: web
      appPool: AcmePool
      type: application              # or virtualDirectory
```

All keys are in the [YAML reference](yaml-reference.md#iis).

## How it works

A native custom action (`iis.cpp` in `Installo.CustomActions.dll`) writes the configuration through the IIS configuration API (`Microsoft.ApplicationHost.WritableAdminManager`, `ahadmin.h`). This is the API that `appcmd.exe` and `Microsoft.Web.Administration` use. It runs in process, so no command line is built, the changes are saved in one transaction per object, and nothing from a property can become part of a command. It is a deferred action that runs as SYSTEM, like the other native actions: it has a scheduler, an execute action and a rollback action, and the settings of a repair come from the values saved at the first install.

| Task | What happens |
|---|---|
| Install | Pools first, then sites, then applications and virtual directories. |
| Uninstall | The reverse order. Only objects this package created are removed. |
| Rollback | An object created by the failed install is removed again. An object removed by a failed uninstall is created again from the settings in the package (an account password is not available then, see below). |
| Repair | Objects that still exist are left alone, so settings an administrator tuned later are kept. A missing object is created again. |

### Existing objects

The package remembers what it created (a protected registry value under `HKLM\SOFTWARE\Installo\Products\<ProductCode>\Iis`). A major upgrade removes the old product first, so the new product creates its objects again.

- An object with the same name that exists before the install, and was not created by this package, **fails the install** with a message that names it. Nothing is changed.
- `existing: reuse` uses such an object as it is (its settings are not touched) and never removes it on uninstall. If it does not exist, it is created, and then removed on uninstall.
- An application or virtual directory needs its site to exist. The site can be an existing one (`Default Web Site`) or one defined in the same `iis` section.

## Site and application settings

A site, an application or a virtual directory can carry IIS settings. They are written into `applicationHost.config` for its location (`<location path="Acme/api">`), so they also work for sections that a `web.config` may not change (authentication is locked by default).

```yaml
iis:
  sites:
    - name: Acme
      path: web
      bindings: [ { protocol: http, port: 8080 } ]
      authentication: { anonymous: false, windows: true, basic: false }
      defaultDocuments: [index.html, default.htm]   # put in front, in this order
      compression: { static: true, dynamic: true }
      requestLimits: { maxAllowedContentLength: 104857600, maxUrl: 4096, maxQueryString: 2048 }
      handlers:
        - { name: AcmeReports, path: "*.report", verb: "GET,POST", type: "Acme.ReportHandler, Acme.Web" }
      modules:
        - { name: AcmeAudit, type: "Acme.AuditModule, Acme.Web", preCondition: managedHandler }
      rewriteRules:
        - name: Force https
          url: "(.*)"
          conditions: [ { input: "{HTTPS}", pattern: "^OFF$" } ]
          action: redirect               # rewrite (default), redirect or abortRequest
          to: "https://{HTTP_HOST}/{R:1}"
          redirectType: permanent        # permanent, found, seeOther, temporary
          stopProcessing: true
  applications:
    - site: Default Web Site
      path: /acme
      physicalPath: web
      authentication: { anonymous: true }
```

| Key | IIS section |
|---|---|
| `authentication` | `system.webServer/security/authentication/anonymousAuthentication`, `windowsAuthentication`, `basicAuthentication` (`enabled`) |
| `defaultDocuments` | `system.webServer/defaultDocument/files` |
| `compression` | `system.webServer/urlCompression` (`doStaticCompression`, `doDynamicCompression`) |
| `requestLimits` | `system.webServer/security/requestFiltering/requestLimits` |
| `handlers`, `modules` | `system.webServer/handlers`, `system.webServer/modules` |
| `rewriteRules` | `system.webServer/rewrite/rules` (URL Rewrite module) |

How the settings behave:

- **Install**: a value is set and the value it replaced is remembered (protected registry key of the product). A handler, module, rule or default document is added unless one with the same name (or file name) is already there, which is then left as it is.
- **Repair**: settings this product made are left alone, so a value an administrator tuned later is kept.
- **Uninstall**: a value that is still the one the package wrote gets the old value back (or is cleared, so the location inherits again). A value changed since the install is left alone. Items the package added are removed. Settings are removed before their site, application or pool.
- **Rollback**: a failed install puts every value back and removes the added items; a failed uninstall writes them again.
- Windows and basic authentication, and compression, need their IIS features (`IIS-WindowsAuthentication`, `IIS-BasicAuthentication`, `IIS-HttpCompressionStatic`, `IIS-HttpCompressionDynamic`). Without the feature the setting is saved but has no effect.
- **URL Rewrite** is a separate download (the IIS URL Rewrite module). Without it, the install stops with a message that says so (INS4133 reminds you at build time). The settings are written as they are: no `[PROPERTY]` references, and `{R:1}` or `{HTTP_HOST}` reach IIS unchanged.

## Application pool identity and password

`identity` is `ApplicationPoolIdentity` (default), `LocalService`, `NetworkService`, `LocalSystem` (a warning, INS1095), or an account written `DOMAIN\user`, `.\user` or `user@domain`. An account needs a password. The password is never written in the YAML file or in the package:

```yaml
iis:
  appPools:
    - name: AcmePool
      identity: ACME\svc-acme
      password: "[POOL_PASSWORD]"
```

```
msiexec /i Acme.msi /qn POOL_PASSWORD=<the password>
```

- The property is **secure** (it can be set on the command line) and **hidden**: it is in `MsiHiddenProperties`, so Windows Installer never writes its value to the log. The native actions are `HideTarget` actions, and their data properties are hidden too.
- The password reaches the deferred action only as part of the data of that one action. It is not saved in the registry for repairs, not part of the rollback data, and never logged. A repair that needs to create the pool again fails with a clear message: uninstall and install again.
- The account must exist (it is looked up before anything is changed) and the pool is started with that account's rights, so grant it only what it needs (see `permissions`).

## Bindings

`protocol` (http or https), `ip` (`*` or an address), `port`, `host` (omit for any host). `port`, `host` and `certificate` may be a `[PROPERTY]`, so installers can choose them on the command line or on a custom page. The values are checked again when the package is installed.

An https binding needs `certificate`: the 40 digit SHA-1 thumbprint of a certificate in the computer store (`certificateStore: My`, or `WebHosting`). Installo does not install certificates in this section. Install the certificate first (with your deployment tool or a PowerShell step of your own). If it is not there, the install stops with a message that names the thumbprint. `requireSni: true` turns on Server Name Indication and needs a `host`.

## Requirements on the target computer

**IIS must be turned on.** The package checks this before anything is installed: a launch condition reads `HKLM\SOFTWARE\Microsoft\InetStp\MajorVersion`, and the install stops with the message "Internet Information Services (IIS) is not turned on" (a repair or removal is still possible). The native action checks again when it runs, and removal never fails because IIS is gone.

Turn on IIS with DISM (elevated prompt). Minimal features for static content and ASP.NET Core:

```
dism /online /enable-feature /featurename:IIS-WebServerRole /featurename:IIS-WebServer /featurename:IIS-CommonHttpFeatures /featurename:IIS-StaticContent /featurename:IIS-DefaultDocument /featurename:IIS-RequestFiltering /all
```

| DISM feature | When |
|---|---|
| `IIS-WebServerRole`, `IIS-WebServer` | Always (the web server and its configuration API). |
| `IIS-CommonHttpFeatures`, `IIS-StaticContent`, `IIS-DefaultDocument` | Static files and default documents. |
| `IIS-RequestFiltering` | Recommended, and `web.config` files of many apps use it. |
| `IIS-NetFxExtensibility45`, `IIS-ASPNET45`, `IIS-ISAPIExtensions`, `IIS-ISAPIFilter` | Classic ASP.NET 4.x sites (`managedRuntime: v4.0`). |
| `IIS-WebSockets`, `IIS-HttpCompressionStatic` | If your app uses them. |
| `IIS-ManagementConsole` | Only to manage IIS from the console. Not needed by the package. |

`installo build` prints the feature names as an info message (INS4131) whenever the `iis` section is used, and INS3132 tells you that the launch condition was added.

### ASP.NET Core Hosting Bundle

An ASP.NET Core app needs the **ASP.NET Core Hosting Bundle** on the server. The bundle installs the shared runtime and the ASP.NET Core Module (ANCM) that IIS uses to start the app. Install the bundle **after** IIS is turned on. Use `managedRuntime: none` for the pool.

The prerequisite catalog of Installo has the ASP.NET Core **runtime** (`aspnetcore-8`, `aspnetcore-9`, `aspnetcore-10`) but no Hosting Bundle entry. The runtime alone does not install the IIS module. When a site looks like an ASP.NET Core app (a `web.config` with the `aspNetCore` handler, or a `*.runtimeconfig.json` for `Microsoft.AspNetCore.App`), the build prints INS4130 with this advice. Installo does not download the bundle for you. Add it as a custom prerequisite with a file you downloaded and checked yourself:

```yaml
prerequisites:
  - name: ASP.NET Core Hosting Bundle 10
    source: prereq/dotnet-hosting-10.0.0-win.exe   # from dotnet.microsoft.com, kept in your repository
    arguments: /install /quiet /norestart
    successCodes: [0, 3010, 1641]
    rebootCodes: [3010, 1641]
    detect:
      - file:
          path: "[ProgramFiles64Folder]IIS\\Asp.Net Core Module\\V2\\aspnetcorev2.dll"
```

(Detection rules are described in the [cookbook](cookbook.md#prerequisites-net-and-vc).) Or ask your administrators to install the bundle once per server.

## Platform

Use `platform: x64` (or `arm64`). A 32-bit installer on 64-bit Windows runs in the 32-bit environment and cannot reach the IIS configuration (INS3133).

## Folders and permissions

`path` and `physicalPath` must be folders below the install folder that contain installed files (INS3131 otherwise). They are written as `web` or `[INSTALLDIR]web`, and `.` means the install folder. A site cannot point at a path outside the package. The default permissions of `Program Files` let IIS read static content. If the site writes files (uploads, logs, a database), grant the pool identity access to just that folder:

```yaml
permissions:
  - path: web\logs
    grant:
      IIS AppPool\AcmePool: modify
```

## Try it

`samples/iis` is a static site on port 8081 and an application below Default Web Site. Build it, turn on IIS in a throwaway machine (Windows Sandbox is fine), install, and check:

1. `http://localhost:8081/` shows "Installo IIS Sample: site".
2. `http://localhost/installo-sample/` shows "Installo IIS Sample: application".
3. In IIS Manager (or `%windir%\system32\inetsrv\appcmd list apppool` and `list site`) the pool `InstalloSamplePool` and the site `Installo Sample` exist.
4. Install again with a second site or pool of the same name already present: the install must fail with a message that names it. With `existing: reuse` it must pass.
5. Uninstall: the pool, the site and the application disappear, and `Default Web Site` is still there.

## Known limits

- An application below a site is added to the site's root application. A virtual directory is added to the root application too.
- A rollback of a failed **uninstall** re-creates a removed pool from the package, so an account password is lost and has to be set again in IIS.
- Removing an application or virtual directory does not delete its files. The normal file removal of the package does that.
- Only the settings listed under [Site and application settings](#site-and-application-settings) can be set. Others (for example IP restrictions or outbound rewrite rules) belong in the `web.config` of the app, which you can edit at install time with `configEdits`.
- A handler, module or rewrite rule is added at the end of its list (default documents go first). Its position among inherited entries cannot be chosen.
