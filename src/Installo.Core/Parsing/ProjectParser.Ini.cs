using Installo.Core.Build;
using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

// Reader for the optional 'iniFiles' section.
public static partial class ProjectParser
{
    private static List<IniEditSpec> ReadIniFiles(ParseContext ctx, YamlSequenceNode? seq, ISet<string> featureIds)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return ReadList(seq, n => ReadIniEdit(ctx, n, featureIds, seen));
    }

    private static IniEditSpec? ReadIniEdit(ParseContext ctx, YamlNode item, ISet<string> featureIds, ISet<string> seen)
    {
        if (!AsMap(ctx, item, "iniFiles", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "iniFiles[]", "file", "section", "key", "value", "action", "folder", "removeOnUninstall", "feature");
        var file = map.String("file", required: true);
        var section = map.String("section", required: true);
        var key = map.String("key", required: true);
        var value = map.String("value", allowEmpty: true);
        var action = map.Enum("action", IniAction.Set);
        var folder = map.Enum("folder", IniFolder.InstallDir);
        // addLine writes only when the key is missing, so uninstall cannot tell our line from one the user had: keep it by default.
        var removeOnUninstall = map.Bool("removeOnUninstall", action != IniAction.AddLine);
        var feature = CheckFeature(ctx, map, featureIds);
        var ok = file is not null && section is not null && key is not null;

        if (file is not null && !IsValidIniFile(file))
        {
            ctx.Error(IniEventLogCodes.IniInvalidFile,
                $"Invalid INI file name '{file}'. Use a path relative to the folder (for example config\\app.ini): no drive, no '..', and none of : * ? \" < > | [ ].", map.Get("file")!);
            ok = false;
        }

        foreach (var (name, text) in new[] { ("section", section), ("key", key) })
        {
            if (text is not null && (text.Trim().Length == 0 || text.Contains('\n') || text.Contains('\r')))
            {
                ctx.Error(IniEventLogCodes.IniInvalidName, $"Invalid INI {name} '{text}': it cannot be blank or contain a line break.", map.Get(name)!);
                ok = false;
            }
        }

        var needsValue = action is not IniAction.Remove;
        if (needsValue && string.IsNullOrEmpty(value))
        {
            ctx.Error(IniEventLogCodes.IniValueRule,
                $"The INI action '{MapReader.Display(action)}' needs a non-empty 'value' (Windows Installer cannot write an empty value).", map.Get("value") ?? node);
            ok = false;
        }
        else if (!needsValue && value is not null)
        {
            ctx.Warning(IniEventLogCodes.IniValueRule, "The 'value' is ignored by the INI action 'remove', which deletes the whole line.", map.Get("value")!);
        }

        if (ok)
        {
            // A line is addressed by file, section and key; tags of the same key differ by their value.
            var tag = action is IniAction.AddTag or IniAction.RemoveTag ? "|" + value : "";
            var identity = $"{folder}|{file!.Replace('/', '\\')}|{section}|{key}{tag}";
            if (!seen.Add(identity))
            {
                ctx.Error(IniEventLogCodes.IniDuplicate, $"The INI entry '{key}' in section '[{section}]' of '{file}' is defined more than once.", node);
                ok = false;
            }
        }

        return ok ? new IniEditSpec(file!, section!, key!, needsValue ? value : null, action, folder, removeOnUninstall, feature) : null;
    }

    private static bool IsValidIniFile(string file)
    {
        var text = file.Replace('/', '\\');
        if (text.StartsWith('\\') || text.EndsWith('\\'))
        {
            return false;
        }

        var segments = text.Split('\\');
        return segments.All(s => s != "." && s != ".." && Names.IsValidSegment(s));
    }
}
