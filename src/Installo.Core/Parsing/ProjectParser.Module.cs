using Installo.Core.Build;
using Installo.Core.Ids;
using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

// Reader for the optional 'module' section (build a merge module instead of a product).
public static partial class ProjectParser
{
    /// <summary>Top-level sections that only make sense for a product package; refused next to 'module'.</summary>
    private static readonly string[] ProductOnlySections =
        ["product", "features", "upgrade", "ui", "pages", "prerequisites", "bundle", "updates", "instances", "mergeModules", "outputs", "patch", "transforms", "checks"];

    private static ModuleSpec? ReadModule(ParseContext ctx, MapReader root)
    {
        var node = root.Map("module");
        if (node is null)
        {
            return null;
        }

        foreach (var section in ProductOnlySections)
        {
            if (root.Get(section) is { } used)
            {
                ctx.Error(MergeModuleCodes.ProductSectionInModule,
                    $"'{section}' cannot be used together with 'module': a merge module has no product identity, features, UI or upgrade rules. The product that merges the module decides those.",
                    used);
            }
        }

        var map = new MapReader(ctx, node, "module", "id", "guid", "version", "manufacturer", "language", "description", "dependencies", "exclusions");
        var id = map.String("id", required: true) ?? "";
        if (id.Length > 0 && (!MsiIdentifier.IsValid(id) || id.Length > ModuleIdMaxName))
        {
            ctx.Error(MergeModuleCodes.InvalidModule,
                $"Invalid module id '{id}'. Use up to {ModuleIdMaxName} letters, digits, '_' or '.', starting with a letter or '_' (the ModuleID adds a dot and the 36 character GUID).",
                map.Get("id")!);
        }

        var guid = Guid.Empty;
        if (map.String("guid", required: true) is { } guidText && (!Guid.TryParse(guidText, out guid) || guid == Guid.Empty))
        {
            guid = Guid.Empty;
            ctx.Error(MergeModuleCodes.InvalidModule,
                $"'module.guid' value '{guidText}' is not a valid GUID. Generate it once and never change it, for example: {Guid.NewGuid().ToString().ToUpperInvariant()}",
                map.Get("guid")!);
        }

        var version = "1.0.0";
        if (map.String("version", required: true) is { } versionText)
        {
            if (MsiVersion.TryParse(versionText, out _, out var error))
            {
                version = versionText;
            }
            else
            {
                ctx.Error(ParseCodes.InvalidVersion, error!, map.Get("version")!);
            }
        }

        var language = map.Int("language", 0);
        if (language is < 0 or > 65535)
        {
            ctx.Error(MergeModuleCodes.InvalidModule, $"Invalid language {language} in 'module.language'. Use a language id (LCID) from 0 to 65535; 0 is language neutral.", map.Get("language")!);
            language = 0;
        }

        return ctx.At(new ModuleSpec(id, guid, version, map.String("manufacturer") ?? id, language)
        {
            Description = map.String("description"),
            Dependencies = ReadModuleReferences(ctx, map.Seq("dependencies"), "module.dependencies", exclusion: false),
            Exclusions = ReadModuleReferences(ctx, map.Seq("exclusions"), "module.exclusions", exclusion: true),
        }, node);
    }

    /// <summary>Longest module name: ModuleID is CHAR(72) and the GUID suffix takes 37.</summary>
    private const int ModuleIdMaxName = 34;

    private static List<ModuleReference> ReadModuleReferences(ParseContext ctx, YamlSequenceNode? seq, string section, bool exclusion)
    {
        var result = new List<ModuleReference>();
        foreach (var item in seq?.Children ?? [])
        {
            if (!AsMap(ctx, item, section, out var node))
            {
                continue;
            }

            var map = exclusion
                ? new MapReader(ctx, node, section + "[]", "id", "language", "minVersion", "maxVersion")
                : new MapReader(ctx, node, section + "[]", "id", "language", "version");
            var id = map.String("id", required: true);
            var normalized = id is null ? null : NormalizeModuleId(id);
            if (id is not null && normalized is null)
            {
                ctx.Error(MergeModuleCodes.InvalidModuleReference,
                    $"'{id}' is not a ModuleID. Write the module name, a dot and its GUID, for example Runtime.6F1E3D2A_1B2C_4D5E_8F90_A1B2C3D4E5F6 (dashes are accepted).",
                    map.Get("id")!);
            }

            var versions = exclusion ? new[] { "minVersion", "maxVersion" } : ["version"];
            foreach (var key in versions)
            {
                if (map.String(key) is { } text && !Version.TryParse(text, out _))
                {
                    ctx.Error(MergeModuleCodes.InvalidModuleReference, $"'{section}[].{key}' value '{text}' is not a version such as 1.2.0.", map.Get(key)!);
                }
            }

            if (normalized is not null)
            {
                result.Add(exclusion
                    ? new ModuleReference(normalized, map.Int("language", 0), map.String("minVersion"), map.String("maxVersion"))
                    : new ModuleReference(normalized, map.Int("language", 0), map.String("version")));
            }
        }

        return result;
    }

    /// <summary>Name.GUID with the GUID written with underscores; null when the text has no GUID part.</summary>
    internal static string? NormalizeModuleId(string text)
    {
        var dot = text.LastIndexOf('.');
        if (dot <= 0 || !Guid.TryParse(text[(dot + 1)..].Replace('_', '-'), out var guid) || !MsiIdentifier.IsValid(text[..dot]))
        {
            return null;
        }

        var id = text[..dot] + "." + guid.ToString("D").ToUpperInvariant().Replace('-', '_');
        return id.Length <= 72 ? id : null;
    }

    /// <summary>Product identity the planner works with when the project is a module.</summary>
    private static ProductInfo ModuleProduct(ModuleSpec module) =>
        new(module.Id, module.Manufacturer, MsiVersion.TryParse(module.Version, out var version, out _) ? version : default, module.Guid,
            module.Description, Language: module.Language == 0 ? 1033 : module.Language);

    /// <summary>Reads <c>mergeModules[].configuration</c>: item name to value.</summary>
    private static IReadOnlyDictionary<string, string> ReadModuleConfiguration(ParseContext ctx, YamlMappingNode? node)
    {
        var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (k, v) in node?.Children ?? Enumerable.Empty<KeyValuePair<YamlNode, YamlNode>>())
        {
            if (k is YamlScalarNode { Value: { Length: > 0 } key } && v is YamlScalarNode value)
            {
                result[key] = value.Value ?? "";
            }
            else
            {
                ctx.Error(MergeModuleCodes.InvalidConfiguration, "Each entry in 'mergeModules[].configuration' must be 'ItemName: value'.", k);
            }
        }

        return result.Count == 0 ? MergeModuleSpec.NoConfiguration : result;
    }
}
