using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

// Reader for 'features', nested as deep as MaxFeatureDepth. The result is a flat list, parents before their children,
// with FeatureSpec.Parent set. Rules are listed in docs/yaml-reference.md.
public static partial class ProjectParser
{
    private const int MaxFeatureDepth = 4;

    private static IReadOnlyList<FeatureSpec> ReadFeatures(ParseContext ctx, YamlSequenceNode? seq)
    {
        var features = new List<FeatureSpec>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (seq is not null)
        {
            var nodes = new Dictionary<string, YamlMappingNode>(StringComparer.Ordinal);
            ReadFeatureLevel(ctx, seq, null, 1, features, seen, nodes);
            NormalizeFeatures(ctx, features, nodes);
        }

        if (features.Count == 0 && seen.Count == 0)
        {
            features.Add(new FeatureSpec(FeatureSpec.ImplicitId, FeatureSpec.ImplicitId, null, true, true));
        }

        return features;
    }

    private static void ReadFeatureLevel(ParseContext ctx, YamlSequenceNode seq, FeatureSpec? parent, int depth, List<FeatureSpec> features, ISet<string> seen, Dictionary<string, YamlMappingNode> nodes)
    {
        foreach (var item in seq.Children)
        {
            if (item is not YamlMappingNode node)
            {
                ctx.Error(ParseCodes.WrongType, "Each feature must be a mapping with at least an 'id'.", item);
                continue;
            }

            var map = new MapReader(ctx, node, "features[]", "id", "title", "description", "default", "required", "hidden", "features");
            var id = map.String("id", required: true);
            if (id is null)
            {
                continue;
            }

            var idNode = map.Get("id")!;
            if (!MsiIdentifier.IsValid(id))
            {
                ctx.Error(ParseCodes.InvalidValue,
                    $"Feature id '{id}' is not a valid identifier. Use letters, digits, '_' or '.', starting with a letter or '_' (max {MsiIdentifier.MaxLength} characters).",
                    idNode);
                continue;
            }

            if (!seen.Add(id))
            {
                ctx.Error(ParseCodes.DuplicateFeature, $"Duplicate feature id '{id}'. Feature ids must be unique.", idNode);
                continue;
            }

            var required = map.Bool("required", false);
            var hidden = map.Bool("hidden", false) || parent?.Hidden == true; // a hidden feature hides what is inside it
            var children = map.Seq("features");
            if (children is { Children.Count: > 0 } && depth >= MaxFeatureDepth)
            {
                ctx.Error(FeatureParseCodes.FeatureNestingTooDeep,
                    $"Feature '{id}' contains features, but features can be nested at most {MaxFeatureDepth} levels deep.", children);
                children = null;
            }

            var feature = new FeatureSpec(id, map.String("title") ?? id, map.String("description"), map.Bool("default", true) || required, required)
            {
                Parent = parent?.Id,
                Hidden = hidden,
            };

            features.Add(feature);
            nodes[id] = node;
            if (children is not null)
            {
                ReadFeatureLevel(ctx, children, feature, depth + 1, features, seen, nodes);
            }
        }
    }

    /// <summary>
    /// A required feature makes its parents required (a parent is installed whenever a child is, and a required feature cannot be
    /// deselected), and a feature is installed by default only when its parent is. Parents come before children in the list.
    /// </summary>
    private static void NormalizeFeatures(ParseContext ctx, List<FeatureSpec> features, Dictionary<string, YamlMappingNode> nodes)
    {
        for (var i = features.Count - 1; i >= 0; i--)
        {
            var child = features[i];
            if (!child.Required || child.Parent is null)
            {
                continue;
            }

            var p = features.FindIndex(f => f.Id == child.Parent);
            if (p >= 0 && !features[p].Required)
            {
                features[p] = features[p] with { Required = true, Default = true };
                ctx.Add(FeatureParseCodes.RequiredChildPromotesParent, Severity.Info,
                    $"Feature '{child.Id}' is required, so its parent '{child.Parent}' is required too.", nodes[child.Id].Start);
            }
        }

        for (var i = 0; i < features.Count; i++)
        {
            var f = features[i];
            if (f.Parent is not null && !f.Required && f.Default && !features.Find(x => x.Id == f.Parent)!.Default)
            {
                features[i] = f with { Default = false };
            }
        }
    }
}
