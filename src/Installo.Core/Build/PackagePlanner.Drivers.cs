using Installo.Core.Build.CustomActions;
using Installo.Core.Diagnostics;

namespace Installo.Core.Build;

/// <summary>Device driver packages (<c>drivers:</c> in the YAML file). Per-machine packages only.</summary>
/// <remarks>
/// Each driver becomes a row of the native <c>InstalloDriver</c> table (see <c>src/Native/CustomActions/driver.cpp</c>): an immediate scheduler, a
/// rollback action and a deferred action that runs as LocalSystem after InstallServices. The deferred action adds the package with
/// DiInstallDriver (or only stages it with SetupCopyOEMInf), requests a restart when Windows needs one, and remembers the published name
/// (<c>oem12.inf</c>) in <c>HKLM\SOFTWARE\Installo\Drivers\{UpgradeCode}</c>, one value per inf, and whether the package was
/// there before the product (it then stays). Uninstall removes the package with DiUninstallDriver; a major upgrade keeps it and the new version removes the old package when its name changed.
/// A driver with a feature gets a dedicated component in that feature; otherwise it follows the component of its .inf file.
/// </remarks>
internal sealed partial class PackagePlanner
{
    private List<DriverRowSpec> BuildDrivers()
    {
        var result = new List<DriverRowSpec>();
        var upgradeCode = Ids.DeterministicGuid.ToMsiString(_project.Product.UpgradeCode);
        foreach (var spec in _project.Drivers)
        {
            var what = $"The driver '{spec.Inf}'";
            var file = FindFile(spec.Inf);
            if (file is null)
            {
                Report(Severity.Error, DriverCodes.InfNotInstalled,
                    $"{what} is not among the installed files. 'inf' is a path relative to the install folder (for example drivers\\device.inf), and the .inf, its .sys and .cat files must be part of 'files'.");
                continue;
            }

            var component = file.ComponentId;
            if (spec.Feature is not null)
            {
                var feature = ResolveFeature(spec.Feature, what);
                if (feature is null)
                {
                    continue;
                }

                component = EnsureNativeComponent("driver", feature);
            }

            var options = string.Join(',', new[] { spec.Force ? "force" : null, spec.StageOnly ? "stageOnly" : null }.OfType<string>());
            _nativeTargets.Add((what, file.Source.RelPath, true, false));
            result.Add(new DriverRowSpec(Claim(_otherIds, "driver_" + spec.Inf), component, $"[#{file.Key}]", spec.Inf.Replace('\\', '/'), options, upgradeCode));
        }

        if (result.Count > 0)
        {
            Report(Severity.Info, DriverCodes.Notes,
                "Drivers are added to the Driver Store as LocalSystem, so the .inf, its .sys and .cat files must be installed with the package and the driver must be signed for the target Windows. A driver still used by a device when the product is removed stays on the computer.");
        }

        return result;
    }
}
