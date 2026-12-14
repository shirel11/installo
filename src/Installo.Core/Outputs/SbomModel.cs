using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Installo.Core.Build;
using Installo.Core.Bundle;
using Installo.Core.Diagnostics;
using Installo.Core.Model;

namespace Installo.Core.Outputs;

/// <summary>An installed file with its hashes and version resource.</summary>
internal sealed record SbomFile(string Path, string Sha256, string Sha1, long Size, string Feature, string? FileVersion, string? ProductVersion, string? Company);

/// <summary>A library found in a <c>.deps.json</c> file.</summary>
internal sealed record SbomLibrary(string Name, string Version, string Source);

/// <summary>A prerequisite or bundle entry the product depends on.</summary>
internal sealed record SbomPrerequisite(string Id, string Name, bool Optional, string? Sha256, string? Url, string? Docs);

/// <summary>Everything an SBOM format needs, collected once.</summary>
internal sealed record SbomModel(
    MsiInfo Info,
    string? Description,
    IReadOnlyList<SbomFile> Files,
    IReadOnlyList<SbomLibrary> Libraries,
    IReadOnlyList<SbomPrerequisite> Prerequisites)
{
    private static readonly string[] PeExtensions = [".exe", ".dll", ".sys", ".ocx", ".scr", ".cpl", ".drv"];

    /// <summary>Collects the model from a project and its MSI. Problems are added to <paramref name="diagnostics"/> as warnings.</summary>
    public static SbomModel Collect(InstalloProject project, MsiInfo info, bool hasProjectFiles, List<Diagnostic> diagnostics)
    {
        var files = new List<SbomFile>();
        var libraries = new Dictionary<string, SbomLibrary>(StringComparer.Ordinal);

        if (!hasProjectFiles)
        {
            diagnostics.Add(new Diagnostic(ExtraOutputCodes.SbomNoFileList, Severity.Info,
                "No project file was given, so the SBOM lists the product and its prerequisites but not the installed files. Pass the installo.yaml to include them."));
        }
        else
        {
            var featureIds = project.Features.Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
            var first = project.Features.Count > 0 ? project.Features[0].Id : FeatureSpec.ImplicitId;
            var harvested = Harvester.Harvest(project, first, featureIds, d => diagnostics.Add(
                new Diagnostic(ExtraOutputCodes.SbomFilesUnavailable, Severity.Warning, "Some installed files are missing from the SBOM: " + d.Message)));
            foreach (var file in harvested)
            {
                try
                {
                    files.Add(Describe(file));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    diagnostics.Add(new Diagnostic(ExtraOutputCodes.SbomFilesUnavailable, Severity.Warning,
                        $"'{file.SourcePath}' could not be hashed and is missing from the SBOM: {ex.Message}"));
                    continue;
                }

                if (file.RelPath.EndsWith(".deps.json", StringComparison.OrdinalIgnoreCase))
                    ReadDeps(file, libraries, diagnostics);
            }
        }

        var prerequisites = project.Prerequisites.Select(Describe).ToList();
        return new SbomModel(info, project.Product.Description, files,
            libraries.Values.OrderBy(l => l.Name, StringComparer.OrdinalIgnoreCase).ThenBy(l => l.Version, StringComparer.Ordinal).ToList(),
            prerequisites);
    }

    private static SbomFile Describe(HarvestedFile file)
    {
        using var stream = File.OpenRead(file.SourcePath);
        using var sha256 = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var sha1 = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        var buffer = new byte[81920];
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            sha256.AppendData(buffer, 0, read);
            sha1.AppendData(buffer, 0, read);
        }

        string? fileVersion = null, productVersion = null, company = null;
        if (PeExtensions.Contains(System.IO.Path.GetExtension(file.RelPath), StringComparer.OrdinalIgnoreCase))
        {
            var version = FileVersionInfo.GetVersionInfo(file.SourcePath);
            fileVersion = Clean(version.FileVersion);
            productVersion = Clean(version.ProductVersion);
            company = Clean(version.CompanyName);
        }

        return new SbomFile(file.RelPath.Replace('\\', '/'), Convert.ToHexString(sha256.GetHashAndReset()).ToLowerInvariant(),
            Convert.ToHexString(sha1.GetHashAndReset()).ToLowerInvariant(), file.Size, file.Feature, fileVersion, productVersion, company);
    }

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    private static void ReadDeps(HarvestedFile file, Dictionary<string, SbomLibrary> libraries, List<Diagnostic> diagnostics)
    {
        try
        {
            using var stream = File.OpenRead(file.SourcePath);
            using var document = JsonDocument.Parse(stream, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            if (!document.RootElement.TryGetProperty("libraries", out var list) || list.ValueKind != JsonValueKind.Object)
                return;

            foreach (var entry in list.EnumerateObject())
            {
                var type = entry.Value.TryGetProperty("type", out var t) ? t.GetString() : null;
                if (type is not ("package" or "runtimepack"))
                    continue;

                var slash = entry.Name.LastIndexOf('/');
                if (slash <= 0)
                    continue;

                var name = entry.Name[..slash];
                if (type == "runtimepack" && name.StartsWith("runtimepack.", StringComparison.OrdinalIgnoreCase))
                    name = name["runtimepack.".Length..];
                var version = entry.Name[(slash + 1)..];
                libraries.TryAdd(name + "@" + version, new SbomLibrary(name, version, file.RelPath.Replace('\\', '/')));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            diagnostics.Add(new Diagnostic(ExtraOutputCodes.SbomDepsUnreadable, Severity.Warning,
                $"'{file.RelPath}' could not be read, so its libraries are missing from the SBOM: {ex.Message}"));
        }
    }

    private static SbomPrerequisite Describe(PrerequisiteSpec spec)
    {
        if (spec.IsCustom)
            return new SbomPrerequisite(spec.Id, spec.Name!, spec.Optional, spec.Sha256?.ToLowerInvariant(), spec.Url, null);

        var entry = PrerequisiteCatalog.Default.Find(spec.Id);
        return new SbomPrerequisite(entry?.Id ?? spec.Id, entry?.DisplayName ?? spec.Id, spec.Optional, null, null, entry?.Docs);
    }
}
