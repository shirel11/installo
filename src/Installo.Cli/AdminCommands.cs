using System.Text.Json;
using Installo.Core.Authoring;
using Installo.Core.Diagnostics;
using Installo.Core.Msi;
using Installo.Core.Patching;
using Installo.Core.Transforms;

namespace Installo.Cli;

/// <summary>IT admin commands: transforms (MST) and patches (MSP).</summary>
internal static partial class Commands
{
    /// <summary>Creates a transform (<c>transform &lt;msi&gt; -o x.mst</c>) or lists what one changes (<c>transform show &lt;mst&gt; --msi &lt;msi&gt;</c>).</summary>
    public static int Transform(CommandContext ctx)
    {
        var args = ctx.Args;
        if (args.Positionals.Count > 0 && args.Positionals[0] == "show")
            return TransformShow(ctx);

        if (IsYaml(args))
            return Build(ctx);

        if (args.Positionals.Count != 1 || args.Get("output") is not { } output)
        {
            ctx.Err.WriteLine("error: transform needs an MSI and an output: transform <product.msi> -o custom.mst [--set PROP=value]... [--disable-feature F] [--from customized.msi].");
            return 1;
        }

        var msi = Path.GetFullPath(args.Positionals[0]);
        var mst = Path.GetFullPath(output);
        if (!File.Exists(msi))
        {
            ctx.Err.WriteLine($"error: file not found: {ctx.Printer.RelativePath(msi)}");
            return 1;
        }

        var properties = new List<KeyValuePair<string, string>>();
        foreach (var item in args.GetAll("set"))
        {
            var eq = item.IndexOf('=');
            if (eq <= 0)
            {
                ctx.Err.WriteLine($"error: --set expects PROPERTY=value, got '{item}'.");
                return 1;
            }

            properties.Add(new(item[..eq], item[(eq + 1)..]));
        }

        var scope = AdminOperations.ParseTransformScope(args.Get("applies-to"));
        if (scope is null)
        {
            ctx.Err.WriteLine("error: --applies-to must be exact, family or any.");
            return 1;
        }

        var (all, created) = AdminOperations.CreateTransform(
            new TransformRequest(msi, mst)
            {
                Properties = properties,
                DisabledFeatures = args.GetAll("disable-feature"),
                FromMsi = args.Get("from") is { } from ? Path.GetFullPath(from) : null,
                Scope = scope.Value,
            },
            !args.Has("no-ice"),
            args.Get("cub"));
        if (created)
            ctx.Progress($"Wrote {ctx.Printer.RelativePath(mst)}");

        ctx.Print(all);
        var failed = HasErrors(all, false);
        ctx.Summary(failed
            ? ctx.Printer.Failure($"Transform failed ({DiagnosticPrinter.Counts(all)})")
            : ctx.Printer.Success($"Transform created ({DiagnosticPrinter.Counts(all)})"));
        return failed ? 1 : 0;
    }

    /// <summary>True when the only argument is a YAML file: the command then runs the build, which writes the YAML transforms and patch.</summary>
    private static bool IsYaml(ParsedArgs args) =>
        args.Positionals.Count == 1 && Path.GetExtension(args.Positionals[0]) is ".yaml" or ".yml";

    private static int TransformShow(CommandContext ctx)
    {
        if (ctx.Args.Positionals.Count != 2 || ctx.Args.Get("msi") is not { } msiArg)
        {
            ctx.Err.WriteLine("error: usage: transform show <custom.mst> --msi <product.msi>.");
            return 1;
        }

        var mst = Path.GetFullPath(ctx.Args.Positionals[1]);
        var msi = Path.GetFullPath(msiArg);
        foreach (var file in new[] { mst, msi })
        {
            if (!File.Exists(file))
            {
                ctx.Err.WriteLine($"error: file not found: {ctx.Printer.RelativePath(file)}");
                return 1;
            }
        }

        try
        {
            var changes = TransformInspector.Show(msi, mst);
            if (ctx.Json)
            {
                ctx.Out.WriteLine(JsonSerializer.Serialize(changes, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
                return 0;
            }

            var info = TransformInspector.ReadInfo(mst);
            ctx.Out.WriteLine($"Validation: product code {CheckedText(info.ChecksProductCode)}, upgrade code {CheckedText(info.ChecksUpgradeCode)}, version {CheckedText(info.ChecksVersion)}");
            if (changes.Count == 0)
            {
                ctx.Out.WriteLine("The transform changes nothing in this MSI.");
                return 0;
            }

            var rows = changes.Select(c => new[] { c.Table, c.Row, c.Column, ShortCell(c.Current), ShortCell(c.Data) }).ToList();
            string[] header = ["Table", "Row", "Column", "Current", "New"];
            var widths = header.Select((h, i) => Math.Max(h.Length, rows.Max(r => r[i].Length))).ToArray();
            string Line(string[] cells) => string.Join("  ", cells.Select((c, i) => c.PadRight(widths[i]))).TrimEnd();
            ctx.Out.WriteLine(Line(header));
            ctx.Out.WriteLine(string.Join("  ", widths.Select(w => new string('-', w))));
            foreach (var row in rows)
                ctx.Out.WriteLine(Line(row));
            ctx.Out.WriteLine($"{changes.Count} change(s).");
            return 0;
        }
        catch (MsiException ex)
        {
            ctx.Err.WriteLine($"error: {TransformCodes.ApplyFailed}: {ex.Message}");
            return 1;
        }
    }

    private static string CheckedText(bool value) => value ? "checked" : "not checked";

    private static string ShortCell(string text)
    {
        text = text.Replace("\r", " ").Replace("\n", " ");
        return text.Length > 60 ? text[..57] + "..." : text;
    }

    /// <summary>Creates a patch (<c>patch --baseline v1.msi --target v2.msi -o x.msp</c>) or describes one (<c>patch show &lt;msp&gt;</c>).</summary>
    public static int Patch(CommandContext ctx)
    {
        var args = ctx.Args;
        if (args.Positionals.Count > 0 && args.Positionals[0] == "show")
            return PatchShow(ctx);

        if (IsYaml(args))
            return Build(ctx);

        if (args.Positionals.Count != 0 || args.GetAll("baseline").Count == 0 || args.Get("target") is not { } targetArg || args.Get("output") is not { } output)
        {
            ctx.Err.WriteLine("error: patch needs --baseline <v1.msi> --target <v1.1.msi> -o <update.msp>, or an installo.yaml with a 'patch:' section.");
            return 1;
        }

        var baselines = args.GetAll("baseline").Select(Path.GetFullPath).ToList();
        var baseline = baselines[0];
        var target = Path.GetFullPath(targetArg);
        foreach (var file in baselines.Append(target))
        {
            if (!File.Exists(file))
            {
                ctx.Err.WriteLine($"error: file not found: {ctx.Printer.RelativePath(file)}");
                return 1;
            }
        }

        var (result, all) = AdminOperations.CreatePatch(
            new PatchRequest(baseline, target, Path.GetFullPath(output))
            {
                AlignProductCode = args.Has("align-product-code"),
                DisplayName = args.Get("display-name"),
                Description = args.Get("description"),
                MoreInfoUrl = args.Get("more-info-url"),
                Classification = args.Get("classification") ?? "Update",
                PatchWizPath = args.Get("patchwiz"),
                AdditionalBaselines = baselines.Skip(1).ToList(),
                Family = args.Get("family") ?? "InstalloPatch",
                Sequence = args.Get("sequence"),
                Supersede = !args.Has("no-supersede"),
            },
            !args.Has("no-validate"),
            ctx.Progress);
        if (result.Success)
            ctx.Progress($"Wrote {ctx.Printer.RelativePath(result.OutputPath!)}");

        ctx.Print(all);
        var failed = HasErrors(all, false);
        ctx.Summary(failed
            ? ctx.Printer.Failure($"Patch failed ({DiagnosticPrinter.Counts(all)})")
            : ctx.Printer.Success($"Patch created ({DiagnosticPrinter.Counts(all)})"));
        return failed ? 1 : 0;
    }

    private static int PatchShow(CommandContext ctx)
    {
        if (ctx.Args.Positionals.Count != 2)
        {
            ctx.Err.WriteLine("error: usage: patch show <update.msp>.");
            return 1;
        }

        var msp = Path.GetFullPath(ctx.Args.Positionals[1]);
        if (!File.Exists(msp))
        {
            ctx.Err.WriteLine($"error: file not found: {ctx.Printer.RelativePath(msp)}");
            return 1;
        }

        try
        {
            var info = PatchInspector.Read(msp);
            if (ctx.Json)
            {
                ctx.Out.WriteLine(JsonSerializer.Serialize(info, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
                return 0;
            }

            ctx.Out.WriteLine($"Title:          {info.Title}");
            ctx.Out.WriteLine($"Manufacturer:   {info.Manufacturer}");
            ctx.Out.WriteLine($"Description:    {info.Description}");
            ctx.Out.WriteLine($"Patch code:     {info.PatchCode}");
            ctx.Out.WriteLine($"Classification: {info.Classification}");
            ctx.Out.WriteLine($"Removable:      {(info.Metadata.GetValueOrDefault("AllowRemoval") == "1" ? "yes" : "no")}");
            ctx.Out.WriteLine("Targets (ProductCode):");
            foreach (var product in info.TargetProducts)
                ctx.Out.WriteLine($"  {product}");
            ctx.Out.WriteLine("Sequence:");
            if (info.Sequence.Count == 0)
                ctx.Out.WriteLine("  (none)");
            foreach (var row in info.Sequence)
                ctx.Out.WriteLine($"  family {row.Family}, sequence {row.Sequence}, {(row.Attributes == "1" ? "supersedes earlier patches in the family" : "does not supersede")}");
            return 0;
        }
        catch (MsiException ex)
        {
            ctx.Err.WriteLine($"error: {PatchCodes.Unreadable}: {ex.Message}");
            return 1;
        }
    }
}
