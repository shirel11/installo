using Installo.Core.Build;
using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

// Reader for the optional 'mergeModules' section.
public static partial class ProjectParser
{
    private static List<MergeModuleSpec> ReadMergeModules(ParseContext ctx, YamlSequenceNode? node, ISet<string> featureIds)
    {
        var result = new List<MergeModuleSpec>();
        if (node is null)
        {
            return result;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in node.Children)
        {
            if (ReadMergeModule(ctx, item, featureIds) is not { } spec)
            {
                continue;
            }

            if (!seen.Add(spec.File.Replace('/', '\\')))
            {
                ctx.Error(MergeModuleCodes.DuplicateModule, $"The merge module '{spec.File}' is listed twice.", item);
                continue;
            }

            result.Add(spec);
        }

        return result;
    }

    private static MergeModuleSpec? ReadMergeModule(ParseContext ctx, YamlNode item, ISet<string> featureIds)
    {
        if (!AsMap(ctx, item, "mergeModules", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "mergeModules[]", "file", "feature", "directory", "language", "configuration");
        var file = map.String("file", required: true);
        var feature = CheckFeature(ctx, map, featureIds);
        var directory = map.String("directory");
        var language = map.Int("language", 0);

        if (file is not null && !string.Equals(Path.GetExtension(file), ".msm", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Error(MergeModuleCodes.NotMsm, $"'{file}' is not a merge module: the file must have the .msm extension.", map.Get("file")!);
        }

        if (language is < 0 or > 65535)
        {
            ctx.Error(MergeModuleCodes.InvalidLanguage, $"Invalid language {language} in 'mergeModules[].language'. Use a language id (LCID) from 0 to 65535, or 0 for any.", map.Get("language")!);
        }

        if (directory is not null && !IsValidModuleDirectory(directory))
        {
            ctx.Error(MergeModuleCodes.InvalidDirectory,
                $"Invalid directory '{directory}' in 'mergeModules[].directory'. Use INSTALLDIR or a relative folder path below it, for example shared\\lib (no '..', drive letters or wildcards).",
                map.Get("directory")!);
        }

        return file is null ? null : new MergeModuleSpec(file, feature, directory, language) { Configuration = ReadModuleConfiguration(ctx, map.Map("configuration")) };
    }

    private static bool IsValidModuleDirectory(string directory)
    {
        if (string.Equals(directory, MergeModuleSpec.InstallDirectory, StringComparison.Ordinal))
        {
            return true;
        }

        var segments = directory.Replace('/', '\\').Trim('\\').Split('\\');
        return segments.Length > 0 && segments.All(Names.IsValidSegment) && !Path.IsPathRooted(directory);
    }
}
