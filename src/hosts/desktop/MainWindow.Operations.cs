using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Shell;
using Installo.Studio.Server;
using Installo.Studio.Shell;
using Microsoft.Win32;

namespace Installo.Studio;

/// <summary>Build, Test, Diff and Preview from the toolbar and the menu, with progress in the status bar and on the taskbar.</summary>
public partial class MainWindow
{
    private static readonly string[] PreviewPages = ["welcome", "license", "folder", "ready", "maint", "progress", "ok", "fail", "cancel"];

    private CancellationTokenSource? _operation;
    private string? _lastMsi;

    private void BeginProgress(string text, bool indeterminate)
    {
        SetStatus(text);
        RevealButton.Visibility = Visibility.Collapsed;
        StatusProgress.Visibility = Visibility.Visible;
        StatusProgress.IsIndeterminate = indeterminate;
        StatusProgress.Value = 0;
        Taskbar.ProgressState = indeterminate ? TaskbarItemProgressState.Indeterminate : TaskbarItemProgressState.Normal;
        Taskbar.ProgressValue = 0;
    }

    private void EndProgress()
    {
        StatusProgress.Visibility = Visibility.Collapsed;
        Taskbar.ProgressState = TaskbarItemProgressState.None;
    }

    private void ShowServerProgress(JsonElement p)
    {
        int step = p.TryGetProperty("step", out JsonElement s) && s.TryGetInt32(out int si) ? si : 0;
        int total = p.TryGetProperty("total", out JsonElement t) && t.TryGetInt32(out int ti) && ti > 0 ? ti : 1;
        string message = p.TryGetProperty("message", out JsonElement m) ? m.GetString() ?? string.Empty : string.Empty;
        if (StatusProgress.Visibility != Visibility.Visible)
        {
            return;
        }

        SetStatus($"{message} ({step}/{total})");
        if (!StatusProgress.IsIndeterminate)
        {
            double fraction = Math.Clamp((double)step / total, 0, 1);
            StatusProgress.Value = fraction;
            Taskbar.ProgressValue = fraction;
        }
    }

    /// <summary>Runs one cancellable server request with progress. Returns null when it failed or was cancelled (already reported).</summary>
    private async Task<JsonElement?> RunAsync(string statusKey, string operationName, string method, object parameters, bool indeterminate = false)
    {
        if (_operation is not null)
        {
            return null;
        }

        _autoSaver.Flush();
        _operation = new CancellationTokenSource();
        CancelButton.Visibility = Visibility.Visible;
        BeginProgress(Loc.T(statusKey), indeterminate);
        try
        {
            return await _server.RequestAsync(method, parameters, _operation.Token);
        }
        catch (RpcException e) when (e.Code == -32800 || _operation.IsCancellationRequested)
        {
            SetStatus(Loc.T("ready"));
            return null;
        }
        catch (RpcException e)
        {
            SetStatus(Loc.T("operationFailed", operationName, e.Message));
            MessageBox.Show(this, e.Message, Loc.T("operationFailed", operationName, string.Empty).TrimEnd(' ', ':'), MessageBoxButton.OK, MessageBoxImage.Error);
            return null;
        }
        finally
        {
            _operation.Dispose();
            _operation = null;
            CancelButton.Visibility = Visibility.Collapsed;
            EndProgress();
            System.Windows.Input.CommandManager.InvalidateRequerySuggested();
        }
    }

    /// <summary>The status line after a build or test that the web UI started: "Built x.msi" or "Build failed (n errors)", never the last progress step.</summary>
    private string StatusAfter(string method, JsonElement result)
    {
        bool ok = result.ValueKind == JsonValueKind.Object && result.TryGetProperty("success", out JsonElement s) && s.ValueKind == JsonValueKind.True;
        switch (method)
        {
            case "installo/build" when ok && result.TryGetProperty("msiPath", out JsonElement msi) && msi.GetString() is { Length: > 0 } msiPath:
                _lastMsi = msiPath;
                RevealButton.Visibility = Visibility.Visible;
                return Loc.T("buildOk", Path.GetFileName(msiPath));
            case "installo/build":
                return Loc.T("buildFailed", ResultSummary.Summarize(result).Errors);
            case "installo/test":
                return ok ? Loc.T("testOk") : Loc.T("testFailed", string.Empty).TrimEnd();
            default:
                return Loc.T("ready");
        }
    }

    private async Task BuildAsync()
    {
        if (_doc is not { } d)
        {
            return;
        }

        JsonElement? r = await RunAsync("building", "Build", "installo/build", new { uri = d.Uri });
        if (r is not { } result)
        {
            return;
        }

        if (result.TryGetProperty("success", out JsonElement ok) && ok.ValueKind == JsonValueKind.True
            && result.TryGetProperty("msiPath", out JsonElement msi) && msi.GetString() is { Length: > 0 } msiPath)
        {
            _lastMsi = msiPath;
            SetStatus(Loc.T("buildOk", Path.GetFileName(msiPath)));
            RevealButton.Visibility = Visibility.Visible;
        }
        else
        {
            (int errors, string text) = ResultSummary.Summarize(result);
            SetStatus(Loc.T("buildFailed", errors));
            MessageBox.Show(this, text, Loc.T("buildFailed", errors), MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async Task TestAsync()
    {
        if (_doc is not { } d)
        {
            return;
        }

        if (MessageBox.Show(this, Loc.T("testConfirmText"), Loc.T("testConfirmTitle"), MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
        {
            return;
        }

        JsonElement? r = await RunAsync("testing", "Test", "installo/test", new { uri = d.Uri }, indeterminate: true);
        if (r is not { } result)
        {
            return;
        }

        bool success = result.TryGetProperty("success", out JsonElement s) && s.ValueKind == JsonValueKind.True;
        string error = result.TryGetProperty("error", out JsonElement e) ? e.GetString() ?? string.Empty : string.Empty;
        if (success)
        {
            SetStatus(Loc.T("testOk"));
            return;
        }

        string text = Loc.T("testFailed", error).Trim();
        SetStatus(text);
        string details = ResultSummary.Summarize(result).Text;
        MessageBox.Show(this, details.Length > 0 ? text + "\n\n" + details : text, Loc.T("app"), MessageBoxButton.OK, MessageBoxImage.Error);
    }

    private async Task DiffAsync()
    {
        var oldDialog = new OpenFileDialog { Filter = Loc.T("msiFilter"), Title = Loc.T("diffPickOld"), InitialDirectory = _doc?.Folder ?? string.Empty };
        if (oldDialog.ShowDialog(this) != true)
        {
            return;
        }

        string current = _lastMsi ?? string.Empty;
        if (!File.Exists(current))
        {
            var newDialog = new OpenFileDialog { Filter = Loc.T("msiFilter"), Title = Loc.T("diffPickNew"), InitialDirectory = Path.GetDirectoryName(oldDialog.FileName) };
            if (newDialog.ShowDialog(this) != true)
            {
                return;
            }

            current = newDialog.FileName;
        }

        JsonElement? r = await RunAsync("building", "Diff", "installo/diff", new { previous = oldDialog.FileName, current });
        if (r is { } result && result.TryGetProperty("report", out JsonElement report) && report.GetString() is { } text)
        {
            SetStatus(Loc.T("diffDone"));
            ResultWindow.ShowText(this, Loc.T("diff").Replace("_", string.Empty).Replace("...", string.Empty), text);
        }
    }

    private async Task PreviewAsync()
    {
        IReadOnlyList<string>? values = PromptWindow.Ask(this, Loc.T("preview").Replace("_", string.Empty), [new PromptField(Loc.T("previewPage"), PreviewPages[0], PreviewPages)], Loc.T("ok"));
        if (values is null)
        {
            return;
        }

        JsonElement? r = await RunAsync("building", "Preview", "installo/preview", new { page = values[0], lang = Loc.Locale, dark = _theme.Kind == Theming.ThemeKind.Dark }, indeterminate: true);
        if (r is { } result && result.TryGetProperty("png", out JsonElement png) && png.GetString() is { } base64)
        {
            SetStatus(Loc.T("ready"));
            ResultWindow.ShowPng(this, values[0], Convert.FromBase64String(base64));
        }
    }

    private void OnRevealClick(object sender, RoutedEventArgs e)
    {
        if (_lastMsi is { } msi && File.Exists(msi))
        {
            ExplorerLauncher.Select(msi);
        }
    }
}
