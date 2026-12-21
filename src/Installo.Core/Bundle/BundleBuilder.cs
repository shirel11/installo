using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Signing;

namespace Installo.Core.Bundle;

/// <summary>Settings for <see cref="BundleBuilder.Build"/>.</summary>
/// <param name="StubPath">The unsigned native bootstrapper to start from.</param>
/// <param name="Offline">Download and embed every prerequisite payload (online mode embeds only the manifest and the MSI).</param>
/// <param name="Downloader">Downloader for offline mode; defaults to <see cref="HttpPayloadDownloader"/>.</param>
/// <param name="SignatureCheck">Authenticode check for unpinned offline payloads; defaults to <see cref="SignatureInspector.GetStatus"/>.</param>
/// <param name="Catalog">Prerequisite catalog; defaults to <see cref="PrerequisiteCatalog.Default"/>.</param>
/// <param name="Accent">Optional accent color <c>#RRGGBB</c> for the bootstrapper window.</param>
public sealed record BundleOptions(
    string StubPath,
    bool Offline = false,
    IPayloadDownloader? Downloader = null,
    Func<string, SignatureInfo>? SignatureCheck = null,
    PrerequisiteCatalog? Catalog = null,
    string? Accent = null);

/// <summary>Result of <see cref="BundleBuilder.Build"/>.</summary>
/// <param name="Success">True when <paramref name="OutputPath"/> was written.</param>
/// <param name="OutputPath">The bundle, or null.</param>
/// <param name="Diagnostics">Everything found.</param>
public sealed record BundleResult(bool Success, string? OutputPath, IReadOnlyList<Diagnostic> Diagnostics);

/// <summary>
/// Writes <c>setup.exe</c>: the native bootstrapper plus the payload container described in <see cref="BundleFormat"/>.
/// Sign the result afterwards (the container must exist before Authenticode signing).
/// </summary>
public static partial class BundleBuilder
{
    /// <summary>Default output file name: <c>&lt;ProductName&gt;-&lt;Version&gt;-&lt;platform&gt;-setup.exe</c>.</summary>
    public static string DefaultFileName(InstalloProject project) =>
        project.Bundle.FileName
        ?? string.Concat($"{project.Product.Name}-{Installo.Core.Build.ProductVersionResolver.Apply(project, _ => { })?.Product.Version.ToString() ?? "unknown-version"}-{PlatformName(project.Platform)}-setup.exe"
            .Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));

    /// <summary>Builds the bundle.</summary>
    public static BundleResult Build(InstalloProject project, string msiPath, string outputPath, BundleOptions options)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(options);
        var diagnostics = new List<Diagnostic>();
        BundleResult Fail(string code, string message)
        {
            diagnostics.Add(new Diagnostic(code, Severity.Error, message));
            return new BundleResult(false, null, diagnostics);
        }

        if (!File.Exists(msiPath))
        {
            return Fail(BundleCodes.MsiMissing, $"The MSI to embed was not found: '{msiPath}'.");
        }

        if (!File.Exists(options.StubPath))
        {
            return Fail(BundleCodes.BootstrapperMissing, $"The bootstrapper was not found: '{options.StubPath}'.");
        }

        long stubEnd;
        using (var stub = File.OpenRead(options.StubPath))
        {
            stubEnd = BundleFormat.FindDataEnd(stub, out var signed);
            if (stubEnd < 0)
            {
                return Fail(BundleCodes.StubInvalid, $"'{options.StubPath}' is not a PE file.");
            }

            if (signed)
            {
                return Fail(BundleCodes.StubInvalid,
                    $"The bootstrapper '{options.StubPath}' is already signed. The payload must be appended before signing, so start from the unsigned stub and sign the finished setup.exe.");
            }
        }

        var catalog = options.Catalog ?? PrerequisiteCatalog.Default;
        var platform = PlatformName(project.Platform);
        var downloader = options.Downloader ?? new HttpPayloadDownloader();
        var signatureCheck = options.SignatureCheck ?? SignatureInspector.GetStatus;
        var work = Path.Combine(Path.GetTempPath(), "installo-bundle-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            var prerequisites = new List<BundlePrerequisite>();
            var payloadFiles = new List<(string Name, string Path)>();
            foreach (var spec in project.Prerequisites)
            {
                if (spec.IsCustom)
                {
                    if (!TryBuildCustom(spec, project, options, work, downloader, signatureCheck, diagnostics, payloadFiles, out var custom))
                    {
                        return new BundleResult(false, null, diagnostics);
                    }

                    prerequisites.Add(custom!);
                    continue;
                }

                var entry = catalog.Find(spec.Id);
                if (entry is null)
                {
                    return Fail(BundleCodes.UnknownPrerequisite, $"Unknown prerequisite '{spec.Id}'.");
                }

                if (!entry.Platforms.TryGetValue(platform, out var data))
                {
                    return Fail(BundleCodes.PlatformUnsupported, $"The prerequisite '{entry.Id}' has no download for platform {platform}.");
                }

                string? payloadName = null;
                string? sha = data.Sha256;
                long size = 0;
                if (options.Offline)
                {
                    var local = Path.Combine(work, entry.Id + "-" + data.FileName);
                    try
                    {
                        downloader.Download(new Uri(data.Url), local);
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        return Fail(BundleCodes.DownloadFailed, $"Downloading '{entry.Id}' from {data.Url} failed: {ex.Message}");
                    }

                    var actual = HashFile(local);
                    if (data.Sha256 is not null && !string.Equals(actual, data.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        return Fail(BundleCodes.HashMismatch, $"The download of '{entry.Id}' has SHA-256 {actual}, but the catalog pins {data.Sha256}.");
                    }

                    if (data.Sha256 is null && entry.Signers.Count > 0)
                    {
                        var info = signatureCheck(local);
                        if (info.Status != SignatureStatus.Signed || !SignerAccepted(info.SignerSubject, entry.Signers))
                        {
                            return Fail(BundleCodes.SignatureRejected,
                                $"The download of '{entry.Id}' is not signed by {string.Join(" or ", entry.Signers)} (status {info.Status}, signer '{info.SignerSubject}').");
                        }
                    }

                    sha = actual;
                    payloadName = $"prereq/{entry.Id}/{data.FileName}";
                    size = new FileInfo(local).Length;
                    payloadFiles.Add((payloadName, local));
                }

                // Without a pinned hash setup.exe verifies by signer, Microsoft root and product family: all three must be recorded.
                if (sha is null && (entry.Signers.Count == 0 || string.IsNullOrWhiteSpace(entry.ExpectedProduct)))
                {
                    return Fail(BundleCodes.UnpinnedNotVerifiable,
                        $"The prerequisite '{entry.Id}' downloads without a pinned SHA-256, so the catalog must give its signers and its expectedProduct (otherwise setup.exe cannot verify the file).");
                }

                prerequisites.Add(new BundlePrerequisite(entry.Id, entry.DisplayName, spec.Optional, data.Url, sha, entry.Signers,
                    data.FileName, entry.SilentArgs, entry.SuccessExitCodes, entry.RebootExitCodes, entry.RequiresAdmin, data.Detection,
                    payloadName, size, "exe", spec.VerifyAfterReboot, ExpectedProduct: string.IsNullOrWhiteSpace(entry.ExpectedProduct) ? null : entry.ExpectedProduct));
            }

            var msiName = "msi/" + Sanitize(Path.GetFileName(msiPath));
            List<BundlePackage>? chain = null;
            BundleRegistration? registration = null;
            if (project.Bundle.Chain.Count > 0)
            {
                if (!TryBuildChain(project, msiPath, msiName, options, work, downloader, diagnostics, payloadFiles, out var built, out var reg))
                {
                    return new BundleResult(false, null, diagnostics);
                }

                chain = built;
                registration = reg;
            }

            var msiInfo = new FileInfo(msiPath);
            var manifest = new BundleManifest(
                chain is null ? 1 : 2,
                new BundleProduct(project.Product.Name, project.Product.Version.ToString(), project.Product.Manufacturer,
                    project.Product.Language, platform, ScopeName(project.Scope), project.Product.UpgradeCode.ToString("D").ToUpperInvariant()),
                new BundleUi(options.Accent),
                new BundleMsi(msiName, Sanitize(Path.GetFileName(msiPath)), msiInfo.Length, HashFile(msiPath)),
                prerequisites,
                registration,
                chain);

            var outDir = Path.GetDirectoryName(Path.GetFullPath(outputPath));
            if (!string.IsNullOrEmpty(outDir))
            {
                Directory.CreateDirectory(outDir);
            }

            Write(options.StubPath, stubEnd, outputPath, manifest.ToJsonBytes(), msiName, msiPath, payloadFiles);
            return new BundleResult(true, Path.GetFullPath(outputPath), diagnostics);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Fail(BundleCodes.WriteFailed, $"Writing the bundle failed: {ex.Message}");
        }
        finally
        {
            try
            {
                Directory.Delete(work, true);
            }
            catch (IOException)
            {
                // Temp files are best effort.
            }
        }
    }

    private static readonly long[] ExeSuccess = [0, 3010, 1641];
    private static readonly long[] MsuSuccess = [0, 3010, 1641, 2359302]; // 2359302 = WU_E_ALREADYINSTALLED
    private static readonly long[] DriverSuccess = [0, 3010, 259];        // pnputil: 259 = nothing to update, detection decides

    /// <summary>Builds the manifest entry (and payload files) of a custom or driver prerequisite. Adds diagnostics; false on error.</summary>
    private static bool TryBuildCustom(PrerequisiteSpec spec, InstalloProject project, BundleOptions options, string work, IPayloadDownloader downloader,
        Func<string, SignatureInfo> signatureCheck, List<Diagnostic> diagnostics, List<(string Name, string Path)> payloadFiles, out BundlePrerequisite? result)
    {
        result = null;
        var name = spec.Name!;
        bool Error(string code, string message)
        {
            diagnostics.Add(new Diagnostic(code, Severity.Error, message));
            return false;
        }

        if (spec.Detect.Count == 0)
        {
            diagnostics.Add(new Diagnostic(BundleCodes.CustomWithoutDetect, Severity.Warning,
                $"The prerequisite '{name}' has no 'detect' rules, so setup.exe cannot tell whether it is installed and cannot verify the install. It will always be installed."));
        }

        string kind, fileName, url = "";
        string? payload = null, sha = spec.Sha256;
        long size = 0;
        List<string>? files = null;
        var args = spec.Arguments;
        long[] defaultSuccess = ExeSuccess;
        long[] defaultReboot = [3010, 1641];
        if (spec.Driver is not null)
        {
            kind = "driver";
            var inf = Path.GetFullPath(spec.Driver, project.ProjectDirectory);
            if (!File.Exists(inf))
            {
                return Error(BundleCodes.DriverInfMissing, $"The driver file '{spec.Driver}' of '{name}' was not found (looked at '{inf}').");
            }

            var folder = Path.GetDirectoryName(inf)!;
            var catalogName = Regex.Match(File.ReadAllText(inf), @"^\s*CatalogFile(?:\.\w+)?\s*=\s*([^\s;]+)", RegexOptions.Multiline | RegexOptions.IgnoreCase) is { Success: true } m
                ? m.Groups[1].Value
                : null;
            var cat = catalogName is not null
                ? Path.Combine(folder, catalogName)
                : Directory.EnumerateFiles(folder, "*.cat").FirstOrDefault();
            if (cat is null || !File.Exists(cat))
            {
                return Error(BundleCodes.DriverCatalogMissing,
                    $"The driver '{spec.Driver}' of '{name}' has no catalog file ({catalogName ?? "*.cat"}) next to the .inf. Windows refuses to install a driver package without a signed catalog.");
            }

            var signature = signatureCheck(cat);
            if (signature.Status != SignatureStatus.Signed)
            {
                diagnostics.Add(new Diagnostic(BundleCodes.DriverCatalogUnsigned, Severity.Warning,
                    $"The driver catalog '{Path.GetFileName(cat)}' of '{name}' is not trusted ({signature.Status}). Unsigned drivers fail to install on machines with Secure Boot or driver signature enforcement."));
            }

            files = [];
            foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                var entryName = $"prereq/{spec.Id}/" + Path.GetRelativePath(folder, file).Replace('\\', '/');
                files.Add(entryName);
                payloadFiles.Add((entryName, file));
                size += new FileInfo(file).Length;
            }

            payload = $"prereq/{spec.Id}/" + Path.GetFileName(inf);
            fileName = Sanitize(Path.GetFileName(inf));
            args = "";
            defaultSuccess = DriverSuccess;
            defaultReboot = [3010];
        }
        else
        {
            kind = spec.Type ?? "exe";
            if (kind == "msi")
            {
                args ??= "/qn /norestart";
            }
            else if (kind == "msu")
            {
                args ??= "/quiet /norestart";
                defaultSuccess = MsuSuccess;
            }

            args ??= "";
            if (spec.Source is not null)
            {
                var path = Path.GetFullPath(spec.Source, project.ProjectDirectory);
                if (!File.Exists(path))
                {
                    return Error(BundleCodes.SourceMissing, $"The source file '{spec.Source}' of '{name}' was not found (looked at '{path}').");
                }

                fileName = Sanitize(Path.GetFileName(path));
                payload = $"prereq/{spec.Id}/{fileName}";
                sha = HashFile(path);
                size = new FileInfo(path).Length;
                payloadFiles.Add((payload, path));
            }
            else
            {
                url = spec.Url!;
                if (spec.Sha256 is null)
                {
                    return Error(BundleCodes.UrlWithoutSha256, $"The prerequisite '{name}' downloads from {url} but has no 'sha256'. Pin the hash of the file.");
                }

                var leaf = Path.GetFileName(new Uri(url).AbsolutePath);
                fileName = Sanitize(leaf.EndsWith("." + kind, StringComparison.OrdinalIgnoreCase) ? leaf : spec.Id + "." + kind);
                if (options.Offline)
                {
                    var local = Path.Combine(work, spec.Id + "-" + fileName);
                    try
                    {
                        downloader.Download(new Uri(url), local);
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        return Error(BundleCodes.DownloadFailed, $"Downloading '{name}' from {url} failed: {ex.Message}");
                    }

                    var actual = HashFile(local);
                    if (!string.Equals(actual, spec.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        return Error(BundleCodes.HashMismatch, $"The download of '{name}' has SHA-256 {actual}, but 'sha256' says {spec.Sha256}.");
                    }

                    payload = $"prereq/{spec.Id}/{fileName}";
                    size = new FileInfo(local).Length;
                    payloadFiles.Add((payload, local));
                }
            }
        }

        var success = (spec.SuccessCodes.Count > 0 ? spec.SuccessCodes : defaultSuccess).ToList();
        var reboot = (spec.RebootCodes.Count > 0 ? spec.RebootCodes : defaultReboot.Where(success.Contains).ToArray()).ToList();
        success.AddRange(reboot.Where(c => !success.Contains(c)));
        result = new BundlePrerequisite(spec.Id, name, spec.Optional, url, sha, [], fileName, args, success, reboot,
            kind == "driver" || spec.RequiresAdmin, new DetectionSpec(spec.DetectAny ? "any" : "all", spec.Detect), payload, size, kind,
            spec.VerifyAfterReboot, files);
        return true;
    }

    private static void Write(string stubPath, long stubLength, string outputPath, byte[] manifestJson, string msiName, string msiPath,
        List<(string Name, string Path)> payloads)
    {
        using var output = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None);
        using (var stub = File.OpenRead(stubPath))
        {
            stub.CopyTo(output);
        }

        var containerOffset = output.Position;
        if (containerOffset != stubLength)
        {
            throw new IOException("The stub changed while it was read.");
        }

        var manifestOffset = output.Position;
        WriteEntry(output, BundleFormat.ManifestName, manifestJson);
        WriteEntry(output, msiName, msiPath);
        foreach (var (name, path) in payloads)
        {
            WriteEntry(output, name, path);
        }

        Span<byte> footer = stackalloc byte[BundleFormat.FooterSize];
        footer.Clear();
        BinaryPrimitives.WriteUInt64LittleEndian(footer, (ulong)containerOffset);
        BinaryPrimitives.WriteUInt64LittleEndian(footer[8..], (ulong)manifestOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(footer[16..], (uint)(2 + payloads.Count));
        Encoding.ASCII.GetBytes(BundleFormat.Magic, footer[24..]);
        output.Write(footer);
        var pad = (int)((8 - (output.Position % 8)) % 8);
        if (pad > 0)
        {
            output.Write(new byte[pad]);
        }
    }

    private static void WriteEntry(Stream output, string name, byte[] data)
    {
        WriteHeader(output, name, data.Length, SHA256.HashData(data));
        output.Write(data);
    }

    private static void WriteEntry(Stream output, string name, string path)
    {
        using var input = File.OpenRead(path);
        var hash = SHA256.HashData(input);
        WriteHeader(output, name, input.Length, hash);
        input.Position = 0;
        input.CopyTo(output);
    }

    private static void WriteHeader(Stream output, string name, long size, byte[] hash)
    {
        var nameBytes = Encoding.UTF8.GetBytes(name);
        Span<byte> number = stackalloc byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(number, (uint)nameBytes.Length);
        output.Write(number[..4]);
        output.Write(nameBytes);
        BinaryPrimitives.WriteUInt64LittleEndian(number, (ulong)size);
        output.Write(number);
        output.Write(hash);
    }

    /// <summary>
    /// True when the common name (CN) of the signing certificate subject equals one of the accepted signer names (ignoring case). Exact, like the native
    /// bootstrapper's check (the simple display name of the certificate): a substring such as "CN=Microsoft Corporation Evil" does not match.
    /// </summary>
    internal static bool SignerAccepted(string? subject, IReadOnlyList<string> signers)
    {
        var name = CommonName(subject);
        return name is not null && signers.Any(s => string.Equals(name, s, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The CN of a distinguished name such as <c>CN=Microsoft Corporation, O=Microsoft Corporation, C=US</c>, or null when there is none.</summary>
    internal static string? CommonName(string? subject)
    {
        if (string.IsNullOrWhiteSpace(subject))
        {
            return null;
        }

        try
        {
            foreach (var rdn in new X500DistinguishedName(subject).EnumerateRelativeDistinguishedNames())
            {
                if (rdn.HasMultipleElements)
                {
                    continue; // a multi valued part is not a plain common name
                }

                if (rdn.GetSingleElementType().Value == "2.5.4.3")
                {
                    return rdn.GetSingleElementValue();
                }
            }
        }
        catch (CryptographicException)
        {
            // not a distinguished name: no common name
        }

        return null;
    }

    private static string HashFile(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    private static string Sanitize(string name) =>
        string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c == ' ' ? '_' : c));

    private static string PlatformName(Platform platform) => platform.ToString().ToLowerInvariant();

    private static string ScopeName(InstallScope scope) => char.ToLowerInvariant(scope.ToString()[0]) + scope.ToString()[1..];
}
