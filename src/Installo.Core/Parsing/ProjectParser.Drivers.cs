using Installo.Core.Build;
using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

// Reader for the optional 'drivers' section.
public static partial class ProjectParser
{
    private static List<DriverSpec> ReadDrivers(ParseContext ctx, YamlSequenceNode? seq, ISet<string> featureIds, InstallScope scope)
    {
        var drivers = ReadList(seq, n => ReadDriver(ctx, n, featureIds));
        if (drivers.Count > 0 && scope != InstallScope.PerMachine)
        {
            ctx.Error(DriverCodes.NeedsPerMachine,
                "'drivers' needs administrator rights, so the package must use 'scope: perMachine'. A per-user or dual package cannot install drivers.", seq!);
        }

        return drivers;
    }

    private static DriverSpec? ReadDriver(ParseContext ctx, YamlNode item, ISet<string> featureIds)
    {
        if (!AsMap(ctx, item, "drivers", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "drivers[]", "inf", "feature", "force", "stageOnly");
        var inf = map.String("inf", required: true);
        var feature = CheckFeature(ctx, map, featureIds);
        var force = map.Bool("force", false);
        var stageOnly = map.Bool("stageOnly", false);
        if (force && stageOnly)
        {
            ctx.Error(DriverCodes.ForceWithStageOnly, "A driver cannot use both 'force' and 'stageOnly': 'force' only matters when the driver is installed on devices.", map.Get("force")!);
        }
        if (inf is null)
        {
            return null;
        }

        if (!IsValidIniFile(inf) || !string.Equals(Path.GetExtension(inf), ".inf", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Error(DriverCodes.InvalidInf,
                $"Invalid driver file '{inf}'. 'inf' must be a .inf file given as a path relative to the install folder (for example drivers\\device.inf): no drive, no '..', and none of : * ? \" < > | [ ].", map.Get("inf")!);
            return null;
        }

        return new DriverSpec(inf, feature) { Force = force, StageOnly = stageOnly };
    }
}
