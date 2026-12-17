using System.Text;
using Installo.Core.Build.EmbeddedUi;
using Installo.Core.Build.Ui;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Msi.Schema;

namespace Installo.Core.Build;

/// <summary>UI style, logo, license and the properties the UIs read.</summary>
/// <remarks>
/// <para>Modern writes the classic dialogs (the fallback for /qr and when the handler cannot load) plus the MsiEmbeddedUI rows:
/// the handler DLL of the package platform, <c>logo.png</c> and <c>license.rtf</c>. An Arm64 package uses an arm64 handler DLL when one was
/// built; otherwise a warning is reported and the classic dialogs are used (an x64 handler cannot be loaded by a native arm64 msiexec).
/// Classic writes the dialogs only. None writes no dialog tables and sets <c>ARPNOMODIFY=1</c> (no Change button in Apps and features).</para>
/// <para><c>INSTALLO_DEFAULT_DIR</c> holds the default folder as a formatted template, for example <c>[ProgramFiles64Folder]Acme\Agent\</c>.
/// Property table values are stored unformatted, so a consumer must run it through MsiFormatRecord; the embedded UI prefers the costed
/// <c>INSTALLDIR</c> and uses this only as a fallback. <c>INSTALLO_LAUNCH_TARGET</c> holds <c>[#FileKey]</c> of the file to launch.</para>
/// </remarks>
internal sealed partial class PackagePlanner
{
    private UiStyle _style = UiStyle.Modern;
    private Ui.UiOptions? _uiOptions;

    private void BuildUi()
    {
        var spec = _project.Ui ?? UiSpec.Default;
        _style = spec.Style;
        _generatedProperties["INSTALLO_DEFAULT_DIR"] = DefaultDirTemplate();
        if (spec.Accent is not null && spec.Style == UiStyle.Modern)
        {
            _generatedProperties["INSTALLO_UI_ACCENT"] = spec.Accent;
        }

        string? launchCommand = null;
        if (!string.IsNullOrWhiteSpace(spec.LaunchAfterInstall))
        {
            var target = FindFile(spec.LaunchAfterInstall);
            if (target is null)
            {
                Report(Severity.Error, BuildCodes.UnresolvedReference,
                    $"ui.launchAfterInstall '{spec.LaunchAfterInstall}' is not among the installed files. Use the path relative to the install folder, for example bin\\App.exe.", spec);
            }
            else
            {
                _generatedProperties["INSTALLO_LAUNCH_TARGET"] = $"[#{target.Key}]";
                _generatedProperties["INSTALLO_LAUNCH_PATH"] = target.Source.RelPath; // plain path below the install folder: the modern UI starts the program from it
                launchCommand = $"\"[#{target.Key}]\"";
                if (!spec.LaunchChecked)
                {
                    _generatedProperties["INSTALLO_LAUNCH_CHECKED"] = "0"; // the classic dialog's checkbox starts unticked (the modern UI reads pages.json "launch")
                }
            }
        }

        if (_style == UiStyle.None)
        {
            _generatedProperties["ARPNOMODIFY"] = "1";
            _uiOptions = null;
            return;
        }

        var licensePath = ResolveLicense();
        FileInfo? dll = null;
        if (_style == UiStyle.Modern)
        {
            dll = EmbeddedUiLocator.FindDll(PlatformName);
            if (dll is null && _project.Platform == Platform.Arm64)
            {
                Report(Severity.Warning, BuildCodes.EmbeddedUiFallback,
                    "No arm64 Embedded UI handler was built, so the classic dialogs are used for this Arm64 package (an x64 handler cannot be loaded by a native arm64 Windows Installer). " +
                    $"Build it with src\\Native\\EmbeddedUi\\build-native.ps1 or set {EmbeddedUiLocator.DllDirectoryVariable}.");
                _style = UiStyle.Classic;
            }
            else if (dll is null)
            {
                Report(Severity.Error, BuildCodes.EmbeddedUiMissing,
                    $"The Embedded UI handler for {PlatformName} was not found. Build it with src\\Native\\EmbeddedUi\\build-native.ps1, set {EmbeddedUiLocator.DllDirectoryVariable} to a folder with {PlatformName}\\{EmbeddedUiRows.DllFileName}, or use ui.style: classic.");
                _style = UiStyle.Classic;
            }
        }

        if (dll is not null)
        {
            AddEmbeddedUiRows(dll, spec, licensePath);
        }

        _uiOptions = new Ui.UiOptions(
            _project.Product.Name,
            LicenseRtfPath: licensePath,
            ShowInstallDirDialog: spec.Screens?.Any(s => s.Name == "folder" && s.Hidden) != true,
            ShowFeatureDialog: _project.Features.Count > 1 && _project.Features.Any(f => !f.Hidden) && spec.Screens?.Any(s => s.Name == "features" && s.Hidden) != true,
            Language: ClassicLanguage(),
            LaunchTarget: launchCommand,
            Pages: _classicPages,
            Overrides: DefaultOverrides(spec),
            Screens: spec.Screens is null ? null : [.. spec.Screens.Select(s => s with { Buttons = TxButtons(s.Buttons) })]);
        CheckStringPlaceholders(spec);
        CheckClassicLanguages(spec);
    }

    private void AddEmbeddedUiRows(FileInfo dll, UiSpec spec, string? licensePath)
    {
        var resources = new List<(string name, string path)>();
        if (!string.IsNullOrWhiteSpace(spec.Logo))
        {
            var logo = Path.GetFullPath(Path.IsPathRooted(spec.Logo) ? spec.Logo : Path.Combine(_project.ProjectDirectory, spec.Logo));
            if (!ImageFiles.IsSupported(logo) || !File.Exists(logo))
            {
                Report(Severity.Error, BuildCodes.InvalidUiResource, $"ui.logo '{spec.Logo}' must be an existing image of type {ImageFiles.SupportedTypes} (looked for '{logo}'). Paths are relative to the YAML file.");
            }
            else if (ImageFiles.ToPngPath(logo, out var logoError) is { } logoPng)
            {
                resources.Add((EmbeddedUiRows.LogoResource, logoPng));
            }
            else
            {
                Report(Severity.Error, BuildCodes.InvalidUiResource, $"ui.logo {logoError}");
            }
        }

        // The window and taskbar icon of the installer: the product icon when it is an .ico file (a missing one is reported with product.icon).
        if (!string.IsNullOrWhiteSpace(_project.Product.Icon) && _project.Product.Icon.EndsWith(".ico", StringComparison.OrdinalIgnoreCase))
        {
            var icon = Path.GetFullPath(Path.IsPathRooted(_project.Product.Icon) ? _project.Product.Icon : Path.Combine(_project.ProjectDirectory, _project.Product.Icon));
            if (File.Exists(icon))
            {
                resources.Add((EmbeddedUiRows.IconResource, icon));
            }
        }

        if (licensePath is not null)
        {
            resources.Add((EmbeddedUiRows.LicenseResource, licensePath));
        }

        if (_pagesJsonPath is not null)
        {
            resources.Add((PagesResourceName, _pagesJsonPath));
            var images = UiBlocks.ImagePaths(_pages, spec, _project.ProjectDirectory);
            for (var i = 0; i < images.Count; i++)
            {
                if (!ImageFiles.IsSupported(images[i]) || !File.Exists(images[i]))
                {
                    Report(Severity.Error, BuildCodes.InvalidUiResource, $"The image block '{images[i]}' must be an existing image of type {ImageFiles.SupportedTypes}. Paths are relative to the YAML file.");
                }
                else if (ImageFiles.ToPngPath(images[i], out var imageError) is { } imagePng)
                {
                    resources.Add((UiBlocks.ImageName(i), imagePng));
                }
                else
                {
                    Report(Severity.Error, BuildCodes.InvalidUiResource, $"The image block {imageError}");
                }
            }

            // files carried for "open: ${asset:Name}": doc0.html, doc1.pdf, ... (checked for existence by CheckBundledFiles)
            var docs = UiBlocks.BundledPaths(_pages, spec, _project.ProjectDirectory);
            for (var i = 0; i < docs.Count; i++)
            {
                resources.Add((UiBlocks.BundledName(i, docs[i]), docs[i]));
            }

            // PowerShell files of "script" checks: chk0.ps1, chk1.ps1, ... (the modern UI runs them when Next is pressed)
            var checkScripts = CheckScriptPaths(_pages, spec, _project.Checks, _project.ProjectDirectory);
            for (var i = 0; i < checkScripts.Count; i++)
            {
                resources.Add((CheckScriptName(i), checkScripts[i]));
            }
        }

        AddStringsResources(resources, spec);

        if (HasErrors)
        {
            return;
        }

        try
        {
            foreach (var row in EmbeddedUiRows.Create(dll.FullName, resources))
            {
                _rows.Add(MsiTables.MsiEmbeddedUI, row.Values);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or FileNotFoundException)
        {
            Report(Severity.Error, BuildCodes.InvalidUiResource, ex.Message);
            return;
        }

        _hashedFiles.Add(dll.FullName);
        _hashedFiles.AddRange(resources.Select(r => r.path));
    }

    /// <summary>
    /// Resolves product.license to an RTF file: .rtf is used as is, .md and .txt are converted into a scratch file.
    /// Null (nothing shown) when there is no license or an error was reported.
    /// </summary>
    private string? ResolveLicense()
    {
        var license = _project.Product.License;
        if (string.IsNullOrWhiteSpace(license))
        {
            return null;
        }

        var full = Path.GetFullPath(Path.IsPathRooted(license) ? license : Path.Combine(_project.ProjectDirectory, license));
        if (!File.Exists(full))
        {
            Report(Severity.Error, BuildCodes.InvalidUiResource, $"product.license '{license}' was not found (looked for '{full}'). Paths are relative to the YAML file.");
            return null;
        }

        var extension = Path.GetExtension(full).ToLowerInvariant();
        if (extension == ".rtf")
        {
            _hashedFiles.Add(full);
            return full;
        }

        if (extension is not (".md" or ".markdown" or ".txt"))
        {
            Report(Severity.Error, BuildCodes.InvalidUiResource, $"product.license '{license}' must be an .rtf, .md or .txt file.");
            return null;
        }

        try
        {
            var text = File.ReadAllText(full);
            var rtf = extension == ".txt" ? Ui.LicenseRtf.FromPlainText(text) : Ui.LicenseRtf.FromMarkdown(text);
            var path = Path.Combine(_scratchDirectory, "installo-license-" + Guid.NewGuid().ToString("N") + ".rtf");
            Directory.CreateDirectory(_scratchDirectory);
            File.WriteAllText(path, rtf, Encoding.ASCII);
            TemporaryFiles.Add(path);
            _hashedFiles.Add(full);
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Report(Severity.Error, BuildCodes.InvalidUiResource, $"product.license '{license}' could not be converted: {ex.Message}");
            return null;
        }
    }

    /// <summary>The default install folder as a formatted template, for example <c>[ProgramFiles64Folder]Acme\Agent\</c>.</summary>
    private string DefaultDirTemplate() => $"[{_layout.Root}]" + string.Concat(_layout.Segments.Select(s => s + "\\"));
}
