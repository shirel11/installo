using System.Text.Json;
using System.Text.Json.Serialization;
using Installo.Core.Analysis;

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
                o.WriteLine($"Error:    {e.Code}: {Shorten(e.Message)}");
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

    /// <summary>Checks an installed product (read only). Exit code 0 when healthy, 1 when a problem was found.</summary>
    public static int Doctor(CommandContext ctx)
    {
        if (ctx.Args.Positionals.Count != 1)
        {
            ctx.Err.WriteLine("error: doctor needs exactly one argument: a product code, UpgradeCode or product name.");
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

    private static string Shorten(string s) => s.Length <= 200 ? s : s[..200] + "...";
}
