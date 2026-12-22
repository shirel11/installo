using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Installo.Core.Parsing;

/// <summary>Limits that keep a hostile or broken YAML document from crashing the process.</summary>
public static class YamlLimits
{
    /// <summary>Largest project file that is read.</summary>
    public const long MaxFileBytes = 5 * 1024 * 1024;

    /// <summary>Deepest nesting of lists and maps, counted through aliases.</summary>
    public const int MaxDepth = 100;

    /// <summary>Most nodes a document may have once every alias is expanded.</summary>
    public const long MaxNodes = 1_000_000;

    /// <summary>
    /// Reads the parser events once (no recursion) and returns the first limit that is broken, or null.
    /// Call it before loading YAML text into a tree.
    /// Syntax errors are thrown by the parser, as the loader would.
    /// </summary>
    public static (string Message, Mark Mark)? Check(string yamlText)
    {
        var parser = new Parser(new StringReader(yamlText));
        var anchors = new Dictionary<AnchorName, (long Nodes, int Height)>();
        var open = new Stack<(AnchorName Anchor, long Nodes, int Height)>();
        var openAnchors = new HashSet<AnchorName>();

        while (parser.MoveNext())
        {
            (long Nodes, int Height) done;
            switch (parser.Current)
            {
                case MappingStart or SequenceStart:
                    var start = (NodeEvent)parser.Current;
                    open.Push((start.Anchor, 1, 1));
                    if (!start.Anchor.IsEmpty)
                        openAnchors.Add(start.Anchor);
                    if (open.Count > MaxDepth)
                        return TooDeep(start.Start);
                    continue;
                case MappingEnd or SequenceEnd:
                    var closed = open.Pop();
                    done = (closed.Nodes, closed.Height);
                    if (!closed.Anchor.IsEmpty)
                    {
                        openAnchors.Remove(closed.Anchor);
                        anchors[closed.Anchor] = done;
                    }

                    break;
                case Scalar scalar:
                    done = (1, 0);
                    if (!scalar.Anchor.IsEmpty)
                        anchors[scalar.Anchor] = done;
                    break;
                case AnchorAlias alias:
                    if (openAnchors.Contains(alias.Value))
                        return ($"The alias '*{alias.Value}' refers to the list or map that contains it.", alias.Start);
                    // An unknown anchor is reported by the loader.
                    done = anchors.GetValueOrDefault(alias.Value, (1, 0));
                    if (open.Count + done.Height > MaxDepth)
                        return TooDeep(alias.Start);
                    break;
                default:
                    continue;
            }

            if (open.TryPop(out var parent))
            {
                var nodes = parent.Nodes + done.Nodes;
                if (nodes > MaxNodes)
                    return ($"The document expands to more than {MaxNodes} values through its aliases.", parser.Current.Start);
                open.Push((parent.Anchor, nodes, Math.Max(parent.Height, done.Height + 1)));
            }
        }

        return null;
    }

    private static (string, Mark) TooDeep(Mark mark) => ($"Lists and maps are nested more than {MaxDepth} levels deep.", mark);
}
