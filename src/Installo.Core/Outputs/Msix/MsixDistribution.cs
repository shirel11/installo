using System.Diagnostics;
using System.Text;
using System.Xml.Linq;
using Installo.Core.Diagnostics;
using Installo.Core.Model;

namespace Installo.Core.Outputs.Msix;

/// <summary>The <c>.msixbundle</c> of several architectures and the <c>.appinstaller</c> file that points to the package.</summary>
public static class MsixDistribution
{
    private static readonly XNamespace AppInstallerNamespace = "http://schemas.microsoft.com/appx/appinstaller/2018";

    /// <summary>
    /// Packs this package and the other architecture packages listed in <c>bundle</c> into <c>&lt;name&gt;.msixbundle</c> next to the package.
    /// The other packages are built from the same YAML with another <c>platform</c> (for example with <c>platform: ${arch}</c> and <c>--var arch=arm64</c>).
    /// </summary>
    /// <returns>The bundle, or null when it could not be written (an error is reported).</returns>
    public static string? Bundle(InstalloProject project, MsixSpec spec, string msixPath, string version, string makeAppx, List<Diagnostic> diagnostics)
    {
        var others = spec.Bundle.Select(p => Path.IsPathRooted(p) ? p : Path.Combine(project.ProjectDirectory, p)).ToList();
        var missing = others.Where(p => !File.Exists(p)).ToList();
        if (missing.Count > 0)
        {
            diagnostics.Add(new Diagnostic(MsixCodes.Bundle, Severity.Error,
                $"The .msixbundle was not written: {string.Join(", ", missing.Select(m => "'" + m + "'"))} does not exist. Build the package of each other architecture first."));
            return null;
        }

        var scratch = Path.Combine(Path.GetTempPath(), "installo-bundle-" + Guid.NewGuid().ToString("N"));
        var bundlePath = Path.ChangeExtension(msixPath, ".msixbundle");
        try
        {
            Directory.CreateDirectory(scratch);
            foreach (var package in others.Prepend(msixPath))
            {
                var target = Path.Combine(scratch, Path.GetFileName(package));
                if (File.Exists(target))
                    target = Path.Combine(scratch, Path.GetFileNameWithoutExtension(package) + "-" + Guid.NewGuid().ToString("N")[..8] + ".msix");
                File.Copy(package, target);
            }

            var (code, output) = Run(makeAppx, "bundle", "/d", scratch, "/p", bundlePath, "/bv", version, "/o");
            if (code == 0 && File.Exists(bundlePath))
                return bundlePath;
            diagnostics.Add(new Diagnostic(MsixCodes.Bundle, Severity.Error, $"makeappx.exe could not write the .msixbundle (exit {code}): {output}"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            diagnostics.Add(new Diagnostic(MsixCodes.Bundle, Severity.Error, $"The .msixbundle could not be written: {ex.Message}"));
        }
        finally
        {
            try
            {
                Directory.Delete(scratch, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Left in the temp folder.
            }
        }

        return null;
    }

    /// <summary>The text of the <c>.appinstaller</c> file.</summary>
    /// <param name="spec">Where the files are published and how often Windows checks for updates.</param>
    /// <param name="input">The package identity.</param>
    /// <param name="packageFileName">File name of the <c>.msix</c> or <c>.msixbundle</c> (used when no package URI is given).</param>
    public static string AppInstallerXml(AppInstallerSpec spec, MsixManifestInput input, string packageFileName)
    {
        var bundle = packageFileName.EndsWith(".msixbundle", StringComparison.OrdinalIgnoreCase);
        var packageUri = spec.PackageUri ?? new Uri(new Uri(spec.Uri), Uri.EscapeDataString(packageFileName)).AbsoluteUri;
        var main = new XElement(AppInstallerNamespace + (bundle ? "MainBundle" : "MainPackage"),
            new XAttribute("Name", input.IdentityName),
            new XAttribute("Publisher", input.Publisher),
            new XAttribute("Version", input.Version),
            bundle ? null : new XAttribute("ProcessorArchitecture", input.Architecture),
            new XAttribute("Uri", packageUri));
        var document = new XDocument(new XDeclaration("1.0", "utf-8", null),
            new XElement(AppInstallerNamespace + "AppInstaller",
                new XAttribute("Uri", spec.Uri),
                new XAttribute("Version", input.Version),
                main,
                new XElement(AppInstallerNamespace + "UpdateSettings",
                    new XElement(AppInstallerNamespace + "OnLaunch", new XAttribute("HoursBetweenUpdateChecks", spec.HoursBetweenUpdateChecks)))));
        return document.Declaration + "\n" + document.Root!.ToString().ReplaceLineEndings("\n") + "\n";
    }

    /// <summary>Writes <c>&lt;name&gt;.appinstaller</c> next to the package.</summary>
    public static string WriteAppInstaller(AppInstallerSpec spec, MsixManifestInput input, string packagePath, List<Diagnostic> diagnostics)
    {
        var path = Path.ChangeExtension(packagePath, ".appinstaller");
        File.WriteAllText(path, AppInstallerXml(spec, input, Path.GetFileName(packagePath)), new UTF8Encoding(false));
        diagnostics.Add(new Diagnostic(MsixCodes.AppInstaller, Severity.Info,
            $"'{Path.GetFileName(path)}' was written. Publish it at {spec.Uri} and the package next to it; Windows checks for a new version every {spec.HoursBetweenUpdateChecks} hour(s) when the app starts."));
        return path;
    }

    internal static (int Code, string Output) Run(string exe, params string[] arguments)
    {
        var start = new ProcessStartInfo(exe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, (output + error.Result).Trim());
    }
}
