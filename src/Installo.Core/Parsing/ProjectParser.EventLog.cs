using Installo.Core.Build;
using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

// Reader for the optional 'eventLogs' section.
public static partial class ProjectParser
{
    // Names Windows reserves for its own logs or for the legacy log files; a source cannot be registered there.
    private static readonly HashSet<string> ReservedLogNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Security", "AppEvent", "SecEvent", "SysEvent",
    };

    private static List<EventLogSpec> ReadEventLogs(ParseContext ctx, YamlSequenceNode? seq, ISet<string> featureIds)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return ReadList(seq, n => ReadEventLog(ctx, n, featureIds, seen));
    }

    private static EventLogSpec? ReadEventLog(ParseContext ctx, YamlNode item, ISet<string> featureIds, ISet<string> seen)
    {
        if (!AsMap(ctx, item, "eventLogs", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "eventLogs[]", "source", "log", "messageFile", "categoryCount", "categoryMessageFile", "feature");
        var source = map.String("source", required: true);
        var log = map.String("log") ?? EventLogSpec.DefaultLog;
        var messageFile = map.String("messageFile", required: true);
        var categoryMessageFile = map.String("categoryMessageFile");
        var feature = CheckFeature(ctx, map, featureIds);
        var ok = source is not null && messageFile is not null;

        if (source is not null && (source.Length > 254 || source.Trim() != source || source.Contains('\\') || source.Any(char.IsControl)))
        {
            ctx.Error(IniEventLogCodes.EventInvalidSource,
                $"Invalid event source '{source}'. Use at most 254 characters, no backslash, no control characters and no leading or trailing spaces.", map.Get("source")!);
            ok = false;
        }

        if (log.Length > 255 || log.Trim() != log || log.Contains('\\') || log.Any(char.IsControl))
        {
            ctx.Error(IniEventLogCodes.EventInvalidLog,
                $"Invalid event log '{log}'. Use at most 255 characters, no backslash, no control characters and no leading or trailing spaces.", map.Get("log") ?? node);
            ok = false;
        }
        else if (ReservedLogNames.Contains(log))
        {
            ctx.Error(IniEventLogCodes.EventInvalidLog,
                $"The event log '{log}' is reserved by Windows; no source can be registered there. Use 'Application' or a custom log name.", map.Get("log") ?? node);
            ok = false;
        }

        int? categoryCount = null;
        if (map.Get("categoryCount") is { } countNode)
        {
            var count = map.Int("categoryCount", 0);
            if (count is < 1 or > 65535)
            {
                ctx.Error(IniEventLogCodes.EventInvalidCategory, $"'eventLogs[].categoryCount' must be a number from 1 to 65535, not {count}.", countNode);
                ok = false;
            }
            else
            {
                categoryCount = count;
            }
        }
        else if (categoryMessageFile is not null)
        {
            ctx.Error(IniEventLogCodes.EventInvalidCategory, "'categoryMessageFile' needs 'categoryCount' to say how many categories the file holds.", map.Get("categoryMessageFile")!);
            ok = false;
        }

        if (ok && !seen.Add(log + "\\" + source))
        {
            ctx.Error(IniEventLogCodes.EventDuplicateSource, $"The event source '{source}' of log '{log}' is registered more than once.", node);
            ok = false;
        }

        return ok ? new EventLogSpec(source!, log, messageFile!, categoryCount, categoryMessageFile, feature) : null;
    }
}
