using System.Text.RegularExpressions;
using Installo.Core.Build;
using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

// Reader for the optional 'steps' section (operations during the install).
public static partial class ProjectParser
{
    private static readonly Regex StepId = new("^[a-z0-9_-]{1,32}$", RegexOptions.CultureInvariant);

    private static readonly Regex ProgramName = new(@"^[A-Za-z0-9._ -]{1,64}$", RegexOptions.CultureInvariant);

    private static readonly string[] StepKindKeys = ["copy", "createFolder", "delete", "writeFile", "run", "closeApp"];

    private static readonly string[] StepRunExtensions = [".ps1", ".exe", ".cmd", ".bat"];

    private static IReadOnlyList<StepSpec> ReadSteps(ParseContext ctx, YamlSequenceNode? seq)
    {
        if (seq is null)
        {
            return [];
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        var list = new List<StepSpec>();
        foreach (var item in seq.Children)
        {
            if (ReadStep(ctx, item, ids) is { } step)
            {
                list.Add(step);
            }
        }

        return list;
    }

    private static StepSpec? ReadStep(ParseContext ctx, YamlNode item, ISet<string> ids)
    {
        if (!AsMap(ctx, item, "steps", out var node))
        {
            return null;
        }

        string[] allowed = ["id", "at", "on", "when", "status", "onError", .. StepKindKeys,
            "to", "include", "exclude", "overwrite", "onUninstall", "content", "encoding", "arguments", "rollback", "rollbackArguments", "asUser"];
        var map = new MapReader(ctx, node, "steps[]", allowed);
        var ok = true;
        var id = map.String("id", required: true);
        if (id is not null)
        {
            if (!StepId.IsMatch(id))
            {
                ctx.Error(StepCodes.InvalidId, $"The step id '{id}' is not valid. Use 1 to 32 lower case letters, digits, '_' or '-'.", map.Get("id")!);
                ok = false;
            }
            else if (!ids.Add(id))
            {
                ctx.Error(StepCodes.DuplicateId, $"The step id '{id}' is used more than once. The id names what the step created, so it must be unique.", map.Get("id")!);
                ok = false;
            }
        }
        else
        {
            ok = false;
        }

        var present = StepKindKeys.Where(k => map.Get(k) is not null).ToList();
        if (present.Count != 1)
        {
            ctx.Error(StepCodes.KindCount, present.Count == 0
                ? $"A step needs exactly one kind: {string.Join(", ", StepKindKeys)}."
                : $"The step '{id}' has more than one kind ({string.Join(", ", present)}). Give exactly one kind per step; write one step for each.", node);
            return null;
        }

        var key = present[0];
        var kind = System.Enum.Parse<StepKind>(key, ignoreCase: true);
        var target = map.String(key, required: true);
        if (target is null)
        {
            return null;
        }

        var stage = map.Enum("at", StepStage.AfterFiles);
        var onError = map.String("onError");
        if (onError is not null && onError is not ("fail" or "continue"))
        {
            ctx.Error(ParseCodes.InvalidEnum, $"Invalid value '{onError}' for 'steps[].onError'. Valid values: fail, continue.", map.Get("onError")!);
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
                ctx.Error(StepCodes.InvalidCondition, $"Invalid condition '{condition}' in 'steps[].when': {problem}.", map.Get("when")!);
                ok = false;
            }
        }

        var on = ReadStepOn(ctx, map);
        ok &= on is not null;

        var status = map.String("status");
        var to = map.String("to");
        var content = map.String("content", allowEmpty: true);
        var arguments = map.String("arguments");
        var rollback = map.String("rollback");
        var rollbackArguments = map.String("rollbackArguments");
        var include = map.StringList("include");
        var exclude = map.StringList("exclude");
        var overwrite = map.Enum("overwrite", StepOverwrite.Always);
        var encoding = map.Enum("encoding", StepEncoding.Utf8);
        var asUser = map.Bool("asUser", false);
        var removeOnUninstall = true;
        if (map.String("onUninstall") is { } uninstall)
        {
            if (uninstall is "remove" or "keep")
            {
                removeOnUninstall = uninstall == "remove";
            }
            else
            {
                ctx.Error(ParseCodes.InvalidEnum, $"Invalid value '{uninstall}' for 'steps[].onUninstall'. Valid values: remove, keep.", map.Get("onUninstall")!);
                ok = false;
            }
        }

        // The keys of each kind (the others are reported as unused: they would be silently ignored).
        string[] used = kind switch
        {
            StepKind.Copy => ["to", "include", "exclude", "overwrite", "onUninstall"],
            StepKind.CreateFolder => ["onUninstall"],
            StepKind.Delete => ["include", "exclude"],
            StepKind.WriteFile => ["content", "encoding", "overwrite", "onUninstall"],
            StepKind.Run => ["arguments", "rollback", "rollbackArguments", "asUser"],
            _ => [],
        };
        foreach (var other in new[] { "to", "include", "exclude", "overwrite", "onUninstall", "content", "encoding", "arguments", "rollback", "rollbackArguments", "asUser" })
        {
            if (map.Get(other) is { } unusedNode && !used.Contains(other))
            {
                ctx.Warning(StepCodes.UnusedKey, $"'{other}' is not used by a '{key}' step and is ignored.", unusedNode);
            }
        }

        if (kind == StepKind.Copy && to is null)
        {
            ctx.Error(StepCodes.MissingKey, "A 'copy' step needs 'to': the folder the content is copied into (for example \"[INSTALLDIR]\").", node);
            ok = false;
        }

        if (kind == StepKind.WriteFile && map.Get("content") is null)
        {
            ctx.Error(StepCodes.MissingKey, "A 'writeFile' step needs 'content': the text of the file.", node);
            ok = false;
        }

        foreach (var (name, text) in new[] { ("status", status), ("arguments", arguments), ("rollbackArguments", rollbackArguments), (key, target), ("to", to) })
        {
            if (text is not null && text.Any(c => char.IsControl(c)))
            {
                ctx.Error(StepCodes.InvalidText, $"'steps[].{name}' cannot contain a line break or another control character.", map.Get(name)!);
                ok = false;
            }
        }

        if (content is not null && content.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t')))
        {
            ctx.Error(StepCodes.InvalidText, "'steps[].content' cannot contain a control character other than line breaks and tabs.", map.Get("content")!);
            ok = false;
        }

        foreach (var (name, globs) in new[] { ("include", include), ("exclude", exclude) })
        {
            if (globs.Any(g => g.Any(char.IsControl) || g.IndexOfAny([':', '"', '<', '>', '|']) >= 0 || g.StartsWith('\\') || g.Contains("..")))
            {
                ctx.Error(StepCodes.InvalidGlob, $"'{name}' takes patterns such as *.dll or config\\*.json: relative, no '..', and none of : \" < > |.", map.Get(name)!);
                ok = false;
            }
        }

        if (kind == StepKind.CloseApp && !ProgramName.IsMatch(target))
        {
            ctx.Error(StepCodes.InvalidProgram, $"'closeApp' needs the file name of a program, for example Mill.exe, not '{target}'.", map.Get(key)!);
            ok = false;
        }

        var targetIsAsset = false;
        var rollbackIsAsset = false;
        if (kind == StepKind.Run)
        {
            ok &= CheckStepRunFile(ctx, map, "run", target, out targetIsAsset);
            if (rollback is not null)
            {
                ok &= CheckStepRunFile(ctx, map, "rollback", rollback, out rollbackIsAsset);
            }
            else if (rollbackArguments is not null)
            {
                ctx.Error(StepCodes.InvalidRunOption, "'rollbackArguments' needs a 'rollback' file.", map.Get("rollbackArguments")!);
                ok = false;
            }

            if (asUser && (targetIsAsset || rollbackIsAsset))
            {
                ctx.Error(StepCodes.InvalidRunOption,
                    "'asUser' cannot run a bundled script: the script is kept in a folder only administrators can read. Install the script with 'files' and run it from there, or remove 'asUser'.", map.Get("asUser")!);
                ok = false;
            }
        }

        return ok
            ? ctx.At(new StepSpec(id!, kind, target)
            {
                At = stage,
                On = on!,
                When = when,
                Status = status,
                FailOnError = onError != "continue",
                To = to,
                Include = include,
                Exclude = exclude,
                Overwrite = overwrite,
                Content = content,
                Encoding = encoding,
                Arguments = arguments,
                Rollback = rollback,
                RollbackArguments = rollbackArguments,
                TargetIsAsset = targetIsAsset,
                RollbackIsAsset = rollbackIsAsset,
                AsUser = asUser,
                RemoveOnUninstall = removeOnUninstall,
            }, item)
            : null;
    }

    private static List<StepPhase>? ReadStepOn(ParseContext ctx, MapReader map)
    {
        var node = map.Get("on");
        if (node is null)
        {
            return [StepPhase.Install];
        }

        var texts = map.StringList("on");
        var result = new List<StepPhase>();
        var ok = texts.Count > 0;
        if (texts.Count == 0)
        {
            ctx.Error(StepCodes.InvalidOn, "'steps[].on' is empty. Use install, upgrade, repair or uninstall (one value or a list).", node);
        }

        foreach (var text in texts)
        {
            if (!MapReader.Enum<StepPhase>(text, out var phase))
            {
                ctx.Error(StepCodes.InvalidOn, $"Invalid value '{text}' for 'steps[].on'. Valid values: install, upgrade, repair, uninstall.", node);
                ok = false;
            }
            else if (result.Contains(phase))
            {
                ctx.Error(StepCodes.InvalidOn, $"'steps[].on' lists '{text}' twice.", node);
                ok = false;
            }
            else
            {
                result.Add(phase);
            }
        }

        return ok ? result : null;
    }

    /// <summary>A <c>run</c> or <c>rollback</c> file: a relative installed path or one <c>${asset:Name}</c> reference, of a supported type.</summary>
    private static bool CheckStepRunFile(ParseContext ctx, MapReader map, string key, string path, out bool isAsset)
    {
        var node = map.Get(key)!;
        isAsset = ctx.BundledOpens.Contains(node);
        if (!isAsset && !IsValidIniFile(path))
        {
            ctx.Error(StepCodes.InvalidRunFile,
                $"Invalid path '{path}' in '{key}'. Use a file installed by this package, relative to the install folder (for example scripts\\setup.ps1), or ${{asset:Name}} for a script carried in the installer.", node);
            return false;
        }

        if (!StepRunExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
        {
            ctx.Error(StepCodes.InvalidRunFile, $"Cannot run '{path}': 'steps' run {string.Join(", ", StepRunExtensions)} files.", node);
            return false;
        }

        if (isAsset && !string.Equals(Path.GetExtension(path), ".ps1", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Error(StepCodes.InvalidRunFile, $"A bundled script must be a PowerShell file (.ps1), not '{path}'. Install other programs with 'files' and run them from there.", node);
            return false;
        }

        return true;
    }
}
