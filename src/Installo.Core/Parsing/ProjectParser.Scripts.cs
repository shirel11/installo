using Installo.Core.Build;
using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

// Reader for the optional 'scripts' section.
public static partial class ProjectParser
{
    private static readonly string[] ScriptExtensions = [".ps1", ".exe", ".cmd", ".bat"];

    private static List<ScriptSpec> ReadScripts(ParseContext ctx, YamlSequenceNode? seq, ISet<string> featureIds) =>
        ReadList(seq, n => ReadScript(ctx, n, featureIds));

    private static ScriptSpec? ReadScript(ParseContext ctx, YamlNode item, ISet<string> featureIds)
    {
        if (!AsMap(ctx, item, "scripts", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "scripts[]", "run", "arguments", "when", "ignoreExitCode", "impersonate", "duringUpgrade", "condition", "feature");
        var run = map.String("run", required: true);
        var arguments = map.String("arguments");
        var ignoreExitCode = map.Bool("ignoreExitCode", false);
        var impersonate = map.Bool("impersonate", false);
        var duringUpgrade = map.Bool("duringUpgrade", false);
        var feature = CheckFeature(ctx, map, featureIds);
        var ok = run is not null;

        if (run is not null)
        {
            if (!IsValidIniFile(run))
            {
                ctx.Error(ScriptCodes.InvalidRun,
                    $"Invalid script path '{run}'. Use a path relative to the install folder (for example scripts\\setup.ps1): no drive, no '..', and none of : * ? \" < > | [ ].", map.Get("run")!);
                ok = false;
            }
            else if (!ScriptExtensions.Contains(Path.GetExtension(run), StringComparer.OrdinalIgnoreCase))
            {
                ctx.Error(ScriptCodes.UnsupportedType,
                    $"Cannot run '{run}': 'scripts' supports {string.Join(", ", ScriptExtensions)} files.", map.Get("run")!);
                ok = false;
            }
        }

        if (arguments is not null && arguments.Any(char.IsControl))
        {
            ctx.Error(ScriptCodes.InvalidArguments, "The script 'arguments' cannot contain a line break or another control character.", map.Get("arguments")!);
            ok = false;
        }

        var condition = map.String("condition");
        if (condition is not null && !IsWellFormedCondition(condition, out var problem))
        {
            ctx.Error(ScriptCodes.InvalidCondition, $"Invalid condition '{condition}' in 'scripts[].condition': {problem}.", map.Get("condition")!);
            ok = false;
        }

        var when = ReadScriptWhen(ctx, map);
        if (when is null)
        {
            ok = false;
        }

        return ok ? new ScriptSpec(run!, arguments, ignoreExitCode, impersonate, duringUpgrade, condition, feature) { When = when! } : null;
    }

    /// <summary>Reads <c>when</c> (one value or a list). Returns the default (install) when absent, null after an error.</summary>
    private static List<ScriptPhase>? ReadScriptWhen(ParseContext ctx, MapReader map)
    {
        var node = map.Get("when");
        if (node is null)
        {
            return [ScriptPhase.Install];
        }

        var texts = map.StringList("when");
        var result = new List<ScriptPhase>();
        var ok = texts.Count > 0;
        if (texts.Count == 0)
        {
            ctx.Error(ScriptCodes.InvalidWhen, "'scripts[].when' is empty. Use install, uninstall or repair (one value or a list).", node);
        }

        foreach (var text in texts)
        {
            if (!MapReader.Enum<ScriptPhase>(text, out var phase))
            {
                ctx.Error(ScriptCodes.InvalidWhen, $"Invalid value '{text}' for 'scripts[].when'. Valid values: install, uninstall, repair.", node);
                ok = false;
            }
            else if (result.Contains(phase))
            {
                ctx.Error(ScriptCodes.InvalidWhen, $"'scripts[].when' lists '{text}' twice.", node);
                ok = false;
            }
            else
            {
                result.Add(phase);
            }
        }

        return ok ? result : null;
    }
}
