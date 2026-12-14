using System.Text;
using Installo.Core.Import;
using Installo.Core.Import.Inno;
using Installo.Core.Import.Vdproj;
using Installo.Core.Import.Wix;

namespace Installo.Cli;

internal static partial class Commands
{
    /// <summary>Imports a WiX source, an Inno Setup script, a Visual Studio setup project or an existing MSI into an Installo project and writes installo.yaml plus import-report.md.</summary>
    public static int Import(CommandContext ctx)
    {
        if (ctx.Args.Positionals.Count != 2 || ctx.Args.Positionals[0] is not ("wix" or "msi" or "inno" or "vdproj"))
        {
            ctx.Err.WriteLine("error: usage: installo import wix|msi|inno|vdproj <input> [-o <installo.yaml>]");
            return 1;
        }

        var kind = ctx.Args.Positionals[0];
        var input = Path.GetFullPath(ctx.Args.Positionals[1]);
        if (!File.Exists(input) && !Directory.Exists(input))
        {
            ctx.Err.WriteLine($"error: not found: {ctx.Printer.RelativePath(input)}");
            return 1;
        }

        var inputFolder = Directory.Exists(input) ? input : Path.GetDirectoryName(input)!;
        var output = Path.GetFullPath(ctx.Args.Get("output") ?? Path.Combine(inputFolder, "installo.yaml"));
        var outputFolder = Path.GetDirectoryName(output)!;
        var yamlName = Path.GetFileName(output);
        Directory.CreateDirectory(outputFolder);

        var result = kind switch
        {
            "wix" => WixImporter.Import(input, new WixImportOptions(outputFolder, null, yamlName)),
            "inno" => InnoImporter.Import(input, new InnoImportOptions(outputFolder, null, yamlName)),
            "vdproj" => VdprojImporter.Import(input, new VdprojImportOptions(outputFolder, yamlName)),
            _ => MsiImporter.Import(input, new MsiImportOptions(outputFolder, yamlName)),
        };

        ctx.Print(result.Diagnostics);
        if (!result.Success)
        {
            ctx.Summary(ctx.Printer.Failure("Import failed"));
            return 1;
        }

        var utf8 = new UTF8Encoding(false);
        var report = Path.Combine(outputFolder, "import-report.md");
        File.WriteAllText(output, result.Yaml, utf8);
        File.WriteAllText(report, result.Report, utf8);
        ctx.Summary(ctx.Printer.Success($"Wrote {ctx.Printer.RelativePath(output)} and {ctx.Printer.RelativePath(report)}"));
        return 0;
    }
}
