using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Installo.Core.Build.EmbeddedUi;
using Installo.Server.Protocol;

namespace Installo.Server.Operations;

/// <summary>Inputs of one preview render.</summary>
/// <param name="Page">welcome, license, folder, features, ready, maint, progress, ok, fail, cancel, or <c>custom:&lt;id&gt;</c> for a custom page of the project.</param>
/// <param name="Language">A culture of the installer languages (en, he, de, fr, es, it, pt-BR, ru, ar, ja, zh-CN; see docs/languages.md).</param>
/// <param name="Dark">Dark theme.</param>
/// <param name="Scale">Requested scale (1 = 100 percent). Passed to the DLL as <c>scale=</c>.</param>
/// <param name="Platform">x86, x64 or arm64: which build of the DLL to use.</param>
/// <param name="Percent">Progress percent for the progress page.</param>
/// <param name="UpgradeFromOld">Show the page as an upgrade over an older version.</param>
/// <param name="ShowShield">Show the elevation shield (ignored when <paramref name="Project"/> is set: the project's scope decides).</param>
/// <param name="Project">The real project to draw, or null to draw sample text.</param>
/// <param name="SampleReason">Why sample text is used (set when <paramref name="Project"/> is null).</param>
internal sealed record PreviewRequest(
    string Page,
    string Language,
    bool Dark,
    double Scale,
    string Platform,
    int? Percent,
    bool UpgradeFromOld,
    bool ShowShield,
    EmbeddedUiPreviewData? Project = null,
    string? SampleReason = null);

/// <summary>
/// Renders embedded UI pages to PNG by running the developer preview export of <c>InstalloEmbeddedUi.dll</c> in a
/// separate <c>rundll32</c> process, so that a crash of the DLL never takes the editor down. Results are cached by a
/// hash of all inputs, including the identity of the DLL file.
/// </summary>
internal sealed partial class PreviewService
{
    private const string ExportName = "PreviewEmbeddedUI";
    private const int MaxCacheEntries = 128;
    private static readonly HashSet<string> Pages = new(StringComparer.Ordinal)
    {
        "welcome", "license", "folder", "features", "ready", "maint", "progress", "ok", "fail", "cancel",
    };

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]{0,71}$", RegexOptions.CultureInvariant)]
    private static partial Regex PageIdPattern();

    private readonly ServerOptions _options;
    private readonly ConcurrentDictionary<string, byte[]> _cache = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _latest = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _running = new(2, 2);

    /// <summary>Creates the service.</summary>
    public PreviewService(ServerOptions options) => _options = options;

    /// <summary>Renders (or fetches from cache) one page. Returns the JSON result object.</summary>
    public async Task<object> RenderAsync(PreviewRequest request, CancellationToken cancellationToken)
    {
        ValidatePage(request);

        if (Installo.Core.Build.Ui.UiLanguages.Parse(request.Language) is not { } language)
        {
            throw new RpcException(RpcErrors.InvalidParams,
                $"lang must be one of: {string.Join(", ", Installo.Core.Build.Ui.UiLanguages.All.Select(l => l.Culture))}.");
        }

        request = request with { Language = language.Culture };

        var dll = LocateDll(request.Platform);
        var key = Hash(dll, request);
        if (_cache.TryGetValue(key, out var hit))
        {
            return Result(hit, cached: true, request);
        }

        // Debounce: a newer request for the same inputs replaces this one while it waits.
        using var mine = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (_latest.TryGetValue(key, out var previous))
        {
            await previous.CancelAsync().ConfigureAwait(false);
        }

        _latest[key] = mine;
        try
        {
            await Task.Delay(_options.PreviewDebounce, mine.Token).ConfigureAwait(false);
            await _running.WaitAsync(mine.Token).ConfigureAwait(false);
            try
            {
                if (_cache.TryGetValue(key, out hit))
                {
                    return Result(hit, cached: true, request);
                }

                var png = await RunPreviewProcessAsync(dll, request, mine.Token).ConfigureAwait(false);
                if (_cache.Count >= MaxCacheEntries)
                {
                    _cache.Clear();
                }

                _cache[key] = png;
                return Result(png, cached: false, request);
            }
            finally
            {
                _running.Release();
            }
        }
        finally
        {
            _latest.TryRemove(new KeyValuePair<string, CancellationTokenSource>(key, mine));
        }
    }

    private static void ValidatePage(PreviewRequest request)
    {
        if (request.Page.StartsWith("custom:", StringComparison.Ordinal))
        {
            var id = request.Page[7..];
            if (!PageIdPattern().IsMatch(id))
            {
                throw new RpcException(RpcErrors.InvalidParams, $"'{id}' is not a valid custom page id.");
            }

            if (request.Project is null)
            {
                throw new RpcException(RpcErrors.InvalidParams, $"Custom page '{id}' cannot be drawn: the project could not be read ({request.SampleReason ?? "no document"}).");
            }

            if (!request.Project.PageIds.Contains(id, StringComparer.Ordinal))
            {
                throw new RpcException(RpcErrors.InvalidParams, $"The project has no custom page '{id}'.");
            }

            return;
        }

        if (!Pages.Contains(request.Page))
        {
            throw new RpcException(RpcErrors.InvalidParams, $"Unknown page '{request.Page}'. Use one of: {string.Join(", ", Pages)}, or custom:<id>.");
        }
    }

    private FileInfo LocateDll(string platform)
    {
        if (platform is not ("x86" or "x64" or "arm64"))
        {
            throw new RpcException(RpcErrors.InvalidParams, "platform must be x86, x64 or arm64.");
        }

        FileInfo? dll;
        if (_options.PreviewDllDirectory is { Length: > 0 } dir)
        {
            // An explicit folder is the only place searched.
            var candidate = Path.Combine(dir, platform, "InstalloEmbeddedUi.dll");
            dll = File.Exists(candidate) ? new FileInfo(candidate) : null;
        }
        else
        {
            dll = EmbeddedUiLocator.FindDll(platform, preview: true);
        }

        const string Hint = "Build it with: src\\Native\\EmbeddedUi\\build-native.ps1";
        if (dll is null)
        {
            throw new RpcException(RpcErrors.OperationFailed, $"The embedded UI preview DLL ({platform}) was not found. {Hint}", new { reason = "previewDllMissing" });
        }

        if (!HasPreviewExport(dll.FullName))
        {
            throw new RpcException(
                RpcErrors.OperationFailed,
                $"'{dll.FullName}' was built without the preview export, so it cannot render pages. Rebuild it with: src\\Native\\EmbeddedUi\\build-native.ps1",
                new { reason = "previewExportMissing" });
        }

        return dll;
    }

    /// <summary>Export names are stored as plain ASCII in the PE file, so a byte search tells whether the preview export exists.</summary>
    private static bool HasPreviewExport(string path)
    {
        var needle = Encoding.ASCII.GetBytes(ExportName + "W");
        return File.ReadAllBytes(path).AsSpan().IndexOf(needle) >= 0;
    }

    private async Task<byte[]> RunPreviewProcessAsync(FileInfo dll, PreviewRequest request, CancellationToken cancellationToken)
    {
        var folder = ScratchFolder();
        Directory.CreateDirectory(folder);
        var shot = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".png");
        var pct = request.Percent is { } p ? $" pct={p.ToString(CultureInfo.InvariantCulture)}" : "";
        var inputs = new List<string>();
        var strings = StringsText(request);
        var config = request.Project is { } project ? WriteProjectFiles(folder, project, inputs, strings) : WriteStringsOnly(folder, strings, inputs);
        var arguments = $"\"{dll.FullName}\",{ExportName} page={request.Page} lang={request.Language} dark={(request.Dark ? 1 : 0)}"
            + $" scale={request.Scale.ToString("0.##", CultureInfo.InvariantCulture)}{pct}"
            + $" old={(request.UpgradeFromOld ? 1 : 0)} shield={(Shield(request) ? 1 : 0)}"
            + (config is null ? "" : $" config={config}")
            + $" shot={shot}";

        using var process = new Process();
        process.StartInfo = new ProcessStartInfo(Rundll32(request.Platform), arguments) { UseShellExecute = false, CreateNoWindow = false };
        try
        {
            process.Start();
            using var timeout = new CancellationTokenSource(_options.PreviewTimeout);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            try
            {
                await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                Kill(process);
                throw new RpcException(RpcErrors.OperationFailed, $"The preview did not finish within {_options.PreviewTimeout.TotalSeconds:0} seconds and was stopped.", new { reason = "previewTimeout" });
            }
            catch (OperationCanceledException)
            {
                Kill(process);
                throw;
            }

            if (!File.Exists(shot))
            {
                throw new RpcException(RpcErrors.OperationFailed, $"The preview process ended (exit code {process.ExitCode}) without writing an image.", new { reason = "previewNoImage" });
            }

            return await File.ReadAllBytesAsync(shot, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            foreach (var file in inputs.Append(shot))
            {
                try
                {
                    File.Delete(file);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // A leftover scratch file is harmless.
                }
            }
        }
    }

    private static bool Shield(PreviewRequest request) => request.Project?.NeedsElevation ?? request.ShowShield;

    /// <summary>
    /// The DLL splits its command line at spaces, so the project goes in a scratch file of UTF-8 <c>key=value</c> lines. The license
    /// and the page definition are written next to it. Logo and license paths were resolved and checked by <see cref="EmbeddedUiPreviewData"/>.
    /// Returns the path of the config file; every file created is added to <paramref name="created"/>.
    /// </summary>
    private static string WriteProjectFiles(string folder, EmbeddedUiPreviewData project, List<string> created, string? strings)
    {
        var id = Guid.NewGuid().ToString("N");
        var lines = new List<string>
        {
            "product=" + OneLine(project.ProductName),
            "version=" + OneLine(project.Version),
            "vendor=" + OneLine(project.Manufacturer),
        };
        if (project.InstallDir.Length > 0)
        {
            lines.Add("dir=" + OneLine(project.InstallDir));
        }

        if (project.Accent is not null)
        {
            lines.Add("accent=" + project.Accent);
        }

        if (project.LogoPath is not null)
        {
            lines.Add("logo=" + OneLine(project.LogoPath));
        }

        if (project.LaunchPath is not null)
        {
            lines.Add("launch=" + OneLine(project.LaunchPath));
        }

        if (project.LicenseRtf is not null)
        {
            var license = Path.Combine(folder, id + ".license.rtf");
            File.WriteAllBytes(license, project.LicenseRtf);
            created.Add(license);
            lines.Add("license=" + license);
        }

        if (project.PagesJson is not null)
        {
            var pages = Path.Combine(folder, id + ".pages.json");
            File.WriteAllBytes(pages, project.PagesJson);
            created.Add(pages);
            lines.Add("pages=" + pages);
        }

        // Images of the blocks in pages.json: "img0=<path>", "img1=<path>", ... (the file at index i is the resource img{i}).
        for (var i = 0; i < (project.ImagePaths?.Count ?? 0); i++)
        {
            lines.Add($"img{i}=" + OneLine(project.ImagePaths![i]));
        }

        AddStrings(lines, folder, id, strings, created);
        var config = Path.Combine(folder, id + ".cfg");
        File.WriteAllLines(config, lines, new UTF8Encoding(false));
        created.Add(config);
        return config;
    }

    /// <summary>The strings resource of the request's language as the build writes it, or null when the built-in text is used (en and he without project texts).</summary>
    private static string? StringsText(PreviewRequest request) =>
        EmbeddedUiPreviewData.StringsFor(request.Language, request.Project?.Overrides, request.Project?.Texts, request.Project?.Culture);

    /// <summary>Writes the strings resource next to the config and points the DLL at it (<c>strings=</c>); the DLL takes right to left and the base table from it.</summary>
    private static void AddStrings(List<string> lines, string folder, string id, string? strings, List<string> created)
    {
        if (strings is null)
        {
            return;
        }

        var file = Path.Combine(folder, id + ".strings.txt");
        File.WriteAllText(file, strings, new UTF8Encoding(false));
        created.Add(file);
        lines.Add("strings=" + file);
    }

    private static string? WriteStringsOnly(string folder, string? strings, List<string> created)
    {
        if (strings is null)
        {
            return null;
        }

        var id = Guid.NewGuid().ToString("N");
        var lines = new List<string>();
        AddStrings(lines, folder, id, strings, created);
        var config = Path.Combine(folder, id + ".cfg");
        File.WriteAllLines(config, lines, new UTF8Encoding(false));
        created.Add(config);
        return config;
    }

    private static string OneLine(string value) => value.Replace('\r', ' ').Replace('\n', ' ');

    private static string ScratchFolder()
    {
        // The DLL reads "shot=<path>" from a space separated command line, so the path cannot contain a space.
        var temp = Path.Combine(Path.GetTempPath(), "installo-preview");
        if (!temp.Contains(' '))
        {
            return temp;
        }

        var common = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Installo", "preview");
        return common.Contains(' ')
            ? throw new RpcException(RpcErrors.OperationFailed, "No temporary folder without spaces in its path is available for the preview image.")
            : common;
    }

    private static string Rundll32(string platform)
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var wow = Path.Combine(windows, "SysWOW64", "rundll32.exe");
        return platform == "x86" && File.Exists(wow) ? wow : Path.Combine(windows, "System32", "rundll32.exe");
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Already gone.
        }
    }

    private static string Hash(FileInfo dll, PreviewRequest r)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Add(string? text)
        {
            var bytes = Encoding.UTF8.GetBytes(text ?? "");
            hash.AppendData(BitConverter.GetBytes(bytes.Length));
            hash.AppendData(bytes);
        }

        Add(dll.FullName);
        Add(dll.Length.ToString(CultureInfo.InvariantCulture));
        Add(dll.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture));
        Add(r.Page);
        Add(r.Language);
        Add(StringsText(r));
        Add(r.Dark ? "1" : "0");
        Add(r.Scale.ToString("R", CultureInfo.InvariantCulture));
        Add(r.Platform);
        Add(r.Percent?.ToString(CultureInfo.InvariantCulture));
        Add(r.UpgradeFromOld ? "1" : "0");
        Add(Shield(r) ? "1" : "0");
        if (r.Project is not { } p)
        {
            Add("sample");
            return Convert.ToHexString(hash.GetHashAndReset());
        }

        Add(p.ProductName);
        Add(p.Version);
        Add(p.Manufacturer);
        Add(p.InstallDir);
        Add(p.Accent);
        Add(p.LogoPath);
        if (p.LogoPath is not null)
        {
            // The logo is read by the DLL, so a changed file must not be served from the cache.
            var logo = new FileInfo(p.LogoPath);
            Add(logo.Length.ToString(CultureInfo.InvariantCulture));
            Add(logo.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture));
        }

        Add(p.LicenseRtf is null ? null : Convert.ToHexString(SHA256.HashData(p.LicenseRtf)));
        Add(p.PagesJson is null ? null : Convert.ToHexString(SHA256.HashData(p.PagesJson)));
        foreach (var image in p.ImagePaths ?? [])
        {
            // Images are read by the DLL too, so a changed file must not be served from the cache.
            Add(image);
            if (File.Exists(image))
            {
                var info = new FileInfo(image);
                Add(info.Length.ToString(CultureInfo.InvariantCulture));
                Add(info.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture));
            }
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    private static object Result(byte[] png, bool cached, PreviewRequest request)
    {
        // PNG: 8 byte signature, then IHDR with big endian width and height.
        int width = 0, height = 0;
        if (png.Length >= 24)
        {
            width = (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19];
            height = (png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23];
        }

        var project = request.Project;
        var sampleParts = new List<string>();
        if (project is null)
        {
            sampleParts.Add("all");
        }
        else if (request.Page == "license" && project.LicenseRtf is null)
        {
            sampleParts.Add("license");
        }

        return new
        {
            mimeType = "image/png",
            png = Convert.ToBase64String(png),
            width,
            height,
            cached,
            usedSample = project is null,
            reason = project is null ? request.SampleReason : null,
            sampleParts,
            style = project is null ? null : project.Style.ToString().ToLowerInvariant(),
            warnings = project?.Warnings ?? [],
        };
    }
}
