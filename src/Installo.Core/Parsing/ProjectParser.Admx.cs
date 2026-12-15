using System.Globalization;
using Installo.Core.Build.Permissions;
using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

public static partial class ProjectParser
{
    // Readers for the outputs.admx section.

    private static AdmxSpec? ReadAdmx(ParseContext ctx, YamlNode? node)
    {
        if (node is null)
            return null;
        if (node is not YamlMappingNode mapNode)
        {
            ctx.Error(ParseCodes.WrongType, "'outputs.admx' must be a mapping with a 'policies' list.", node);
            return null;
        }

        var map = new MapReader(ctx, mapNode, "outputs.admx", "policies", "category", "key");
        var key = map.String("key");
        if (key is not null && !IsValidAdmxKey(key))
            ctx.Error(ParseCodes.InvalidAdmxRegistry, $"Invalid registry key '{key}' in 'outputs.admx.key'. Use a path below the hive without a leading backslash, for example Software\\Policies\\Acme\\Notes.", map.Get("key")!);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seq = map.Seq("policies");
        var policies = ReadList(seq, item => ReadAdmxPolicy(ctx, item, seen));
        if (map.Get("policies") is null || seq is { Children.Count: 0 })
            ctx.Error(ParseCodes.InvalidAdmxShape, "'outputs.admx' needs at least one policy in 'policies'.", mapNode);
        return new AdmxSpec(policies) { Category = map.String("category"), Key = key };
    }

    private static AdmxPolicy? ReadAdmxPolicy(ParseContext ctx, YamlNode item, ISet<string> seen)
    {
        if (!AsMap(ctx, item, "outputs.admx.policies", out var node))
            return null;

        var map = new MapReader(ctx, node, "outputs.admx.policies[]", "name", "registry", "key", "value", "type", "displayName",
            "explain", "default", "min", "max", "items");
        var name = map.String("name", required: true);
        if (name is not null)
        {
            if (!IsValidAdmxName(name))
                ctx.Error(ParseCodes.InvalidAdmxName, $"Invalid policy name '{name}'. Use letters, digits and underscores, start with a letter or underscore, and no double underscore.", map.Get("name")!);
            else if (!seen.Add(name))
                ctx.Error(ParseCodes.DuplicateAdmxName, $"Policy name '{name}' is used twice.", map.Get("name")!);
        }

        var scope = AdmxScope.Machine;
        var registry = map.String("registry", required: true);
        if (registry is not null)
        {
            switch (registry.ToLowerInvariant())
            {
                case "hklm": scope = AdmxScope.Machine; break;
                case "hkcu": scope = AdmxScope.User; break;
                case "both": scope = AdmxScope.Both; break;
                default:
                    ctx.Error(ParseCodes.InvalidAdmxRegistry, $"Invalid registry hive '{registry}'. Valid values: HKLM, HKCU, both.", map.Get("registry")!);
                    break;
            }
        }

        var key = map.String("key");
        if (key is not null && !IsValidAdmxKey(key))
            ctx.Error(ParseCodes.InvalidAdmxRegistry, $"Invalid registry key '{key}'. Use a path below the hive without a leading backslash.", map.Get("key")!);
        var valueName = map.String("value", required: true);
        var type = map.Enum("type", AdmxPolicyType.Boolean);
        var displayName = map.String("displayName") ?? name;
        var items = ReadList(map.Seq("items"), i => ReadAdmxItem(ctx, i));
        if (type == AdmxPolicyType.Enum && items.Count == 0)
            ctx.Error(ParseCodes.InvalidAdmxShape, "A policy of type enum needs 'items' (each with 'name' and 'value').", node);
        else if (type != AdmxPolicyType.Enum && map.Get("items") is { } itemsNode)
            ctx.Error(ParseCodes.InvalidAdmxShape, "'items' is only valid for a policy of type enum.", itemsNode);

        long? min = map.Get("min") is null ? null : map.Int("min", 0);
        long? max = map.Get("max") is null ? null : map.Int("max", 0);
        if (min > max)
            ctx.Error(ParseCodes.InvalidAdmxShape, "'min' is larger than 'max'.", node);

        if (name is null || valueName is null || displayName is null)
            return null;
        return new AdmxPolicy(name, scope, valueName, type, displayName)
        {
            Key = key,
            Explain = map.String("explain"),
            Default = map.String("default"),
            Min = min,
            Max = max,
            Items = items,
        };
    }

    private static AdmxEnumItem? ReadAdmxItem(ParseContext ctx, YamlNode item)
    {
        if (!AsMap(ctx, item, "outputs.admx.policies[].items", out var node))
            return null;

        var map = new MapReader(ctx, node, "outputs.admx.policies[].items[]", "name", "value");
        var name = map.String("name", required: true);
        var value = map.String("value", required: true);
        return name is null || value is null ? null : new AdmxEnumItem(name, value);
    }

    private static bool IsValidAdmxName(string name) =>
        name.Length > 0 && (char.IsAsciiLetter(name[0]) || name[0] == '_') && name.All(c => char.IsAsciiLetterOrDigit(c) || c == '_')
        && !name.Contains("__", StringComparison.Ordinal);

    private static bool IsValidAdmxKey(string key) =>
        key.Trim().Length > 0 && !key.StartsWith('\\') && !key.EndsWith('\\') && !key.Contains("\\\\", StringComparison.Ordinal);

}
