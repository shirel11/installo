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

        var map = new MapReader(ctx, node, "scripts[]", "run", "arguments", "when", "ignoreExitCode", "impersonate", "duringUpgrade", "condition", "feature", "rollback", "rollbackArguments");
        var run = map.String("run", required: true);
        var arguments = map.String("arguments");
        var ignoreExitCode = map.Bool("ignoreExitCode", false);
        var impersonate = map.Bool("impersonate", false);
        var duringUpgrade = map.Bool("duringUpgrade", false);
        var feature = CheckFeature(ctx, map, featureIds);
        var ok = run is not null;

        if (run is not null && !CheckScriptFile(ctx, map, "run", run))
        {
            ok = false;
        }

        var rollback = map.String("rollback");
        var rollbackArguments = map.String("rollbackArguments");
        if (rollback is not null && !CheckScriptFile(ctx, map, "rollback", rollback))
        {
            ok = false;
        }

        if (rollbackArguments is not null && (rollback is null || rollbackArguments.Any(char.IsControl)))
        {
            ctx.Error(ScriptCodes.InvalidArguments,
                rollback is null ? "'rollbackArguments' needs a 'rollback' file." : "The script 'rollbackArguments' cannot contain a line break or another control character.", map.Get("rollbackArguments")!);
            ok = false;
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
        else if (condition is not null)
        {
            ctx.Conditions.Add((condition, map.Get("condition")!));
        }

        var when = ReadScriptWhen(ctx, map);
        if (when is null)
        {
            ok = false;
        }

        return ok ? ctx.At(new ScriptSpec(run!, arguments, ignoreExitCode, impersonate, duringUpgrade, condition, feature) { When = when!, Rollback = rollback, RollbackArguments = rollbackArguments }, item) : null;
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
            ctx.Error(ScriptCodes.InvalidWhen, "'scripts[].when' is empty. Use install, upgrade, uninstall or repair (one value or a list).", node);
        }

        foreach (var text in texts)
        {
            if (!MapReader.Enum<ScriptPhase>(text, out var phase))
            {
                ctx.Error(ScriptCodes.InvalidWhen, $"Invalid value '{text}' for 'scripts[].when'. Valid values: install, upgrade, uninstall, repair.", node);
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

        if (ok && result.Contains(ScriptPhase.Install) && result.Contains(ScriptPhase.Upgrade))
        {
            ctx.Error(ScriptCodes.InvalidWhen, "'scripts[].when' lists both install and upgrade. 'install' also runs when an older version is replaced, so 'upgrade' would run the script twice. Use install alone, or upgrade alone for scripts that only run when replacing an older version.", node);
            ok = false;
        }

        return ok ? result : null;
    }

    /// <summary>Checks a script or rollback path (relative, installed, supported type); reports and returns false when it is not valid.</summary>
    private static bool CheckScriptFile(ParseContext ctx, MapReader map, string key, string path)
    {
        if (!IsValidIniFile(path))
        {
            ctx.Error(ScriptCodes.InvalidRun,
                $"Invalid script path '{path}' in '{key}'. Use a path relative to the install folder (for example scripts\\setup.ps1): no drive, no '..', and none of : * ? \" < > | [ ].", map.Get(key)!);
            return false;
        }

        if (!ScriptExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
        {
            ctx.Error(ScriptCodes.UnsupportedType,
                $"Cannot run '{path}': 'scripts' supports {string.Join(", ", ScriptExtensions)} files.", map.Get(key)!);
            return false;
        }

        return true;
    }
}
