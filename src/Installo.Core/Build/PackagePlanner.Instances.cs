using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Model;

namespace Installo.Core.Build;

/// <summary>Multiple instances (<c>instances:</c> in the YAML file): one embedded instance transform per instance.</summary>
/// <remarks>
/// Windows Installer installs a second copy of a product when a transform that changes the ProductCode is applied together with
/// <c>MSINEWINSTANCE=1</c>. The transform is stored inside the MSI (substorage <c>id.mst</c>) and selected with <c>TRANSFORMS=:id.mst</c>.
/// Besides ProductCode the planner changes UpgradeCode (a major upgrade of one instance must not remove another), ProductName, the install
/// folder names, the instance property and, at write time, the GUID of every component (so instances do not share reference counts, which
/// would let one instance's uninstall remove the other's files). Every new value is a UUIDv5 of the instance id, so rebuilding gives the same transform content.
/// </remarks>
internal sealed partial class PackagePlanner
{
    private string? _instanceProperty;
    private List<InstanceTransformPlan> _instancePlans = [];

    /// <summary>The name used inside a service name to select the instance, for example <c>[INSTANCEID]</c>; empty without instances.</summary>
    private string InstanceToken => _project.Instances.IsEmpty ? "" : "[" + _project.Instances.Property + "]";

    private string ServiceNameWithoutInstanceToken(string name) => InstanceToken.Length == 0 ? name : name.Replace(InstanceToken, "", StringComparison.Ordinal);

    private bool UsesInstanceToken(string text) => InstanceToken.Length > 0 && text.Contains(InstanceToken, StringComparison.Ordinal);

    private void BuildInstances(string productSeed)
    {
        var spec = _project.Instances;
        if (spec.IsEmpty)
        {
            return;
        }

        _instanceProperty = spec.Property;
        if (IsReservedPropertyName(spec.Property) || !IsPublicPropertyName(spec.Property))
        {
            Report(Severity.Error, InstanceCodes.InvalidProperty, $"'instances.property' value '{spec.Property}' is not usable as the instance property.");
            return;
        }

        if (FixedProductCode)
        {
            Report(Severity.Warning, InstanceCodes.FixedProductCode,
                "'product.productCode' is a fixed GUID (minor upgrade mode). The instance product codes are derived from it and stay the same in every version, so instances can only be upgraded by minor upgrade or patch, not by a major upgrade.");
        }

        var baseLayout = _layout;
        var folders = new Dictionary<string, string> { [baseLayout.LogicalPath] = "the default instance" };
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [_project.Product.Name] = "the default instance" };
        var plans = new List<InstanceTransformPlan>();
        foreach (var instance in spec.List)
        {
            var name = instance.ProductName ?? _project.Product.Name;
            var layout = InstanceLayout(instance, name, baseLayout);
            if (layout is null)
            {
                continue;
            }

            if (folders.TryGetValue(layout.LogicalPath, out var otherFolder))
            {
                Report(Severity.Warning, InstanceCodes.SameInstallDir,
                    $"The instance '{instance.Id}' installs into the same folder as {otherFolder}, so they would overwrite each other's files. Give it an 'installDir' (or a 'productName' when installDir contains [ProductName]).");
            }
            else
            {
                folders[layout.LogicalPath] = $"the instance '{instance.Id}'";
            }

            if (names.TryGetValue(name, out var otherName))
            {
                Report(Severity.Warning, InstanceCodes.SameProductName,
                    $"The instance '{instance.Id}' has the same product name as {otherName}, so Add or remove programs shows identical entries. Give it a 'productName'.");
            }
            else
            {
                names[name] = $"the instance '{instance.Id}'";
            }

            plans.Add(new InstanceTransformPlan(
                instance.Id,
                instance.TransformName,
                InstanceProductCode(instance.Id, productSeed),
                InstanceUpgradeCode(instance.Id),
                name,
                Directories(layout, baseLayout),
                instance.ProductName is null ? null : new ShortNameGenerator().Add(Names.SafeFileName(name))));
        }

        _instancePlans = plans;
        LintInstances();
        Report(Severity.Info, InstanceCodes.Usage, "Instances: " + string.Join("; ", plans.Select(p =>
            $"msiexec /i app.msi MSINEWINSTANCE=1 TRANSFORMS=:{p.StorageName} installs '{p.Id}' as {p.ProductCode}")) + ".");
    }

    private InstallLayout? InstanceLayout(InstanceSpec instance, string productName, InstallLayout baseLayout)
    {
        var template = instance.InstallDir ?? _project.InstallDir;
        var copy = _project with { InstallDir = template, Product = _project.Product with { Name = productName } };
        var found = new List<Diagnostic>();
        var layout = InstallLayout.Parse(copy, found.Add);
        if (layout is null)
        {
            Report(Severity.Error, InstanceCodes.InvalidInstallDir,
                $"The installDir of the instance '{instance.Id}' is not valid: {found.FirstOrDefault()?.Message}");
            return null;
        }

        if (!layout.Root.Equals(baseLayout.Root, StringComparison.Ordinal) || layout.Segments.Count != baseLayout.Segments.Count)
        {
            Report(Severity.Error, InstanceCodes.InvalidInstallDir,
                $"The installDir of the instance '{instance.Id}' ('{template}') must start with the same folder and have the same number of subfolders as the top level installDir ('{_project.InstallDir}'): the instance transform only renames the folders. " +
                "Use a different last folder name instead, for example [ProgramFiles]\\[Manufacturer]\\[ProductName] Instance 2.");
            return null;
        }

        return layout;
    }

    private List<InstanceDirectory> Directories(InstallLayout layout, InstallLayout baseLayout)
    {
        var changes = new List<InstanceDirectory>();
        for (var i = 0; i < layout.Segments.Count; i++)
        {
            if (!layout.Segments[i].Equals(baseLayout.Segments[i], StringComparison.Ordinal))
            {
                changes.Add(new InstanceDirectory(_chainDirectoryIds[i], new ShortNameGenerator().Add(layout.Segments[i])));
            }
        }

        return changes;
    }

    private string InstanceProductCode(string id, string productSeed) =>
        FixedProductCode
            ? DeterministicGuid.CreateMsiString(_project.Product.ProductCode!.Value, $"instance|{id}")
            : DeterministicGuid.CreateMsiString(_project.Product.UpgradeCode, $"{productSeed}|instance|{id}");

    private string InstanceUpgradeCode(string id) =>
        DeterministicGuid.CreateMsiString(_project.Product.UpgradeCode, $"instance-upgrade|{id}");

    /// <summary>Warns about names that are the same in every instance. The default instance and every extra instance would use them at once.</summary>
    private void LintInstances()
    {
        var token = InstanceToken;
        foreach (var service in _project.Services.Where(s => !UsesInstanceToken(s.Name)))
        {
            Report(Severity.Warning, InstanceCodes.ServiceName,
                $"The service '{service.Name}' has the same name in every instance, so a second instance cannot install it. Put {token} in the name, for example {service.Name}_{token}.");
        }

        foreach (var rule in _project.Firewall)
        {
            Report(Severity.Warning, InstanceCodes.FirewallName,
                $"The firewall rule '{rule.Name}' has the same name in every instance: removing one instance removes the rule of all of them. Declare it only for the default instance or accept that it is shared.");
        }

        foreach (var key in _project.Registry.Where(r => !UsesInstanceToken(r.Key)).Select(r => r.Root.ToString().ToUpperInvariant() + "\\" + r.Key.Trim('\\')).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            Report(Severity.Warning, InstanceCodes.RegistryKey,
                $"The registry key '{key}' is the same in every instance, so instances overwrite each other's values. Put {token} in the key path.");
        }

        foreach (var task in _project.ScheduledTasks)
        {
            Report(Severity.Warning, InstanceCodes.MachineWideName, $"The scheduled task '{task.Path}' has the same path in every instance.");
        }

        foreach (var reservation in _project.UrlReservations)
        {
            Report(Severity.Warning, InstanceCodes.MachineWideName, $"The URL reservation '{reservation.Url}' is the same in every instance; only one can own it.");
        }

        foreach (var log in _project.EventLogs)
        {
            Report(Severity.Warning, InstanceCodes.MachineWideName, $"The Event Log source '{log.Source}' is the same in every instance.");
        }

        foreach (var pool in _project.Iis.AppPools)
        {
            Report(Severity.Warning, InstanceCodes.IisName, $"The IIS application pool '{pool.Name}' has the same name in every instance.");
        }

        foreach (var site in _project.Iis.Sites)
        {
            Report(Severity.Warning, InstanceCodes.IisName, $"The IIS site '{site.Name}' has the same name in every instance.");
        }

        foreach (var extension in _project.FileAssociations.SelectMany(a => a.Extensions))
        {
            Report(Severity.Warning, InstanceCodes.ShellRegistration, $"The file association '{extension}' is registered by every instance; the last one installed wins.");
        }

        foreach (var protocol in _project.Protocols)
        {
            Report(Severity.Warning, InstanceCodes.ShellRegistration, $"The URL protocol '{protocol.Scheme}' is registered by every instance; the last one installed wins.");
        }

        foreach (var variable in _project.Environment.Where(e => e.System).Select(e => e.Name).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            Report(Severity.Warning, InstanceCodes.EnvironmentName, $"The machine environment variable '{variable}' is changed by every instance.");
        }

        if (_project.Shortcuts.Count > 0 && _project.Instances.List.Any(i => i.ProductName is null))
        {
            Report(Severity.Warning, InstanceCodes.ShortcutName,
                "The shortcuts have the same names in every instance, and an instance without a 'productName' also uses the same Start menu folder. Give each instance a 'productName' (it renames the Start menu folder).");
        }
    }
}
