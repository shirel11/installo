using System.Text.Json;
using Installo.Core.Diagnostics;
using Installo.Core.Lint;
using Installo.Core.Parsing;
using Installo.Core.Validation;
using Installo.Server.Language;
using Installo.Server.Operations;
using Installo.Server.Protocol;

namespace Installo.Server;

public sealed partial class InstalloServer
{
    private const int DefaultTestTimeoutMinutes = 15;

    private sealed record ProjectSource(string YamlPath, string Text);

    /// <summary>
    /// Finds the YAML to work on. <c>uri</c> uses the text of the open document when there is one (so unsaved edits count),
    /// <c>path</c> may be a file or a folder with <c>installo.yaml</c>, and <c>text</c> overrides the content.
    /// </summary>
    private ProjectSource ResolveProject(JsonElement p)
    {
        var uri = p.GetString("uri");
        var given = p.GetString("text");
        string path;
        if (uri is not null)
        {
            path = PathOf(uri);
            if (given is null && _documents.TryGetValue(uri, out var open))
            {
                given = open.Text;
            }
        }
        else if (p.GetString("path") is { Length: > 0 } raw)
        {
            path = Path.GetFullPath(raw);
            if (Directory.Exists(path))
            {
                path = new[] { "installo.yaml", "installo.yml" }.Select(n => Path.Combine(path, n)).FirstOrDefault(File.Exists)
                    ?? throw new RpcException(RpcErrors.InvalidParams, $"No installo.yaml found in '{path}'.");
            }
        }
        else
        {
            throw new RpcException(RpcErrors.InvalidParams, "Give 'uri' or 'path' of the installo.yaml.");
        }

        if (given is null)
        {
            if (!File.Exists(path))
            {
                throw new RpcException(RpcErrors.InvalidParams, $"File not found: '{path}'.");
            }

            given = File.ReadAllText(path);
        }

        return new ProjectSource(path, given);
    }

    private static string RequireFile(JsonElement p, string name)
    {
        var value = p.GetString(name);
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new RpcException(RpcErrors.InvalidParams, $"'{name}' is required.");
        }

        var full = Path.GetFullPath(value);
        return File.Exists(full) ? full : throw new RpcException(RpcErrors.InvalidParams, $"File not found: '{full}'.");
    }

    private object Model(JsonElement p)
    {
        var source = ResolveProject(p);
        var analysis = DocumentAnalyzer.Analyze(source.Text, source.YamlPath);
        var document = new TextDocument(source.Text);
        object? model = null;
        if (analysis.Project is { } project)
        {
            try
            {
                model = JsonSerializer.SerializeToElement(project, RpcJson.Options);
            }
            catch (NotSupportedException ex)
            {
                throw new RpcException(RpcErrors.InternalError, "The model could not be converted to JSON: " + ex.Message);
            }
        }

        return new
        {
            ok = model is not null && analysis.Diagnostics.All(d => d.Severity != Severity.Error),
            path = source.YamlPath,
            model,
            diagnostics = DiagnosticJson.ToDtos(analysis.Diagnostics, document, _options.DocsBaseUrl),
        };
    }

    private async Task<object> BuildAsync(JsonElement p, JsonElement id, CancellationToken ct)
    {
        var source = ResolveProject(p);
        var request = new BuildRequest(
            source.YamlPath,
            source.Text,
            p.GetString("output"),
            p.GetString("intermediate"),
            p.GetBool("noValidate"),
            p.GetBool("noSign"),
            p.GetBool("noOutputs"),
            p.GetBool("warnAsError"),
            p.GetString("baseline"));

        await _buildGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var outcome = await Task.Run(
                () => BuildPipeline.Run(
                    request,
                    _options.Hooks,
                    (step, message) => SendProgressAsync(id, "build", step, BuildPipeline.TotalSteps, message).GetAwaiter().GetResult(),
                    ct),
                ct).ConfigureAwait(false);
            return new
            {
                success = outcome.Success,
                msiPath = outcome.MsiPath,
                upgradeReportPath = outcome.UpgradeReportPath,
                outputs = outcome.Outputs,
                diagnostics = DiagnosticJson.ToDtos(outcome.Diagnostics, new TextDocument(source.Text), _options.DocsBaseUrl),
            };
        }
        finally
        {
            _buildGate.Release();
        }
    }

    private async Task<object> ValidateAsync(JsonElement p, CancellationToken ct)
    {
        var msi = RequireFile(p, "msi");
        var suppress = new List<string>();
        if (p.TryGetProperty("suppress", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            suppress.AddRange(list.EnumerateArray().Select(e => e.GetString()).OfType<string>());
        }

        var cub = p.GetString("cub");
        var diagnostics = await Task.Run(() => IceValidator.Validate(msi, cub, p.GetBool("includeInfo"), suppress), ct).ConfigureAwait(false);
        return new
        {
            success = diagnostics.All(d => d.Severity != Severity.Error),
            diagnostics = DiagnosticJson.ToDtos(diagnostics, null, _options.DocsBaseUrl),
        };
    }

    private async Task<object> DiffAsync(JsonElement p, CancellationToken ct)
    {
        var previous = RequireFile(p, "previous");
        var current = RequireFile(p, "current");
        return await Task.Run(
            () =>
            {
                var diagnostics = UpgradeGuard.Compare(previous, current);
                return new
                {
                    success = diagnostics.All(d => d.Severity != Severity.Error),
                    diagnostics = DiagnosticJson.ToDtos(diagnostics, null, _options.DocsBaseUrl),
                    report = UpgradeReport.ToMarkdown(previous, current, diagnostics),
                };
            },
            ct).ConfigureAwait(false);
    }

    private async Task<object> TestAsync(JsonElement p, JsonElement id, CancellationToken ct)
    {
        var run = _options.Hooks.RunSandboxTest
            ?? throw new RpcException(RpcErrors.OperationFailed, "Windows Sandbox testing is not available in this host.", new { reason = "testUnavailable" });

        string msi;
        var baseline = p.GetString("baseline") is { Length: > 0 } b ? Path.GetFullPath(b) : null;
        if (p.GetString("msi") is { Length: > 0 } explicitMsi)
        {
            msi = Path.GetFullPath(explicitMsi);
        }
        else
        {
            var source = ResolveProject(p);
            var parse = ProjectParser.Parse(source.Text, source.YamlPath);
            if (parse.HasErrors || parse.Project is not { } project)
            {
                return new
                {
                    started = false,
                    success = false,
                    diagnostics = DiagnosticJson.ToDtos(parse.Diagnostics, new TextDocument(source.Text), _options.DocsBaseUrl),
                };
            }

            var yamlDir = Path.GetDirectoryName(source.YamlPath)!;
            msi = BuildPipeline.DefaultMsiPath(project, yamlDir);
            if (baseline is null && project.Upgrade.Baseline is { Length: > 0 } rel)
            {
                baseline = Path.GetFullPath(Path.Combine(yamlDir, rel));
            }
        }

        foreach (var file in new[] { msi, baseline }.OfType<string>())
        {
            if (!File.Exists(file))
            {
                throw new RpcException(RpcErrors.OperationFailed, $"File not found: '{file}'. Build first.", new { reason = "msiMissing" });
            }
        }

        var minutes = p.GetInt("timeoutMinutes", DefaultTestTimeoutMinutes);
        if (minutes <= 0)
        {
            throw new RpcException(RpcErrors.InvalidParams, "timeoutMinutes must be positive.");
        }

        const int total = 4;
        var step = 0;
        await SendProgressAsync(id, "test", ++step, total, "Preparing the Sandbox test").ConfigureAwait(false);
        var progress = new SyncProgress(text => SendProgressAsync(id, "test", Math.Min(++step, total - 1), total, text).GetAwaiter().GetResult());
        SandboxTestResult result;
        try
        {
            result = await Task.Run(() => run(new SandboxTestRequest(msi, baseline, minutes, p.GetBool("keepOpen")), progress, ct), ct).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            throw new RpcException(RpcErrors.OperationFailed, ex.Message, new { reason = "testFailedToRun" });
        }

        await SendProgressAsync(id, "test", total, total, result.Success ? "Test passed" : "Test failed").ConfigureAwait(false);
        var diagnostics = new List<Diagnostic>();
        foreach (var failed in result.Steps.Where(s => !s.Succeeded))
        {
            diagnostics.Add(new Diagnostic("INS7001", Severity.Error, $"Step '{failed.Name}' failed with exit code {failed.ExitCode}. See {Path.Combine(result.LogsFolder, failed.Log)}."));
        }

        if (result.Error.Length > 0)
        {
            diagnostics.Add(new Diagnostic("INS7002", Severity.Error, $"The test script failed: {result.Error}"));
        }

        diagnostics.AddRange(result.Leftovers.Select(item => new Diagnostic("INS7003", Severity.Warning, $"Left behind after uninstall: {item}")));
        return new
        {
            started = true,
            success = result.Success,
            logsFolder = result.LogsFolder,
            steps = result.Steps,
            leftovers = result.Leftovers,
            error = result.Error,
            diagnostics = DiagnosticJson.ToDtos(diagnostics, null, _options.DocsBaseUrl),
        };
    }

    private async Task<object> PreviewAsync(JsonElement p, CancellationToken ct)
    {
        var scale = p.TryGetProperty("scale", out var s) && s.ValueKind == JsonValueKind.Number ? s.GetDouble() : 1.0;
        if (scale is < 0.5 or > 4)
        {
            throw new RpcException(RpcErrors.InvalidParams, "scale must be between 0.5 and 4.");
        }

        var request = new PreviewRequest(
            p.GetString("page") ?? "welcome",
            p.GetString("lang") ?? "en",
            p.GetBool("dark"),
            scale,
            p.GetString("platform") ?? "x64",
            p.TryGetProperty("percent", out var pct) && pct.ValueKind == JsonValueKind.Number ? pct.GetInt32() : null,
            p.GetBool("upgradeFromOld"),
            p.GetBool("shield"));
        return await _preview.RenderAsync(request, ct).ConfigureAwait(false);
    }

    private Task SendProgressAsync(JsonElement requestId, string operation, int step, int total, string message) =>
        SendNotificationAsync("installo/progress", new { requestId, operation, step, total, message });

    /// <summary>An <see cref="IProgress{T}"/> that runs the callback on the calling thread, so notifications keep their order.</summary>
    private sealed class SyncProgress(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }
}
