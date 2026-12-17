using System.Globalization;
using System.Text.RegularExpressions;
using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

// Reader for the optional 'pages' section (custom wizard pages).
public static partial class ProjectParser
{
    /// <summary>Built-in checks a page action can run.</summary>
    internal static readonly string[] PageActionNames = ["test-sql", "test-port", "test-http", "test-path"];

    // Public property name: upper case, digits and underscore, starts with a letter or underscore.
    private static readonly Regex PublicPropertyName = new("^[A-Z_][A-Z0-9_]{0,71}$", RegexOptions.CultureInvariant);

    private static readonly Regex PageIdentifier = new("^[A-Za-z_][A-Za-z0-9_]{0,71}$", RegexOptions.CultureInvariant);

    private static IReadOnlyList<PageSpec> ReadPages(ParseContext ctx, YamlSequenceNode? seq, ISet<string> fieldIds)
    {
        var pages = new List<PageSpec>();
        if (seq is null)
        {
            return pages;
        }

        var pageIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in seq.Children)
        {
            if (ReadPage(ctx, item, pageIds, fieldIds) is { } page)
            {
                pages.Add(page);
            }
        }

        return pages;
    }

    private static PageSpec? ReadPage(ParseContext ctx, YamlNode item, ISet<string> pageIds, ISet<string> fieldIds)
    {
        if (!AsMap(ctx, item, "pages", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "pages[]", "id", "title", "description", "when", "fields", "actions", "blocks", "buttons", "card", "flow");
        var id = map.String("id", required: true);
        var title = map.String("title", required: true);
        var when = ReadPageCondition(ctx, map, "when");
        var flow = ReadFlow(ctx, map, null);
        var valid = true;
        if (id is not null)
        {
            if (!PageIdentifier.IsMatch(id))
            {
                ctx.Error(PageParseCodes.InvalidPageId,
                    $"Page id '{id}' is not valid. Use letters, digits and '_', starting with a letter or '_' (at most 72 characters).", map.Get("id")!);
                valid = false;
            }
            else if (!pageIds.Add(id))
            {
                ctx.Error(PageParseCodes.DuplicatePageId, $"Page id '{id}' is used more than once.", map.Get("id")!);
                valid = false;
            }
        }

        var fields = new List<FieldSpec>();
        var fieldsNode = map.Seq("fields");
        var actionsNode = map.Seq("actions");
        var blocksNode = map.Seq("blocks");
        var buttons = ReadButtons(ctx, map.Seq("buttons"), null);
        if (blocksNode is not null)
        {
            if (fieldsNode is not null)
            {
                ctx.Error(PageParseCodes.FieldsAndBlocks,
                    $"Page '{id ?? "?"}' gives 'blocks' together with 'fields'. Use one of them: put the fields inside 'blocks' as field blocks (and the test buttons as action blocks).",
                    map.Get("blocks")!);
            }

            // 'actions' of a page with blocks holds rules (items with 'on'); an item that is an old test button (label, run) belongs in the blocks
            var oldButtons = actionsNode?.Children.OfType<YamlMappingNode>().Any(a => a.Children.Keys.OfType<YamlScalarNode>().All(k => k.Value != "on")
                && a.Children.Keys.OfType<YamlScalarNode>().Any(k => k.Value is "label" or "run")) == true;
            if (oldButtons)
            {
                ctx.Error(PageParseCodes.FieldsAndBlocks,
                    $"Page '{id ?? "?"}' gives 'blocks' together with test buttons in 'actions'. Put the test buttons inside 'blocks' as action blocks; 'actions' on a page with blocks holds rules (items with 'on').",
                    map.Get("blocks")!);
            }

            var scope = new BlockScope(null, fieldIds);
            var blocks = ReadBlocks(ctx, blocksNode, scope, 1, false);
            var rules = oldButtons ? null : ReadRules(ctx, actionsNode, scope);
            WarnButtonsWithoutRule(ctx, scope, rules);
            if (blocksNode.Children.Count == 0)
            {
                ctx.Error(PageParseCodes.EmptyPage, $"Page '{id ?? "?"}' needs at least one entry in 'blocks'.", blocksNode);
            }

            return id is null || title is null || !valid
                ? null
                : ctx.At(new PageSpec(id, title, map.String("description"), when, scope.Fields, scope.Actions, blocks, buttons) { Card = map.Get("card") is null ? null : map.Bool("card", true), Rules = rules, Flow = flow }, node);
        }

        if (fieldsNode is not null)
        {
            foreach (var fieldItem in fieldsNode.Children)
            {
                if (ReadField(ctx, fieldItem, fieldIds) is { } field)
                {
                    fields.Add(field);
                }
            }
        }

        if (fieldsNode is null || fieldsNode.Children.Count == 0)
        {
            ctx.Error(PageParseCodes.EmptyPage, $"Page '{id ?? "?"}' needs at least one entry in 'fields' (or a layout in 'blocks').", map.Get("fields") ?? node);
        }

        var actions = new List<PageActionSpec>();
        if (actionsNode is not null)
        {
            foreach (var actionItem in actionsNode.Children)
            {
                if (actionItem is YamlMappingNode ruleNode && ruleNode.Children.Keys.OfType<YamlScalarNode>().Any(k => k.Value == "on"))
                {
                    ctx.Error(ActionParseCodes.RuleOnFieldsPage,
                        $"Page '{id ?? "?"}' is written with 'fields', where 'actions' are the old test buttons. Rules (an item with 'on') need a page written with 'blocks': move the fields into 'blocks' as field blocks.", ruleNode);
                    continue;
                }

                if (ReadPageAction(ctx, actionItem) is { } action)
                {
                    actions.Add(action);
                }
            }
        }

        return id is null || title is null || !valid
            ? null
            : ctx.At(new PageSpec(id, title, map.String("description"), when, fields, actions, null, buttons) { Card = map.Get("card") is null ? null : map.Bool("card", true), Flow = flow }, node);
    }

    private static string? ReadPageCondition(ParseContext ctx, MapReader map, string key)
    {
        var text = map.String(key);
        if (text is not null && !IsWellFormedCondition(text, out var problem))
        {
            ctx.Error(PageParseCodes.InvalidCondition, $"Invalid condition '{text}' in '{map.Path}.{key}': {problem}.", map.Get(key)!);
        }
        else if (text is not null)
        {
            ctx.Conditions.Add((text, map.Get(key)!));
        }

        return text;
    }

    private static FieldSpec? ReadField(ParseContext ctx, YamlNode item, ISet<string> fieldIds) => ReadFieldCore(ctx, item, fieldIds, false, out _);

    /// <summary>Reads one field. In a <c>field</c> block (<paramref name="inBlock"/>) its map may also carry the <c>appearance</c> of the block.</summary>
    private static FieldSpec? ReadFieldCore(ParseContext ctx, YamlNode item, ISet<string> fieldIds, bool inBlock, out BlockAppearance? appearance)
    {
        appearance = null;
        if (!AsMap(ctx, item, "pages[].fields", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "pages[].fields[]", inBlock
            ? ["id", "label", "type", "default", "required", "when", "options", "pattern", "min", "max", "hint", "rows", "checks", "appearance"]
            : ["id", "label", "type", "default", "required", "when", "options", "pattern", "min", "max", "hint", "rows", "checks"]);
        appearance = ReadAppearance(ctx, map.Get("appearance"), BlockKind.Field);
        var id = map.String("id", required: true);
        var type = map.Enum("type", FieldType.Text);
        var label = map.String("label");
        var required = map.Bool("required", false);
        var when = ReadPageCondition(ctx, map, "when");
        var hint = map.String("hint");
        var pattern = map.String("pattern");
        var options = map.StringList("options");
        var valid = true;

        if (id is not null)
        {
            if (!PublicPropertyName.IsMatch(id))
            {
                ctx.Error(PageParseCodes.InvalidFieldId,
                    $"Field id '{id}' must be a public property name: upper case letters, digits and '_' (for example {SuggestPropertyName(id)}).",
                    map.Get("id")!);
                valid = false;
            }
            else if (!fieldIds.Add(id))
            {
                ctx.Error(PageParseCodes.DuplicateFieldId,
                    $"Field id '{id}' is used more than once. Every field is a property, so ids must be unique across all pages.", map.Get("id")!);
                valid = false;
            }
        }

        var defaultValue = map.String("default");
        if (type == FieldType.Checkbox && defaultValue is not null)
        {
            defaultValue = CheckboxDefault(ctx, defaultValue, map.Get("default")!);
        }

        int? min = map.Get("min") is null ? null : map.Int("min", 0);
        int? max = map.Get("max") is null ? null : map.Int("max", 0);

        if (type == FieldType.Choice)
        {
            ValidateChoice(ctx, map, options, defaultValue);
        }
        else if (options.Count > 0)
        {
            ctx.Warning(PageParseCodes.OptionIgnored, $"'options' is only used by type choice and is ignored for type {MapReader.Display(type)}.", map.Get("options")!);
        }

        if (type == FieldType.Number)
        {
            if (min is not null && max is not null && min > max)
            {
                ctx.Error(PageParseCodes.InvalidRange, $"'min' ({min}) is greater than 'max' ({max}).", map.Get("min")!);
            }
        }
        else if (min is not null || max is not null)
        {
            ctx.Warning(PageParseCodes.OptionIgnored, $"'min' and 'max' are only used by type number and are ignored for type {MapReader.Display(type)}.",
                map.Get("min") ?? map.Get("max")!);
        }

        CheckDefault(ctx, map, type, defaultValue, min, max);
        int? rows = null;
        if (map.Get("rows") is { } rowsNode)
        {
            if (type != FieldType.Multiline)
            {
                ctx.Warning(PageParseCodes.OptionIgnored, $"'rows' is only used by type multiline and is ignored for type {MapReader.Display(type)}.", rowsNode);
            }
            else if (rowsNode is YamlScalarNode { Value: { } rowsText } && int.TryParse(rowsText, NumberStyles.None, CultureInfo.InvariantCulture, out var rowCount) && rowCount is >= 2 and <= 8)
            {
                rows = rowCount;
            }
            else
            {
                ctx.Error(AppearanceParseCodes.InvalidRows, "'rows' must be a whole number from 2 to 8.", rowsNode);
            }
        }

        if (pattern is not null)
        {
            try
            {
                _ = new Regex(pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
            }
            catch (ArgumentException ex)
            {
                ctx.Error(PageParseCodes.InvalidPattern, $"'pattern' is not a valid regular expression: {ex.Message}", map.Get("pattern")!);
            }
        }

        if (type == FieldType.Password && !string.IsNullOrEmpty(defaultValue))
        {
            ctx.Warning(PageParseCodes.PasswordDefault,
                $"Password field '{id}' has a default value, which is ignored: it would be stored in the MSI in clear text. Remove it and pass the password on the command line or let the user type it.",
                map.Get("default")!);
        }

        return id is null || !valid
            ? null
            : new FieldSpec(id, label ?? id, type, defaultValue, required, when, type == FieldType.Choice ? options : null, pattern, min, max, hint) { Rows = rows, Checks = ReadChecks(ctx, map.Seq("checks"), false, null) };
    }

    private static string? CheckboxDefault(ParseContext ctx, string text, YamlNode node)
    {
        switch (text.Trim().ToLowerInvariant())
        {
            case "1" or "true" or "yes" or "on":
                return "1";
            case "" or "0" or "false" or "no" or "off":
                return null;
            default:
                ctx.Error(PageParseCodes.InvalidDefault, $"A checkbox default must be true or false, not '{text}'.", node);
                return null;
        }
    }

    private static void ValidateChoice(ParseContext ctx, MapReader map, IReadOnlyList<string> options, string? defaultValue)
    {
        if (options.Count == 0)
        {
            ctx.Error(PageParseCodes.InvalidChoice, "A choice field needs 'options' (a list of values).", map.Get("options") ?? map.Node);
            return;
        }

        if (options.Distinct(StringComparer.Ordinal).Count() != options.Count)
        {
            ctx.Error(PageParseCodes.InvalidChoice, "'options' contains the same value more than once.", map.Get("options")!);
        }

        if (options.Any(o => o.IndexOfAny(['|', '[', ']']) >= 0 || o.Length > 64))
        {
            ctx.Error(PageParseCodes.InvalidChoice, "An option value cannot contain '|', '[' or ']' and can have at most 64 characters.", map.Get("options")!);
        }

        if (defaultValue is not null && !options.Contains(defaultValue, StringComparer.Ordinal))
        {
            ctx.Error(PageParseCodes.InvalidChoice, $"The default '{defaultValue}' is not one of the options ({string.Join(", ", options)}).", map.Get("default")!);
        }
    }

    private static void CheckDefault(ParseContext ctx, MapReader map, FieldType type, string? value, int? min, int? max)
    {
        if (string.IsNullOrEmpty(value))
        {
            return;
        }

        var node = map.Get("default")!;
        switch (type)
        {
            case FieldType.Port:
                if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var port) || port is < 1 or > 65535)
                {
                    ctx.Error(PageParseCodes.InvalidDefault, $"The default '{value}' is not a port number (1 to 65535).", node);
                }

                break;
            case FieldType.Number:
                if (!long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number))
                {
                    ctx.Error(PageParseCodes.InvalidDefault, $"The default '{value}' is not a whole number.", node);
                }
                else if ((min is not null && number < min) || (max is not null && number > max))
                {
                    ctx.Error(PageParseCodes.InvalidDefault, $"The default {number} is outside the range {min?.ToString(CultureInfo.InvariantCulture) ?? "-"} to {max?.ToString(CultureInfo.InvariantCulture) ?? "-"}.", node);
                }

                break;
            default:
                break;
        }
    }

    private static PageActionSpec? ReadPageAction(ParseContext ctx, YamlNode item)
    {
        if (!AsMap(ctx, item, "pages[].actions", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "pages[].actions[]", "label", "run", "arguments");
        var label = map.String("label", required: true);
        var run = map.String("run", required: true);
        if (run is not null && !PageActionNames.Contains(run, StringComparer.Ordinal))
        {
            ctx.Error(PageParseCodes.UnknownAction, $"Unknown check '{run}'. Valid values: {string.Join(", ", PageActionNames)}.", map.Get("run")!);
            return null;
        }

        return label is null || run is null ? null : new PageActionSpec(label, run, map.String("arguments"));
    }

    private static string SuggestPropertyName(string id)
    {
        var upper = Regex.Replace(id.ToUpperInvariant(), "[^A-Z0-9_]", "_");
        return upper.Length == 0 || char.IsAsciiDigit(upper[0]) ? "_" + upper : upper;
    }

    /// <summary>
    /// Syntax check of an MSI condition (see <see cref="MsiCondition"/>): quotes, parentheses, operators and operands. The problem
    /// names the first error and its position. Windows Installer evaluates the text; this catches typos early.
    /// </summary>
    internal static bool IsWellFormedCondition(string text, out string problem)
    {
        problem = MsiCondition.Analyze(text).Problem ?? "";
        return problem.Length == 0;
    }
}
