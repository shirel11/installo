using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

// Reader for 'blocks' (custom pages and standard screens) and 'ui.screens'. The rules are listed in docs/ui-blocks.md.
public static partial class ProjectParser
{
    private const int MaxBlockDepth = 4;

    private static readonly string[] BlockKindKeys = ["text", "field", "image", "link", "action", "group", "columns", "spacer", "part", "button", "divider", "callout", "list"];

    // Built-in part -> the standard screen it belongs to.
    private static readonly Dictionary<string, string> PartScreens = new(StringComparer.Ordinal)
    {
        ["upgradeNotice"] = "welcome",
        ["licenseText"] = "license",
        ["licenseAccept"] = "license",
        ["folderPicker"] = "folder",
        ["diskSpace"] = "folder",
        ["featureList"] = "features",
        ["summary"] = "ready",
        ["progressBar"] = "progress",
        ["progressStatus"] = "progress",
        ["resultMessage"] = "finish",
        ["launchApp"] = "finish",
        ["maintenanceOptions"] = "maint",
        ["errorDetails"] = "fail",
        ["logLink"] = "fail",
        ["logo"] = "welcome",
        ["title"] = "welcome",
        ["subtitle"] = "welcome",
        ["hint"] = "welcome",
    };

    private static readonly Dictionary<string, string[]> RequiredParts = new(StringComparer.Ordinal)
    {
        ["license"] = ["licenseText", "licenseAccept"],
        ["folder"] = ["folderPicker"],
        ["features"] = ["featureList"],
        ["progress"] = ["progressBar"],
        ["maint"] = ["maintenanceOptions"],
    };

    // Parts that a second screen can place as well (diskSpace is on the folder and on the features screen).
    private static readonly Dictionary<string, string> ExtraPartScreens = new(StringComparer.Ordinal) { ["diskSpace"] = "features" };

    private static readonly string[] HideableScreens = ["welcome", "folder", "features", "ready"];

    // Screens that take action blocks (test buttons, which run before the install) and screens that take input fields. The finish, fail, cancel and
    // maint screens take fields only: the values are properties (live on the result screens, passed to the execute sequence from maint). The progress
    // screen takes no input at all because nobody can type while setup runs, and the features screen is a list.
    private static readonly string[] InputScreens = ["welcome", "license", "folder", "ready"];

    private static readonly string[] FieldScreens = ["welcome", "license", "folder", "ready", "maint", "finish", "fail", "cancel"];

    private static readonly string[] TextStyles = ["body", "heading", "note"];

    private static readonly string[] ImageAlignments = ["start", "center", "end"];

    private static readonly string[] SpacerSizes = ["small", "medium", "large"];

    private static readonly string[] CalloutKinds = ["info", "success", "warning", "error"];

    private static readonly string[] ListMarkers = ["bullet", "number", "check"];

    /// <summary>State shared while one page or one screen is read.</summary>
    private sealed class BlockScope(string? screen, ISet<string> fieldIds)
    {
        /// <summary>Standard screen name, or null for a custom page.</summary>
        public string? Screen { get; } = screen;

        public ISet<string> FieldIds { get; } = fieldIds;

        public List<FieldSpec> Fields { get; } = [];

        public List<PageActionSpec> Actions { get; } = [];

        public Dictionary<string, (BlockSpec Block, YamlNode Node)> Parts { get; } = new(StringComparer.Ordinal);

        /// <summary>The block ids used on this screen with the kind of block that has them (unique per screen; see <c>ReadBlockId</c>).</summary>
        public Dictionary<string, BlockKind> BlockIds { get; } = new(StringComparer.Ordinal);

        /// <summary>The map of every <c>button</c> block by its id, to warn about a button that no click rule uses.</summary>
        public Dictionary<string, YamlNode> ButtonNodes { get; } = new(StringComparer.Ordinal);
    }

    private static IReadOnlyList<ScreenSpec>? ReadScreens(ParseContext ctx, YamlMappingNode? node, ISet<string> fieldIds)
    {
        if (node is null)
        {
            return null;
        }

        var map = new MapReader(ctx, node, "ui.screens", [.. BlockWalker.ScreenNames]);
        var screens = new List<ScreenSpec>();
        foreach (var name in BlockWalker.ScreenNames)
        {
            var value = map.Get(name);
            if (value is null)
            {
                continue;
            }

            if (value is not YamlMappingNode screenNode)
            {
                ctx.Error(ParseCodes.WrongType, $"'ui.screens.{name}' must be a mapping (key: value pairs).", value);
                continue;
            }

            screens.Add(ReadScreen(ctx, name, screenNode, fieldIds));
        }

        return screens.Count == 0 ? null : screens;
    }

    private static ScreenSpec ReadScreen(ParseContext ctx, string name, YamlMappingNode node, ISet<string> fieldIds)
    {
        var map = new MapReader(ctx, node, "ui.screens." + name, "title", "description", "hidden", "blocks", "buttons", "card", "actions", "flow");
        var title = map.String("title");
        var description = map.String("description", allowEmpty: true);
        var hidden = map.Bool("hidden", false);
        if (hidden && !HideableScreens.Contains(name))
        {
            ctx.Error(PageParseCodes.CannotHideScreen,
                $"The '{name}' screen cannot be hidden. Only {string.Join(", ", HideableScreens)} can.", map.Get("hidden")!);
            hidden = false;
        }

        IReadOnlyList<BlockSpec>? blocks = null;
        var blocksNode = map.Seq("blocks");
        var scope = new BlockScope(name, fieldIds);
        if (blocksNode is not null)
        {
            blocks = ReadBlocks(ctx, blocksNode, scope, 1, false);
            foreach (var required in RequiredParts.GetValueOrDefault(name, []))
            {
                if (!scope.Parts.TryGetValue(required, out var found))
                {
                    ctx.Error(PageParseCodes.RequiredPartMissing, $"The '{name}' screen needs the '{required}' part in its blocks.", blocksNode);
                }
                else if (!string.IsNullOrEmpty(found.Block.When))
                {
                    ctx.Error(PageParseCodes.RequiredPartMissing, $"The required part '{required}' of the '{name}' screen cannot have a 'when' condition.", found.Node);
                }
            }
        }

        var buttons = ReadButtons(ctx, map.Seq("buttons"), name);
        var flow = ReadFlow(ctx, map, name);
        var rules = ReadRules(ctx, map.Seq("actions"), scope);
        WarnButtonsWithoutRule(ctx, scope, rules);
        return ctx.At(new ScreenSpec(name, title, description, hidden, blocks, buttons) { Card = map.Get("card") is null ? null : map.Bool("card", false), Rules = rules, Flow = flow }, node);
    }

    private static List<BlockSpec> ReadBlocks(ParseContext ctx, YamlSequenceNode seq, BlockScope scope, int depth, bool inColumns)
    {
        var result = new List<BlockSpec>();
        foreach (var item in seq.Children)
        {
            if (ReadBlock(ctx, item, scope, depth, inColumns) is { } block)
            {
                result.Add(block);
            }
        }

        return result;
    }

    private static BlockSpec? ReadBlock(ParseContext ctx, YamlNode item, BlockScope scope, int depth, bool inColumns)
    {
        if (!AsMap(ctx, item, "blocks", out var node))
        {
            return null;
        }

        var present = node.Children.Keys.OfType<YamlScalarNode>().Select(k => k.Value ?? "").Where(BlockKindKeys.Contains).ToList();
        if (present.Count != 1)
        {
            // Reports misspelled keys with a suggestion.
            _ = new MapReader(ctx, node, "blocks[]", [.. BlockKindKeys, "style", "when", "height", "align", "url", "blocks", "id", "appearance", "kind", "title", "marker"]);
            if (present.Count == 0)
            {
                ctx.Error(ParseCodes.MissingField, $"A block needs one of these keys: {string.Join(", ", BlockKindKeys)}.", node);
            }
            else
            {
                ctx.Error(ParseCodes.WrongType, $"A block has exactly one of these keys: {string.Join(", ", BlockKindKeys)}. Found: {string.Join(", ", present)}.", node);
            }

            return null;
        }

        return present[0] switch
        {
            "text" => ReadTextBlock(ctx, node, scope),
            "field" => ReadFieldBlock(ctx, node, scope),
            "action" => ReadActionBlock(ctx, node, scope),
            "image" => ReadImageBlock(ctx, node, scope),
            "link" => ReadLinkBlock(ctx, node, scope),
            "group" => ReadGroupBlock(ctx, node, scope, depth, inColumns),
            "columns" => ReadColumnsBlock(ctx, node, scope, depth, inColumns),
            "spacer" => ReadSpacerBlock(ctx, node, scope),
            "button" => ReadButtonBlock(ctx, node, scope),
            "divider" => ReadDividerBlock(ctx, node, scope),
            "callout" => ReadCalloutBlock(ctx, node, scope),
            "list" => ReadListBlock(ctx, node, scope),
            _ => ReadPartBlock(ctx, node, scope),
        };
    }

    private static BlockSpec? ReadTextBlock(ParseContext ctx, YamlMappingNode node, BlockScope scope)
    {
        var map = new MapReader(ctx, node, "blocks[]", "text", "style", "when", "id", "appearance");
        var text = map.String("text", required: true);
        var style = ReadChoice(ctx, map, "style", TextStyles, "body");
        var when = ReadPageCondition(ctx, map, "when");
        var (id, appearance) = ReadBlockCommon(ctx, map, scope, BlockKind.Text);
        return text is null ? null : new BlockSpec(BlockKind.Text) { Text = text, Style = style, When = when, Id = id, Appearance = appearance };
    }

    private static BlockSpec? ReadFieldBlock(ParseContext ctx, YamlMappingNode node, BlockScope scope)
    {
        var map = new MapReader(ctx, node, "blocks[]", "field", "id", "appearance");
        if (!CheckInputsAllowed(ctx, scope, "field", node))
        {
            return null;
        }

        if (map.Get("field") is not { } value || ReadFieldCore(ctx, value, scope.FieldIds, true, out var appearance) is not { } field)
        {
            return null;
        }

        if (map.Get("appearance") is { } stray)
        {
            ctx.Error(AppearanceParseCodes.InapplicableKey, "For a field block the 'appearance' map is written inside the field map (next to 'when'), not next to 'field'.", stray);
        }

        var (id, _) = ReadBlockCommon(ctx, map, scope, BlockKind.Field);
        scope.Fields.Add(field);
        return new BlockSpec(BlockKind.Field) { Field = field, Id = id, Appearance = appearance };
    }

    private static BlockSpec? ReadActionBlock(ParseContext ctx, YamlMappingNode node, BlockScope scope)
    {
        var map = new MapReader(ctx, node, "blocks[]", "action", "id", "appearance");
        if (!CheckInputsAllowed(ctx, scope, "action", node))
        {
            return null;
        }

        if (map.Get("action") is not { } value || ReadPageAction(ctx, value) is not { } action)
        {
            return null;
        }

        scope.Actions.Add(action);
        var (id, _) = ReadBlockCommon(ctx, map, scope, BlockKind.Action);
        return new BlockSpec(BlockKind.Action) { Action = action, Id = id };
    }

    private static bool CheckInputsAllowed(ParseContext ctx, BlockScope scope, string kind, YamlNode node)
    {
        var allowed = kind is "field" or "button" ? FieldScreens : InputScreens;
        if (scope.Screen is null || allowed.Contains(scope.Screen))
        {
            return true;
        }

        var why = scope.Screen == "progress" ? " (setup is running and nobody can type there; show text, images or links instead)" : "";
        ctx.Error(PageParseCodes.FieldNotAllowedHere,
            $"A {kind} block is not allowed on the '{scope.Screen}' screen{why}. {(kind == "field" ? "Fields" : kind == "button" ? "Buttons" : "Actions")} fit only on {string.Join(", ", allowed)} and custom pages.", node);
        return false;
    }

    private static BlockSpec? ReadImageBlock(ParseContext ctx, YamlMappingNode node, BlockScope scope)
    {
        var map = new MapReader(ctx, node, "blocks[]", "image", "height", "align", "when", "id", "appearance");
        var (id, appearance) = ReadBlockCommon(ctx, map, scope, BlockKind.Image);
        var path = map.String("image", required: true);
        var align = ReadChoice(ctx, map, "align", ImageAlignments, "start");
        var when = ReadPageCondition(ctx, map, "when");
        int? height = null;
        if (map.Get("height") is { } heightNode)
        {
            height = map.Int("height", 0);
            if (height is < 16 or > 400)
            {
                ctx.Error(ParseCodes.WrongType, $"'blocks[].height' must be between 16 and 400, not {height}.", heightNode);
                height = null;
            }
        }

        if (path is null)
        {
            return null;
        }

        if (!Installo.Core.Build.ImageFiles.IsSupported(path))
        {
            ctx.Error(PageParseCodes.InvalidBlockResource, $"The image '{path}' must be one of these types: {Installo.Core.Build.ImageFiles.SupportedTypes}.", map.Get("image")!);
        }
        else if (ctx.File.Length > 0)
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(ctx.File)) ?? "";
            var full = Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(directory, path));
            if (!File.Exists(full))
            {
                ctx.Error(PageParseCodes.InvalidBlockResource, $"The image '{path}' was not found (looked for '{full}'). Paths are relative to the YAML file.", map.Get("image")!);
            }
        }

        return new BlockSpec(BlockKind.Image) { Image = path, Height = height, Align = appearance?.Align ?? align, When = when, Id = id, Appearance = appearance };
    }

    private static BlockSpec? ReadLinkBlock(ParseContext ctx, YamlMappingNode node, BlockScope scope)
    {
        var map = new MapReader(ctx, node, "blocks[]", "link", "url", "when", "id", "appearance");
        var text = map.String("link", required: true);
        var url = map.String("url", required: true);
        var when = ReadPageCondition(ctx, map, "when");
        var (id, appearance) = ReadBlockCommon(ctx, map, scope, BlockKind.Link);
        if (url is not null && !(url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Host.Length > 0))
        {
            ctx.Error(PageParseCodes.InvalidBlockResource, $"The link address '{url}' must be a valid https:// address.", map.Get("url")!);
        }

        return text is null || url is null ? null : new BlockSpec(BlockKind.Link) { Text = text, Url = url, When = when, Id = id, Appearance = appearance };
    }

    private static BlockSpec? ReadGroupBlock(ParseContext ctx, YamlMappingNode node, BlockScope scope, int depth, bool inColumns)
    {
        var map = new MapReader(ctx, node, "blocks[]", "group", "blocks", "when", "id", "appearance");
        var (id, appearance) = ReadBlockCommon(ctx, map, scope, BlockKind.Group);
        var heading = map.String("group", allowEmpty: true) ?? "";
        var when = ReadPageCondition(ctx, map, "when");
        var inner = map.Seq("blocks");
        if (inner is null)
        {
            if (map.Get("blocks") is null)
            {
                map.Missing("blocks");
            }

            return null;
        }

        if (depth + 1 > MaxBlockDepth)
        {
            ctx.Error(PageParseCodes.InvalidBlockNesting, $"Blocks are nested too deeply (at most {MaxBlockDepth} levels of group and columns).", node);
            return null;
        }

        var children = ReadBlocks(ctx, inner, scope, depth + 1, inColumns);
        return new BlockSpec(BlockKind.Group) { Text = heading, When = when, Blocks = children, Id = id, Appearance = appearance };
    }

    private static BlockSpec? ReadColumnsBlock(ParseContext ctx, YamlMappingNode node, BlockScope scope, int depth, bool inColumns)
    {
        var map = new MapReader(ctx, node, "blocks[]", "columns", "when", "id", "appearance");
        var (id, appearance) = ReadBlockCommon(ctx, map, scope, BlockKind.Columns);
        var when = ReadPageCondition(ctx, map, "when");
        var list = map.Seq("columns");
        if (list is null)
        {
            return null;
        }

        if (inColumns)
        {
            ctx.Error(PageParseCodes.InvalidBlockNesting, "'columns' cannot be nested inside another 'columns'.", node);
            return null;
        }

        if (depth + 1 > MaxBlockDepth)
        {
            ctx.Error(PageParseCodes.InvalidBlockNesting, $"Blocks are nested too deeply (at most {MaxBlockDepth} levels of group and columns).", node);
            return null;
        }

        if (list.Children.Count is < 2 or > 3)
        {
            ctx.Error(PageParseCodes.InvalidBlockNesting, $"'columns' needs 2 or 3 columns, not {list.Children.Count}.", list);
            return null;
        }

        var columns = new List<IReadOnlyList<BlockSpec>>();
        foreach (var column in list.Children)
        {
            if (column is not YamlSequenceNode columnSeq)
            {
                ctx.Error(ParseCodes.WrongType, "Each column must be a list of blocks.", column);
                continue;
            }

            columns.Add(ReadBlocks(ctx, columnSeq, scope, depth + 1, true));
        }

        return new BlockSpec(BlockKind.Columns) { When = when, Columns = columns, Id = id, Appearance = appearance };
    }

    private static BlockSpec? ReadSpacerBlock(ParseContext ctx, YamlMappingNode node, BlockScope scope)
    {
        var map = new MapReader(ctx, node, "blocks[]", "spacer", "id", "appearance");
        var (id, appearance) = ReadBlockCommon(ctx, map, scope, BlockKind.Spacer);
        var size = ReadChoice(ctx, map, "spacer", SpacerSizes, "medium");
        return new BlockSpec(BlockKind.Spacer) { Size = size, Id = id, Appearance = appearance };
    }

    private static BlockSpec? ReadPartBlock(ParseContext ctx, YamlMappingNode node, BlockScope scope)
    {
        var map = new MapReader(ctx, node, "blocks[]", "part", "when", "id", "appearance");
        var name = map.String("part", required: true);
        var when = ReadPageCondition(ctx, map, "when");
        if (name is null)
        {
            return null;
        }

        if (!PartScreens.TryGetValue(name, out var home))
        {
            ctx.Error(ParseCodes.InvalidEnum, $"Unknown part '{name}'. Valid values: {string.Join(", ", PartScreens.Keys)}.", map.Get("part")!);
            return null;
        }

        if (scope.Screen is null)
        {
            ctx.Error(PageParseCodes.InvalidPart, $"The part '{name}' is only for the '{home}' screen and cannot be used on a custom page.", map.Get("part")!);
            return null;
        }

        if (home != scope.Screen && !(ExtraPartScreens.TryGetValue(name, out var also) && also == scope.Screen))
        {
            ctx.Error(PageParseCodes.InvalidPart, $"The part '{name}' belongs to the '{home}' screen and cannot be used on '{scope.Screen}'.", map.Get("part")!);
            return null;
        }

        var (id, appearance) = ReadBlockCommon(ctx, map, scope, BlockKind.Part, name);
        var block = new BlockSpec(BlockKind.Part) { Part = name, When = when, Id = id, Appearance = appearance };
        if (!scope.Parts.TryAdd(name, (block, node)))
        {
            ctx.Error(PageParseCodes.InvalidPart, $"The part '{name}' is used more than once on the '{scope.Screen}' screen.", map.Get("part")!);
            return null;
        }

        return block;
    }

    /// <summary>Reads the <c>id</c> and the <c>appearance</c> that every block may carry.</summary>
    private static (string? Id, BlockAppearance? Appearance) ReadBlockCommon(ParseContext ctx, MapReader map, BlockScope scope, BlockKind kind, string? part = null) =>
        (ReadBlockId(ctx, map, scope, kind), ReadAppearance(ctx, map.Get("appearance"), kind, part));

    private static BlockSpec? ReadButtonBlock(ParseContext ctx, YamlMappingNode node, BlockScope scope)
    {
        var map = new MapReader(ctx, node, "blocks[]", "button", "style", "when", "id", "appearance");
        if (!CheckInputsAllowed(ctx, scope, "button", node))
        {
            return null;
        }

        var text = map.String("button", required: true);
        var style = ReadChoice(ctx, map, "style", ButtonStyles, "default");
        var when = ReadPageCondition(ctx, map, "when");
        if (map.Get("id") is null)
        {
            ctx.Error(AppearanceParseCodes.ButtonNeedsId, "A button needs an 'id': the click rule that says what it does names it as its 'target'.", node);
        }

        var (id, appearance) = ReadBlockCommon(ctx, map, scope, BlockKind.Button);
        if (text is null || id is null)
        {
            return null;
        }

        scope.ButtonNodes[id] = node;
        return new BlockSpec(BlockKind.Button) { Text = text, Style = style, When = when, Id = id, Appearance = appearance };
    }

    private static BlockSpec? ReadDividerBlock(ParseContext ctx, YamlMappingNode node, BlockScope scope)
    {
        var map = new MapReader(ctx, node, "blocks[]", "divider", "when", "id", "appearance");
        if (map.Bool("divider", true) == false)
        {
            ctx.Error(AppearanceParseCodes.InvalidBlockContent, "'divider' is written as 'divider: true' (leave the block out for no line).", map.Get("divider")!);
            return null;
        }

        var when = ReadPageCondition(ctx, map, "when");
        var (id, appearance) = ReadBlockCommon(ctx, map, scope, BlockKind.Divider);
        return new BlockSpec(BlockKind.Divider) { When = when, Id = id, Appearance = appearance };
    }

    private static BlockSpec? ReadCalloutBlock(ParseContext ctx, YamlMappingNode node, BlockScope scope)
    {
        var map = new MapReader(ctx, node, "blocks[]", "callout", "kind", "title", "when", "id", "appearance");
        var text = map.String("callout", required: true);
        var kind = ReadChoice(ctx, map, "kind", CalloutKinds, "info");
        var title = map.String("title");
        var when = ReadPageCondition(ctx, map, "when");
        var (id, appearance) = ReadBlockCommon(ctx, map, scope, BlockKind.Callout);
        return text is null ? null : new BlockSpec(BlockKind.Callout) { Text = text, CalloutKind = kind, Title = title, When = when, Id = id, Appearance = appearance };
    }

    private static BlockSpec? ReadListBlock(ParseContext ctx, YamlMappingNode node, BlockScope scope)
    {
        var map = new MapReader(ctx, node, "blocks[]", "list", "marker", "when", "id", "appearance");
        var marker = ReadChoice(ctx, map, "marker", ListMarkers, "bullet");
        var when = ReadPageCondition(ctx, map, "when");
        var (id, appearance) = ReadBlockCommon(ctx, map, scope, BlockKind.List);
        var seq = map.Seq("list");
        if (seq is null)
        {
            if (map.Get("list") is null)
            {
                map.Missing("list");
            }

            return null;
        }

        var items = new List<string>();
        foreach (var item in seq.Children)
        {
            if (item is YamlScalarNode { Value: { Length: > 0 } text })
            {
                items.Add(text);
            }
            else
            {
                ctx.Error(AppearanceParseCodes.InvalidBlockContent, "Each item of 'list' must be a non-empty text.", item);
            }
        }

        if (seq.Children.Count == 0)
        {
            ctx.Error(AppearanceParseCodes.InvalidBlockContent, "A 'list' needs at least one item.", seq);
        }

        return items.Count == 0 ? null : new BlockSpec(BlockKind.List) { Items = items, Marker = marker, When = when, Id = id, Appearance = appearance };
    }

    private static string ReadChoice(ParseContext ctx, MapReader map, string key, string[] allowed, string defaultValue)
    {
        var text = map.String(key);
        if (text is null)
        {
            return defaultValue;
        }

        if (allowed.Contains(text, StringComparer.Ordinal))
        {
            return text;
        }

        ctx.Error(ParseCodes.InvalidEnum, $"Invalid value '{text}' for '{map.Path}.{key}'. Valid values: {string.Join(", ", allowed)}.", map.Get(key)!);
        return defaultValue;
    }
}
