using Installo.Core.Diagnostics;
using Installo.Core.Msi;
using Microsoft.Win32;

namespace Installo.Core.Analysis;

/// <summary>Where an installed product lives.</summary>
public enum ProductInstallContext
{
    /// <summary>Not known.</summary>
    Unknown,
    /// <summary>Installed per user and managed (assigned by policy).</summary>
    PerUserManaged,
    /// <summary>Installed for one user.</summary>
    PerUser,
    /// <summary>Installed for all users.</summary>
    PerMachine,
}

/// <summary>A component whose key path is missing or broken.</summary>
/// <param name="ComponentId">Component GUID.</param>
/// <param name="Name">Component name from the cached package.</param>
/// <param name="State">INSTALLSTATE name.</param>
public sealed record BrokenComponent(string ComponentId, string Name, string State);

/// <summary>Another installed product that shares the UpgradeCode.</summary>
/// <param name="ProductCode">Product code.</param>
/// <param name="Name">Product name.</param>
/// <param name="Version">Version.</param>
public sealed record RelatedProduct(string ProductCode, string? Name, string? Version);

/// <summary>The Add/Remove Programs registry entry of a product.</summary>
/// <param name="RegistryPath">Where it was found.</param>
/// <param name="DisplayName">DisplayName value.</param>
/// <param name="DisplayVersion">DisplayVersion value.</param>
/// <param name="UninstallString">UninstallString value.</param>
public sealed record ArpEntry(string RegistryPath, string? DisplayName, string? DisplayVersion, string? UninstallString);

/// <summary>Result of <see cref="InstalledProductInspector.Inspect"/>.</summary>
public sealed record InstalledProductReport
{
    /// <summary>What the user asked for.</summary>
    public string Query { get; init; } = "";
    /// <summary>True when an installed product matched.</summary>
    public bool Found { get; init; }
    /// <summary>Product code of the match.</summary>
    public string? ProductCode { get; init; }
    /// <summary>Product name.</summary>
    public string? ProductName { get; init; }
    /// <summary>Version string.</summary>
    public string? Version { get; init; }
    /// <summary>Name of the INSTALLSTATE from MsiQueryProductState.</summary>
    public string? State { get; init; }
    /// <summary>Per-machine or per-user.</summary>
    public ProductInstallContext Context { get; init; }
    /// <summary>UpgradeCode read from the cached package, when available.</summary>
    public string? UpgradeCode { get; init; }
    /// <summary>Path of the cached MSI under C:\Windows\Installer.</summary>
    public string? LocalPackage { get; init; }
    /// <summary>True when the cached MSI exists. Without it the product cannot be repaired or uninstalled.</summary>
    public bool LocalPackageExists { get; init; }
    /// <summary>Install sources (network and URL).</summary>
    public IReadOnlyList<string> Sources { get; init; } = [];
    /// <summary>InstallLocation property.</summary>
    public string? InstallLocation { get; init; }
    /// <summary>Components checked.</summary>
    public int ComponentsChecked { get; init; }
    /// <summary>Components whose key path is broken or absent (first 50).</summary>
    public IReadOnlyList<BrokenComponent> BrokenComponents { get; init; } = [];
    /// <summary>Total number of broken components.</summary>
    public int BrokenComponentCount { get; init; }
    /// <summary>Other products with the same UpgradeCode.</summary>
    public IReadOnlyList<RelatedProduct> RelatedProducts { get; init; } = [];
    /// <summary>Pending reboot indicators found.</summary>
    public IReadOnlyList<string> PendingReboot { get; init; } = [];
    /// <summary>Add/Remove Programs entry.</summary>
    public ArpEntry? Arp { get; init; }
    /// <summary>Findings (INS81xx).</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; init; } = [];

    /// <summary>True when no error was found.</summary>
    public bool Healthy => Diagnostics.All(d => d.Severity != Severity.Error);
}

/// <summary>Read-only health check of an installed product ("doctor"). Never changes the system.</summary>
public static class InstalledProductInspector
{
    private static readonly Dictionary<int, string> StateNames = new()
    {
        [-7] = "NOTUSED", [-6] = "BADCONFIG", [-5] = "INCOMPLETE", [-4] = "SOURCEABSENT", [-3] = "MOREDATA",
        [-2] = "INVALIDARG", [-1] = "UNKNOWN", [0] = "BROKEN", [1] = "ADVERTISED", [2] = "ABSENT",
        [3] = "LOCAL", [4] = "SOURCE", [5] = "DEFAULT",
    };

    /// <summary>Inspects a product by product code, UpgradeCode or (part of) its name.</summary>
    /// <param name="query">Product code GUID, UpgradeCode GUID, or product name.</param>
    public static InstalledProductReport Inspect(string query)
    {
        var diagnostics = new List<Diagnostic>();
        var pending = PendingRebootIndicators();
        var all = InstallerApi.EnumerateProducts();
        var matches = Match(query, all, out var relatedByUpgrade);

        if (matches.Count == 0)
        {
            diagnostics.Add(new Diagnostic(AnalysisCodes.ProductNotFound, Severity.Error,
                $"No installed product matches '{query}'. Check the product code, UpgradeCode or name (per-user products of other users are not visible)."));
            AddPending(diagnostics, pending);
            return new InstalledProductReport { Query = query, State = "NOT INSTALLED", PendingReboot = pending, Diagnostics = diagnostics };
        }

        var p = matches[0];
        if (matches.Count > 1)
            diagnostics.Add(new Diagnostic(AnalysisCodes.MultipleMatches, Severity.Info,
                $"{matches.Count} products matched; inspecting {p.ProductCode}. Others: {string.Join(", ", matches.Skip(1).Take(5).Select(m => m.ProductCode))}."));

        var name = InstallerApi.GetProductInfo(p, "ProductName");
        var versionString = InstallerApi.GetProductInfo(p, "VersionString");
        var local = InstallerApi.GetProductInfo(p, "LocalPackage");
        var location = InstallerApi.GetProductInfo(p, "InstallLocation");
        var stateValue = InstallerApi.MsiQueryProductState(p.ProductCode);
        var state = StateNames.GetValueOrDefault(stateValue, stateValue.ToString());
        var context = p.Context switch
        {
            1 => ProductInstallContext.PerUserManaged,
            2 => ProductInstallContext.PerUser,
            4 => ProductInstallContext.PerMachine,
            _ => ProductInstallContext.Unknown,
        };

        if (stateValue != 5)
            diagnostics.Add(new Diagnostic(AnalysisCodes.InstallStateNotDefault, Severity.Error,
                $"Install state is {state}, not DEFAULT. The product is partly installed or advertised only. Reinstall or run 'msiexec /fa' with the original package."));

        var localExists = !string.IsNullOrEmpty(local) && File.Exists(local);
        if (!localExists)
            diagnostics.Add(new Diagnostic(AnalysisCodes.CachedMsiMissing, Severity.Error,
                $"The cached package {(string.IsNullOrEmpty(local) ? "is not registered" : local + " is missing")}. Repair and uninstall will fail until the original MSI is available (use the original MSI with /fvomus, or a Fix It / msizap-style cleanup)."));

        string? upgradeCode = null;
        var components = new List<(string Id, string Name)>();
        if (localExists)
        {
            try
            {
                (upgradeCode, components) = ReadCachedPackage(local!);
            }
            catch (Exception ex) when (ex is MsiException or IOException or UnauthorizedAccessException)
            {
                diagnostics.Add(new Diagnostic(AnalysisCodes.CachedPackageUnreadable, Severity.Warning, $"Could not read the cached package {local}: {ex.Message}"));
            }
        }

        var broken = new List<BrokenComponent>();
        var brokenCount = 0;
        foreach (var (id, cname) in components)
        {
            var cs = InstallerApi.ComponentState(p.ProductCode, id);
            if (cs is 0 or 2 or -4 or -5 or -6)
            {
                brokenCount++;
                if (broken.Count < 50)
                    broken.Add(new BrokenComponent(id, cname, StateNames.GetValueOrDefault(cs, cs.ToString())));
            }
        }

        if (brokenCount > 0)
            diagnostics.Add(new Diagnostic(AnalysisCodes.BrokenKeyPaths, Severity.Error,
                $"{brokenCount} component(s) have a missing or broken key path (for example {broken[0].Name}). The next repair (or self-repair) will restore them; 'msiexec /fomus {{{p.ProductCode.Trim('{', '}')}}}' does this."));

        var related = new List<RelatedProduct>();
        var relatedCodes = relatedByUpgrade ?? (upgradeCode is null ? [] : InstallerApi.RelatedProducts(upgradeCode));
        foreach (var code in relatedCodes.Where(c => !c.Equals(p.ProductCode, StringComparison.OrdinalIgnoreCase)))
        {
            var other = all.FirstOrDefault(a => a.ProductCode.Equals(code, StringComparison.OrdinalIgnoreCase));
            related.Add(new RelatedProduct(code, other is null ? null : InstallerApi.GetProductInfo(other, "ProductName"),
                other is null ? null : InstallerApi.GetProductInfo(other, "VersionString")));
        }

        if (related.Count > 0)
            diagnostics.Add(new Diagnostic(AnalysisCodes.SharedUpgradeCode, Severity.Info,
                $"{related.Count} other product(s) share the UpgradeCode: {string.Join(", ", related.Select(r => $"{r.Name ?? r.ProductCode} {r.Version}".Trim()))}. Side-by-side versions usually mean a broken upgrade."));

        var arp = FindArp(p.ProductCode);
        if (arp is null)
            diagnostics.Add(new Diagnostic(AnalysisCodes.NoArpEntry, Severity.Warning,
                "No Add/Remove Programs entry was found. The product cannot be removed from Settings."));
        AddPending(diagnostics, pending);

        return new InstalledProductReport
        {
            Query = query,
            Found = true,
            ProductCode = p.ProductCode,
            ProductName = name,
            Version = versionString,
            State = state,
            Context = context,
            UpgradeCode = upgradeCode,
            LocalPackage = local,
            LocalPackageExists = localExists,
            Sources = InstallerApi.Sources(p),
            InstallLocation = string.IsNullOrEmpty(location) ? null : location,
            ComponentsChecked = components.Count,
            BrokenComponents = broken,
            BrokenComponentCount = brokenCount,
            RelatedProducts = related,
            PendingReboot = pending,
            Arp = arp,
            Diagnostics = diagnostics,
        };
    }

    /// <summary>Product codes of all products visible to the current user (used by tests and tooling).</summary>
    public static IReadOnlyList<string> ListInstalledProductCodes() =>
        InstallerApi.EnumerateProducts().Select(p => p.ProductCode).ToList();

    private static List<InstallerApi.Enumerated> Match(string query, List<InstallerApi.Enumerated> all, out List<string>? relatedByUpgrade)
    {
        relatedByUpgrade = null;
        query = query.Trim();
        if (Guid.TryParse(query, out var guid))
        {
            var braced = guid.ToString("B").ToUpperInvariant();
            var direct = all.Where(a => a.ProductCode.Equals(braced, StringComparison.OrdinalIgnoreCase)).ToList();
            if (direct.Count > 0)
                return direct;
            var related = InstallerApi.RelatedProducts(braced);
            if (related.Count > 0)
            {
                relatedByUpgrade = related;
                return all.Where(a => related.Contains(a.ProductCode, StringComparer.OrdinalIgnoreCase)).ToList();
            }

            return [];
        }

        var named = all.Select(a => (A: a, Name: InstallerApi.GetProductInfo(a, "ProductName"))).Where(x => x.Name is not null).ToList();
        var exact = named.Where(x => x.Name!.Equals(query, StringComparison.OrdinalIgnoreCase)).Select(x => x.A).ToList();
        return exact.Count > 0
            ? exact
            : named.Where(x => x.Name!.Contains(query, StringComparison.OrdinalIgnoreCase)).Select(x => x.A).ToList();
    }

    private static (string? UpgradeCode, List<(string Id, string Name)> Components) ReadCachedPackage(string path)
    {
        using var db = MsiDatabase.OpenReadOnly(path);
        string? upgrade = null;
        foreach (var r in db.Query("SELECT `Value` FROM `Property` WHERE `Property`='UpgradeCode'"))
        {
            using (r)
                upgrade = r.GetString(1);
        }

        var components = new List<(string, string)>();
        foreach (var r in db.Query("SELECT `Component`, `ComponentId` FROM `Component`"))
        {
            using (r)
            {
                var id = r.GetString(2);
                if (!string.IsNullOrEmpty(id))
                    components.Add((id, r.GetString(1) ?? id));
            }
        }

        return (upgrade, components);
    }

    private static List<string> PendingRebootIndicators()
    {
        var found = new List<string>();
        try
        {
            using var sm = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager");
            if (sm?.GetValue("PendingFileRenameOperations") is string[] { Length: > 0 } ops && ops.Any(o => !string.IsNullOrEmpty(o)))
                found.Add("PendingFileRenameOperations is set (files wait for a restart to be replaced).");
            using var cbs = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending");
            if (cbs is not null)
                found.Add("Component Based Servicing reports RebootPending.");
            using var wu = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired");
            if (wu is not null)
                found.Add("Windows Update reports RebootRequired.");
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            // Indicators are best effort.
        }

        return found;
    }

    private static void AddPending(List<Diagnostic> diagnostics, List<string> pending)
    {
        if (pending.Count > 0)
            diagnostics.Add(new Diagnostic(AnalysisCodes.RestartPending, Severity.Warning,
                $"A restart is pending ({string.Join(" ", pending)}) Install and uninstall may fail or leave files behind until the machine restarts."));
    }

    private static ArpEntry? FindArp(string productCode)
    {
        var candidates = new (RegistryHive Hive, RegistryView View, string Label)[]
        {
            (RegistryHive.LocalMachine, RegistryView.Registry64, "HKLM"),
            (RegistryHive.LocalMachine, RegistryView.Registry32, "HKLM (32-bit)"),
            (RegistryHive.CurrentUser, RegistryView.Default, "HKCU"),
        };
        foreach (var (hive, view, label) in candidates)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var key = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + productCode);
                if (key is not null)
                    return new ArpEntry($@"{label}\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{productCode}",
                        key.GetValue("DisplayName") as string, key.GetValue("DisplayVersion") as string, key.GetValue("UninstallString") as string);
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException)
            {
                // Skip unreadable hives.
            }
        }

        return null;
    }
}
