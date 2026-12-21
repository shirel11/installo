using System.Text.RegularExpressions;
using Installo.Core.Build;
using Installo.Core.Ids;
using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

// Reader for the optional 'customActions' section.
public static partial class ProjectParser
{
    /// <summary>Longest custom action id: leaves room for the generated "&lt;id&gt;_Data" property-setter action within the 72 character limit.</summary>
    internal const int MaxCustomActionIdLength = 60;

    private static readonly string[] CustomActionKindKeys = ["dll", "exe", "dotnet", "setProperty", "setDirectory"];

    private static readonly Regex ExportName = new("^[A-Za-z_][A-Za-z0-9_@?$]*$", RegexOptions.CultureInvariant);

    private static readonly Regex DotNetEntry = new(@"^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*){2,}$", RegexOptions.CultureInvariant);

    private static List<CustomActionSpec> ReadCustomActions(ParseContext ctx, YamlSequenceNode? seq, ISet<string> featureIds)
    {
        var result = new List<CustomActionSpec>();
        if (seq is null)
        {
            return result;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in seq.Children)
        {
            if (ReadCustomAction(ctx, item, featureIds) is not { } spec)
            {
                continue;
            }

            if (!seen.Add(spec.Id))
            {
                ctx.Error(CustomActionCodes.InvalidId, $"The custom action id '{spec.Id}' is used twice. Each action needs its own id.", item);
                continue;
            }

            result.Add(spec);
        }

        return result;
    }

    private static CustomActionSpec? ReadCustomAction(ParseContext ctx, YamlNode item, ISet<string> featureIds)
    {
        if (!AsMap(ctx, item, "customActions", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "customActions[]", "id", "dll", "exe", "dotnet", "setProperty", "setDirectory", "entry", "arguments", "value",
            "execute", "sequence", "before", "after", "when", "condition", "feature", "impersonate", "continueOnError", "data", "duringUpgrade", "dotnetVersion");
        var ok = true;

        var id = map.String("id", required: true);
        if (id is not null && (!MsiIdentifier.IsValid(id) || id.Length > MaxCustomActionIdLength || id.StartsWith("Installo", StringComparison.OrdinalIgnoreCase)))
        {
            ctx.Error(CustomActionCodes.InvalidId,
                $"Invalid custom action id '{id}'. Use letters, digits, '_' and '.', start with a letter or '_', at most {MaxCustomActionIdLength} characters; ids starting with 'Installo' are reserved.",
                map.Get("id")!);
            ok = false;
        }

        ok &= id is not null;

        var kinds = CustomActionKindKeys.Where(k => map.Get(k) is not null).ToList();
        if (kinds.Count != 1)
        {
            ctx.Error(CustomActionCodes.InvalidKind,
                kinds.Count == 0
                    ? "A custom action needs one of: dll, exe, dotnet, setProperty, setDirectory."
                    : $"A custom action can have only one of dll, exe, dotnet, setProperty, setDirectory; this one has {string.Join(" and ", kinds)}.",
                node);
            return null;
        }

        var kindKey = kinds[0];
        var kind = kindKey switch
        {
            "dll" => CustomActionKind.Dll,
            "exe" => CustomActionKind.Exe,
            "dotnet" => CustomActionKind.DotNet,
            "setProperty" => CustomActionKind.SetProperty,
            _ => CustomActionKind.SetDirectory,
        };

        var source = map.String(kindKey, required: true);
        ok &= source is not null;
        ok &= CheckCustomActionSource(ctx, map, kind, kindKey, source);

        var target = ReadCustomActionTarget(ctx, map, kind, ref ok);

        var isSet = kind is CustomActionKind.SetProperty or CustomActionKind.SetDirectory;
        var execute = map.Enum("execute", isSet ? CustomActionExecution.Immediate : CustomActionExecution.Deferred);
        if (isSet && execute != CustomActionExecution.Immediate)
        {
            ctx.Error(CustomActionCodes.InvalidExecute,
                $"'{kindKey}' actions are always immediate: they set a value for the rest of the sequence. Remove 'execute', or pass values to a deferred action through its 'data'.",
                map.Get("execute")!);
            ok = false;
        }

        var sequence = map.Enum("sequence", CustomActionSequence.Execute);
        if (sequence != CustomActionSequence.Execute && execute != CustomActionExecution.Immediate)
        {
            ctx.Error(CustomActionCodes.InvalidSequence,
                $"'sequence: {MapReader.Display(sequence)}' needs an immediate action: deferred, rollback and commit actions run only in the execute sequence.", map.Get("sequence")!);
            ok = false;
        }

        var deferred = execute != CustomActionExecution.Immediate;
        var data = map.String("data");
        if (data is not null && !deferred)
        {
            ctx.Error(CustomActionCodes.DeferredOnly,
                "'data' is for deferred, rollback and commit actions (it becomes CustomActionData). An immediate action reads properties directly.", map.Get("data")!);
            ok = false;
        }

        var impersonate = map.Bool("impersonate", false);
        if (map.Get("impersonate") is not null && !deferred)
        {
            ctx.Error(CustomActionCodes.DeferredOnly,
                "'impersonate' is for deferred, rollback and commit actions. Immediate actions always run as the installing user.", map.Get("impersonate")!);
            ok = false;
        }

        var before = map.String("before");
        var after = map.String("after");
        if (before is not null && after is not null)
        {
            ctx.Error(CustomActionCodes.InvalidPlacement, "Use 'before' or 'after', not both.", map.Get("after")!);
            ok = false;
        }

        foreach (var (key, value) in new[] { ("before", before), ("after", after) })
        {
            if (value is not null && !MsiIdentifier.IsValid(value))
            {
                ctx.Error(CustomActionCodes.InvalidPlacement, $"'{key}: {value}' is not a valid action name.", map.Get(key)!);
                ok = false;
            }
            else if (value is not null && value == id)
            {
                ctx.Error(CustomActionCodes.InvalidPlacement, $"The custom action '{id}' cannot be placed relative to itself.", map.Get(key)!);
                ok = false;
            }
        }

        var when = ReadCustomActionWhen(ctx, map, ref ok);
        var condition = map.String("condition");
        if (condition is not null && !IsWellFormedCondition(condition, out var problem))
        {
            ctx.Error(CustomActionCodes.InvalidCondition, $"Invalid condition '{condition}' in 'customActions[].condition': {problem}.", map.Get("condition")!);
            ok = false;
        }
        else if (condition is not null)
        {
            ctx.Conditions.Add((condition, map.Get("condition")!));
        }

        var dotnetVersion = map.Get("dotnetVersion") is null ? (int?)null : map.Int("dotnetVersion", 0);
        if (dotnetVersion is not null && (kind != CustomActionKind.DotNet || dotnetVersion is < 8 or > 99))
        {
            ctx.Error(CustomActionCodes.InvalidDotNetVersion,
                kind != CustomActionKind.DotNet ? "'dotnetVersion' is only for 'dotnet' actions." : $"Invalid 'dotnetVersion' {dotnetVersion}: use a .NET major version from 8 up (for example 8 or 10).",
                map.Get("dotnetVersion")!);
            ok = false;
        }

        var feature = CheckFeature(ctx, map, featureIds);
        if (kind == CustomActionKind.SetProperty && source is not null)
        {
            ctx.SetProperties.Add(source);
        }

        if (!ok)
        {
            return null;
        }

        return ctx.At(new CustomActionSpec(id!, kind, source!, target, execute)
        {
            Sequence = sequence,
            Before = before,
            After = after,
            When = when!,
            Condition = condition,
            Feature = feature,
            Impersonate = impersonate,
            ContinueOnError = map.Bool("continueOnError", false),
            Data = data,
            DuringUpgrade = map.Bool("duringUpgrade", false),
            DotNetVersion = dotnetVersion,
        }, item);
    }

    /// <summary>Checks the file or name in the kind key; reports and returns false when it is not valid.</summary>
    private static bool CheckCustomActionSource(ParseContext ctx, MapReader map, CustomActionKind kind, string key, string? source)
    {
        if (source is null)
        {
            return false;
        }

        switch (kind)
        {
            case CustomActionKind.SetProperty when !MsiPropertyName.IsValidPublic(source) && !MsiIdentifier.IsValid(source):
                ctx.Error(CustomActionCodes.InvalidId, $"'{source}' is not a valid property name.", map.Get(key)!);
                return false;
            case CustomActionKind.SetDirectory when !MsiIdentifier.IsValid(source):
                ctx.Error(CustomActionCodes.InvalidId, $"'{source}' is not a valid directory id.", map.Get(key)!);
                return false;
            case CustomActionKind.Dll or CustomActionKind.Exe or CustomActionKind.DotNet:
                var expected = kind == CustomActionKind.Exe ? ".exe" : ".dll";
                var name = Path.GetFileName(source.Replace('/', '\\'));
                if (source.Trim().Length == 0 || source.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || name.Length == 0)
                {
                    ctx.Error(CustomActionCodes.InvalidFile, $"Invalid file path '{source}' in '{key}'.", map.Get(key)!);
                    return false;
                }

                if (!string.Equals(Path.GetExtension(name), expected, StringComparison.OrdinalIgnoreCase))
                {
                    ctx.Error(CustomActionCodes.InvalidFile, $"'{key}' needs a {expected} file; '{source}' is not one.", map.Get(key)!);
                    return false;
                }

                return true;
            default:
                return true;
        }
    }

    /// <summary>Reads entry, arguments or value (whichever the kind uses) and rejects the others.</summary>
    private static string? ReadCustomActionTarget(ParseContext ctx, MapReader map, CustomActionKind kind, ref bool ok)
    {
        var wanted = kind switch
        {
            CustomActionKind.Dll or CustomActionKind.DotNet => "entry",
            CustomActionKind.Exe => "arguments",
            _ => "value",
        };

        foreach (var other in new[] { "entry", "arguments", "value" }.Where(k => k != wanted && map.Get(k) is not null))
        {
            ctx.Error(CustomActionCodes.MissingOrExtraKey, $"'{other}' does not apply to this kind of custom action; it uses '{wanted}'.", map.Get(other)!);
            ok = false;
        }

        var text = map.String(wanted, required: wanted != "arguments", allowEmpty: wanted == "value");
        if (text is null)
        {
            ok &= wanted == "arguments";
            return null;
        }

        if (wanted == "entry")
        {
            var valid = kind == CustomActionKind.Dll ? ExportName.IsMatch(text) : DotNetEntry.IsMatch(text);
            if (!valid)
            {
                ctx.Error(CustomActionCodes.InvalidEntry,
                    kind == CustomActionKind.Dll
                        ? $"'{text}' is not a valid exported function name."
                        : $"'{text}' is not a valid entry. Use Namespace.Type.Method, for example Contoso.Setup.Actions.MigrateDatabase.",
                    map.Get("entry")!);
                ok = false;
            }
        }
        else if (wanted == "arguments" && text.Any(char.IsControl))
        {
            ctx.Error(CustomActionCodes.MissingOrExtraKey, "'arguments' cannot contain a line break or another control character.", map.Get("arguments")!);
            ok = false;
        }

        return text;
    }

    /// <summary>Reads <c>when</c> (one value or a list). Returns an empty list when absent, null after an error.</summary>
    private static List<ScriptPhase>? ReadCustomActionWhen(ParseContext ctx, MapReader map, ref bool ok)
    {
        var node = map.Get("when");
        if (node is null)
        {
            return [];
        }

        var result = new List<ScriptPhase>();
        var texts = map.StringList("when");
        if (texts.Count == 0)
        {
            ctx.Error(CustomActionCodes.InvalidWhen, "'customActions[].when' is empty. Use install, upgrade, uninstall or repair (one value or a list), or leave it out.", node);
            ok = false;
            return null;
        }

        foreach (var text in texts)
        {
            if (!MapReader.Enum<ScriptPhase>(text, out var phase) || result.Contains(phase))
            {
                ctx.Error(CustomActionCodes.InvalidWhen,
                    result.Contains(phase) ? $"'customActions[].when' lists '{text}' twice." : $"Invalid value '{text}' for 'customActions[].when'. Valid values: install, upgrade, uninstall, repair.", node);
                ok = false;
                return null;
            }

            result.Add(phase);
        }

        if (result.Contains(ScriptPhase.Install) && result.Contains(ScriptPhase.Upgrade))
        {
            ctx.Error(CustomActionCodes.InvalidWhen, "'customActions[].when' lists both install and upgrade; 'install' also runs when an older version is replaced. Use one of them.", node);
            ok = false;
            return null;
        }

        return result;
    }
}
