using System.Text.RegularExpressions;
using Installo.Core.Build;
using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

// Reader for 'checks': validations on a field (pages[].fields[].checks) and at the top level (checks).
public static partial class ProjectParser
{
    private static readonly Regex CheckId = new("^[a-z0-9_-]{1,32}$", RegexOptions.CultureInvariant);

    /// <summary>The standard screens whose Next can run a top-level check.</summary>
    internal static readonly string[] CheckScreens = ["welcome", "license", "folder", "features", "ready"];

    private static readonly string[] CheckKindKeys =
        ["folderExists", "fileExists", "contains", "notContains", "empty", "writable", "freeSpaceMb", "matches", "equals", "notEquals", "portFree", "reachable", "script"];

    /// <summary>Longest pattern the installer UI matches (std::wregex recurses); the same limit as the field <c>pattern</c>.</summary>
    internal const int MaxCheckPatternLength = 512;

    private static IReadOnlyList<CheckSpec> ReadChecks(ParseContext ctx, YamlSequenceNode? seq, bool topLevel, IReadOnlyList<PageSpec>? pages)
    {
        if (seq is null)
        {
            return [];
        }

        var list = new List<CheckSpec>();
        foreach (var item in seq.Children)
        {
            if (ReadCheck(ctx, item, topLevel, pages) is { } check)
            {
                list.Add(check);
            }
        }

        return list;
    }

    private static CheckSpec? ReadCheck(ParseContext ctx, YamlNode item, bool topLevel, IReadOnlyList<PageSpec>? pages)
    {
        var where = topLevel ? "checks" : "pages[].fields[].checks";
        if (!AsMap(ctx, item, where, out var node))
        {
            return null;
        }

        string[] allowed = topLevel
            ? [.. CheckKindKeys, "id", "message", "when", "severity", "value", "on", "arguments"]
            : [.. CheckKindKeys, "id", "message", "when", "severity", "arguments"];
        var map = new MapReader(ctx, node, where + "[]", allowed);
        var ok = true;
        var message = map.String("message", required: true);
        ok &= message is not null;
        var severity = map.Enum("severity", CheckSeverity.Error);
        var arguments = map.String("arguments");
        var id = map.String("id");
        if (id is not null && (!CheckId.IsMatch(id) || !ctx.CheckIds.Add(id)))
        {
            ctx.Error(CheckCodes.InvalidId, CheckId.IsMatch(id)
                ? $"The check id '{id}' is used more than once."
                : $"The check id '{id}' is not valid. Use 1 to 32 lower case letters, digits, '_' or '-'.", map.Get("id")!);
            ok = false;
        }

        string? when = null;
        if (map.String("when") is { } condition)
        {
            if (IsWellFormedCondition(condition, out var problem))
            {
                when = condition;
                ctx.Conditions.Add((condition, map.Get("when")!));
            }
            else
            {
                ctx.Error(CheckCodes.InvalidCondition, $"Invalid condition '{condition}' in '{where}[].when': {problem}.", map.Get("when")!);
                ok = false;
            }
        }

        var present = CheckKindKeys.Where(k => map.Get(k) is not null && k != "arguments").ToList();
        if (present.Count != 1)
        {
            ctx.Error(CheckCodes.KindCount, present.Count == 0
                ? $"A check needs exactly one kind: {string.Join(", ", CheckKindKeys)}."
                : $"A check has more than one kind ({string.Join(", ", present)}). Give exactly one kind per check; write one check for each.", node);
            return null;
        }

        var key = present[0];
        var kind = key switch
        {
            "equals" => CheckKind.EqualTo,
            "notEquals" => CheckKind.NotEqualTo,
            _ => System.Enum.Parse<CheckKind>(key, ignoreCase: true),
        };

        string? value = null;
        string? on = null;
        if (topLevel)
        {
            value = map.String("value");
            if (value is null)
            {
                ctx.Error(CheckCodes.ValueKey, "A top-level check needs 'value': the text that is tested, for example \"[INSTALLDIR]\".", map.Get("value") ?? node);
                ok = false;
            }

            on = map.String("on");
            if (on is not null && !CheckScreens.Contains(on, StringComparer.OrdinalIgnoreCase) && pages?.Any(p => string.Equals(p.Id, on, StringComparison.OrdinalIgnoreCase)) != true)
            {
                ctx.Error(CheckCodes.InvalidOn,
                    $"'{on}' is not a screen or a page. Use one of {string.Join(", ", CheckScreens)}, or the id of a page.", map.Get("on")!);
                ok = false;
            }
        }

        if (arguments is not null && kind != CheckKind.Script)
        {
            ctx.Error(CheckCodes.InvalidArguments, "'arguments' is only used by the script kind.", map.Get("arguments")!);
            ok = false;
        }
        else if (arguments is not null && arguments.Any(char.IsControl))
        {
            ctx.Error(CheckCodes.InvalidArguments, "The 'arguments' of a check cannot contain a line break or another control character.", map.Get("arguments")!);
            ok = false;
        }

        var valueNode = map.Get(key)!;
        var expect = true;
        IReadOnlyList<string> paths = [];
        long number = 0;
        string? text = null;
        string? script = null;
        switch (kind)
        {
            case CheckKind.FolderExists or CheckKind.FileExists or CheckKind.Empty:
                expect = map.Bool(key, true);
                break;
            case CheckKind.Writable or CheckKind.PortFree or CheckKind.Reachable:
                if (map.Bool(key, true) is false)
                {
                    ctx.Error(CheckCodes.InvalidKindValue, $"'{key}' only accepts true. To require the opposite, use another kind.", valueNode);
                    ok = false;
                }

                break;
            case CheckKind.Contains or CheckKind.NotContains:
                paths = map.StringList(key);
                if (paths.Count == 0)
                {
                    ctx.Error(CheckCodes.InvalidPath,
                        $"'{key}' names no file or folder yet. Add at least one path inside the checked folder, for example bin\\Toolkit.exe or config\\*.json.", valueNode);
                    ok = false;
                }
                else if (paths.FirstOrDefault(p => !IsValidCheckPath(p)) is { } bad)
                {
                    ctx.Error(CheckCodes.InvalidPath,
                        $"'{bad}' in '{key}' is not a path inside the checked folder. Write only the part after the folder (for example bin\\Toolkit.exe or config\\*.json): no drive, no '..', and none of : \" < > | [ ].", valueNode);
                    ok = false;
                }

                break;
            case CheckKind.FreeSpaceMb:
                if (valueNode is not YamlScalarNode { Value: { } mb } || !long.TryParse(mb, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out number) || number < 1)
                {
                    ctx.Error(CheckCodes.InvalidKindValue, "'freeSpaceMb' needs a whole number of megabytes, 1 or more.", valueNode);
                    ok = false;
                }

                break;
            case CheckKind.Matches:
                text = map.String(key);
                if (text is null || text.Length > MaxCheckPatternLength)
                {
                    ctx.Error(CheckCodes.InvalidPattern, $"'matches' needs a regular expression of at most {MaxCheckPatternLength} characters.", valueNode);
                    ok = false;
                }
                else
                {
                    try
                    {
                        _ = new Regex(text, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
                    }
                    catch (ArgumentException ex)
                    {
                        ctx.Error(CheckCodes.InvalidPattern, $"'matches' is not a valid regular expression: {ex.Message}", valueNode);
                        ok = false;
                    }
                }

                break;
            case CheckKind.EqualTo or CheckKind.NotEqualTo:
                text = map.String(key, allowEmpty: true) ?? "";
                break;
            case CheckKind.Script:
                script = map.String(key);
                if (script is null || script.Any(char.IsControl) || !string.Equals(Path.GetExtension(script), ".ps1", StringComparison.OrdinalIgnoreCase))
                {
                    ctx.Error(CheckCodes.InvalidScript, "'script' needs a PowerShell file: write ${asset:Name} for a file declared under 'assets', or a path relative to the YAML file ending in .ps1.", valueNode);
                    ok = false;
                }

                break;
        }

        return ok
            ? ctx.At(new CheckSpec(kind, message!)
            {
                Id = id,
                Value = value,
                On = on,
                When = when,
                Severity = severity,
                Expect = expect,
                Paths = paths,
                Number = number,
                Text = text,
                Script = script,
                Arguments = arguments,
            }, item)
            : null;
    }

    private static bool IsValidCheckPath(string path) =>
        path.Length is > 0 and <= 260
        && !path.Any(char.IsControl)
        && path.IndexOfAny([':', '"', '<', '>', '|', '[', ']']) < 0
        && !path.StartsWith('\\') && !path.StartsWith('/')
        && !path.Split('\\', '/').Any(s => s is ".." or "");
}
