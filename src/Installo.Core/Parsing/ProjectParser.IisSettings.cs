using System.Globalization;
using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

// Reader of the settings a site or application of the iis section may carry: authentication, defaultDocuments, compression, requestLimits,
// handlers, modules, rewriteRules.
public static partial class ProjectParser
{
    /// <summary>The keys <see cref="ReadIisWebSettings"/> reads, for the allowed keys of a site or application.</summary>
    private static readonly string[] IisSettingKeys = ["authentication", "defaultDocuments", "compression", "requestLimits", "handlers", "modules", "rewriteRules"];

    private enum IisRewriteAction { Rewrite, Redirect, AbortRequest }

    private enum IisRedirectType { Permanent, Found, SeeOther, Temporary }

    private enum IisResourceType { Unspecified, File, Directory, Either }

    private static IisWebSettings ReadIisWebSettings(ParseContext ctx, MapReader map)
    {
        var settings = new IisWebSettings();
        if (map.Map("authentication") is { } authNode)
        {
            var auth = new MapReader(ctx, authNode, map.Path + ".authentication", "anonymous", "windows", "basic");
            settings = settings with
            {
                AnonymousAuthentication = OptionalBool(auth, "anonymous"),
                WindowsAuthentication = OptionalBool(auth, "windows"),
                BasicAuthentication = OptionalBool(auth, "basic"),
            };
        }

        if (map.Map("compression") is { } compressionNode)
        {
            var compression = new MapReader(ctx, compressionNode, map.Path + ".compression", "static", "dynamic");
            settings = settings with { StaticCompression = OptionalBool(compression, "static"), DynamicCompression = OptionalBool(compression, "dynamic") };
        }

        if (map.Map("requestLimits") is { } limitsNode)
        {
            var limits = new MapReader(ctx, limitsNode, map.Path + ".requestLimits", "maxAllowedContentLength", "maxUrl", "maxQueryString");
            settings = settings with
            {
                MaxAllowedContentLength = IisLimit(ctx, limits, "maxAllowedContentLength"),
                MaxUrl = IisLimit(ctx, limits, "maxUrl"),
                MaxQueryString = IisLimit(ctx, limits, "maxQueryString"),
            };
        }

        var documents = map.StringList("defaultDocuments").Select(d => d.Trim()).ToList();
        foreach (var document in documents.Where(d => d.Length == 0 || d.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) >= 0 || d.Any(char.IsControl)))
        {
            ctx.Error(IisParseCodes.InvalidIisSetting, $"Invalid default document '{document}'. Use a file name such as index.html.", map.Get("defaultDocuments")!);
        }

        CheckIisSettingDuplicates(ctx, map.Get("defaultDocuments"), documents, "default document");
        var handlers = ReadList(map.Seq("handlers"), n => ReadIisHandler(ctx, n, map.Path));
        CheckIisSettingDuplicates(ctx, map.Get("handlers"), handlers.Select(h => h.Name), "handler");
        var modules = ReadList(map.Seq("modules"), n => ReadIisModule(ctx, n, map.Path));
        CheckIisSettingDuplicates(ctx, map.Get("modules"), modules.Select(m => m.Name), "module");
        var rules = ReadList(map.Seq("rewriteRules"), n => ReadIisRewriteRule(ctx, n, map.Path));
        CheckIisSettingDuplicates(ctx, map.Get("rewriteRules"), rules.Select(r => r.Name), "rewrite rule");
        return settings with { DefaultDocuments = documents, Handlers = handlers, Modules = modules, RewriteRules = rules };
    }

    private static bool? OptionalBool(MapReader map, string key) => map.Get(key) is null ? null : map.Bool(key, false);

    private static long? IisLimit(ParseContext ctx, MapReader map, string key)
    {
        if (map.String(key) is not { } text)
        {
            return null;
        }

        if (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value is < 1 or > uint.MaxValue)
        {
            ctx.Error(IisParseCodes.InvalidIisSetting, $"'{map.Path}.{key}' must be a whole number from 1 to {uint.MaxValue}, not '{text}'.", map.Get(key)!);
            return null;
        }

        return value;
    }

    private static void CheckIisSettingDuplicates(ParseContext ctx, YamlNode? node, IEnumerable<string> names, string what)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in names.Where(n => !seen.Add(n)))
        {
            ctx.Error(IisParseCodes.InvalidIisSetting, $"The {what} '{name}' is listed twice.", node!);
        }
    }

    /// <summary>A required text without control characters.</summary>
    private static string? IisText(ParseContext ctx, MapReader map, string key, bool required)
    {
        var text = map.String(key, required);
        if (text is not null && text.Any(char.IsControl))
        {
            ctx.Error(IisParseCodes.InvalidIisSetting, $"'{map.Path}.{key}' has a control character.", map.Get(key)!);
            return null;
        }

        return text;
    }

    private static IisHandlerSpec? ReadIisHandler(ParseContext ctx, YamlNode item, string parent)
    {
        if (!AsMap(ctx, item, parent + ".handlers", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, parent + ".handlers[]", "name", "path", "verb", "type", "modules", "scriptProcessor", "resourceType", "preCondition");
        var name = IisText(ctx, map, "name", required: true);
        var path = IisText(ctx, map, "path", required: true);
        var type = IisText(ctx, map, "type", required: false);
        var modules = IisText(ctx, map, "modules", required: false);
        if (type is null && modules is null)
        {
            ctx.Error(IisParseCodes.InvalidIisSetting, "A handler needs 'type' (a managed handler) or 'modules' (for example IsapiModule).", node);
            return null;
        }

        var resourceType = map.Get("resourceType") is null ? null : MapReader.Display(map.Enum("resourceType", IisResourceType.Unspecified));
        return name is null || path is null
            ? null
            : new IisHandlerSpec(name, path)
            {
                Verb = IisText(ctx, map, "verb", required: false) ?? "*",
                Type = type,
                Modules = modules,
                ScriptProcessor = IisText(ctx, map, "scriptProcessor", required: false),
                ResourceType = resourceType,
                PreCondition = IisText(ctx, map, "preCondition", required: false),
            };
    }

    private static IisModuleSpec? ReadIisModule(ParseContext ctx, YamlNode item, string parent)
    {
        if (!AsMap(ctx, item, parent + ".modules", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, parent + ".modules[]", "name", "type", "preCondition");
        var name = IisText(ctx, map, "name", required: true);
        var type = IisText(ctx, map, "type", required: true);
        return name is null || type is null ? null : new IisModuleSpec(name, type) { PreCondition = IisText(ctx, map, "preCondition", required: false) };
    }

    private static IisRewriteRuleSpec? ReadIisRewriteRule(ParseContext ctx, YamlNode item, string parent)
    {
        if (!AsMap(ctx, item, parent + ".rewriteRules", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, parent + ".rewriteRules[]", "name", "url", "action", "to", "redirectType", "ignoreCase", "appendQueryString",
            "stopProcessing", "conditions");
        var name = IisText(ctx, map, "name", required: true);
        var url = IisText(ctx, map, "url", required: true);
        var action = map.Enum("action", IisRewriteAction.Rewrite);
        var to = IisText(ctx, map, "to", required: false);
        if (action == IisRewriteAction.AbortRequest ? to is not null : to is null)
        {
            ctx.Error(IisParseCodes.InvalidRewriteRule,
                action == IisRewriteAction.AbortRequest ? "An abortRequest rule has no 'to'." : $"A {MapReader.Display(action)} rule needs 'to', for example https://{{HTTP_HOST}}/{{R:1}}.",
                map.Get("to") ?? node);
            return null;
        }

        if (map.Get("redirectType") is { } redirectNode && action != IisRewriteAction.Redirect)
        {
            ctx.Error(IisParseCodes.InvalidRewriteRule, "'redirectType' only applies to a redirect rule.", redirectNode);
        }

        var conditions = ReadList(map.Seq("conditions"), n => ReadIisCondition(ctx, n, parent));
        return name is null || url is null
            ? null
            : new IisRewriteRuleSpec(name, url)
            {
                Action = MapReader.Display(action),
                To = to,
                RedirectType = MapReader.Display(map.Enum("redirectType", IisRedirectType.Permanent)),
                IgnoreCase = map.Bool("ignoreCase", true),
                AppendQueryString = map.Bool("appendQueryString", true),
                StopProcessing = map.Bool("stopProcessing", false),
                Conditions = conditions,
            };
    }

    private static IisRewriteConditionSpec? ReadIisCondition(ParseContext ctx, YamlNode item, string parent)
    {
        if (!AsMap(ctx, item, parent + ".rewriteRules[].conditions", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, parent + ".rewriteRules[].conditions[]", "input", "pattern", "negate");
        var input = IisText(ctx, map, "input", required: true);
        var pattern = IisText(ctx, map, "pattern", required: true);
        return input is null || pattern is null ? null : new IisRewriteConditionSpec(input, pattern, map.Bool("negate", false));
    }
}
