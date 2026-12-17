using System.Text.Json;
using Installo.Core.Build.EmbeddedUi;
using Installo.Core.Diagnostics;
using Installo.Core.Lifecycle;
using Installo.Core.Lint;
using Installo.Core.Model;
using Installo.Core.Parsing;
using Installo.Core.Pipeline;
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

    private const int TotalBuildSteps = 8;

    /// <summary>A relative path resolved against the folder of the project file (not the process working folder); null stays null.</summary>
    internal static string? ProjectRelative(string yamlPath, string? path) =>
        string.IsNullOrWhiteSpace(path) ? null : Path.GetFullPath(path, Path.GetDirectoryName(Path.GetFullPath(yamlPath))!);

    private async Task<object> BuildAsync(JsonElement p, JsonElement id, CancellationToken ct)
    {
        var source = ResolveProject(p);
        int step = 0;
        var options = new BuildPipelineOptions(source.YamlPath)
        {
            Text = source.Text,
            // Relative paths belong to the project, not to the server's working folder.
            OutputPath = ProjectRelative(source.YamlPath, p.GetString("output")),
            IntermediateDirectory = ProjectRelative(source.YamlPath, p.GetString("intermediate")),
            Validate = !p.GetBool("noValidate"),
            Sign = !p.GetBool("noSign"),
            WriteOutputs = !p.GetBool("noOutputs"),
            WarningsAsErrors = p.GetBool("warnAsError"),
            BaselinePath = ProjectRelative(source.YamlPath, p.GetString("baseline")),
            Profile = p.GetString("profile"),
            CancellationToken = ct,
            Progress = line =>
            {
                // "[3/8] Checking ..." carries the step; a sub-line (the setup.exe bundle) keeps the current one.
                var text = line.Trim();
                if (text.Length > 4 && text[0] == '[' && text.IndexOf('/') is > 1 and var slash && int.TryParse(text.AsSpan(1, slash - 1), out var n))
                {
                    step = n;
                    text = text[(text.IndexOf(']') + 1)..].Trim();
                }

                SendProgressAsync(id, "build", step, TotalBuildSteps, text).GetAwaiter().GetResult();
            },
        };

        await _buildGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var outcome = await Task.Run(() => BuildPipeline.Run(options), ct).ConfigureAwait(false);
            // A failed build reports no output path at all, so no screen can say "Built <path>" for a file that is not a result.
            var ok = outcome.Succeeded;
            return new
            {
                success = ok,
                msiPath = ok ? outcome.MsiPath : null,
                bundlePath = ok ? outcome.BundlePath : null,
                upgradeReportPath = ok ? outcome.UpgradeReportPath : null,
                outputs = ok ? outcome.OutputFiles.Where(f => f != outcome.BundlePath).ToList() : [],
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
        InstalloProject? tested = null;
        var baseline = p.GetString("baseline") is { Length: > 0 } b ? Path.GetFullPath(b) : null;
        if (p.GetString("msi") is { Length: > 0 } explicitMsi)
        {
            msi = Path.GetFullPath(explicitMsi);
        }
        else
        {
            var source = ResolveProject(p);
            var parse = ProjectLoader.LoadText(source.Text, source.YamlPath);
            if (parse.HasErrors || parse.Project is not { } project)
            {
                return new
                {
                    started = false,
                    success = false,
                    diagnostics = DiagnosticJson.ToDtos(parse.Diagnostics, new TextDocument(source.Text), _options.DocsBaseUrl),
                };
            }

            tested = project;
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

        var properties = new Dictionary<string, string>(StringComparer.Ordinal);
        if (p.TryGetProperty("properties", out var props) && props.ValueKind != JsonValueKind.Null)
        {
            if (props.ValueKind != JsonValueKind.Object)
            {
                throw new RpcException(RpcErrors.InvalidParams, "properties must be an object of NAME to string value.");
            }

            foreach (var prop in props.EnumerateObject())
            {
                if (!Installo.Core.Ids.MsiPropertyName.IsValidPublic(prop.Name))
                {
                    throw new RpcException(RpcErrors.InvalidParams, Installo.Core.Ids.MsiPropertyName.Describe(prop.Name));
                }

                if (prop.Value.ValueKind != JsonValueKind.String)
                {
                    throw new RpcException(RpcErrors.InvalidParams, $"The value of property {prop.Name} must be a string.");
                }

                properties[prop.Name] = prop.Value.GetString()!;
            }
        }

        const int total = 4;
        var step = 0;
        await SendProgressAsync(id, "test", ++step, total, "Preparing the Sandbox test").ConfigureAwait(false);
        var progress = new SyncProgress(text => SendProgressAsync(id, "test", Math.Min(++step, total - 1), total, text).GetAwaiter().GetResult());
        SandboxTestResult result;
        try
        {
            result = await Task.Run(() => run(new SandboxTestRequest(msi, baseline, minutes, p.GetBool("keepOpen"))
            {
                Expect = tested?.Expect ?? [],
                Platform = tested?.Platform ?? Platform.X64,
                Scope = tested?.Scope ?? InstallScope.PerMachine,
                Properties = properties,
                Features = tested?.Features ?? [],
                Modify = p.GetBool("modify"),
                Rollback = p.GetBool("rollback"),
            }, progress, ct), ct).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            throw new RpcException(RpcErrors.OperationFailed, ex.Message, new { reason = "testFailedToRun" });
        }

        await SendProgressAsync(id, "test", total, total, result.Success ? "Test passed" : "Test failed").ConfigureAwait(false);
        var diagnostics = new List<Diagnostic>();
        foreach (var failed in result.Steps.Where(s => !s.Succeeded))
        {
            diagnostics.Add(new Diagnostic(SandboxCodes.StepFailed, Severity.Error, $"Step '{failed.Name}' failed with exit code {failed.ExitCode}. See {Path.Combine(result.LogsFolder, failed.Log)}."));
        }

        if (result.Error.Length > 0)
        {
            diagnostics.Add(new Diagnostic(SandboxCodes.ScriptFailed, Severity.Error, $"The test script failed: {result.Error}"));
        }

        diagnostics.AddRange(result.Leftovers.Select(item => new Diagnostic(SandboxCodes.LeftBehind, Severity.Warning, $"Left behind after uninstall: {item}")));
        if (result.Modify is { } modify)
        {
            diagnostics.AddRange(modify.StillPresent.Select(f => new Diagnostic(SandboxCodes.ModifyStillPresent, Severity.Error, $"Still present after removing the optional features: {f}")));
            diagnostics.AddRange(modify.NotRestored.Select(f => new Diagnostic(SandboxCodes.ModifyNotRestored, Severity.Error, $"Removed with the optional features and not brought back by ADDLOCAL: {f}")));
        }

        if (result.Rollback is { } rollback)
        {
            if (!rollback.Triggered)
            {
                diagnostics.Add(new Diagnostic(SandboxCodes.RollbackNotTested, Severity.Error, "The forced failure did not run in the rollback step, so the rollback was not tested."));
            }

            diagnostics.AddRange(rollback.Leftovers.Select(i => new Diagnostic(SandboxCodes.RollbackLeftBehind, Severity.Error, $"Left behind after the rolled back install: {i}")));
        }

        foreach (var a in result.Assertions)
        {
            switch (a.Status)
            {
                case "fail":
                    diagnostics.Add(new Diagnostic(SandboxCodes.AssertionFailed, Severity.Error, $"Assertion failed after {a.Phase}: {a.Description}. Found: {a.Actual}." + (a.Message.Length > 0 ? " " + a.Message : "")));
                    break;
                case "error":
                    diagnostics.Add(new Diagnostic(SandboxCodes.AssertionError, Severity.Error, $"Assertion could not be evaluated after {a.Phase}: {a.Description}. {a.Message}"));
                    break;
                case "skip":
                    diagnostics.Add(new Diagnostic(SandboxCodes.AssertionSkipped, Severity.Warning, $"Assertion skipped ({a.Phase}): {a.Description}. {a.Message}"));
                    break;
            }
        }

        return new
        {
            started = true,
            success = result.Success,
            logsFolder = result.LogsFolder,
            steps = result.Steps,
            leftovers = result.Leftovers,
            assertions = result.Assertions,
            modify = result.Modify,
            rollback = result.Rollback,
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

        var (project, sampleReason) = LoadPreviewProject(p);
        var request = new PreviewRequest(
            p.GetString("page") ?? "welcome",
            p.GetString("lang") ?? project?.Culture ?? "en",
            p.GetBool("dark"),
            scale,
            p.GetString("platform") ?? "x64",
            p.TryGetProperty("percent", out var pct) && pct.ValueKind == JsonValueKind.Number ? pct.GetInt32() : null,
            p.GetBool("upgradeFromOld"),
            p.GetBool("shield"),
            project,
            sampleReason);
        return await _preview.RenderAsync(request, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// <c>installo/tryUi</c>: opens the interactive trial of the installer UI (the real native window with the project's pages, navigation, validation and
    /// rules; nothing is installed and nothing on the machine changes). Parameters: the document (<c>uri</c>, <c>path</c> or <c>text</c>), <c>mode</c>
    /// (<c>install</c> or <c>upgrade</c>), <c>language</c> (a culture of the installer languages) and <c>theme</c> (<c>light</c> or <c>dark</c>); all optional.
    /// Returns <c>{ started: true }</c> when the window is on screen, or <c>{ started: false, error }</c>. A new trial closes the previous trial window.
    /// </summary>
    private async Task<object> TryUiAsync(JsonElement p, CancellationToken ct)
    {
        var mode = p.GetString("mode") ?? "install";
        if (mode is not ("install" or "upgrade"))
        {
            throw new RpcException(RpcErrors.InvalidParams, "mode must be install or upgrade.");
        }

        var theme = p.GetString("theme");
        if (theme is not (null or "light" or "dark"))
        {
            throw new RpcException(RpcErrors.InvalidParams, "theme must be light or dark.");
        }

        var (project, reason) = LoadPreviewProject(p);
        if (project is null)
        {
            return new { started = false, error = reason is null or "noDocument" ? "There is no project to try." : reason };
        }

        // the start waits for the window to open (up to a few seconds): off the request loop
        var result = await Task.Run(() => TrialLauncher.Start(project, mode == "upgrade" ? TrialMode.Upgrade : TrialMode.Install, p.GetString("language"), theme is null ? null : theme == "dark"), ct).ConfigureAwait(false);
        result.Process?.Dispose(); // the window keeps running; this only releases the handle
        return new { started = result.Started, error = result.Error };
    }

    /// <summary>
    /// The project to draw in the preview: the open document (or file) parsed like the build does. Returns null with a short reason
    /// when there is no document or it does not parse, so the preview falls back to sample text.
    /// </summary>
    private (EmbeddedUiPreviewData? Project, string? SampleReason) LoadPreviewProject(JsonElement p)
    {
        if (p.GetString("uri") is null && p.GetString("path") is null && p.GetString("text") is null)
        {
            return (null, "noDocument");
        }

        try
        {
            var source = ResolveProject(p);
            var parse = ProjectLoader.LoadText(source.Text, source.YamlPath, ParseOptions.ForEditor);
            if (parse.Project is not { } project)
            {
                var first = parse.Diagnostics.FirstOrDefault(d => d.Severity == Severity.Error);
                return (null, first is null ? "The document could not be parsed." : $"The document could not be parsed: {first.Message}");
            }

            return (EmbeddedUiPreviewData.Create(project), null);
        }
        catch (RpcException ex)
        {
            return (null, ex.Message);
        }
    }

    private Task SendProgressAsync(JsonElement requestId, string operation, int step, int total, string message) =>
        SendNotificationAsync("installo/progress", new { requestId, operation, step, total, message });

    /// <summary>An <see cref="IProgress{T}"/> that runs the callback on the calling thread, so notifications keep their order.</summary>
    private sealed class SyncProgress(Action<string> report) : IProgress<string>
    {
        public void Report(string value) => report(value);
    }
}
