using Installo.Core.Ids;
using Installo.Core.Model;
using Installo.Core.Patching;
using Installo.Core.Transforms;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

// Readers for the optional 'patch' and 'transforms' sections.
public static partial class ProjectParser
{
    private static readonly string[] Classifications = ["Update", "Hotfix", "Security Update", "Critical Update", "Service Pack", "Update Rollup"];

    private static PatchSpec? ReadPatch(ParseContext ctx, YamlMappingNode? node)
    {
        if (node is null)
        {
            return null;
        }

        var map = new MapReader(ctx, node, "patch", "baselines", "output", "family", "sequence", "supersede", "classification",
            "alignProductCode", "allowRemoval", "displayName", "description", "moreInfoUrl");
        var baselines = map.StringList("baselines");
        if (baselines.Count == 0)
        {
            ctx.Error(PatchCodes.InvalidPatchSection, "'patch.baselines' needs at least one released MSI that the patch updates, for example out/MyApp-1.0.0-x64.msi.", map.Get("baselines") ?? node);
        }

        var family = map.String("family") ?? "InstalloPatch";
        if (!MsiIdentifier.IsValid(family) || family.Length > 72)
        {
            ctx.Error(PatchCodes.InvalidPatchSection, $"Invalid 'patch.family' '{family}'. Use up to 72 letters, digits, '_' or '.', starting with a letter or '_'.", map.Get("family")!);
        }

        var sequence = map.String("sequence");
        if (sequence is not null && !Version.TryParse(sequence, out _))
        {
            ctx.Error(PatchCodes.InvalidPatchSection, $"'patch.sequence' value '{sequence}' is not a version such as 1.1.0. Patches of a family apply in the order of this value.", map.Get("sequence")!);
        }

        var classification = map.String("classification") ?? "Update";
        var known = Classifications.FirstOrDefault(c => string.Equals(c, classification, StringComparison.OrdinalIgnoreCase));
        if (known is null)
        {
            ctx.Error(PatchCodes.InvalidPatchSection, $"Invalid 'patch.classification' '{classification}'. Valid values: {string.Join(", ", Classifications)}.", map.Get("classification")!);
        }

        return ctx.At(new PatchSpec(baselines)
        {
            Output = map.String("output"),
            Family = family,
            Sequence = sequence,
            Supersede = map.Bool("supersede", true),
            Classification = known ?? "Update",
            AlignProductCode = map.Bool("alignProductCode", false),
            AllowRemoval = map.Bool("allowRemoval", true),
            DisplayName = map.String("displayName"),
            Description = map.String("description"),
            MoreInfoUrl = map.String("moreInfoUrl"),
        }, node);
    }

    private static List<TransformSpec> ReadTransforms(ParseContext ctx, YamlSequenceNode? seq)
    {
        var result = new List<TransformSpec>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in seq?.Children ?? [])
        {
            if (!AsMap(ctx, item, "transforms", out var node))
            {
                continue;
            }

            var map = new MapReader(ctx, node, "transforms[]", "name", "appliesTo", "properties", "features", "registry", "shortcuts", "files");
            var name = map.String("name", required: true);
            if (name is null)
            {
                continue;
            }

            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.EndsWith('.'))
            {
                ctx.Error(TransformCodes.InvalidTransformSection, $"'transforms[].name' '{name}' must be a file name without folders (the transform is written as {name}.mst next to the MSI).", map.Get("name")!);
            }
            else if (!names.Add(name))
            {
                ctx.Error(TransformCodes.InvalidTransformSection, $"The transform name '{name}' is used twice.", map.Get("name")!);
            }

            var appliesTo = map.String("appliesTo") ?? "exact";
            if (Authoring.AdminOperations.ParseTransformScope(appliesTo) is null)
            {
                ctx.Error(TransformCodes.InvalidTransformSection, $"Invalid 'transforms[].appliesTo' '{appliesTo}'. Valid values: exact, family, any.", map.Get("appliesTo")!);
            }

            var properties = ReadProperties(ctx, map.Map("properties"));
            foreach (var key in properties.Keys.Where(k => !TransformBuilder.IsPublicPropertyName(k)))
            {
                ctx.Error(TransformCodes.InvalidPropertyName, $"'{key}' in 'transforms[].properties' is not a public property name (upper case letters, digits, '_' and '.').", map.Get("properties")!);
            }

            var spec = new TransformSpec(name)
            {
                AppliesTo = appliesTo.ToLowerInvariant(),
                Properties = new SortedDictionary<string, string>(new Dictionary<string, string>(properties), StringComparer.Ordinal),
                Features = ReadFeatureLevels(ctx, map.Map("features")),
            };

            if (map.Map("registry") is { } registryNode)
            {
                var registry = new MapReader(ctx, registryNode, "transforms[].registry", "set", "remove");
                spec = spec with
                {
                    SetRegistry = ReadList(registry.Seq("set"), n => ReadTransformRegistry(ctx, n, "transforms[].registry.set", needsValue: true)),
                    RemoveRegistry = ReadList(registry.Seq("remove"), n => ReadTransformRegistry(ctx, n, "transforms[].registry.remove", needsValue: false)),
                };
            }

            if (map.Map("shortcuts") is { } shortcutsNode)
            {
                spec = spec with { RemoveShortcuts = new MapReader(ctx, shortcutsNode, "transforms[].shortcuts", "remove").StringList("remove") };
            }

            if (map.Map("files") is { } filesNode)
            {
                spec = spec with { DisableFiles = new MapReader(ctx, filesNode, "transforms[].files", "disable").StringList("disable") };
            }

            if (spec.Properties.Count == 0 && spec.Features.Count == 0 && spec.SetRegistry.Count == 0 && spec.RemoveRegistry.Count == 0
                && spec.RemoveShortcuts.Count == 0 && spec.DisableFiles.Count == 0)
            {
                ctx.Error(TransformCodes.InvalidTransformSection, $"The transform '{name}' changes nothing. Give it properties, features, registry, shortcuts or files.", node);
            }

            result.Add(ctx.At(spec, node));
        }

        return result;
    }

    private static SortedDictionary<string, int> ReadFeatureLevels(ParseContext ctx, YamlMappingNode? node)
    {
        var result = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var (k, v) in node?.Children ?? Enumerable.Empty<KeyValuePair<YamlNode, YamlNode>>())
        {
            var text = (v as YamlScalarNode)?.Value?.Trim().ToLowerInvariant();
            int? level = text switch
            {
                "off" or "disabled" or "absent" => 0,
                "on" or "enabled" or "local" => 1,
                _ => int.TryParse(text, out var n) && n is >= 0 and <= 32767 ? n : null,
            };
            if (k is not YamlScalarNode { Value: { Length: > 0 } feature } || level is null)
            {
                ctx.Error(TransformCodes.InvalidTransformSection,
                    "Each entry in 'transforms[].features' must be 'FeatureId: off', 'FeatureId: on' or 'FeatureId: <install level 0 to 32767>'.", k);
                continue;
            }

            result[feature] = level.Value;
        }

        return result;
    }

    private static TransformRegistryValue? ReadTransformRegistry(ParseContext ctx, YamlNode item, string section, bool needsValue)
    {
        if (!AsMap(ctx, item, section, out var node))
        {
            return null;
        }

        var map = needsValue
            ? new MapReader(ctx, node, section + "[]", "root", "key", "name", "value")
            : new MapReader(ctx, node, section + "[]", "root", "key", "name");
        var root = (map.String("root", required: true) ?? "").ToUpperInvariant();
        if (root.Length > 0 && root is not ("HKLM" or "HKCU" or "HKCR" or "HKU" or "HKMU"))
        {
            ctx.Error(TransformCodes.InvalidTransformSection, $"Invalid registry root '{root}' in '{section}'. Valid values: HKLM, HKCU, HKCR, HKU, HKMU.", map.Get("root")!);
        }

        var key = map.String("key", required: true);
        var value = needsValue ? map.String("value", required: true, allowEmpty: true) : null;
        return key is null || root.Length == 0 ? null : ctx.At(new TransformRegistryValue(root, key.Replace('/', '\\').Trim('\\'), map.String("name"), value), node);
    }
}
