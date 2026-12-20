using System.Text.RegularExpressions;
using Installo.Core.Bundle;
using Installo.Core.Build.CustomActions;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Msi.Schema;

namespace Installo.Core.Build;

/// <summary>IIS pools, sites, applications and virtual directories (the <c>InstalloIis</c> table of the native custom actions).</summary>
/// <remarks>
/// Per-machine only. One component per feature (with an HKLM key path) drives the objects, like URL reservations do. Physical paths are
/// folders below the install folder, written as <c>[INSTALLDIR]folder</c> and expanded by the deferred action from the values saved at the
/// first install (so a standard user cannot redirect a site by repairing with another INSTALLDIR). An account password is never put into a
/// table: the table holds only the name of a hidden, secure property.
/// A launch condition stops the install when IIS is not turned on (registry value InetStp\MajorVersion, found by AppSearch before
/// LaunchConditions).
/// </remarks>
internal sealed partial class PackagePlanner
{
    /// <summary>Property that holds the IIS major version (AppSearch of <c>HKLM\SOFTWARE\Microsoft\InetStp\MajorVersion</c>).</summary>
    internal const string IisMajorVersionProperty = "INSTALLO_IIS_MAJOR";

    private const string IisDismFeatures = "dism /online /enable-feature /featurename:IIS-WebServerRole /featurename:IIS-WebServer /featurename:IIS-CommonHttpFeatures " +
        "/featurename:IIS-StaticContent /featurename:IIS-DefaultDocument /featurename:IIS-RequestFiltering /all";

    private static readonly Regex IisReferencePattern = new(@"\[(?<name>[A-Z_][A-Z0-9_.]*)\]", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private bool _iisSearchNeeded;

    private List<IisItemSpec> BuildIis()
    {
        var iis = _project.Iis;
        var result = new List<IisItemSpec>();
        if (iis.IsEmpty)
        {
            return result;
        }

        if (_project.Scope != InstallScope.PerMachine)
        {
            Report(Severity.Error, IisBuildCodes.InvalidIis,
                "IIS hosting needs a per-machine package (IIS configuration is machine wide). Set 'scope: perMachine' or remove the 'iis' section.");
            return result;
        }

        if (_project.Platform == Platform.X86)
        {
            Report(Severity.Warning, IisBuildCodes.IisPlatformX86,
                "The package is 32-bit. On 64-bit Windows the 32-bit installer cannot reach the IIS configuration. Set 'platform: x64' (or arm64) for IIS packages.");
        }

        foreach (var pool in iis.AppPools)
        {
            if (BuildIisPool(pool) is { } spec)
            {
                result.Add(spec);
            }
        }

        foreach (var site in iis.Sites)
        {
            if (BuildIisSite(site) is { } spec)
            {
                result.Add(spec);
                result.AddRange(BuildIisSettings(site.Name, null, site.Settings, spec.Component));
            }
        }

        foreach (var app in iis.Applications)
        {
            if (BuildIisApplication(app) is { } spec)
            {
                result.Add(spec);
                result.AddRange(BuildIisSettings(app.Site, app.Path, app.Settings, spec.Component));
            }
        }

        if (result.Count > 0 && !HasErrors)
        {
            AddIisLaunchCondition();
            LintIis();
        }

        return result;
    }

    private IisItemSpec? BuildIisPool(IisAppPoolSpec pool)
    {
        var what = $"The IIS application pool '{pool.Name}'";
        var feature = ResolveFeature(pool.Feature, what);
        if (feature is null)
        {
            return null;
        }

        string? account = null;
        string? passwordProperty = null;
        var identity = IisSpecNames.NormalizeBuiltIn(pool.Identity);
        if (identity is null)
        {
            identity = "SpecificUser";
            account = pool.Identity;
            passwordProperty = pool.PasswordProperty;
            if (passwordProperty is null)
            {
                Report(Severity.Error, IisBuildCodes.InvalidIis, $"{what} runs as '{pool.Identity}' and needs 'password' set to a property such as \"[POOL_PASSWORD]\".");
                return null;
            }

            // Hidden: kept out of the log. Secure: can be set on the msiexec command line.
            _hiddenProperties.Add(passwordProperty);
            _secureProperties.Add(passwordProperty);
            NoteIisReferences(account);
        }

        return new IisItemSpec(Claim(_otherIds, "iis_pool_" + pool.Name), EnsureNativeComponent("iis", feature), IisItemKind.Pool, pool.Name)
        {
            Runtime = pool.ManagedRuntime,
            Pipeline = pool.Pipeline,
            Identity = identity,
            Account = account,
            PasswordProperty = passwordProperty,
            StartMode = pool.StartMode.Equals("alwaysRunning", StringComparison.OrdinalIgnoreCase) ? "AlwaysRunning" : "OnDemand",
            IdleMinutes = pool.IdleTimeoutMinutes,
            RecycleMinutes = pool.RecycleMinutes,
            RecycleAt = pool.RecycleAt.Count == 0 ? null : string.Join(',', pool.RecycleAt),
            Reuse = IsReuse(pool.Existing),
        };
    }

    private IisItemSpec? BuildIisSite(IisSiteSpec site)
    {
        var what = $"The IIS site '{site.Name}'";
        var feature = ResolveFeature(site.Feature, what);
        var physical = IisPhysicalPath(site.Path, what);
        if (feature is null || physical is null)
        {
            return null;
        }

        var bindings = string.Join(';', site.Bindings.Select(b =>
        {
            NoteIisReferences(b.Port, b.Host, b.Certificate);
            return string.Join('|', b.Protocol, b.Ip, b.Port, b.Host ?? "", b.Certificate ?? "", b.Protocol == "https" ? b.CertificateStore : "", b.RequireSni ? "1" : "0");
        }));

        return new IisItemSpec(Claim(_otherIds, "iis_site_" + site.Name), EnsureNativeComponent("iis", feature), IisItemKind.Site, site.Name)
        {
            PhysicalPath = physical,
            AppPool = site.AppPool,
            Bindings = bindings,
            Reuse = IsReuse(site.Existing),
        };
    }

    private IisItemSpec? BuildIisApplication(IisApplicationSpec app)
    {
        var what = $"The IIS {(app.Type == "virtualDirectory" ? "virtual directory" : "application")} '{app.Site}{app.Path}'";
        var feature = ResolveFeature(app.Feature, what);
        var physical = IisPhysicalPath(app.PhysicalPath, what);
        if (feature is null || physical is null)
        {
            return null;
        }

        var kind = app.Type == "virtualDirectory" ? IisItemKind.VDir : IisItemKind.App;
        return new IisItemSpec(Claim(_otherIds, $"iis_{(kind == IisItemKind.VDir ? "vdir" : "app")}_{app.Site}{app.Path}"), EnsureNativeComponent("iis", feature), kind, app.Site)
        {
            Path = app.Path,
            PhysicalPath = physical,
            AppPool = app.AppPool,
            Reuse = IsReuse(app.Existing),
        };
    }

    /// <summary>One Config row per setting: values set at the location of the site or application, and items added to its collections.</summary>
    private List<IisItemSpec> BuildIisSettings(string site, string? path, IisWebSettings settings, string component)
    {
        const string Authentication = "system.webServer/security/authentication/";
        var rows = new List<IisItemSpec>();
        void Add(string section, string setting, string key) =>
            rows.Add(new IisItemSpec(Claim(_otherIds, $"iis_cfg_{site}{path}_{key}"), component, IisItemKind.Config, site) { Path = path, Section = section, Setting = setting });
        void Set(string section, string element, string attribute, object? value)
        {
            if (value is not null)
            {
                var text = value is bool b ? (b ? "true" : "false") : Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)!;
                Add(section, IisSettingText.Set(element, attribute, text), attribute);
            }
        }

        Set(Authentication + "anonymousAuthentication", "", "enabled", settings.AnonymousAuthentication);
        Set(Authentication + "windowsAuthentication", "", "enabled", settings.WindowsAuthentication);
        Set(Authentication + "basicAuthentication", "", "enabled", settings.BasicAuthentication);
        Set("system.webServer/urlCompression", "", "doStaticCompression", settings.StaticCompression);
        Set("system.webServer/urlCompression", "", "doDynamicCompression", settings.DynamicCompression);
        Set("system.webServer/security/requestFiltering", "requestLimits", "maxAllowedContentLength", settings.MaxAllowedContentLength);
        Set("system.webServer/security/requestFiltering", "requestLimits", "maxUrl", settings.MaxUrl);
        Set("system.webServer/security/requestFiltering", "requestLimits", "maxQueryString", settings.MaxQueryString);

        // Each document goes in front, so the last one added (the first listed) ends up first.
        foreach (var document in settings.DefaultDocuments.Reverse())
        {
            Add("system.webServer/defaultDocument", IisSettingText.Add("files", "add", true, [("value", document)]), "doc_" + document);
        }

        foreach (var h in settings.Handlers)
        {
            var values = new List<(string, string)> { ("name", h.Name), ("path", h.Path), ("verb", h.Verb) };
            AddOptional(values, ("type", h.Type), ("modules", h.Modules), ("scriptProcessor", h.ScriptProcessor), ("resourceType", Capitalize(h.ResourceType)),
                ("preCondition", h.PreCondition));
            Add("system.webServer/handlers", IisSettingText.Add("", "add", false, values), "handler_" + h.Name);
        }

        foreach (var m in settings.Modules)
        {
            var values = new List<(string, string)> { ("name", m.Name), ("type", m.Type) };
            AddOptional(values, ("preCondition", m.PreCondition));
            Add("system.webServer/modules", IisSettingText.Add("", "add", false, values), "module_" + m.Name);
        }

        foreach (var rule in settings.RewriteRules)
        {
            var values = new List<(string, string)>
            {
                ("name", rule.Name), ("stopProcessing", Bool(rule.StopProcessing)), ("match/url", rule.Url), ("match/ignoreCase", Bool(rule.IgnoreCase)),
                ("action/type", Capitalize(rule.Action)!),
            };
            if (rule.To is not null)
            {
                values.Add(("action/url", rule.To));
                values.Add(("action/appendQueryString", Bool(rule.AppendQueryString)));
            }

            if (rule.Action == "redirect")
            {
                values.Add(("action/redirectType", Capitalize(rule.RedirectType)!));
            }

            for (var i = 0; i < rule.Conditions.Count; i++)
            {
                var c = rule.Conditions[i];
                values.AddRange([($"conditions/#{i}/input", c.Input), ($"conditions/#{i}/pattern", c.Pattern), ($"conditions/#{i}/negate", Bool(c.Negate))]);
            }

            Add("system.webServer/rewrite/rules", IisSettingText.Add("", "rule", false, values), "rule_" + rule.Name);
        }

        if (settings.RewriteRules.Count > 0)
        {
            Report(Severity.Info, IisBuildCodes.IisRewriteModule,
                $"The rewrite rules of '{site}{path}' need the IIS URL Rewrite module on the target computer; without it the install stops with a message that says so.");
        }

        return rows;

        static string Bool(bool value) => value ? "true" : "false";
        static string? Capitalize(string? text) => string.IsNullOrEmpty(text) ? text : char.ToUpperInvariant(text[0]) + text[1..];
        static void AddOptional(List<(string, string)> values, params (string Name, string? Value)[] optional) =>
            values.AddRange(optional.Where(o => o.Value is not null).Select(o => (o.Name, o.Value!)));
    }

    private static bool IsReuse(string existing) => existing.Equals("reuse", StringComparison.OrdinalIgnoreCase);

    /// <summary>Property references in a binding or account become secure properties, so the values can be passed on the msiexec command line.</summary>
    private void NoteIisReferences(params string?[] texts)
    {
        foreach (var text in texts.Where(t => t is not null))
        {
            foreach (Match match in IisReferencePattern.Matches(text!))
            {
                _secureProperties.Add(match.Groups["name"].Value);
            }
        }
    }

    /// <summary>Checks that the folder is part of the package and returns <c>[INSTALLDIR]folder</c>.</summary>
    private string? IisPhysicalPath(string relative, string what)
    {
        if (relative == ".")
        {
            return "[INSTALLDIR]";
        }

        if (!_dirsByPath.TryGetValue(Names.NormalizeRelative(relative), out var node) || (node.Files.Count == 0 && node.Children.Count == 0))
        {
            Report(Severity.Error, IisBuildCodes.IisFolderNotPackaged,
                $"{what} uses the folder '{relative}', which is not among the installed files. Add it to 'files' (the path is relative to the install folder).");
            return null;
        }

        return "[INSTALLDIR]" + relative.Replace('/', '\\');
    }

    /// <summary>Stops the install with a clear message when IIS is not turned on. The check runs before the launch conditions.</summary>
    private void AddIisLaunchCondition()
    {
        _iisSearchNeeded = true;
        _secureProperties.Add(IisMajorVersionProperty);
        _rows.Add(MsiTables.RegLocator, "INSTALLO_IIS_LOCATOR", 2, @"SOFTWARE\Microsoft\InetStp", "MajorVersion", 18);
        _rows.Add(MsiTables.AppSearch, IisMajorVersionProperty, "INSTALLO_IIS_LOCATOR");
        _rows.Ensure(MsiTables.Signature); // AppSearch fails with error 2228 when the Signature table is missing
        _rows.Add(MsiTables.LaunchCondition, $"Installed OR {IisMajorVersionProperty} >= \"#7\"",
            "Internet Information Services (IIS) is not turned on, but [ProductName] needs it. Turn on the Windows feature Internet Information Services (IIS-WebServerRole), then run this installer again.");
        Report(Severity.Info, IisBuildCodes.IisLaunchCondition,
            "A launch condition was added: the install stops with a clear message when IIS is not turned on (registry HKLM\\SOFTWARE\\Microsoft\\InetStp\\MajorVersion).");
    }

    /// <summary>Hints a build can know: the IIS features, and the Hosting Bundle for ASP.NET Core sites.</summary>
    private void LintIis()
    {
        Report(Severity.Info, IisBuildCodes.IisFeaturesHint,
            "IIS must be turned on before this package is installed. On a server or client run: " + IisDismFeatures + " (add IIS-ASPNET45 and IIS-NetFxExtensibility45 for classic ASP.NET 4.x sites).");

        var aspNetCoreSites = new List<(string Name, string Pool)>();
        foreach (var site in _project.Iis.Sites)
        {
            if (IsAspNetCoreFolder(site.Path))
            {
                aspNetCoreSites.Add((site.Name, site.AppPool ?? ""));
            }
        }

        foreach (var app in _project.Iis.Applications.Where(a => a.Type == "application" && IsAspNetCoreFolder(a.PhysicalPath)))
        {
            aspNetCoreSites.Add((app.Site + app.Path, app.AppPool ?? ""));
        }

        if (aspNetCoreSites.Count == 0)
        {
            return;
        }

        var names = string.Join(", ", aspNetCoreSites.Select(s => $"'{s.Name}'"));
        var bundle = PrerequisiteCatalog.Default.Entries.FirstOrDefault(e =>
            e.Id.Contains("hosting", StringComparison.OrdinalIgnoreCase) || e.DisplayName.Contains("Hosting Bundle", StringComparison.OrdinalIgnoreCase));
        var chosen = _project.Prerequisites.Any(p => p.Id.Contains("hosting", StringComparison.OrdinalIgnoreCase) || (p.IsCustom && (p.Name ?? "").Contains("hosting", StringComparison.OrdinalIgnoreCase)));
        if (!chosen)
        {
            var advice = bundle is not null
                ? $"Add the prerequisite '{bundle.Id}' ({bundle.DisplayName}) to 'prerequisites'."
                : "The prerequisite catalog has no Hosting Bundle entry (the aspnetcore-N entries install the shared runtime only, not the IIS module). "
                  + "Add the Hosting Bundle installer from dotnet.microsoft.com as a custom prerequisite with a 'source' file, or ask your administrators to install it. See docs/iis.md.";
            Report(Severity.Info, IisBuildCodes.IisNeedsHostingBundle,
                $"{names} looks like an ASP.NET Core app. IIS runs it through the ASP.NET Core Module, which the ASP.NET Core Hosting Bundle installs on the target computer. {advice}");
        }

        foreach (var (name, poolName) in aspNetCoreSites)
        {
            var pool = _project.Iis.AppPools.FirstOrDefault(p => p.Name.Equals(poolName, StringComparison.OrdinalIgnoreCase));
            if (pool is not null && !pool.ManagedRuntime.Equals("none", StringComparison.OrdinalIgnoreCase))
            {
                Report(Severity.Warning, IisBuildCodes.IisPoolRuntimeForAspNetCore,
                    $"'{name}' looks like an ASP.NET Core app but its pool '{pool.Name}' has managedRuntime '{pool.ManagedRuntime}'. ASP.NET Core apps run with 'managedRuntime: none' (no managed code).");
            }
        }
    }

    /// <summary>True when the packaged folder holds a web.config with the ASP.NET Core module or a runtimeconfig.json for Microsoft.AspNetCore.App.</summary>
    private bool IsAspNetCoreFolder(string relative)
    {
        var prefix = relative == "." ? "" : Names.NormalizeRelative(relative) + "\\";
        foreach (var (path, entry) in _filesByPath)
        {
            if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || (prefix.Length > 0 && path.Length == prefix.Length))
            {
                continue;
            }

            var inRoot = path.IndexOf('\\', prefix.Length) < 0;
            if (!inRoot || entry.Source.Size > 1_000_000)
            {
                continue;
            }

            var name = entry.Name;
            var wanted = name.Equals("web.config", StringComparison.OrdinalIgnoreCase) ? "aspNetCore"
                : name.EndsWith(".runtimeconfig.json", StringComparison.OrdinalIgnoreCase) ? "Microsoft.AspNetCore.App"
                : null;
            if (wanted is null)
            {
                continue;
            }

            try
            {
                if (File.ReadAllText(entry.Source.SourcePath).Contains(wanted, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A file that cannot be read is reported elsewhere; the hint just does not fire.
            }
        }

        return false;
    }
}
