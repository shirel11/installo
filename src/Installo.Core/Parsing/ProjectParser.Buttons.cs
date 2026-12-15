using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

// Reader for the footer 'buttons' of custom pages and standard screens. The rules are listed in docs/ui-blocks.md ("Buttons").
public static partial class ProjectParser
{
    private static readonly string[] ButtonKeys = ["button", "id", "text", "hidden", "action", "side", "style", "when"];

    private static readonly string[] ButtonActionKeys = ["open", "run", "goto", "copy", "args", "wait"];

    private static readonly System.Text.RegularExpressions.Regex ButtonId = new("^[a-z0-9_-]{1,32}$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    private static readonly string[] ButtonSides = ["start", "end"];

    private static readonly string[] ButtonStyles = ["default", "primary", "link"];

    /// <summary>Reads <c>buttons</c> of a page (<paramref name="screen"/> null) or of a standard screen.</summary>
    private static IReadOnlyList<ButtonSpec>? ReadButtons(ParseContext ctx, YamlSequenceNode? seq, string? screen)
    {
        if (seq is null)
        {
            return null;
        }

        var result = new List<ButtonSpec>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in seq.Children)
        {
            if (!AsMap(ctx, item, "buttons", out var node))
            {
                continue;
            }

            var map = new MapReader(ctx, node, "buttons[]", ButtonKeys);
            if (map.Get("button") is not null && map.Get("id") is not null)
            {
                // Say exactly this and nothing else: reading either half would add errors about the other half.
                ctx.Error(ButtonParseCodes.InvalidButton, "A button is either a standard button ('button') or a custom button ('id'), not both.", node);
                continue;
            }

            var button = map.Get("button") is null ? null : ReadStandardButton(ctx, map, screen);
            var custom = map.Get("id") is null ? null : ReadCustomButton(ctx, map, screen);
            if (map.Get("button") is null && map.Get("id") is null)
            {
                ctx.Error(ButtonParseCodes.InvalidButton, "A button needs 'button' (back, next or cancel) or 'id' (a custom button).", node);
                continue;
            }

            var spec = button ?? custom;
            if (spec is null)
            {
                continue;
            }

            var key = spec.Standard ?? "id:" + spec.Id;
            if (!seen.Add(key))
            {
                ctx.Error(ButtonParseCodes.DuplicateButton,
                    spec.Standard is null ? $"The custom button '{spec.Id}' is listed more than once." : $"The standard button '{spec.Standard}' is listed more than once.", node);
                continue;
            }

            result.Add(spec);
        }

        // An empty list is the same as no list: the default set and order.
        return result.Count == 0 ? null : result;
    }

    private static ButtonSpec? ReadStandardButton(ParseContext ctx, MapReader map, string? screen)
    {
        var name = map.String("button", required: true);
        if (name is null)
        {
            return null;
        }

        if (!ButtonRules.StandardNames.Contains(name))
        {
            ctx.Error(ButtonParseCodes.InvalidButton,
                $"Unknown standard button '{name}'. Valid values: {string.Join(", ", ButtonRules.StandardNames)}.", map.Get("button")!);
            return null;
        }

        foreach (var key in new[] { "action", "side", "style", "when" })
        {
            if (map.Get(key) is { } stray)
            {
                ctx.Error(ButtonParseCodes.InvalidButton, $"'{key}' is only for custom buttons ('id'), not for the standard button '{name}'.", stray);
            }
        }

        var hidden = map.Bool("hidden", false);
        if (hidden && name == "next")
        {
            ctx.Error(ButtonParseCodes.ButtonNotAvailable,
                $"The 'next' button of {(screen is null ? "a page" : $"the '{screen}' screen")} cannot be hidden: it is the only way forward. Change its text instead.", map.Get("hidden")!);
            hidden = false;
        }

        var text = ReadButtonText(ctx, map, required: false);
        return new ButtonSpec { Standard = name, Text = text, Hidden = hidden };
    }

    private static ButtonSpec? ReadCustomButton(ParseContext ctx, MapReader map, string? screen)
    {
        var id = map.String("id", required: true);
        if (map.Get("hidden") is { } hiddenNode)
        {
            ctx.Error(ButtonParseCodes.InvalidButton, "'hidden' is only for standard buttons. Remove the custom button instead, or give it a 'when'.", hiddenNode);
        }

        if (id is not null && !ButtonId.IsMatch(id))
        {
            ctx.Error(ButtonParseCodes.InvalidButton,
                $"Button id '{id}' is not valid. Use lower case letters, digits, '_' and '-' (at most 32 characters).", map.Get("id")!);
            id = null;
        }

        var text = ReadButtonText(ctx, map, required: true);
        var side = ReadChoice(ctx, map, "side", ButtonSides, "end");
        var style = ReadChoice(ctx, map, "style", ButtonStyles, "default");
        var when = ReadPageCondition(ctx, map, "when");
        var action = ReadButtonAction(ctx, map, screen);
        return id is null || text is null || action is null
            ? null
            : new ButtonSpec { Id = id, Text = text, Action = action, Side = side, Style = style, When = when };
    }

    private static string? ReadButtonText(ParseContext ctx, MapReader map, bool required)
    {
        var text = map.String("text", required: required);
        if (text is not null && text.Length > ButtonRules.MaxTextLength)
        {
            ctx.Error(ButtonParseCodes.InvalidButton, $"The button text is {text.Length} characters; at most {ButtonRules.MaxTextLength} fit.", map.Get("text")!);
            return null;
        }

        return text;
    }

    private static ButtonActionSpec? ReadButtonAction(ParseContext ctx, MapReader map, string? screen)
    {
        if (map.Get("action") is not { } actionNode)
        {
            ctx.Error(ButtonParseCodes.UnknownButtonAction, "A custom button needs an 'action': open, run, goto or copy.", map.Node);
            return null;
        }

        if (actionNode is not YamlMappingNode actionMap)
        {
            ctx.Error(ButtonParseCodes.UnknownButtonAction, "'action' must be a mapping with one of: open, run, goto, copy.", actionNode);
            return null;
        }

        var keys = actionMap.Children.Keys.OfType<YamlScalarNode>().Select(k => k.Value ?? "").ToList();
        var kinds = keys.Where(k => k is "open" or "run" or "goto" or "copy").ToList();
        foreach (var key in keys.Where(k => !ButtonActionKeys.Contains(k)))
        {
            var hint = EditDistance.Closest(key, ButtonActionKeys);
            ctx.Error(ButtonParseCodes.UnknownButtonAction,
                $"Unknown action '{key}'.{(hint is null ? "" : $" Did you mean '{hint}'?")} Valid: open, run, goto, copy (run also takes args and wait).", actionMap);
            return null;
        }

        if (kinds.Count != 1)
        {
            ctx.Error(ButtonParseCodes.UnknownButtonAction,
                kinds.Count == 0 ? "The action needs one of: open, run, goto, copy." : $"The action has more than one of open, run, goto, copy ({string.Join(", ", kinds)}). Use one.", actionMap);
            return null;
        }

        var reader = new MapReader(ctx, actionMap, "buttons[].action", ButtonActionKeys);
        var kind = kinds[0];
        var value = reader.String(kind, required: true);
        if (value is null)
        {
            return null;
        }

        if (kind != "run" && (reader.Get("args") is not null || reader.Get("wait") is not null))
        {
            ctx.Error(ButtonParseCodes.UnknownButtonAction, "'args' and 'wait' belong to the 'run' action only.", reader.Get("args") ?? reader.Get("wait")!);
            return null;
        }

        switch (kind)
        {
            case "open":
                if (!(value.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Host.Length > 0))
                {
                    ctx.Error(PageParseCodes.InvalidBlockResource, $"The address '{value}' must be a valid https:// address.", reader.Get("open")!);
                    return null;
                }

                return new ButtonActionSpec(ButtonActionKind.Open, value);
            case "run":
                if (string.IsNullOrWhiteSpace(value) || value.Any(char.IsControl))
                {
                    ctx.Error(ButtonParseCodes.InvalidButtonCommand, "The 'run' command is empty or has control characters.", reader.Get("run")!);
                    return null;
                }

                var args = reader.String("args", allowEmpty: true);
                if (args is not null && args.Any(c => c is '\r' or '\n' or '\0'))
                {
                    ctx.Error(ButtonParseCodes.InvalidButtonCommand, "'args' must be one line.", reader.Get("args")!);
                    return null;
                }

                return new ButtonActionSpec(ButtonActionKind.Run, value) { Args = args, Wait = reader.Bool("wait", false) };
            case "goto":
                ctx.ButtonGotos.Add((value, reader.Get("goto")!));
                return new ButtonActionSpec(ButtonActionKind.Goto, value);
            default:
                return new ButtonActionSpec(ButtonActionKind.Copy, value);
        }
    }

    /// <summary>Checks every <c>goto</c> target once pages and screens are known: a page id, or a standard screen before the install.</summary>
    private static void CheckButtonTargets(ParseContext ctx, IReadOnlyList<PageSpec> pages)
    {
        var pageIds = pages.Select(p => p.Id).ToList();
        var screens = ButtonRules.GotoScreens.ToList();
        foreach (var (target, node) in ctx.ButtonGotos)
        {
            if (pageIds.Contains(target, StringComparer.OrdinalIgnoreCase) || screens.Contains(target, StringComparer.Ordinal))
            {
                continue;
            }

            var hint = EditDistance.Closest(target, [.. pageIds, .. screens]);
            ctx.Error(ButtonParseCodes.UnknownButtonTarget,
                $"The 'goto' target '{target}' is not a page id or a standard screen ({string.Join(", ", screens)}).{(hint is null ? "" : $" Did you mean '{hint}'?")}", node);
        }
    }
}
