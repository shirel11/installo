using System.Text.RegularExpressions;
using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

// Reader for the 'actions' rules of a screen or a page with blocks, and for the block 'id'. The rules are listed in docs/ui-blocks.md ("Actions").
public static partial class ProjectParser
{
    private static readonly string[] RuleTriggers = ["enter", "next", "change", "click"];

    private static readonly string[] RuleKinds = ["open", "run", "goto", "copy", "set", "message"];

    private static readonly string[] RuleKeys = ["on", "target", "when", .. RuleKinds, "args", "wait", "value", "title", "kind"];

    private static readonly Regex BlockIdFormat = new(ScreenActionRules.IdPattern, RegexOptions.CultureInvariant);

    // Block kinds a click rule can target. The kinds that have an id and can be clicked are listed here, so a new one is one entry.
    private static readonly BlockKind[] ClickableKinds = [BlockKind.Link, BlockKind.Button];

    private static readonly string[] FlowNames = ["both", "install", "upgrade"];

    /// <summary>Reads <c>flow</c> of a custom page (<paramref name="screen"/> null) or of a standard screen, and rejects it on a screen that has no flows.</summary>
    private static ScreenFlow ReadFlow(ParseContext ctx, MapReader map, string? screen)
    {
        if (map.Get("flow") is not { } node)
        {
            return ScreenFlow.Both;
        }

        if (screen is not null && !ScreenActionRules.FlowScreens.Contains(screen))
        {
            ctx.Error(ActionParseCodes.FlowNotAllowedHere,
                $"The '{screen}' screen takes no 'flow': it is shown in every setup. Only {string.Join(", ", ScreenActionRules.FlowScreens)} and custom pages can be limited to a new install or an upgrade.", node);
            return ScreenFlow.Both;
        }

        return ReadChoice(ctx, map, "flow", FlowNames, "both") switch
        {
            "install" => ScreenFlow.Install,
            "upgrade" => ScreenFlow.Upgrade,
            _ => ScreenFlow.Both,
        };
    }

    /// <summary>Reads the optional <c>id</c> of a block: its format and that it is unique on the screen. Returns null (and reports) when it is not valid.</summary>
    private static string? ReadBlockId(ParseContext ctx, MapReader map, BlockScope scope, BlockKind kind)
    {
        var id = map.String("id");
        if (id is null)
        {
            return null;
        }

        if (!BlockIdFormat.IsMatch(id))
        {
            ctx.Error(ActionParseCodes.InvalidBlockId,
                $"Block id '{id}' is not valid. Use lower case letters, digits, '_' and '-' (at most {ScreenActionRules.MaxIdLength} characters).", map.Get("id")!);
            return null;
        }

        if (!scope.BlockIds.TryAdd(id, kind))
        {
            ctx.Error(ActionParseCodes.DuplicateBlockId, $"Block id '{id}' is used more than once on this screen.", map.Get("id")!);
            return null;
        }

        return id;
    }

    /// <summary>
    /// Reads <c>actions</c> of a standard screen or of a custom page written with blocks. <paramref name="scope"/> holds the fields and block ids read
    /// from the same screen, which <c>change</c> and <c>click</c> rules name as their target.
    /// </summary>
    private static IReadOnlyList<ScreenActionSpec>? ReadRules(ParseContext ctx, YamlSequenceNode? seq, BlockScope scope)
    {
        if (seq is null)
        {
            return null;
        }

        if (scope.Screen is { } screen && !ScreenActionRules.Screens.Contains(screen))
        {
            var why = screen == "progress" ? "setup is running and nobody can click there" : "it is a list of features; put the rules on the welcome, folder or ready screen";
            ctx.Error(ActionParseCodes.ActionNotAllowedHere, $"The '{screen}' screen takes no 'actions' ({why}).", seq);
            return null;
        }

        var rules = new List<ScreenActionSpec>();
        foreach (var item in seq.Children)
        {
            if (AsMap(ctx, item, "actions", out var node) && ReadRule(ctx, node, scope) is { } rule)
            {
                rules.Add(rule);
            }
        }

        return rules.Count == 0 ? null : rules;
    }

    private static ScreenActionSpec? ReadRule(ParseContext ctx, YamlMappingNode node, BlockScope scope)
    {
        var map = new MapReader(ctx, node, "actions[]", RuleKeys);
        var ok = true;
        var on = map.String("on");
        ActionTrigger trigger = default;
        if (on is null)
        {
            ctx.Error(ActionParseCodes.UnknownTrigger,
                $"A rule needs 'on': {string.Join(", ", RuleTriggers)}.{(scope.Screen is null ? " (The old test buttons of a page are 'action' blocks inside 'blocks'.)" : "")}", node);
            ok = false;
        }
        else if (!MapReader.Enum(on, out trigger) || !RuleTriggers.Contains(on, StringComparer.Ordinal))
        {
            var hint = EditDistance.Closest(on, RuleTriggers);
            ctx.Error(ActionParseCodes.UnknownTrigger,
                $"Unknown trigger '{on}'.{(hint is null ? "" : $" Did you mean '{hint}'?")} Valid: {string.Join(", ", RuleTriggers)}.", map.Get("on")!);
            ok = false;
        }

        var target = map.String("target");
        if (ok)
        {
            ok = CheckRuleTrigger(ctx, map, scope, trigger, target);
        }

        var when = ReadPageCondition(ctx, map, "when");
        var kinds = RuleKinds.Where(k => map.Get(k) is not null).ToList();
        ButtonActionSpec? action = null;
        if (kinds.Count != 1)
        {
            ctx.Error(ActionParseCodes.InvalidRuleAction,
                kinds.Count == 0 ? $"A rule needs one action: {string.Join(", ", RuleKinds)}." : $"A rule has more than one action ({string.Join(", ", kinds)}). Use one per rule.", node);
        }
        else
        {
            action = ReadActionKind(ctx, map, kinds[0], new RuleSite(scope.Screen));
        }

        return !ok || action is null ? null : ctx.At(new ScreenActionSpec(trigger, action) { Target = target, When = when }, node);
    }

    /// <summary>Warns about every <c>button</c> block of the screen that no <c>on: click</c> rule targets: clicking it would do nothing.</summary>
    private static void WarnButtonsWithoutRule(ParseContext ctx, BlockScope scope, IReadOnlyList<ScreenActionSpec>? rules)
    {
        foreach (var (id, node) in scope.ButtonNodes)
        {
            if (rules?.Any(r => r.Trigger == ActionTrigger.Click && r.Target == id) != true)
            {
                ctx.Warning(AppearanceParseCodes.ButtonWithoutRule, $"The button '{id}' has no rule: add an 'actions' item with 'on: click' and 'target: {id}', or clicking it does nothing.", node);
            }
        }
    }

    // Which trigger a screen offers, and that the target of change and click exists on the screen and is the right kind of element.
    private static bool CheckRuleTrigger(ParseContext ctx, MapReader map, BlockScope scope, ActionTrigger trigger, string? target)
    {
        var onNode = map.Get("on")!;
        if (trigger == ActionTrigger.Next && scope.Screen is { } screen && ScreenActionRules.NoNextScreens.Contains(screen))
        {
            ctx.Error(ActionParseCodes.ActionNotAllowedHere,
                $"'on: next' is not valid on the '{screen}' screen: it has Repair and Remove instead of Next. Use 'enter' or a 'click' on a link.", onNode);
            return false;
        }

        if (trigger is ActionTrigger.Enter or ActionTrigger.Next)
        {
            if (map.Get("target") is { } stray)
            {
                ctx.Error(ActionParseCodes.InvalidRuleTarget, $"'target' is not allowed with 'on: {map.String("on")}'. It names a field (change) or a button or link (click).", stray);
                return false;
            }

            return true;
        }

        var isChange = trigger == ActionTrigger.Change;
        if (target is null)
        {
            ctx.Error(ActionParseCodes.InvalidRuleTarget,
                isChange ? "'on: change' needs a 'target': the id of a field on this screen." : "'on: click' needs a 'target': the id of a button or link on this screen.", map.Node);
            return false;
        }

        var targetNode = map.Get("target")!;
        var fields = scope.Fields.Select(f => f.Id).ToList();
        var clickable = scope.BlockIds.Where(b => ClickableKinds.Contains(b.Value)).Select(b => b.Key).ToList();
        var candidates = isChange ? fields : clickable;
        if (candidates.Contains(target, StringComparer.Ordinal))
        {
            return true;
        }

        var hint = EditDistance.Closest(target, candidates);
        string problem;
        if (isChange && scope.BlockIds.ContainsKey(target))
        {
            problem = $"'{target}' is a {scope.BlockIds[target].ToString().ToLowerInvariant()} block, not a field. 'on: change' names a field id.";
        }
        else if (!isChange && fields.Contains(target, StringComparer.Ordinal))
        {
            problem = $"'{target}' is a field, not a button or link. 'on: click' names the id of a button or link; use 'on: change' for a field.";
        }
        else if (!isChange && scope.BlockIds.ContainsKey(target))
        {
            problem = $"'{target}' is a {scope.BlockIds[target].ToString().ToLowerInvariant()} block, which cannot be clicked. 'on: click' names the id of a button or link.";
        }
        else
        {
            problem = $"There is no {(isChange ? "field" : "button or link with an id")} '{target}' on this screen.{(hint is null ? "" : $" Did you mean '{hint}'?")}";
            if (candidates.Count == 0)
            {
                problem += isChange ? " The screen has no field." : " Add a button block, or give the link an 'id'.";
            }
        }

        ctx.Error(ActionParseCodes.InvalidRuleTarget, problem, targetNode);
        return false;
    }
}
