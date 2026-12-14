namespace Installo.Core.Import;

/// <summary>Options for <see cref="MsiImporter"/>.</summary>
/// <param name="OutputDirectory">Folder the YAML is written to. The extracted files go to a subfolder of it.</param>
/// <param name="YamlFileName">File name of the YAML, used in the report.</param>
/// <param name="ExtractedFolderName">Name of the subfolder that receives the extracted files.</param>
public sealed record MsiImportOptions(string OutputDirectory, string YamlFileName = "installo.yaml", string ExtractedFolderName = "extracted");

/// <summary>
/// Decompiles an existing MSI into an Installo project and extracts its files (from embedded or external cabinets, or from uncompressed source folders).
/// The UpgradeCode is kept as it is: changing it would stop the package from upgrading installed copies.
/// </summary>
public static class MsiImporter
{
    /// <summary>
    /// Decompiles the MSI. Files are written to <see cref="MsiImportOptions.ExtractedFolderName"/> below the output folder;
    /// the YAML and report texts are returned for the caller to write.
    /// </summary>
    /// <param name="msiPath">The .msi file.</param>
    /// <param name="options">Output settings.</param>
    public static ImportResult Import(string msiPath, MsiImportOptions options)
    {
        ArgumentException.ThrowIfNullOrEmpty(msiPath);
        ArgumentNullException.ThrowIfNull(options);
        return new MsiSession(Path.GetFullPath(msiPath), options).Run();
    }
}
