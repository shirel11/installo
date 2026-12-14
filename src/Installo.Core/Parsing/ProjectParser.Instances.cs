using Installo.Core.Build;
using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

// Reader for the optional 'instances' section: the selecting property and the list of extra instances.
public static partial class ProjectParser
{
    private static readonly HashSet<string> InstanceReservedProperties = new(StringComparer.Ordinal)
    {
        "MSINEWINSTANCE", "TRANSFORMS", "ADDLOCAL", "ADDSOURCE", "ADDDEFAULT", "REMOVE", "ADVERTISE", "COMPANYNAME", "USERNAME",
        "PIDKEY", "PRIMARYFOLDER", "ROOTDRIVE", "SOURCEDIR", "TARGETDIR", "REBOOT", "MSIRESTARTMANAGERCONTROL", "CURRENTDIRECTORY",
    };

    private static InstancesSpec ReadInstances(ParseContext ctx, YamlMappingNode? node, IReadOnlyDictionary<string, string> properties)
    {
        if (node is null)
        {
            return new InstancesSpec();
        }

        var map = new MapReader(ctx, node, "instances", "property", "list");
        var property = ReadInstanceProperty(ctx, map, properties);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = ReadList(map.Seq("list"), n => ReadInstance(ctx, n, seen));
        if (list.Count == 0 && map.Get("list") is null)
        {
            ctx.Error(InstanceCodes.EmptyList, "'instances' needs a 'list' with at least one instance, for example: list: [ { id: Instance2 } ].", node);
        }
        else if (list.Count == 0 && map.Seq("list") is { Children.Count: 0 })
        {
            ctx.Error(InstanceCodes.EmptyList, "'instances.list' is empty. Add at least one instance or remove the 'instances' section.", node);
        }

        return new InstancesSpec { Property = property ?? "", List = list };
    }

    private static string? ReadInstanceProperty(ParseContext ctx, MapReader map, IReadOnlyDictionary<string, string> properties)
    {
        var property = map.String("property");
        if (property is null)
        {
            if (map.Get("property") is null)
            {
                ctx.Error(InstanceCodes.InvalidProperty,
                    "Missing 'instances.property': the public property the instance transform sets (for example INSTANCEID), which names and registry keys can use as [INSTANCEID].", map.Node);
            }

            return null;
        }

        var bad = !PackagePlanner.IsPublicPropertyName(property)
            || PackagePlanner.IsReservedPropertyName(property)
            || InstanceReservedProperties.Contains(property);
        if (bad)
        {
            ctx.Error(InstanceCodes.InvalidProperty,
                $"'instances.property' value '{property}' is not usable. Use an UPPER CASE public property name that Installo and Windows Installer do not use, for example INSTANCEID.", map.Get("property")!);
            return null;
        }

        if (properties.ContainsKey(property))
        {
            ctx.Error(InstanceCodes.InvalidProperty,
                $"'instances.property' value '{property}' is also defined under 'properties'. The instance transform sets it, so remove it from 'properties'.", map.Get("property")!);
            return null;
        }

        return property;
    }

    private static InstanceSpec? ReadInstance(ParseContext ctx, YamlNode item, ISet<string> seen)
    {
        if (!AsMap(ctx, item, "instances.list", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "instances.list[]", "id", "productName", "installDir");
        var id = map.String("id", required: true);
        var ok = id is not null;
        if (id is not null)
        {
            if (!IsValidInstanceId(id))
            {
                ctx.Error(InstanceCodes.InvalidId,
                    $"Instance id '{id}' is not valid: use 1 to {InstanceSpec.MaxIdLength} letters, digits or '_', starting with a letter. It becomes the transform name '{id}.mst'.", map.Get("id")!);
                ok = false;
            }
            else if (!seen.Add(id))
            {
                ctx.Error(InstanceCodes.DuplicateId, $"The instance '{id}' is listed twice.", map.Get("id")!);
                ok = false;
            }
        }

        var productName = map.String("productName");
        if (productName is not null && (string.IsNullOrWhiteSpace(productName) || productName.Length > 255))
        {
            ctx.Error(InstanceCodes.InvalidText, "'instances.list[].productName' must be 1 to 255 characters.", map.Get("productName")!);
            ok = false;
        }

        var installDir = map.String("installDir");
        if (map.Get("installDir") is not null && installDir is null)
        {
            ctx.Error(InstanceCodes.InvalidText, "'instances.list[].installDir' must not be blank. Remove it to keep the top level installDir.", map.Get("installDir")!);
            ok = false;
        }

        return ok ? new InstanceSpec(id!, productName?.Trim(), installDir?.Trim()) : null;
    }

    private static bool IsValidInstanceId(string id) =>
        id.Length is > 0 and <= InstanceSpec.MaxIdLength
        && char.IsAsciiLetter(id[0])
        && id.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');
}
