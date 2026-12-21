using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Signing;

namespace Installo.Core.Outputs.Msix;

/// <summary>
/// Writes an MSIX package (Desktop Bridge, full trust) for the same project as the MSI: the files that the MSI installs go below <c>VFS</c>
/// in the folder that matches the install folder (or to the package root), registry values into <c>Registry.dat</c> and <c>User.dat</c>,
/// <c>AppxManifest.xml</c> declares one application per shortcut target plus services, COM servers and firewall rules, and the logos come
/// from <c>product.icon</c>. The package is packed with <c>makeappx.exe</c> from the Windows SDK and signed with the project's <c>signing:</c>
/// settings; it can be bundled with other architectures and published with an <c>.appinstaller</c> file.
/// Without <c>makeappx.exe</c> the unpacked package folder stays next to the outputs.
/// </summary>
public static partial class MsixWriter
{
    /// <summary>Name of the unpacked package folder below the outputs folder.</summary>
    public const string LayoutFolderName = "msix-layout";

    private static readonly string[] ReservedRootNames = ["AppxManifest.xml", "AppxBlockMap.xml", "AppxSignature.p7x", "[Content_Types].xml", "AppxMetadata"];

    private static readonly (string File, int Size)[] Logos =
        [("Square44x44Logo.png", 44), ("Square150x150Logo.png", 150), ("StoreLogo.png", 50)];

    [GeneratedRegex(@"[^A-Za-z0-9.\-]")]
    private static partial Regex NotIdentityChar();

    [GeneratedRegex(@"[^A-Za-z0-9]")]
    private static partial Regex NotAlnum();

    /// <summary>
    /// Writes the MSIX next to the MSI (<c>info.Path</c> with the extension <c>.msix</c>) and <c>msix-report.md</c> into
    /// <paramref name="folder"/>.
    /// </summary>
    /// <param name="project">The project the MSI was built from; its files are resolved again against the YAML folder.</param>
    /// <param name="info">Facts of the finished MSI (the version comes from here).</param>
    /// <param name="folder">Outputs folder.</param>
    /// <param name="spec">MSIX settings.</param>
    /// <param name="signing">Signing options to sign the package with, or null to leave it unsigned.</param>
    /// <param name="makeAppxPath">Explicit makeappx.exe; when null <see cref="MakeAppxLocator"/> is used.</param>
    public static OutputsResult Write(InstalloProject project, MsiInfo info, string folder, MsixSpec spec, SigningOptions? signing = null, string? makeAppxPath = null)
    {
        var diagnostics = new List<Diagnostic>();
        var files = new List<string>();
        if (project.Files.Count == 0)
        {
            diagnostics.Add(new Diagnostic(MsixCodes.NoProject, Severity.Error,
                "The MSIX needs the project file because the files come from it. Pass the installo.yaml: installo outputs <msi> <installo.yaml> --msix."));
            return new OutputsResult(files, diagnostics);
        }

        var featureIds = project.Features.Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        var harvested = Harvester.Harvest(project, project.Features[0].Id, featureIds, diagnostics.Add);
        if (diagnostics.Any(d => d.Severity == Severity.Error))
            return new OutputsResult(files, diagnostics);

        var publisher = spec.Publisher;
        if (string.IsNullOrWhiteSpace(publisher))
        {
            publisher = "CN=" + EscapeDistinguishedName(project.Product.Manufacturer);
            diagnostics.Add(new Diagnostic(MsixCodes.PublisherDefaulted, Severity.Warning,
                $"No outputs.msix.publisher is set, so '{publisher}' is used. Windows only accepts the package when this equals the subject of the signing certificate."));
        }

        var root = spec.Layout == MsixLayout.Root ? "" : VfsRoot(project);
        var relative = harvested.Select(f => root + f.RelPath).ToList();
        var inPackage = relative.ToHashSet(StringComparer.OrdinalIgnoreCase);
        string? PackagePath(string path) => inPackage.TryGetValue(root + Names.NormalizeRelative(path), out var actual) ? actual : null;
        var applications = PlanApplications(project, relative, root, diagnostics);
        if (applications.Count == 0)
        {
            diagnostics.Add(new Diagnostic(MsixCodes.NoExecutable, Severity.Error,
                "The package has no .exe among its files, so no application can be declared. Add the program to 'files' and a shortcut to it."));
            return new OutputsResult(files, diagnostics);
        }

        var extensions = MsixExtensions.Build(project, PackagePath, spec.MinVersion ?? MsixSpec.DefaultMinVersion, diagnostics);
        var input = new MsixManifestInput(
            spec.IdentityName ?? DefaultIdentityName(project.Product),
            publisher,
            spec.PublisherDisplayName ?? project.Product.Manufacturer,
            FourPartVersion(info.ProductVersion),
            project.Platform switch { Platform.X86 => "x86", Platform.Arm64 => "arm64", _ => "x64" },
            project.Product.Name,
            MsixManifest.LanguageTag(project.Product.Language),
            extensions.MinVersion,
            MsixManifest.NormalizeCapabilities([.. spec.Capabilities, .. extensions.Capabilities]),
            applications,
            root,
            extensions.Extensions,
            extensions.PackageExtensions);

        var layout = Path.Combine(folder, LayoutFolderName);
        var msixPath = Path.ChangeExtension(info.Path, ".msix");
        var reportPath = Path.Combine(folder, MsixReport.FileName);
        try
        {
            Directory.CreateDirectory(folder);
            if (Directory.Exists(layout))
                Directory.Delete(layout, true);
            Directory.CreateDirectory(layout);
            CopyFiles(harvested, layout, root, diagnostics);
            WriteAssets(project, layout, diagnostics);
            MsixRegistry.Write(project, layout, diagnostics);
            File.WriteAllText(Path.Combine(layout, "AppxManifest.xml"), MsixManifest.Build(input, project), new UTF8Encoding(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            diagnostics.Add(new Diagnostic(MsixCodes.LayoutFailed, Severity.Error, $"The MSIX package folder '{layout}' could not be written: {ex.Message}"));
            return new OutputsResult(files, diagnostics);
        }

        if (root.Length == 0)
        {
            diagnostics.Add(new Diagnostic(MsixCodes.PackageRootLayout, Severity.Info,
                "The files are placed at the package root, not under VFS. A program that reads its install folder from the registry or a fixed Program Files path will not find them."));
        }
        if (project.Features.Count > 1)
        {
            diagnostics.Add(new Diagnostic(MsixCodes.FeaturesFlattened, Severity.Info,
                $"An MSIX has no features, so the files of all {project.Features.Count} features are included."));
        }

        diagnostics.AddRange(MsixReport.Unsupported(project));

        var makeAppx = makeAppxPath is null ? MakeAppxLocator.Find() : File.Exists(makeAppxPath) ? makeAppxPath : null;
        var packed = Pack(layout, msixPath, makeAppx, diagnostics);
        var signed = false;
        if (packed)
        {
            TryDelete(layout);
            files.Add(msixPath);
            if (signing is null)
            {
                diagnostics.Add(new Diagnostic(MsixCodes.Unsigned, Severity.Info,
                    "The MSIX is not signed. Windows installs only signed MSIX packages; add a 'signing:' section (the publisher must equal the certificate subject) or sign it with installo sign."));
            }
            else
            {
                var signDiagnostics = new CodeSigner().Sign([msixPath], signing);
                diagnostics.AddRange(signDiagnostics);
                signed = !signDiagnostics.Any(d => d.Severity == Severity.Error);
            }
        }
        else
        {
            files.Add(layout);
        }

        var published = packed ? msixPath : null;
        if (packed && spec.Bundle.Count > 0)
        {
            published = MsixDistribution.Bundle(project, spec, msixPath, input.Version, makeAppx!, diagnostics);
            if (published is not null)
            {
                files.Add(published);
                if (signing is not null)
                    diagnostics.AddRange(new CodeSigner().Sign([published], signing));
            }
        }

        if (published is not null && spec.AppInstaller is not null)
            files.Add(MsixDistribution.WriteAppInstaller(spec.AppInstaller, input, published, diagnostics));

        MsixReport.Write(reportPath, input, packed ? msixPath : null, signed, diagnostics);
        files.Add(reportPath);
        return new OutputsResult(files, diagnostics);
    }

    /// <summary>The default package identity name: manufacturer and product name without characters that are not allowed.</summary>
    public static string DefaultIdentityName(ProductInfo product)
    {
        var name = NotIdentityChar().Replace(NotAlnum().Replace(product.Manufacturer, "") + "." + NotAlnum().Replace(product.Name, ""), "");
        name = name.Trim('.', '-');
        if (name.Length > 50)
            name = name[..50].TrimEnd('.', '-');
        return name.Length >= 3 ? name : "Installo.App";
    }

    /// <summary>Turns an MSI version into the four-part MSIX version; the fourth part is always 0 (the Store reserves it).</summary>
    public static string FourPartVersion(string msiVersion)
    {
        var parts = msiVersion.Split('.').Take(3).Select(p => int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? Math.Min(n, 65535) : 0).ToList();
        while (parts.Count < 3)
            parts.Add(0);
        return string.Join('.', parts.Select(p => p.ToString(CultureInfo.InvariantCulture))) + ".0";
    }

    private static string EscapeDistinguishedName(string value) =>
        value.IndexOfAny([',', '+', '"', '\\', '<', '>', ';', '=', '#']) < 0 ? value : "\"" + value.Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    /// <summary>
    /// The package folder that stands for the install folder, for example <c>VFS\ProgramFilesX64\Acme\Notes\</c>. Windows shows the files of a
    /// <c>VFS</c> folder to the app at the real path (C:\Program Files\Acme\Notes), so a program that looks there finds them.
    /// </summary>
    public static string VfsRoot(InstalloProject project)
    {
        var layout = InstallLayout.Parse(project, _ => { });
        var known = layout?.Root switch
        {
            "ProgramFiles64Folder" => "ProgramFilesX64",
            "ProgramFilesFolder" => "ProgramFilesX86",
            "CommonFiles64Folder" => "ProgramFilesCommonX64",
            "CommonFilesFolder" => "ProgramFilesCommonX86",
            "CommonAppDataFolder" => "Common AppData",
            "LocalAppDataFolder" => "Local AppData",
            "AppDataFolder" => "AppData",
            _ => null,
        };
        return known is null ? "" : string.Join('\\', layout!.Segments.Prepend(known).Prepend("VFS")) + "\\";
    }

    private static List<MsixApplication> PlanApplications(InstalloProject project, IReadOnlyList<string> files, string root, List<Diagnostic> diagnostics)
    {
        var byPath = files.ToDictionary(f => f, StringComparer.OrdinalIgnoreCase);
        var apps = new List<MsixApplication>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        string? Find(string path)
        {
            var key = root + Names.NormalizeRelative(path);
            return byPath.TryGetValue(key, out var actual) ? actual : null;
        }

        void AddApp(string executable, string name, string? description, bool hidden)
        {
            if (apps.Any(a => a.Executable.Equals(executable, StringComparison.OrdinalIgnoreCase)))
                return;
            var stem = NotAlnum().Replace(Path.GetFileNameWithoutExtension(executable), "");
            stem = stem.Length == 0 ? "App" : char.IsLetter(stem[0]) ? stem : "App" + stem;
            var id = stem.Length > 50 ? stem[..50] : stem;
            for (var i = 2; !ids.Add(id); i++)
                id = stem + i.ToString(CultureInfo.InvariantCulture);
            apps.Add(new MsixApplication(id, executable, name, description ?? project.Product.Description ?? name, hidden));
        }

        foreach (var shortcut in project.Shortcuts)
        {
            var target = Find(shortcut.Target);
            if (target is null || !target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                diagnostics.Add(new Diagnostic(MsixCodes.ShortcutNotConverted, Severity.Info,
                    $"Shortcut '{shortcut.Name}' points to '{shortcut.Target}', which is not an installed .exe, so it has no application in the MSIX."));
                continue;
            }

            if (shortcut.Location != ShortcutLocation.StartMenu)
            {
                diagnostics.Add(new Diagnostic(MsixCodes.ShortcutNotConverted, Severity.Info,
                    $"The {shortcut.Location.ToString().ToLowerInvariant()} shortcut '{shortcut.Name}' is not created: an MSIX app appears in the Start menu only. A startup entry can be added to the manifest as a startupTask."));
            }

            if (!string.IsNullOrEmpty(shortcut.Arguments) || !string.IsNullOrEmpty(shortcut.WorkingDirectory))
            {
                diagnostics.Add(new Diagnostic(MsixCodes.ShortcutNotConverted, Severity.Info,
                    $"The arguments and start-in folder of shortcut '{shortcut.Name}' are not used: an MSIX application starts the executable without arguments."));
            }

            AddApp(target, shortcut.Name, shortcut.Description, false);
        }

        foreach (var (program, what) in project.FileAssociations.Select(a => (a.Program, "file association for " + string.Join(", ", a.Extensions)))
                     .Concat(project.Protocols.Select(p => (p.Program, $"protocol '{p.Scheme}'"))))
        {
            var target = Find(program);
            if (target is null || !target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!apps.Any(a => a.Executable.Equals(target, StringComparison.OrdinalIgnoreCase)))
            {
                AddApp(target, project.Product.Name, null, true);
                diagnostics.Add(new Diagnostic(MsixCodes.HiddenApplication, Severity.Info,
                    $"'{target}' only serves the {what}, so its application has no Start menu entry."));
            }
        }

        if (apps.Count == 0)
        {
            var exe = files.Where(f => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f.Count(c => c == '\\')).ThenBy(f => f, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
            if (exe is not null)
                AddApp(exe, project.Product.Name, null, false);
        }

        if (project.FileAssociations.Any(a => (a.Verbs?.Count ?? 0) > 0 || !string.IsNullOrEmpty(a.Arguments) || !string.IsNullOrEmpty(a.Icon))
            || project.Protocols.Any(p => !string.IsNullOrEmpty(p.Arguments) || !string.IsNullOrEmpty(p.Icon)))
        {
            diagnostics.Add(new Diagnostic(MsixCodes.AssociationDetailsDropped, Severity.Info,
                "Extra verbs, command line arguments and icons of file associations and protocols are not converted: Windows passes the file or URL to the application as its argument and uses the application logo."));
        }

        return apps;
    }

    private static void CopyFiles(IReadOnlyList<HarvestedFile> files, string layout, string root, List<Diagnostic> diagnostics)
    {
        var logoPaths = Logos.Select(l => MsixManifest.AssetsFolder + "\\" + l.File).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            var path = root + file.RelPath;
            var first = path.Split('\\')[0];
            if (ReservedRootNames.Concat(["Registry.dat", "User.dat", "UserClasses.dat"]).Contains(first, StringComparer.OrdinalIgnoreCase) || logoPaths.Contains(path))
            {
                diagnostics.Add(new Diagnostic(MsixCodes.ReservedFileName, Severity.Warning,
                    $"'{file.RelPath}' uses a name that an MSIX reserves for the package itself, so it is left out. Put it in a subfolder with 'target'."));
                continue;
            }

            var destination = Path.Combine(layout, path);
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(file.SourcePath, destination, true);
        }
    }

    private static void WriteAssets(InstalloProject project, string layout, List<Diagnostic> diagnostics)
    {
        RgbaImage? icon = null;
        var iconPath = project.Product.Icon;
        if (string.IsNullOrWhiteSpace(iconPath))
        {
            diagnostics.Add(new Diagnostic(MsixCodes.PlaceholderAssets, Severity.Info,
                "product.icon is not set, so the MSIX logos are a plain colored square. Set product.icon to an .ico file to get your own logos."));
        }
        else
        {
            var full = Path.IsPathRooted(iconPath) ? iconPath : Path.Combine(project.ProjectDirectory, iconPath);
            try
            {
                if (!full.EndsWith(".ico", StringComparison.OrdinalIgnoreCase))
                    throw new NotSupportedException("only .ico files are used for the logos");
                icon = RgbaImage.ReadLargestIcon(full);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException or EndOfStreamException)
            {
                diagnostics.Add(new Diagnostic(MsixCodes.PlaceholderAssets, Severity.Info,
                    $"The icon '{iconPath}' could not be used for the MSIX logos ({ex.Message}), so they are a plain colored square."));
            }
        }

        var assets = Path.Combine(layout, MsixManifest.AssetsFolder);
        Directory.CreateDirectory(assets);
        foreach (var (name, size) in Logos)
        {
            var image = icon?.Scale(size) ?? RgbaImage.Solid(size, 0x2B, 0x57, 0x9A);
            File.WriteAllBytes(Path.Combine(assets, name), image.ToPng());
        }
    }

    private static bool Pack(string layout, string msixPath, string? makeAppx, List<Diagnostic> diagnostics)
    {
        if (makeAppx is null)
        {
            diagnostics.Add(new Diagnostic(MsixCodes.MakeAppxNotFound, Severity.Info,
                $"makeappx.exe was not found, so the MSIX was not packed. The package folder is '{layout}'. Install the Windows SDK or set {MakeAppxLocator.EnvironmentVariable} to its full path, then run: makeappx pack /d \"{layout}\" /p \"{msixPath}\"."));
            return false;
        }

        var start = new ProcessStartInfo(makeAppx)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in new[] { "pack", "/d", layout, "/p", msixPath, "/o" })
            start.ArgumentList.Add(argument);

        try
        {
            using var process = Process.Start(start)!;
            var error = process.StandardError.ReadToEndAsync();
            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            if (process.ExitCode == 0 && File.Exists(msixPath))
                return true;
            diagnostics.Add(new Diagnostic(MsixCodes.PackFailed, Severity.Error,
                $"makeappx.exe failed (exit {process.ExitCode}): {(output + error.Result).Trim()}"));
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            diagnostics.Add(new Diagnostic(MsixCodes.PackFailed, Severity.Error, $"makeappx.exe could not be started: {ex.Message}"));
        }

        return false;
    }

    private static void TryDelete(string folder)
    {
        try
        {
            Directory.Delete(folder, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Leaving the folder behind is harmless.
        }
    }
}
