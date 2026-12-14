using System.Text.RegularExpressions;
using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

// Readers for the shell integration sections: fileAssociations, protocols, contextMenu.
public static partial class ProjectParser
{
    private static readonly HashSet<string> ReservedSchemes = new(StringComparer.OrdinalIgnoreCase)
    {
        "http", "https", "ftp", "ftps", "file", "mailto", "tel", "sms", "javascript", "data", "about", "ws", "wss", "ldap",
        "telnet", "gopher", "news", "nntp", "res", "ms-settings", "shell", "search-ms", "ms-windows-store",
    };

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9+.-]{0,63}$")]
    private static partial Regex SchemeRegex();

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9._-]{0,38}$")]
    private static partial Regex ProgIdRegex();

    [GeneratedRegex(@"^[A-Za-z0-9_.-]{1,64}$")]
    private static partial Regex VerbRegex();

    [GeneratedRegex(@"^\.[^\s\\/:*?""<>|\[\]%.]{1,63}$")]
    private static partial Regex ExtensionRegex();

    private static List<FileAssociationSpec> ReadFileAssociations(ParseContext ctx, YamlSequenceNode? seq, ISet<string> featureIds)
    {
        var extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var progIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return ReadList(seq, n => ReadFileAssociation(ctx, n, featureIds, extensions, progIds));
    }

    private static FileAssociationSpec? ReadFileAssociation(ParseContext ctx, YamlNode item, ISet<string> featureIds,
        ISet<string> seenExtensions, ISet<string> seenProgIds)
    {
        if (!AsMap(ctx, item, "fileAssociations", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "fileAssociations[]", "extensions", "progId", "description", "program", "arguments",
            "icon", "iconIndex", "verbs", "contentType", "setAsDefault", "feature");
        var extensions = ReadExtensions(ctx, map, "extensions", seenExtensions);
        if (extensions.Count == 0 && map.Get("extensions") is null)
        {
            ctx.Error(ShellParseCodes.ShellNeedsTarget, "A file association needs 'extensions', for example extensions: [.acme].", node);
        }

        var progId = map.String("progId");
        if (progId is not null)
        {
            if (!ProgIdRegex().IsMatch(progId))
            {
                ctx.Error(ShellParseCodes.InvalidProgId,
                    $"Invalid progId '{progId}'. Use letters, digits, '.', '_' or '-', start with a letter, at most 39 characters (for example Acme.Document).", map.Get("progId")!);
            }
            else if (!seenProgIds.Add(progId))
            {
                ctx.Error(ShellParseCodes.DuplicateShellEntry, $"The progId '{progId}' is used by more than one file association.", map.Get("progId")!);
            }
        }

        var description = map.String("description", required: true);
        var program = map.String("program", required: true);
        var feature = CheckFeature(ctx, map, featureIds);
        var verbs = ReadVerbs(ctx, map);
        var spec = new FileAssociationSpec(extensions, progId, description ?? "", program ?? "", map.String("arguments"), map.String("icon"),
            map.Int("iconIndex", 0), verbs, map.String("contentType"), map.Bool("setAsDefault", false), feature);
        return description is null || program is null ? null : spec;
    }

    private static List<string> ReadExtensions(ParseContext ctx, MapReader map, string key, ISet<string> seen)
    {
        var result = new List<string>();
        var node = map.Get(key);
        foreach (var extension in map.StringList(key))
        {
            if (!ExtensionRegex().IsMatch(extension))
            {
                ctx.Error(ShellParseCodes.InvalidExtension,
                    $"Invalid extension '{extension}'. Start with a dot and use no spaces or any of \\ / : * ? \" < > | [ ] % (for example .acme).", node!);
            }
            else if (seen is not null && !seen.Add(extension))
            {
                ctx.Error(ShellParseCodes.DuplicateShellEntry, $"The extension '{extension}' is defined more than once in '{map.Path}.{key}'.", node!);
            }
            else
            {
                result.Add(extension.ToLowerInvariant());
            }
        }

        return result;
    }

    private static List<ShellVerbSpec> ReadVerbs(ParseContext ctx, MapReader map)
    {
        var verbs = new List<ShellVerbSpec>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seq = map.Seq("verbs");
        if (seq is null)
        {
            return verbs;
        }

        foreach (var item in seq.Children)
        {
            if (!AsMap(ctx, item, "verbs", out var node))
            {
                continue;
            }

            var verbMap = new MapReader(ctx, node, "verbs[]", "name", "label", "arguments");
            var name = verbMap.String("name", required: true);
            if (name is null)
            {
                continue;
            }

            if (!VerbRegex().IsMatch(name))
            {
                ctx.Error(ShellParseCodes.InvalidVerb, $"Invalid verb name '{name}'. Use letters, digits, '.', '_' or '-' (for example print).", verbMap.Get("name")!);
            }
            else if (name.Equals("open", StringComparison.OrdinalIgnoreCase))
            {
                ctx.Error(ShellParseCodes.InvalidVerb, "The verb 'open' is the main command of the association: set 'program' and 'arguments' instead of adding it to 'verbs'.", verbMap.Get("name")!);
            }
            else if (!seen.Add(name))
            {
                ctx.Error(ShellParseCodes.DuplicateShellEntry, $"The verb '{name}' is defined twice.", verbMap.Get("name")!);
            }
            else
            {
                verbs.Add(new ShellVerbSpec(name, verbMap.String("label"), verbMap.String("arguments")));
            }
        }

        return verbs;
    }

    private static List<ProtocolSpec> ReadProtocols(ParseContext ctx, YamlSequenceNode? seq, ISet<string> featureIds)
    {
        var schemes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return ReadList(seq, n => ReadProtocol(ctx, n, featureIds, schemes));
    }

    private static ProtocolSpec? ReadProtocol(ParseContext ctx, YamlNode item, ISet<string> featureIds, ISet<string> seenSchemes)
    {
        if (!AsMap(ctx, item, "protocols", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "protocols[]", "scheme", "description", "program", "arguments", "icon", "iconIndex", "feature");
        var scheme = map.String("scheme", required: true)?.TrimEnd(':', '/');
        var program = map.String("program", required: true);
        var feature = CheckFeature(ctx, map, featureIds);
        if (scheme is not null)
        {
            if (!SchemeRegex().IsMatch(scheme))
            {
                ctx.Error(ShellParseCodes.InvalidScheme,
                    $"Invalid scheme '{scheme}'. Use letters, digits, '+', '-' or '.', starting with a letter (for example acme).", map.Get("scheme")!);
                scheme = null;
            }
            else if (ReservedSchemes.Contains(scheme))
            {
                ctx.Error(ShellParseCodes.ReservedScheme,
                    $"The scheme '{scheme}' belongs to Windows or a browser and cannot be registered. Choose a scheme of your own, for example your product name.", map.Get("scheme")!);
                scheme = null;
            }
            else if (!seenSchemes.Add(scheme))
            {
                ctx.Error(ShellParseCodes.DuplicateShellEntry, $"The scheme '{scheme}' is defined more than once.", map.Get("scheme")!);
                scheme = null;
            }
        }

        return scheme is null || program is null
            ? null
            : new ProtocolSpec(scheme.ToLowerInvariant(), map.String("description"), program, map.String("arguments"), map.String("icon"),
                map.Int("iconIndex", 0), feature);
    }

    private static List<ContextMenuSpec> ReadContextMenu(ParseContext ctx, YamlSequenceNode? seq, ISet<string> featureIds)
    {
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return ReadList(seq, n => ReadContextMenuEntry(ctx, n, featureIds, ids));
    }

    private static ContextMenuSpec? ReadContextMenuEntry(ParseContext ctx, YamlNode item, ISet<string> featureIds, ISet<string> seenIds)
    {
        if (!AsMap(ctx, item, "contextMenu", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "contextMenu[]", "name", "id", "program", "arguments", "icon", "iconIndex", "on", "extensions", "feature");
        var name = map.String("name", required: true);
        var program = map.String("program", required: true);
        var id = map.String("id");
        var feature = CheckFeature(ctx, map, featureIds);
        var extensions = ReadExtensions(ctx, map, "extensions", new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        var targets = new List<ContextMenuTarget>();
        foreach (var text in map.StringList("on"))
        {
            if (MapReader.Enum<ContextMenuTarget>(text, out var target))
            {
                if (!targets.Contains(target))
                {
                    targets.Add(target);
                }
            }
            else
            {
                var valid = string.Join(", ", Enum.GetValues<ContextMenuTarget>().Select(MapReader.Display));
                ctx.Error(ParseCodes.InvalidEnum, $"Invalid value '{text}' for 'contextMenu[].on'. Valid values: {valid}.", map.Get("on")!);
            }
        }

        if (targets.Count == 0 && extensions.Count == 0 && map.Get("on") is null && map.Get("extensions") is null)
        {
            ctx.Error(ShellParseCodes.ShellNeedsTarget,
                "A context menu entry needs 'on' (allFiles, folders, background), 'extensions' (for example [.acme]), or both.", node);
        }

        if (id is not null && !VerbRegex().IsMatch(id))
        {
            ctx.Error(ShellParseCodes.InvalidVerb, $"Invalid id '{id}'. Use letters, digits, '.', '_' or '-'.", map.Get("id")!);
            id = null;
        }

        var effectiveId = id ?? (name is null ? null : DeriveMenuId(name));
        if (effectiveId is not null && !seenIds.Add(effectiveId))
        {
            ctx.Error(ShellParseCodes.DuplicateShellEntry, $"The context menu id '{effectiveId}' is used twice. Set a different 'id'.", (map.Get("id") ?? map.Get("name"))!);
        }

        var spec = new ContextMenuSpec(name ?? "", id, program ?? "", map.String("arguments"), map.String("icon"), map.Int("iconIndex", 0),
            targets, extensions, feature);
        return name is null || program is null ? null : spec;
    }

    /// <summary>Verb key derived from the menu text: letters and digits only, or "Verb" when nothing is left.</summary>
    internal static string DeriveMenuId(string name)
    {
        var letters = new string(name.Where(char.IsAsciiLetterOrDigit).ToArray());
        return letters.Length == 0 ? "Verb" : letters.Length > 64 ? letters[..64] : letters;
    }
}
