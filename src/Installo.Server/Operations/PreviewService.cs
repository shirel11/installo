using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Installo.Core.Build.EmbeddedUi;
using Installo.Server.Protocol;

namespace Installo.Server.Operations;

/// <summary>Inputs of one preview render.</summary>
/// <param name="Page">welcome, license, folder, ready, maint, progress, ok, fail or cancel.</param>
/// <param name="Language">en or he.</param>
/// <param name="Dark">Dark theme.</param>
/// <param name="Scale">Requested scale (1 = 100 percent). Passed to the DLL as <c>scale=</c>.</param>
/// <param name="Platform">x86, x64 or arm64: which build of the DLL to use.</param>
/// <param name="Percent">Progress percent for the progress page.</param>
/// <param name="UpgradeFromOld">Show the page as an upgrade over an older version.</param>
/// <param name="ShowShield">Show the elevation shield.</param>
internal sealed record PreviewRequest(string Page, string Language, bool Dark, double Scale, string Platform, int? Percent, bool UpgradeFromOld, bool ShowShield);

/// <summary>
/// Renders embedded UI pages to PNG by running the developer preview export of <c>InstalloEmbeddedUi.dll</c> in a
/// separate <c>rundll32</c> process, so that a crash of the DLL never takes the editor down. Results are cached by a
/// hash of all inputs, including the identity of the DLL file.
/// </summary>
internal sealed class PreviewService
{
    private const string ExportName = "PreviewEmbeddedUI";
    private const int MaxCacheEntries = 128;
    private static readonly HashSet<string> Pages = new(StringComparer.Ordinal)
    {
        "welcome", "license", "folder", "ready", "maint", "progress", "ok", "fail", "cancel",
    };

    private readonly ServerOptions _options;
    private readonly ConcurrentDictionary<string, byte[]> _cache = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, CancellationTokenSource> _latest = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _running = new(2, 2);

    /// <summary>Creates the service.</summary>
    public PreviewService(ServerOptions options) => _options = options;

    /// <summary>Renders (or fetches from cache) one page. Returns the JSON result object.</summary>
    public async Task<object> RenderAsync(PreviewRequest request, CancellationToken cancellationToken)
    {
        if (!Pages.Contains(request.Page))
        {
            throw new RpcException(RpcErrors.InvalidParams, $"Unknown page '{request.Page}'. Use one of: {string.Join(", ", Pages)}.");
        }

        if (request.Language is not ("en" or "he"))
        {
            throw new RpcException(RpcErrors.InvalidParams, "lang must be 'en' or 'he'.");
        }

        var dll = LocateDll(request.Platform);
        var key = Hash(dll, request);
        if (_cache.TryGetValue(key, out var hit))
        {
            return Result(hit, cached: true);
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
                    return Result(hit, cached: true);
                }

                var png = await RunPreviewProcessAsync(dll, request, mine.Token).ConfigureAwait(false);
                if (_cache.Count >= MaxCacheEntries)
                {
                    _cache.Clear();
                }

                _cache[key] = png;
                return Result(png, cached: false);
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
            dll = EmbeddedUiLocator.FindDll(platform);
        }

        const string Hint = "Build it with: src\\Native\\EmbeddedUi\\build-native.ps1 -Preview";
        if (dll is null)
        {
            throw new RpcException(RpcErrors.OperationFailed, $"The embedded UI preview DLL ({platform}) was not found. {Hint}", new { reason = "previewDllMissing" });
        }

        if (!HasPreviewExport(dll.FullName))
        {
            throw new RpcException(
                RpcErrors.OperationFailed,
                $"'{dll.FullName}' was built without the preview export, so it cannot render pages. Rebuild it with: src\\Native\\EmbeddedUi\\build-native.ps1 -Preview",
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
        var arguments = $"\"{dll.FullName}\",{ExportName} page={request.Page} lang={request.Language} dark={(request.Dark ? 1 : 0)}"
            + $" scale={request.Scale.ToString("0.##", CultureInfo.InvariantCulture)}{pct}"
            + $" old={(request.UpgradeFromOld ? 1 : 0)} shield={(request.ShowShield ? 1 : 0)} shot={shot}";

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
            try
            {
                File.Delete(shot);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A leftover scratch image is harmless.
            }
        }
    }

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
        var text = string.Join(
            '|',
            dll.FullName,
            dll.Length.ToString(CultureInfo.InvariantCulture),
            dll.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture),
            r.Page,
            r.Language,
            r.Dark ? "1" : "0",
            r.Scale.ToString("R", CultureInfo.InvariantCulture),
            r.Platform,
            r.Percent?.ToString(CultureInfo.InvariantCulture) ?? "",
            r.UpgradeFromOld ? "1" : "0",
            r.ShowShield ? "1" : "0");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    private static object Result(byte[] png, bool cached)
    {
        // PNG: 8 byte signature, then IHDR with big endian width and height.
        int width = 0, height = 0;
        if (png.Length >= 24)
        {
            width = (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19];
            height = (png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23];
        }

        return new { mimeType = "image/png", png = Convert.ToBase64String(png), width, height, cached };
    }
}
