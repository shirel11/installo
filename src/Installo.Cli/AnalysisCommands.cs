using System.Text.Json;
using System.Text.Json.Serialization;
using Installo.Core.Analysis;
using Installo.Core.Detect;
using Installo.Core.Msi;

namespace Installo.Cli;

internal static partial class Commands
{
    private static readonly JsonSerializerOptions AnalysisJson = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Analyzes a verbose MSI log. Exit code 0 when the operation succeeded, 1 otherwise.</summary>
    public static int Log(CommandContext ctx)
    {
        if (ctx.Args.Positionals.Count != 1)
        {
            ctx.Err.WriteLine("error: log needs exactly one argument: the path of a verbose log (msiexec /l*v).");
            return 1;
        }

        var path = Path.GetFullPath(ctx.Args.Positionals[0]);
        if (!File.Exists(path))
        {
            ctx.Err.WriteLine($"error: file not found: {ctx.Printer.RelativePath(path)}");
            return 1;
        }

        var a = MsiLogAnalyzer.Analyze(path);
        if (ctx.Json)
        {
            ctx.Out.WriteLine(JsonSerializer.Serialize(a, AnalysisJson));
            return a.Succeeded ? 0 : 1;
        }

        var o = ctx.Out;
        var product = a.Product is null ? "(unknown product)" : $"{a.Product} {a.ProductVersion}".Trim();
        o.WriteLine($"Log:      {ctx.Printer.RelativePath(path)}");
        o.WriteLine($"Product:  {product}");
        var exit = a.ExitCode is { } c ? $" (exit code {c})" : "";
        o.WriteLine(a.Outcome switch
        {
            LogOutcome.Succeeded => ctx.Printer.Success($"Result:   Succeeded{exit}"),
            LogOutcome.SucceededRebootRequired => ctx.Printer.Success($"Result:   Succeeded, restart required{exit}"),
            LogOutcome.Failed => ctx.Printer.Failure($"Result:   Failed{exit}"),
            _ => "Result:   Unknown (the log has no final result; it may be truncated)",
        });

        if (a.Outcome == LogOutcome.Failed)
        {
            if (a.FailingAction is not null)
            {
                var ca = a.FailingCustomAction is null ? "" : $" (custom action {a.FailingCustomAction}{(string.IsNullOrEmpty(a.FailingCustomActionLocation) ? "" : ", " + a.FailingCustomActionLocation)})";
                o.WriteLine($"Failed in: {a.FailingAction}{ca}, log line {a.FailureLine}");
            }

            if (a.PrimaryError is { } e)
                o.WriteLine(e.Code == MsiLogAnalyzer.LaunchConditionCode
                    ? $"Blocked:  {Shorten(e.Message)}"
                    : $"Error:    {e.Code}: {Shorten(e.Message)}");
            if (a.Explanation is { } x)
            {
                o.WriteLine($"Meaning:  {x.Title}. {x.Explanation}");
                o.WriteLine($"Fix:      {x.Fix}");
            }

            if (a.ExitCodeExplanation is { } xe)
                o.WriteLine($"Exit {xe.Code}: {xe.Title}. {xe.Explanation}");
        }

        if (a.RebootRequired)
            o.WriteLine("Restart:  a restart is required.");
        if (a.FilesInUse.Count > 0)
            o.WriteLine($"In use:   {string.Join(", ", a.FilesInUse.Take(5).Select(f => f.Process is null ? f.File : $"{f.File} ({f.Process})"))}");

        if (a.SlowestActions.Count > 0)
        {
            o.WriteLine("Slowest actions:");
            foreach (var s in a.SlowestActions.Take(ctx.Verbose ? 10 : 5))
                o.WriteLine($"  {s.Elapsed.TotalSeconds,5:0}s  {s.Name}");
        }

        if (ctx.Verbose)
        {
            foreach (var p in a.Phases)
                o.WriteLine($"Phase {p.Name}: {p.Lines} lines, returned {p.ReturnCode?.ToString() ?? "n/a"}");
            if (a.Errors.Count > 0)
            {
                o.WriteLine("Errors:");
                foreach (var e in a.Errors)
                    o.WriteLine($"  line {e.Line}: {e.Code} {Shorten(e.Message)}");
            }

            if (a.LinesBeforeFailure.Count > 0)
            {
                o.WriteLine("Last lines before the failure:");
                foreach (var l in a.LinesBeforeFailure)
                    o.WriteLine("  " + l);
            }

            if (a.Properties.Count > 0)
            {
                o.WriteLine("Properties:");
                foreach (var p in a.Properties)
                    o.WriteLine($"  [{p.Scope}] {p.Name} = {p.Value}");
            }
        }
        else
        {
            o.WriteLine("Full details: run with --verbose");
        }

        return a.Succeeded ? 0 : 1;
    }

    /// <summary>Without an argument checks that this machine has the tools Installo needs; with a product checks that installed product (both read only). Exit code 0 when healthy, 1 when a problem was found.</summary>
    public static int Doctor(CommandContext ctx)
    {
        if (ctx.Args.Positionals.Count == 0)
            return EnvironmentDoctorReport(ctx);

        if (ctx.Args.Positionals.Count != 1)
        {
            ctx.Err.WriteLine("error: doctor takes no argument (checks this machine) or one: a product code, UpgradeCode or product name.");
            return 1;
        }

        var r = InstalledProductInspector.Inspect(ctx.Args.Positionals[0]);
        if (ctx.Json)
        {
            ctx.Out.WriteLine(JsonSerializer.Serialize(r, AnalysisJson));
            return r.Healthy ? 0 : 1;
        }

        var o = ctx.Out;
        if (!r.Found)
        {
            o.WriteLine(ctx.Printer.Failure($"Not installed: {r.Query}"));
        }
        else
        {
            o.WriteLine($"Product:       {r.ProductName} {r.Version} {r.ProductCode}");
            o.WriteLine($"State:         {r.State} ({r.Context})");
            o.WriteLine($"Cached MSI:    {r.LocalPackage} ({(r.LocalPackageExists ? "present" : "MISSING")})");
            if (r.InstallLocation is not null)
                o.WriteLine($"Location:      {r.InstallLocation}");
            if (r.UpgradeCode is not null)
                o.WriteLine($"UpgradeCode:   {r.UpgradeCode}");
            foreach (var s in r.Sources)
                o.WriteLine($"Source:        {s}");
            o.WriteLine($"Components:    {r.ComponentsChecked} checked, {r.BrokenComponentCount} broken");
            foreach (var b in r.BrokenComponents.Take(ctx.Verbose ? 50 : 5))
                o.WriteLine($"  {b.State,-12} {b.Name} {b.ComponentId}");
            if (r.Arp is { } arp)
                o.WriteLine($"ARP entry:     {arp.RegistryPath}");
        }

        foreach (var d in r.Diagnostics)
            o.WriteLine($"{d.Severity.ToString().ToLowerInvariant()} {d.Code}: {d.Message}");
        o.WriteLine(r.Healthy ? ctx.Printer.Success("Healthy") : ctx.Printer.Failure("Problems found"));
        if (!ctx.Verbose)
            o.WriteLine("Full details: run with --verbose");
        return r.Healthy ? 0 : 1;
    }

    private static int EnvironmentDoctorReport(CommandContext ctx)
    {
        var report = EnvironmentDoctor.Run();
        if (ctx.Json)
        {
            ctx.Out.WriteLine(JsonSerializer.Serialize(report, AnalysisJson));
            return report.Healthy ? 0 : 1;
        }

        foreach (var c in report.Checks)
        {
            var mark = c.Status switch { "ok" => "ok     ", "warning" => "missing", _ => "info   " };
            ctx.Out.WriteLine($"{mark}  {c.Title}: {c.Detail}");
            if (c.Status == "warning")
            {
                ctx.Out.WriteLine($"         needed for: {c.Needed}");
                ctx.Out.WriteLine($"         fix: {c.Fix}");
            }
        }

        ctx.Out.WriteLine(report.Healthy ? ctx.Printer.Success("Everything Installo needs was found") : ctx.Printer.Failure("Some tools are missing (see above); only the commands named there are affected"));
        return report.Healthy ? 0 : 1;
    }

    /// <summary>Suggests YAML for a publish folder: prerequisites, a service, firewall rules, a license, shortcuts, config edits and signing. Reads files only. Exit code 0 on success, 1 when the input is not usable.</summary>
    public static int Suggest(CommandContext ctx)
    {
        if (ctx.Args.Positionals.Count != 1)
        {
            ctx.Err.WriteLine("error: suggest needs exactly one argument: the publish folder.");
            return 1;
        }

        var folder = Path.GetFullPath(ctx.Args.Positionals[0]);
        if (!Directory.Exists(folder))
        {
            ctx.Err.WriteLine($"error: folder not found: {ctx.Printer.RelativePath(folder)}");
            return 1;
        }

        IReadOnlyList<Suggestion> suggestions;
        try
        {
            suggestions = SuggestionEngine.Suggest(folder, ctx.Args.Get("project"), ctx.Args.Get("yaml-dir"));
        }
        catch (ProjectInspectionException ex)
        {
            ctx.Err.WriteLine($"error: {ex.Message}");
            return 1;
        }

        if (ctx.Json)
        {
            ctx.Out.WriteLine(JsonSerializer.Serialize(suggestions, AnalysisJson));
            return 0;
        }

        if (suggestions.Count == 0)
        {
            ctx.Out.WriteLine("Nothing to suggest.");
            return 0;
        }

        foreach (var s in suggestions)
        {
            ctx.Out.WriteLine($"[{s.Confidence}] {s.Kind}: {s.Title}");
            ctx.Out.WriteLine($"  {s.Reason}");
            foreach (var line in s.Yaml.TrimEnd().Split('\n'))
                ctx.Out.WriteLine("    " + line);
            ctx.Out.WriteLine();
        }

        ctx.Out.WriteLine($"{suggestions.Count} suggestion(s). Merge the snippets you want into installo.yaml.");
        return 0;
    }

    /// <summary>Describes any MSI in plain language (read only). Exit code 0 on success, 1 when the file is missing or not an MSI.</summary>
    public static int Explain(CommandContext ctx)
    {
        if (ctx.Args.Positionals.Count != 1)
        {
            ctx.Err.WriteLine("error: explain needs exactly one argument: the path of an MSI file.");
            return 1;
        }

        var path = Path.GetFullPath(ctx.Args.Positionals[0]);
        if (!File.Exists(path))
        {
            ctx.Err.WriteLine($"error: file not found: {ctx.Printer.RelativePath(path)}");
            return 1;
        }

        MsiExplanation e;
        try
        {
            e = MsiExplainer.Explain(path);
        }
        catch (MsiException ex)
        {
            ctx.Err.WriteLine($"error: not a readable MSI: {ctx.Printer.RelativePath(path)}: {ex.Message}");
            return 1;
        }

        if (ctx.Json)
        {
            ctx.Out.WriteLine(JsonSerializer.Serialize(e, AnalysisJson));
            return 0;
        }

        var o = ctx.Out;
        o.WriteLine($"MSI:           {e.FileName}");
        o.WriteLine($"Product:       {e.ProductName} {e.Version}".TrimEnd());
        o.WriteLine($"Manufacturer:  {e.Manufacturer}");
        o.WriteLine($"ProductCode:   {e.ProductCode}");
        o.WriteLine($"UpgradeCode:   {e.UpgradeCode}");
        if (e.CreatedBy is not null)
            o.WriteLine($"Created by:    {e.CreatedBy}");
        o.WriteLine($"Installs for:  {e.ScopeNote}");
        o.WriteLine($"Platform:      {e.Platform}");
        o.WriteLine($"Install to:    {e.InstallFolder ?? "(no INSTALLDIR; see the Directory table)"}");
        o.WriteLine($"Contents:      {e.FileCount} file(s), {FormatSize(e.TotalSizeBytes)}, {e.ComponentCount} component(s)");
        o.WriteLine($"Signed:        {(e.Signature.Signed ? "yes (signature present, not verified here)" : "no")}");

        Section(o, "Features", e.Features.Select(f => $"{f.Id}{(f.Title is null ? "" : $" ({f.Title})")}: {f.Components} component(s){(f.Level == 0 ? ", disabled" : "")}{(f.Parent is null ? "" : $", under {f.Parent}")}"));
        Section(o, "Shortcuts", e.Shortcuts.Select(s => $"{s.Name} in {s.Location}"));
        Section(o, "Services installed", e.ServicesInstalled.Select(s => $"{s.Name}: {s.StartType}, runs as {s.Account}{(s.Dependencies.Count > 0 ? ", needs " + string.Join(", ", s.Dependencies) : "")}"));
        Section(o, "Services controlled", e.ServicesControlled.Select(s => $"{s.Name}: {string.Join(", ", s.Actions)}"));
        Section(o, "Registry", e.Registry.Total == 0 ? [] : [$"{e.Registry.Total} value(s): {string.Join(", ", e.Registry.ByRoot.Select(kv => $"{kv.Key} {kv.Value}"))}"]);
        if (e.Checks.Count > 0)
            Section(o, "Checks", e.Checks);
        if (e.Steps.Count > 0)
            Section(o, "Steps", e.Steps);
        Section(o, "Environment", e.Environment.Select(v => $"{v.Name} {v.Action}{(v.Value is null ? "" : $": {v.Value}")}"));

        if (e.CustomActions.Count > 0)
        {
            o.WriteLine("Custom actions:");
            foreach (var group in e.CustomActions.GroupBy(a => a.Risk).OrderByDescending(g => g.Key))
            {
                var label = group.Key switch
                {
                    ActionRisk.High => "High risk (runs code as SYSTEM)",
                    ActionRisk.Medium => "Medium (runs code as the installing user)",
                    _ => "Low (sets values only)",
                };
                o.WriteLine($"  {label}: {group.Count()}");
                foreach (var a in group.Take(ctx.Verbose ? int.MaxValue : 10))
                {
                    var how = $"{a.Kind}{(a.EmbeddedBinary ? " from embedded binary" : "")}, {a.Timing.ToLowerInvariant()}{(a.Scheduled ? "" : ", not scheduled")}";
                    o.WriteLine($"    {a.Name}: {how}{(ctx.Verbose && a.Target is not null ? $" [{a.Target}]" : "")}");
                }

                if (!ctx.Verbose && group.Count() > 10)
                    o.WriteLine($"    ... {group.Count() - 10} more (use --verbose)");
            }
        }

        if (e.EmbeddedBinaries.Count > 0)
            o.WriteLine($"Embedded binaries: {e.EmbeddedBinaries.Count} ({string.Join(", ", e.EmbeddedBinaries.Take(8))}{(e.EmbeddedBinaries.Count > 8 ? ", ..." : "")})");
        Section(o, "Launch conditions", e.LaunchConditions.Select(c => c.Message is null ? c.Condition : $"{c.Condition} - {c.Message}"));
        Section(o, "Upgrade behavior", e.Upgrades.Select(u => u.Summary));
        Section(o, "Restart", e.RebootHints);

        if (e.PublicProperties.Count > 0)
        {
            o.WriteLine("Properties you can set on the command line:");
            foreach (var p in e.PublicProperties.Take(ctx.Verbose ? int.MaxValue : 15))
                o.WriteLine($"  {p.Name}{(p.Default is null ? "" : $" (default {p.Default})")}");
            if (!ctx.Verbose && e.PublicProperties.Count > 15)
                o.WriteLine($"  ... {e.PublicProperties.Count - 15} more (use --verbose)");
        }

        o.WriteLine("Silent install:");
        o.WriteLine($"  {e.SilentInstall}");
        o.WriteLine("Silent uninstall:");
        o.WriteLine($"  {e.SilentUninstall}");
        foreach (var d in e.Diagnostics)
            o.WriteLine($"{d.Severity.ToString().ToLowerInvariant()} {d.Code}: {d.Message}");
        return 0;
    }

    private static void Section(TextWriter o, string title, IEnumerable<string> lines)
    {
        var list = lines.ToList();
        if (list.Count == 0)
            return;
        o.WriteLine($"{title}:");
        foreach (var l in list)
            o.WriteLine($"  {l}");
    }

    private static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} bytes",
        < 1024 * 1024 => $"{bytes / 1024.0:0.#} KB",
        < 1024L * 1024 * 1024 => $"{bytes / 1024.0 / 1024:0.#} MB",
        _ => $"{bytes / 1024.0 / 1024 / 1024:0.#} GB",
    };

    private static string Shorten(string s) => s.Length <= 200 ? s : s[..200] + "...";
}
