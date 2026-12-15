using Installo.Core.Model;
using Installo.Core.Msi;

namespace Installo.Core.Import;

// LaunchCondition table.
internal sealed partial class MsiSession
{
    /// <summary>Simple launch conditions become <c>requirements.custom</c>; the others are reported as not imported.</summary>
    private RequirementsSpec ReadLaunchConditions(MsiDatabase db)
    {
        var custom = new List<CustomRequirement>();
        if (!db.TableExists("LaunchCondition"))
        {
            return new RequirementsSpec();
        }

        var known = _properties.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var r in Rows(db, "LaunchCondition", "Condition", "Description"))
        {
            var where = Row("LaunchCondition", r[0] ?? "");
            if (LaunchConditionMapper.TryMap(r[0], r[1], known, out var requirement) && requirement is not null)
            {
                custom.Add(requirement);
                _log.Mapped("Launch conditions", $"Launch condition '{requirement.Condition}' became requirements.custom.", where);
            }
            else
            {
                _log.Unmapped("Launch conditions", $"The launch condition '{r[0]}' (message: '{r[1]}') was not imported.",
                    "It uses a property that Installo does not set. Use 'requirements:' (windows, architecture, admin, memoryMb, installed) or 'prerequisites:', or write it under 'requirements.custom'.", where);
            }
        }

        return new RequirementsSpec { Custom = custom };
    }
}
