using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Installo.Core.Diagnostics;
using Installo.Core.Ids;
using Installo.Core.Model;

namespace Installo.Core.Outputs;

/// <summary>Options for <see cref="SbomWriter"/>.</summary>
/// <param name="Format">Which formats to write.</param>
/// <param name="Timestamp">Creation time to record. Null writes no timestamp (SPDX, which requires one, gets <c>1970-01-01T00:00:00Z</c>), so the output is reproducible.</param>
public sealed record SbomOptions(SbomFormat Format = SbomFormat.CycloneDx, DateTimeOffset? Timestamp = null);

/// <summary>
/// Writes a software bill of materials for a built MSI: CycloneDX 1.5 and/or SPDX 2.3 JSON. The product is the main component,
/// the installed files (SHA-256, version resource) and the prerequisites are its parts, and the libraries listed in any installed
/// <c>.deps.json</c> are its NuGet dependencies. The output is deterministic: no timestamp unless one is given.
/// </summary>
public static class SbomWriter
{
    /// <summary>Namespace of the UUIDv5 serial numbers.</summary>
    public static readonly Guid SerialNamespace = Guid.Parse("5a1b7f3e-2c64-4d89-9e0a-7b3c1d2e4f60");

    /// <summary>Environment variable (seconds since 1970-01-01 UTC) that sets the SBOM timestamp, as in reproducible-builds.org.</summary>
    public const string SourceDateEpochVariable = "SOURCE_DATE_EPOCH";

    /// <summary>Reads <see cref="SourceDateEpochVariable"/>. Returns null when it is not set; an invalid value adds a warning and gives null.</summary>
    public static DateTimeOffset? TimestampFromEnvironment(List<Diagnostic> diagnostics)
    {
        var text = Environment.GetEnvironmentVariable(SourceDateEpochVariable);
        if (string.IsNullOrWhiteSpace(text))
            return null;
        if (long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) && seconds <= 253402300799)
            return DateTimeOffset.FromUnixTimeSeconds(seconds);

        diagnostics.Add(new Diagnostic(ExtraOutputCodes.SbomInvalidSourceDateEpoch, Severity.Warning,
            $"{SourceDateEpochVariable} is '{text}', which is not a number of seconds. It was ignored and the SBOM has no timestamp."));
        return null;
    }

    /// <summary>Writes the SBOM file(s) into <paramref name="folder"/>: <c>&lt;msi&gt;.cdx.json</c> and/or <c>&lt;msi&gt;.spdx.json</c>.</summary>
    public static OutputsResult Write(InstalloProject project, MsiInfo info, string folder, SbomOptions options)
    {
        var diagnostics = new List<Diagnostic>();
        var model = SbomModel.Collect(project, info, project.Files.Count > 0, diagnostics);
        Directory.CreateDirectory(folder);
        var baseName = Path.GetFileNameWithoutExtension(info.Path);
        var written = new List<string>();
        var utf8 = new UTF8Encoding(false);

        if (options.Format is SbomFormat.CycloneDx or SbomFormat.Both)
        {
            var path = Path.Combine(folder, baseName + ".cdx.json");
            File.WriteAllText(path, RenderCycloneDx(model, options.Timestamp), utf8);
            written.Add(path);
        }

        if (options.Format is SbomFormat.Spdx or SbomFormat.Both)
        {
            var path = Path.Combine(folder, baseName + ".spdx.json");
            File.WriteAllText(path, RenderSpdx(model, options.Timestamp), utf8);
            written.Add(path);
        }

        return new OutputsResult(written, diagnostics);
    }

    /// <summary>The UUID used as CycloneDX serial number and in the SPDX namespace: UUIDv5 of product code and version.</summary>
    public static Guid Serial(MsiInfo info) => DeterministicGuid.Create(SerialNamespace, info.ProductCode.ToUpperInvariant() + "|" + info.ProductVersion);

    internal static string RenderCycloneDx(SbomModel model, DateTimeOffset? timestamp)
    {
        var info = model.Info;
        return Json(w =>
        {
            w.WriteStartObject();
            w.WriteString("bomFormat", "CycloneDX");
            w.WriteString("specVersion", "1.5");
            w.WriteString("serialNumber", "urn:uuid:" + Serial(info).ToString("D"));
            w.WriteNumber("version", 1);

            w.WriteStartObject("metadata");
            if (timestamp is { } ts)
                w.WriteString("timestamp", Iso(ts));
            w.WriteStartObject("tools");
            w.WriteStartArray("components");
            w.WriteStartObject();
            w.WriteString("type", "application");
            w.WriteString("name", "Installo");
            w.WriteString("version", ToolVersion());
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteEndObject();

            w.WriteStartObject("component");
            w.WriteString("type", "application");
            w.WriteString("bom-ref", "product");
            if (!string.IsNullOrEmpty(info.Manufacturer))
            {
                w.WriteStartObject("supplier");
                w.WriteString("name", info.Manufacturer);
                w.WriteEndObject();
                w.WriteString("publisher", info.Manufacturer);
            }

            w.WriteString("name", info.ProductName);
            w.WriteString("version", info.ProductVersion);
            if (!string.IsNullOrWhiteSpace(model.Description))
                w.WriteString("description", model.Description);
            Hashes(w, info.Sha256.ToLowerInvariant());
            w.WriteStartArray("properties");
            Property(w, "installo:msiFile", Path.GetFileName(info.Path));
            Property(w, "installo:productCode", info.ProductCode);
            Property(w, "installo:upgradeCode", info.UpgradeCode);
            Property(w, "installo:platform", info.Platform);
            w.WriteEndArray();
            w.WriteEndObject();
            w.WriteEndObject();

            w.WriteStartArray("components");
            foreach (var p in model.Prerequisites)
            {
                w.WriteStartObject();
                w.WriteString("type", "application");
                w.WriteString("bom-ref", "prerequisite:" + p.Id);
                w.WriteString("name", p.Name);
                if (p.Sha256 is { Length: 64 })
                    Hashes(w, p.Sha256);
                if (p.Url is not null || p.Docs is not null)
                {
                    w.WriteStartArray("externalReferences");
                    if (p.Url is not null)
                        Reference(w, "distribution", p.Url);
                    if (p.Docs is not null)
                        Reference(w, "documentation", p.Docs);
                    w.WriteEndArray();
                }

                w.WriteStartArray("properties");
                Property(w, "installo:kind", "prerequisite");
                Property(w, "installo:optional", p.Optional ? "true" : "false");
                w.WriteEndArray();
                w.WriteEndObject();
            }

            foreach (var l in model.Libraries)
            {
                w.WriteStartObject();
                w.WriteString("type", "library");
                w.WriteString("bom-ref", Purl(l));
                w.WriteString("name", l.Name);
                w.WriteString("version", l.Version);
                w.WriteString("purl", Purl(l));
                w.WriteStartArray("properties");
                Property(w, "installo:kind", "dotnet-dependency");
                Property(w, "installo:source", l.Source);
                w.WriteEndArray();
                w.WriteEndObject();
            }

            foreach (var f in model.Files)
            {
                w.WriteStartObject();
                w.WriteString("type", "file");
                w.WriteString("bom-ref", "file:" + f.Path);
                w.WriteString("name", f.Path);
                if (f.FileVersion is not null)
                    w.WriteString("version", f.FileVersion);
                if (f.Company is not null)
                {
                    w.WriteStartObject("supplier");
                    w.WriteString("name", f.Company);
                    w.WriteEndObject();
                }

                Hashes(w, f.Sha256);
                w.WriteStartArray("properties");
                Property(w, "installo:kind", "installed-file");
                Property(w, "installo:feature", f.Feature);
                Property(w, "installo:size", f.Size.ToString(CultureInfo.InvariantCulture));
                if (f.ProductVersion is not null && f.ProductVersion != f.FileVersion)
                    Property(w, "installo:productVersion", f.ProductVersion);
                w.WriteEndArray();
                w.WriteEndObject();
            }

            w.WriteEndArray();

            w.WriteStartArray("dependencies");
            w.WriteStartObject();
            w.WriteString("ref", "product");
            w.WriteStartArray("dependsOn");
            foreach (var p in model.Prerequisites)
                w.WriteStringValue("prerequisite:" + p.Id);
            foreach (var l in model.Libraries)
                w.WriteStringValue(Purl(l));
            w.WriteEndArray();
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteEndObject();
        });
    }

    internal static string RenderSpdx(SbomModel model, DateTimeOffset? timestamp)
    {
        var info = model.Info;
        var serial = Serial(info).ToString("D");
        var packages = new List<(string Id, SbomLibrary? Library, SbomPrerequisite? Prerequisite)>();
        for (var i = 0; i < model.Prerequisites.Count; i++)
            packages.Add(($"SPDXRef-Prerequisite-{i + 1}", null, model.Prerequisites[i]));
        for (var i = 0; i < model.Libraries.Count; i++)
            packages.Add(($"SPDXRef-Library-{i + 1}", model.Libraries[i], null));

        return Json(w =>
        {
            w.WriteStartObject();
            w.WriteString("spdxVersion", "SPDX-2.3");
            w.WriteString("dataLicense", "CC0-1.0");
            w.WriteString("SPDXID", "SPDXRef-DOCUMENT");
            w.WriteString("name", $"{info.ProductName} {info.ProductVersion}");
            w.WriteString("documentNamespace", "https://spdx.org/spdxdocs/installo-" + serial);
            w.WriteStartObject("creationInfo");
            w.WriteString("created", Iso(timestamp ?? DateTimeOffset.UnixEpoch));
            w.WriteStartArray("creators");
            w.WriteStringValue("Tool: Installo-" + ToolVersion());
            w.WriteEndArray();
            w.WriteEndObject();

            w.WriteStartArray("packages");
            w.WriteStartObject();
            w.WriteString("SPDXID", "SPDXRef-Product");
            w.WriteString("name", info.ProductName);
            w.WriteString("versionInfo", info.ProductVersion);
            w.WriteString("supplier", string.IsNullOrEmpty(info.Manufacturer) ? "NOASSERTION" : "Organization: " + info.Manufacturer);
            w.WriteString("downloadLocation", "NOASSERTION");
            w.WriteString("packageFileName", Path.GetFileName(info.Path));
            w.WriteBoolean("filesAnalyzed", false);
            w.WriteStartArray("checksums");
            w.WriteStartObject();
            w.WriteString("algorithm", "SHA256");
            w.WriteString("checksumValue", info.Sha256.ToLowerInvariant());
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteString("licenseConcluded", "NOASSERTION");
            w.WriteString("licenseDeclared", "NOASSERTION");
            w.WriteString("copyrightText", "NOASSERTION");
            if (!string.IsNullOrWhiteSpace(model.Description))
                w.WriteString("description", model.Description);
            w.WriteEndObject();

            foreach (var (id, library, prerequisite) in packages)
            {
                w.WriteStartObject();
                w.WriteString("SPDXID", id);
                w.WriteString("name", library?.Name ?? prerequisite!.Name);
                if (library is not null)
                    w.WriteString("versionInfo", library.Version);
                w.WriteString("downloadLocation", prerequisite?.Url ?? "NOASSERTION");
                w.WriteBoolean("filesAnalyzed", false);
                if (prerequisite?.Sha256 is { Length: 64 } hash)
                {
                    w.WriteStartArray("checksums");
                    w.WriteStartObject();
                    w.WriteString("algorithm", "SHA256");
                    w.WriteString("checksumValue", hash);
                    w.WriteEndObject();
                    w.WriteEndArray();
                }

                w.WriteString("licenseConcluded", "NOASSERTION");
                w.WriteString("licenseDeclared", "NOASSERTION");
                w.WriteString("copyrightText", "NOASSERTION");
                if (library is not null)
                {
                    w.WriteStartArray("externalRefs");
                    w.WriteStartObject();
                    w.WriteString("referenceCategory", "PACKAGE-MANAGER");
                    w.WriteString("referenceType", "purl");
                    w.WriteString("referenceLocator", Purl(library));
                    w.WriteEndObject();
                    w.WriteEndArray();
                }

                w.WriteEndObject();
            }

            w.WriteEndArray();

            w.WriteStartArray("files");
            for (var i = 0; i < model.Files.Count; i++)
            {
                var f = model.Files[i];
                w.WriteStartObject();
                w.WriteString("SPDXID", $"SPDXRef-File-{i + 1}");
                w.WriteString("fileName", "./" + f.Path);
                w.WriteStartArray("checksums");
                Checksum(w, "SHA1", f.Sha1);
                Checksum(w, "SHA256", f.Sha256);
                w.WriteEndArray();
                w.WriteString("licenseConcluded", "NOASSERTION");
                w.WriteStartArray("licenseInfoInFiles");
                w.WriteStringValue("NOASSERTION");
                w.WriteEndArray();
                w.WriteString("copyrightText", "NOASSERTION");
                w.WriteEndObject();
            }

            w.WriteEndArray();

            w.WriteStartArray("relationships");
            Relationship(w, "SPDXRef-DOCUMENT", "DESCRIBES", "SPDXRef-Product");
            for (var i = 0; i < model.Files.Count; i++)
                Relationship(w, "SPDXRef-Product", "CONTAINS", $"SPDXRef-File-{i + 1}");
            foreach (var (id, _, _) in packages)
                Relationship(w, "SPDXRef-Product", "DEPENDS_ON", id);
            w.WriteEndArray();
            w.WriteEndObject();
        });
    }

    private static string Json(Action<Utf8JsonWriter> write)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions
        {
            Indented = true,
            IndentSize = 2,
            NewLine = "\n",
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        }))
        {
            write(writer);
        }

        return Encoding.UTF8.GetString(stream.ToArray()) + "\n";
    }

    private static void Hashes(Utf8JsonWriter w, string sha256)
    {
        w.WriteStartArray("hashes");
        w.WriteStartObject();
        w.WriteString("alg", "SHA-256");
        w.WriteString("content", sha256);
        w.WriteEndObject();
        w.WriteEndArray();
    }

    private static void Property(Utf8JsonWriter w, string name, string value)
    {
        w.WriteStartObject();
        w.WriteString("name", name);
        w.WriteString("value", value);
        w.WriteEndObject();
    }

    private static void Reference(Utf8JsonWriter w, string type, string url)
    {
        w.WriteStartObject();
        w.WriteString("type", type);
        w.WriteString("url", url);
        w.WriteEndObject();
    }

    private static void Checksum(Utf8JsonWriter w, string algorithm, string value)
    {
        w.WriteStartObject();
        w.WriteString("algorithm", algorithm);
        w.WriteString("checksumValue", value);
        w.WriteEndObject();
    }

    private static void Relationship(Utf8JsonWriter w, string from, string type, string to)
    {
        w.WriteStartObject();
        w.WriteString("spdxElementId", from);
        w.WriteString("relationshipType", type);
        w.WriteString("relatedSpdxElement", to);
        w.WriteEndObject();
    }

    private static string Purl(SbomLibrary library) =>
        "pkg:nuget/" + Uri.EscapeDataString(library.Name) + "@" + Uri.EscapeDataString(library.Version);

    private static string Iso(DateTimeOffset time) => time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static string ToolVersion() =>
        (typeof(SbomWriter).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0").Split('+')[0];
}
