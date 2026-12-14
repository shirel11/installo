using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Msi.Schema;

namespace Installo.Core.Build;

/// <summary>Event Log sources (<c>eventLogs:</c> in the YAML file).</summary>
/// <remarks>
/// A source is registered the way <c>EventLog.CreateEventSource</c> does: Registry rows under
/// <c>HKLM\SYSTEM\CurrentControlSet\Services\EventLog\&lt;log&gt;\&lt;source&gt;</c> with <c>EventMessageFile</c>, <c>TypesSupported</c> (7: error, warning,
/// information) and optionally <c>CategoryCount</c> and <c>CategoryMessageFile</c>. A custom log needs nothing more: the Event Log service creates
/// the log the first time it reads the new key (it may need a restart of the service or the machine, and the first events can be lost until then).
/// Uninstall removes the source key (the "-" Registry row). The log key itself is never written or deleted by the package, so a log that
/// existed before, or that holds events, stays. Per-machine packages only: HKLM is not writable for a per-user install.
/// </remarks>
internal sealed partial class PackagePlanner
{
    private const string EventLogKey = @"SYSTEM\CurrentControlSet\Services\EventLog\";

    private static readonly HashSet<string> BuiltInLogs = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Setup", "HardwareEvents", "ForwardedEvents", "Windows PowerShell", "Internet Explorer", "Key Management Service", "OAlerts",
    };

    private void BuildEventLogs()
    {
        if (_project.EventLogs.Count == 0)
        {
            return;
        }

        if (_project.Scope != InstallScope.PerMachine)
        {
            Report(Severity.Error, IniEventLogCodes.EventNeedsPerMachine,
                "Event Log sources are registered under HKEY_LOCAL_MACHINE, so they need a per-machine package. Set 'scope: perMachine', or remove 'eventLogs'.");
            return;
        }

        var customLogs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var spec in _project.EventLogs.OrderBy(s => s.Log, StringComparer.OrdinalIgnoreCase).ThenBy(s => s.Source, StringComparer.OrdinalIgnoreCase))
        {
            var what = $"The event source '{spec.Source}'";
            var feature = ResolveFeature(spec.Feature, what);
            var key = EventLogKey + Names.EscapeFormatted(spec.Log) + @"\" + Names.EscapeFormatted(spec.Source);
            if (key.Length > 255)
            {
                Report(Severity.Error, IniEventLogCodes.EventKeyTooLong, $"{what} gives a registry key longer than 255 characters. Use a shorter log or source name.");
                continue;
            }

            var messageFile = ResolveEventFile(spec.MessageFile, "messageFile", what);
            var categoryFile = spec.CategoryCount is null ? null : ResolveEventFile(spec.CategoryMessageFile ?? spec.MessageFile, "categoryMessageFile", what);
            if (feature is null || messageFile is null || (spec.CategoryCount is not null && categoryFile is null))
            {
                continue;
            }

            var componentId = Claim(_componentIds, $"c_evt_{spec.Log}_{spec.Source}");
            var values = new List<(string Name, string? Value)> { ("EventMessageFile", messageFile), ("TypesSupported", "#7") };
            if (spec.CategoryCount is { } count)
            {
                values.Add(("CategoryCount", "#" + count));
                values.Add(("CategoryMessageFile", categoryFile));
            }

            // The key row ("-") makes the installer delete the source key on uninstall; it must not be the key path, so it goes last.
            values.Add(("-", null));
            var ids = new List<string>();
            foreach (var (name, value) in values)
            {
                ids.Add(Claim(_otherIds, $"reg_evt_{spec.Log}_{spec.Source}_{name}"));
                _rows.Add(MsiTables.Registry, ids[^1], 2, key, name, value, componentId);
            }

            _rows.Add(MsiTables.Component, componentId, ComponentGuid($"eventlog|{spec.Log}|{spec.Source}"), "INSTALLDIR", ComponentAttributes(true), null, ids[0]);
            _rows.Add(MsiTables.FeatureComponents, feature, componentId);

            if (BuiltInLogs.Contains(spec.Log))
            {
                Report(Severity.Warning, IniEventLogCodes.EventBuiltInLog,
                    $"{what} is registered in the built-in log '{spec.Log}'. Windows components write there too; use 'Application' or a custom log of your own.");
            }
            else if (!spec.Log.Equals(EventLogSpec.DefaultLog, StringComparison.OrdinalIgnoreCase) && customLogs.Add(spec.Log))
            {
                Report(Severity.Info, IniEventLogCodes.EventCustomLog,
                    $"The custom log '{spec.Log}' is created by Windows when the Event Log service next reads the new source key: events written before a restart of the service (or the machine) can be lost. Its first 8 characters must differ from every other log.");
            }
        }
    }

    /// <summary>Registry value text (expandable string) for a message file: the .NET messages DLL, a literal path, or an installed file.</summary>
    private string? ResolveEventFile(string text, string field, string what)
    {
        if (text.Equals(EventLogSpec.DotNetMessageFile, StringComparison.OrdinalIgnoreCase))
        {
            return @"#%%SystemRoot%\Microsoft.NET\" + (Is64Bit ? "Framework64" : "Framework") + @"\v4.0.30319\EventLogMessages.dll";
        }

        var trimmed = text.Trim();
        if (trimmed.Contains('%') || trimmed.StartsWith(@"\\", StringComparison.Ordinal) || (trimmed.Length > 2 && char.IsAsciiLetter(trimmed[0]) && trimmed[1] == ':'))
        {
            return "#%" + Names.EscapeFormatted(trimmed);
        }

        var file = FindFile(trimmed);
        if (file is null)
        {
            Report(Severity.Error, IniEventLogCodes.EventMessageFileNotInstalled,
                $"{what} uses '{trimmed}' as {field}, which is not among the installed files. Use the path relative to the install folder (for example bin\\Messages.dll), a literal path such as %SystemRoot%\\..., or 'dotnet' for the .NET EventLogMessages.dll.");
            return null;
        }

        return "#%" + InstalledPath(file);
    }
}
