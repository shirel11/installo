using Installo.Core.Import;
using Installo.Core.Import.Inno;
using Installo.Core.Import.Vdproj;
using Installo.Core.Import.Wix;

namespace Installo.Core.Authoring;

/// <summary>Runs one of the importers by name. Shared by <c>installo import</c> and the server method <c>installo/import</c>.</summary>
public static class ImportRunner
{
    /// <summary>The import kinds: <c>wix</c>, <c>msi</c>, <c>inno</c> and <c>vdproj</c>.</summary>
    public static readonly IReadOnlyList<string> Kinds = ["wix", "msi", "inno", "vdproj"];

    /// <summary>True when <paramref name="kind"/> is one of <see cref="Kinds"/>.</summary>
    public static bool IsKnown(string kind) => Kinds.Contains(kind);

    /// <summary>Imports <paramref name="input"/> and returns the generated YAML, the report and the diagnostics. Nothing is written.</summary>
    /// <param name="kind">One of <see cref="Kinds"/>.</param>
    /// <param name="input">The WiX source, Inno script, .vdproj file or MSI (a folder is accepted by the importers that scan one).</param>
    /// <param name="outputFolder">Folder where the YAML will be saved; relative paths in the YAML are computed against it.</param>
    /// <param name="yamlName">File name of the YAML.</param>
    public static ImportResult Run(string kind, string input, string outputFolder, string yamlName) => kind switch
    {
        "wix" => WixImporter.Import(input, new WixImportOptions(outputFolder, null, yamlName)),
        "inno" => InnoImporter.Import(input, new InnoImportOptions(outputFolder, null, yamlName)),
        "vdproj" => VdprojImporter.Import(input, new VdprojImportOptions(outputFolder, yamlName)),
        "msi" => MsiImporter.Import(input, new MsiImportOptions(outputFolder, yamlName)),
        _ => throw new ArgumentException($"Unknown import kind '{kind}'.", nameof(kind)),
    };
}
