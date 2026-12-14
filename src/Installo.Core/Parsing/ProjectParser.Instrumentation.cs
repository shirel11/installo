using Installo.Core.Build;
using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

// Reader for the optional 'instrumentation' section: etwManifests and perfCounters.
public static partial class ProjectParser
{
    private static readonly string[] ManifestExtensions = [".man", ".xml"];
    private static readonly string[] ResourceExtensions = [".dll", ".exe"];

    private static InstrumentationSpec ReadInstrumentation(ParseContext ctx, YamlMappingNode? node, ISet<string> featureIds)
    {
        if (node is null)
        {
            return new InstrumentationSpec();
        }

        var map = new MapReader(ctx, node, "instrumentation", "etwManifests", "perfCounters");
        var etwSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var perfSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return new InstrumentationSpec
        {
            EtwManifests = ReadList(map.Seq("etwManifests"), n => ReadEtwManifest(ctx, n, featureIds, etwSeen)),
            PerfCounters = ReadList(map.Seq("perfCounters"), n => ReadPerfCounter(ctx, n, featureIds, perfSeen)),
        };
    }

    /// <summary>Reads an installed file path with an allowed extension. Returns null (after an error) when it is invalid.</summary>
    private static string? ReadInstrumentationFile(ParseContext ctx, MapReader map, string key, bool required, string[] extensions)
    {
        var file = map.String(key, required);
        if (file is null)
        {
            return null;
        }

        if (!IsValidIniFile(file))
        {
            ctx.Error(InstrumentationCodes.InvalidPath,
                $"Invalid path '{file}' in '{map.Path}.{key}'. Use a path relative to the install folder (for example bin\\Provider.man): no drive, no '..', and none of : * ? \" < > | [ ].", map.Get(key)!);
            return null;
        }

        if (!extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
        {
            ctx.Error(InstrumentationCodes.UnsupportedType,
                $"'{map.Path}.{key}' value '{file}' must be a {string.Join(" or ", extensions)} file.", map.Get(key)!);
            return null;
        }

        return file;
    }

    private static bool CheckManifestUnique(ParseContext ctx, MapReader map, string manifest, ISet<string> seen)
    {
        if (seen.Add(manifest.Replace('/', '\\').Trim('\\')))
        {
            return true;
        }

        ctx.Error(InstrumentationCodes.DuplicateManifest, $"The manifest '{manifest}' is listed twice in '{map.Path}'.", map.Get("manifest")!);
        return false;
    }

    private static EtwManifestSpec? ReadEtwManifest(ParseContext ctx, YamlNode item, ISet<string> featureIds, ISet<string> seen)
    {
        if (!AsMap(ctx, item, "instrumentation.etwManifests", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "instrumentation.etwManifests[]", "manifest", "resourceFile", "feature", "duringUpgrade");
        var manifest = ReadInstrumentationFile(ctx, map, "manifest", true, ManifestExtensions);
        var resource = ReadInstrumentationFile(ctx, map, "resourceFile", false, ResourceExtensions);
        var duringUpgrade = map.Bool("duringUpgrade", false);
        var feature = CheckFeature(ctx, map, featureIds);
        var ok = manifest is not null && (map.Get("resourceFile") is null || resource is not null);
        if (manifest is not null && !CheckManifestUnique(ctx, map, manifest, seen))
        {
            ok = false;
        }

        return ok ? new EtwManifestSpec(manifest!, resource, feature, duringUpgrade) : null;
    }

    private static PerfCounterSpec? ReadPerfCounter(ParseContext ctx, YamlNode item, ISet<string> featureIds, ISet<string> seen)
    {
        if (!AsMap(ctx, item, "instrumentation.perfCounters", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "instrumentation.perfCounters[]", "manifest", "feature", "duringUpgrade");
        var manifest = ReadInstrumentationFile(ctx, map, "manifest", true, ManifestExtensions);
        var duringUpgrade = map.Bool("duringUpgrade", false);
        var feature = CheckFeature(ctx, map, featureIds);
        var ok = manifest is not null;
        if (manifest is not null && !CheckManifestUnique(ctx, map, manifest, seen))
        {
            ok = false;
        }

        return ok ? new PerfCounterSpec(manifest!, feature, duringUpgrade) : null;
    }
}
