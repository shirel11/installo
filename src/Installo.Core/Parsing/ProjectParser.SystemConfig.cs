using System.Globalization;
using Installo.Core.Build.Permissions;
using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

public static partial class ProjectParser
{
    // Readers for scheduledTasks, configEdits and permissions.

    private enum ConfigValueType { String, Number, Boolean, Null, Raw }


    private static ScheduledTaskModel? ReadScheduledTask(ParseContext ctx, YamlNode item)
    {
        if (!AsMap(ctx, item, "scheduledTasks", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "scheduledTasks[]", "path", "definition");
        var path = map.String("path", required: true);
        var definition = map.String("definition", required: true);
        return path is null || definition is null ? null : new ScheduledTaskModel(path, definition);
    }

    private static ConfigEditSpec? ReadConfigEdit(ParseContext ctx, YamlNode item)
    {
        if (!AsMap(ctx, item, "configEdits", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "configEdits[]", "file", "format", "path", "value", "type");
        var file = map.String("file", required: true);
        var path = map.String("path", required: true);
        var type = map.Enum("type", ConfigValueType.String);
        var value = map.String("value", allowEmpty: true);
        if (value is null && type != ConfigValueType.Null)
        {
            map.Missing("value");
        }

        ConfigFormat? format = null;
        if (map.Get("format") is not null)
        {
            format = map.Enum("format", ConfigFormat.Json);
        }
        else if (file is not null)
        {
            format = InferFormat(file);
            if (format is null)
            {
                ctx.Error(ParseCodes.ConfigFormatUnknown,
                    $"Cannot infer the format of '{file}' from its extension. Set 'format: json' or 'format: xml' (.json is JSON; .xml and .config are XML).",
                    map.Get("file")!);
            }
        }

        if (format == ConfigFormat.Json && path is not null && !path.StartsWith('/'))
        {
            ctx.Error(ParseCodes.InvalidJsonPointer,
                $"Invalid JSON pointer '{path}'. It must start with '/', for example /Logging/LogLevel/Default.", map.Get("path")!);
        }

        if (format == ConfigFormat.Json && value is not null && !value.Contains('[') && map.Get("value") is { } valueNode)
        {
            ValidateConfigValue(ctx, type, value, valueNode);
        }

        return file is null || path is null || format is null || (value is null && type != ConfigValueType.Null)
            ? null
            : ctx.At(new ConfigEditSpec(file, format.Value, path, value ?? "", MapReader.Display(type)), item);
    }

    private static ConfigFormat? InferFormat(string file) =>
        Path.GetExtension(file).ToLowerInvariant() switch
        {
            ".json" => ConfigFormat.Json,
            ".xml" or ".config" => ConfigFormat.Xml,
            _ => null,
        };

    private static void ValidateConfigValue(ParseContext ctx, ConfigValueType type, string value, YamlNode node)
    {
        var ok = type switch
        {
            ConfigValueType.Number => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _),
            ConfigValueType.Boolean => bool.TryParse(value, out _),
            _ => true,
        };

        if (!ok)
        {
            ctx.Error(ParseCodes.InvalidValue, $"Value '{value}' is not valid for type '{MapReader.Display(type)}'.", node);
        }
    }

    private static PermissionSpec? ReadPermission(ParseContext ctx, YamlNode item)
    {
        if (!AsMap(ctx, item, "permissions", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "permissions[]", "path", "registry", "service", "grant", "sddl");
        var targets = new (PermissionTarget Target, string Key)[]
        {
            (PermissionTarget.Path, "path"), (PermissionTarget.Registry, "registry"), (PermissionTarget.Service, "service"),
        }.Where(t => map.Get(t.Key) is not null).ToList();

        if (targets.Count != 1)
        {
            ctx.Error(ParseCodes.PermissionTargetCount,
                "A permission entry needs exactly one of 'path', 'registry' or 'service'" + (targets.Count == 0 ? "." : $", not {targets.Count}."), node);
        }

        string? name = null;
        var target = PermissionTarget.Path;
        if (targets.Count >= 1)
        {
            target = targets[0].Target;
            name = map.String(targets[0].Key, required: true);
        }

        var ok = targets.Count == 1 && name is not null;
        if (map.Get("sddl") is { } sddlNode)
        {
            var sddl = map.String("sddl");
            if (map.Get("grant") is { } grantNode)
            {
                ctx.Error(ParseCodes.PermissionGrantAndSddl, "'grant' and 'sddl' cannot be used together in one permission entry. Use one or the other.", grantNode);
                return null;
            }

            if (sddl is null)
            {
                return null;
            }

            if (SddlBuilder.ValidateRaw(sddl) is { } problem)
            {
                ctx.Error(ParseCodes.InvalidSddl, $"'permissions[].sddl' is not valid SDDL: {problem}", sddlNode);
                return null;
            }

            return ok ? ctx.At(new PermissionSpec(target, name!, new Dictionary<string, IReadOnlyList<string>>(), sddl.Trim()), item) : null;
        }

        var grants = ReadGrants(ctx, map, target);
        return !ok || grants is null ? null : ctx.At(new PermissionSpec(target, name!, grants), item);
    }

    private static Dictionary<string, IReadOnlyList<string>>? ReadGrants(ParseContext ctx, MapReader map, PermissionTarget target)
    {
        var grantNode = map.Map("grant");
        if (grantNode is null)
        {
            if (map.Get("grant") is null)
            {
                ctx.Error(ParseCodes.MissingField, "A permission entry needs 'grant' (account to rights) or 'sddl' (raw SDDL).", map.Node);
            }

            return null;
        }

        if (grantNode.Children.Count == 0)
        {
            ctx.Error(ParseCodes.MissingField, "'permissions[].grant' must list at least one account and right.", grantNode);
            return null;
        }

        var grants = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var (k, v) in grantNode.Children)
        {
            if (k is not YamlScalarNode { Value: { Length: > 0 } account })
            {
                ctx.Error(ParseCodes.WrongType, "Each entry in 'grant' must be 'Account: right' or 'Account: [right, right]'.", k);
                continue;
            }

            if (account.Contains('['))
            {
                ctx.Error(ParseCodes.InvalidSddl,
                    $"The grant account '{account}' contains '[': property references are not supported in permission accounts (a property value must never decide who gets access).", k);
                continue;
            }

            var valueNodes = v switch
            {
                YamlScalarNode scalar => [scalar],
                YamlSequenceNode seq => seq.Children.ToList(),
                _ => new List<YamlNode>(),
            };
            if (valueNodes.Count == 0 || valueNodes.Any(n => n is not YamlScalarNode { Value: not null }))
            {
                ctx.Error(ParseCodes.WrongType, $"The rights for '{account}' must be a right name or a non-empty list of right names.", v);
                continue;
            }

            var rights = new List<string>();
            foreach (var n in valueNodes)
            {
                var right = ((YamlScalarNode)n).Value!;
                if (PermissionRights.Canonical(target, right) is not { } canonical)
                {
                    ctx.Error(ParseCodes.InvalidPermissionRight,
                        $"Invalid right '{right}' for {target.ToString().ToLowerInvariant()} permissions. Allowed: {PermissionRights.ValidRights(target)}.", n);
                    continue;
                }

                if (!rights.Contains(canonical))
                {
                    rights.Add(canonical);
                }
            }

            if (rights.Count > 0)
            {
                grants[account] = rights;
            }
        }

        return grants;
    }

}
