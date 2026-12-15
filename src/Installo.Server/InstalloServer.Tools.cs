using System.Text.Json;
using Installo.Core.Analysis;
using Installo.Core.Authoring;
using Installo.Core.Detect;
using Installo.Core.Diagnostics;
using Installo.Core.Msi;
using Installo.Core.Parsing;
using Installo.Core.Patching;
using Installo.Core.Pipeline;
using Installo.Core.Signing;
using Installo.Core.Transforms;
using Installo.Server.Language;
using Installo.Server.Operations;
using Installo.Server.Protocol;
using Installo.Updates;

namespace Installo.Server;

/// <summary>The server methods that expose the other commands of the command line tool (import, init, sign, outputs, patch, transform, feed, log, doctor, explain) and the smart helpers (quick fixes, suggestions).</summary>
public sealed partial class InstalloServer
{
    private static string RequireExisting(JsonElement p, string name, string folder)
    {
        var full = Resolve(folder, RequireText(p, name));
        return File.Exists(full) ? full : throw new RpcException(RpcErrors.InvalidParams, $"File not found: '{full}'.");
    }

    private static List<string> StringList(JsonElement p, string name)
    {
        var list = new List<string>();
        if (p.ValueKind == JsonValueKind.Object && p.TryGetProperty(name, out var array) && array.ValueKind != JsonValueKind.Null)
        {
            if (array.ValueKind != JsonValueKind.Array)
            {
                throw new RpcException(RpcErrors.InvalidParams, $"'{name}' must be an array of strings.");
            }

            foreach (var item in array.EnumerateArray())
            {
                list.Add(item.ValueKind == JsonValueKind.String ? item.GetString()! : throw new RpcException(RpcErrors.InvalidParams, $"'{name}' must be an array of strings."));
            }
        }

        return list;
    }

    private object DiagnosticList(IEnumerable<Diagnostic> diagnostics, string? text = null) =>
        DiagnosticJson.ToDtos(diagnostics, text is null ? null : new TextDocument(text), _options.DocsBaseUrl);

    // ---- installo/import ------------------------------------------------------------------------------------

    private async Task<object> ImportAsync(JsonElement p, CancellationToken ct)
    {
        var kind = p.GetString("kind") ?? "";
        if (!ImportRunner.IsKnown(kind))
        {
            throw new RpcException(RpcErrors.InvalidParams, $"'kind' must be one of: {string.Join(", ", ImportRunner.Kinds)}.");
        }

        var input = Path.GetFullPath(RequireText(p, "path"));
        if (!File.Exists(input) && !Directory.Exists(input))
        {
            throw new RpcException(RpcErrors.InvalidParams, $"Not found: '{input}'.");
        }

        // The YAML is returned, not written. Relative paths inside it are computed against the folder where it will live.
        var inputFolder = Directory.Exists(input) ? input : Path.GetDirectoryName(input)!;
        var target = p.GetString("output") is { Length: > 0 } output ? Path.GetFullPath(output) : Path.Combine(inputFolder, "installo.yaml");
        try
        {
            var result = await Task.Run(() => ImportRunner.Run(kind, input, Path.GetDirectoryName(target)!, Path.GetFileName(target)), ct).ConfigureAwait(false);
            return new { success = result.Success, yaml = result.Yaml, report = result.Report, diagnostics = DiagnosticList(result.Diagnostics) };
        }
        catch (MsiException ex)
        {
            throw new RpcException(RpcErrors.OperationFailed, $"'{input}' could not be read as an MSI: {ex.Message}", new { reason = "importFailed" });
        }
    }

    // ---- installo/templates, installo/init ------------------------------------------------------------------

    private static object Templates() => new
    {
        templates = ProjectTemplates.All
            .Select(t => new { id = t.Name, title = t.Title, description = t.Description })
            .Prepend(new { id = ProjectTemplates.BlankId, title = "Blank project", description = "A minimal commented starter file" })
            .ToList(),
    };

    private static object Init(JsonElement p)
    {
        var template = p.GetString("template");
        if (template is { Length: > 0 } && template != ProjectTemplates.BlankId && !ProjectTemplates.Exists(template))
        {
            throw new RpcException(RpcErrors.InvalidParams, $"Unknown template '{template}'. Use one of: {string.Join(", ", ProjectTemplates.All.Select(t => t.Name).Prepend(ProjectTemplates.BlankId))}.");
        }

        var name = p.GetString("name") is { Length: > 0 } n ? n : "My App";
        var manufacturer = p.GetString("manufacturer") is { Length: > 0 } m ? m : "My Company";
        var exe = p.GetString("exe") is { Length: > 0 } e ? e : ProjectTemplates.Identifier(name) + ".exe";
        var upgradeCode = Guid.NewGuid();
        var yaml = template is null or "" or ProjectTemplates.BlankId
            ? ProjectTemplates.RenderBlank(name, manufacturer, upgradeCode)
            : ProjectTemplates.Render(template, name, manufacturer, upgradeCode, exe);
        return new { yaml, upgradeCode = upgradeCode.ToString().ToUpperInvariant() };
    }

    // ---- installo/sign --------------------------------------------------------------------------------------

    private async Task<object> SignAsync(JsonElement p, JsonElement id, CancellationToken ct)
    {
        var source = ResolveProject(p);
        var yamlDir = Path.GetDirectoryName(source.YamlPath)!;
        var explicitFiles = StringList(p, "files");
        var parse = ProjectLoader.LoadText(source.Text, source.YamlPath, new ParseOptions { Profile = p.GetString("profile") });
        if (parse.HasErrors || parse.Project is not { } project)
        {
            return new { success = false, signed = Array.Empty<string>(), diagnostics = DiagnosticList(parse.Diagnostics, source.Text) };
        }

        List<string> files;
        if (explicitFiles.Count > 0)
        {
            files = explicitFiles.Select(f => Resolve(yamlDir, f)).ToList();
        }
        else
        {
            var msi = BuildPipeline.DefaultMsiPath(project, yamlDir);
            files = new[] { msi, Path.Combine(Path.GetDirectoryName(msi)!, Installo.Core.Bundle.BundleBuilder.DefaultFileName(project)) }.Where(File.Exists).ToList();
            if (files.Count == 0)
            {
                throw new RpcException(RpcErrors.InvalidParams, $"No files to sign: give 'files', or build first so that '{msi}' exists.");
            }
        }

        await SendProgressAsync(id, "sign", 1, 2, $"Signing {files.Count} file{(files.Count == 1 ? "" : "s")}").ConfigureAwait(false);
        await _buildGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var outcome = await Task.Run(() => SignOperation.Run(project, yamlDir, files), ct).ConfigureAwait(false);
            var diagnostics = outcome.Diagnostics.ToList();
            if (!outcome.HasSigningSection)
            {
                diagnostics.Add(new Diagnostic(SigningCodes.InvalidOptions, Severity.Error, "The project has no 'signing' section, so there is nothing to sign with."));
            }

            await SendProgressAsync(id, "sign", 2, 2, outcome.Success ? "Signed" : "Signing failed").ConfigureAwait(false);
            return new
            {
                success = outcome.HasSigningSection && diagnostics.All(d => d.Severity != Severity.Error),
                provider = outcome.Provider,
                signed = outcome.Success ? outcome.Files : [],
                diagnostics = DiagnosticList(diagnostics, source.Text),
            };
        }
        finally
        {
            _buildGate.Release();
        }
    }

    // ---- installo/outputs -----------------------------------------------------------------------------------

    private async Task<object> OutputsAsync(JsonElement p, JsonElement id, CancellationToken ct)
    {
        var source = ResolveProject(p);
        var yamlDir = Path.GetDirectoryName(source.YamlPath)!;
        var parse = ProjectLoader.LoadText(source.Text, source.YamlPath, new ParseOptions { Profile = p.GetString("profile") });
        if (parse.HasErrors || parse.Project is not { } project)
        {
            return new { success = false, folder = (string?)null, files = Array.Empty<string>(), diagnostics = DiagnosticList(parse.Diagnostics, source.Text) };
        }

        var msi = p.GetString("msi") is { Length: > 0 } given ? Resolve(yamlDir, given) : BuildPipeline.DefaultMsiPath(project, yamlDir);
        if (!File.Exists(msi))
        {
            throw new RpcException(RpcErrors.OperationFailed, $"File not found: '{msi}'. Build first.", new { reason = "msiMissing" });
        }

        var diagnostics = new List<Diagnostic>(parse.Diagnostics);
        SigningOptions? signing = null;
        if (project.Signing is not null && !p.GetBool("noSign"))
        {
            var (options, error) = SigningMapper.Map(project.Signing, yamlDir);
            if (error is not null)
            {
                diagnostics.Add(error);
            }

            signing = options;
        }

        await SendProgressAsync(id, "outputs", 1, 2, $"Writing outputs for {Path.GetFileName(msi)}").ConfigureAwait(false);
        await _buildGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var outcome = await Task.Run(
                () => OutputsOperation.Run(new OutputsRequest(msi)
                {
                    Project = project,
                    Folder = p.GetString("output") is { Length: > 0 } folder ? Resolve(yamlDir, folder) : null,
                    Sbom = p.GetBool("sbom"),
                    Psadt = p.GetBool("psadt"),
                    Answers = p.GetBool("answers"),
                    GuidePdf = p.GetBool("pdf"),
                    Msix = p.GetBool("msix"),
                    Signing = signing,
                }),
                ct).ConfigureAwait(false);
            diagnostics.AddRange(outcome.Result.Diagnostics);
            await SendProgressAsync(id, "outputs", 2, 2, "Outputs written").ConfigureAwait(false);
            return new
            {
                success = diagnostics.All(d => d.Severity != Severity.Error),
                folder = outcome.Folder,
                files = outcome.Result.Files,
                diagnostics = DiagnosticList(diagnostics, source.Text),
            };
        }
        finally
        {
            _buildGate.Release();
        }
    }

    // ---- installo/patch, installo/patchShow -----------------------------------------------------------------

    private async Task<object> PatchAsync(JsonElement p, JsonElement id, CancellationToken ct)
    {
        var baseline = RequireFile(p, "baseline");
        var target = RequireFile(p, "target");
        var output = Path.GetFullPath(RequireText(p, "output"));
        var step = 0;
        await SendProgressAsync(id, "patch", ++step, 2, "Creating the patch").ConfigureAwait(false);
        var request = new PatchRequest(baseline, target, output)
        {
            AlignProductCode = p.GetBool("alignProductCode"),
            DisplayName = p.GetString("displayName"),
            Description = p.GetString("description"),
            MoreInfoUrl = p.GetString("moreInfoUrl"),
            Classification = p.GetString("classification") ?? "Update",
            PatchWizPath = p.GetString("patchwiz"),
        };
        var (result, diagnostics) = await Task.Run(
            () => AdminOperations.CreatePatch(request, !p.GetBool("noValidate"), line => SendProgressAsync(id, "patch", 2, 2, line).GetAwaiter().GetResult()),
            ct).ConfigureAwait(false);
        return new
        {
            success = result.Success && diagnostics.All(d => d.Severity != Severity.Error),
            outputPath = result.OutputPath,
            diagnostics = DiagnosticList(diagnostics),
        };
    }

    private async Task<object> PatchShowAsync(JsonElement p, CancellationToken ct)
    {
        var msp = RequireFile(p, "msp");
        try
        {
            return await Task.Run(() => PatchInspector.Read(msp), ct).ConfigureAwait(false);
        }
        catch (MsiException ex)
        {
            throw new RpcException(RpcErrors.OperationFailed, $"{PatchCodes.Unreadable}: {ex.Message}", new { reason = "patchUnreadable" });
        }
    }

    // ---- installo/transform, installo/transformShow ---------------------------------------------------------

    private async Task<object> TransformAsync(JsonElement p, JsonElement id, CancellationToken ct)
    {
        var msi = RequireFile(p, "msi");
        var output = Path.GetFullPath(RequireText(p, "output"));
        var properties = new List<KeyValuePair<string, string>>();
        if (p.TryGetProperty("set", out var set) && set.ValueKind != JsonValueKind.Null)
        {
            if (set.ValueKind != JsonValueKind.Object)
            {
                throw new RpcException(RpcErrors.InvalidParams, "'set' must be an object of PROPERTY to string value.");
            }

            foreach (var item in set.EnumerateObject())
            {
                if (item.Value.ValueKind != JsonValueKind.String)
                {
                    throw new RpcException(RpcErrors.InvalidParams, $"The value of '{item.Name}' in 'set' must be a string.");
                }

                properties.Add(new(item.Name, item.Value.GetString()!));
            }
        }

        var scope = AdminOperations.ParseTransformScope(p.GetString("appliesTo"))
            ?? throw new RpcException(RpcErrors.InvalidParams, "'appliesTo' must be exact, family or any.");
        var from = p.GetString("from") is { Length: > 0 } ? RequireFile(p, "from") : null;
        var request = new TransformRequest(msi, output)
        {
            Properties = properties,
            DisabledFeatures = StringList(p, "disableFeatures"),
            FromMsi = from,
            Scope = scope,
        };
        await SendProgressAsync(id, "transform", 1, 1, "Creating the transform").ConfigureAwait(false);
        var (diagnostics, created) = await Task.Run(() => AdminOperations.CreateTransform(request, !p.GetBool("noIce"), p.GetString("cub")), ct).ConfigureAwait(false);
        return new
        {
            success = created && diagnostics.All(d => d.Severity != Severity.Error),
            outputPath = created ? output : null,
            diagnostics = DiagnosticList(diagnostics),
        };
    }

    private async Task<object> TransformShowAsync(JsonElement p, CancellationToken ct)
    {
        var mst = RequireFile(p, "mst");
        var msi = RequireFile(p, "msi");
        try
        {
            return await Task.Run(
                () => new { info = TransformInspector.ReadInfo(mst), changes = TransformInspector.Show(msi, mst) },
                ct).ConfigureAwait(false);
        }
        catch (MsiException ex)
        {
            throw new RpcException(RpcErrors.OperationFailed, $"{TransformCodes.ApplyFailed}: {ex.Message}", new { reason = "transformUnreadable" });
        }
    }

    // ---- installo/feed --------------------------------------------------------------------------------------

    private async Task<object> FeedAsync(JsonElement p, CancellationToken ct)
    {
        var msi = RequireFile(p, "msi");
        var request = new FeedRequest(msi, p.GetString("url"))
        {
            KeyEnv = p.GetString("keyEnv"),
            KeyFile = p.GetString("keyFile"),
            Product = p.GetString("product"),
            Channel = p.GetString("channel"),
            Version = p.GetString("version"),
            Notes = p.GetString("notes"),
            NotesFile = p.GetString("notesFile"),
            MinimumVersion = p.GetString("minimumVersion"),
            Rollback = p.GetBool("rollback"),
            Output = p.GetString("output"),
        };
        try
        {
            var result = await Task.Run(() => FeedPublisher.Publish(request), ct).ConfigureAwait(false);
            return new
            {
                success = true,
                feedPath = result.FeedPath,
                signaturePath = result.SignaturePath,
                product = result.Feed.Product,
                channel = result.Feed.Channel,
                version = result.Feed.Version,
                sha256 = result.Feed.Sha256,
                size = result.Feed.Size,
            };
        }
        catch (FeedRequestException ex)
        {
            throw new RpcException(RpcErrors.InvalidParams, ex.Message);
        }
        catch (UpdateException ex)
        {
            throw new RpcException(RpcErrors.OperationFailed, ex.Message, new { reason = "feedInvalid" });
        }
    }

    // ---- installo/analyzeLog, installo/doctor, installo/explain ---------------------------------------------

    private static async Task<object> AnalyzeLogAsync(JsonElement p, CancellationToken ct)
    {
        var path = RequireFile(p, "path");
        return await Task.Run(() => MsiLogAnalyzer.Analyze(path), ct).ConfigureAwait(false);
    }

    private static async Task<object> DoctorAsync(JsonElement p, CancellationToken ct)
    {
        if (p.GetString("product") is { Length: > 0 } product)
        {
            var report = await Task.Run(() => InstalledProductInspector.Inspect(product), ct).ConfigureAwait(false);
            return new { kind = "product", healthy = report.Healthy, product = report };
        }

        var environment = await Task.Run(EnvironmentDoctor.Run, ct).ConfigureAwait(false);
        return new { kind = "environment", healthy = environment.Healthy, checks = environment.Checks };
    }

    private object Explain(JsonElement p)
    {
        if (p.GetString("code") is { Length: > 0 } code)
        {
            return ExplainCode(code.Trim());
        }

        if (p.GetString("msi") is { Length: > 0 })
        {
            var msi = RequireFile(p, "msi");
            try
            {
                return new { kind = "msi", explanation = MsiExplainer.Explain(msi) };
            }
            catch (MsiException ex)
            {
                throw new RpcException(RpcErrors.OperationFailed, $"'{msi}' is not a readable MSI: {ex.Message}", new { reason = "msiUnreadable" });
            }
        }

        throw new RpcException(RpcErrors.InvalidParams, "Give 'code' (a diagnostic code such as INS1002) or 'msi'.");
    }

    private object ExplainCode(string code)
    {
        if (DiagnosticCatalog.Find(code) is { } entry)
        {
            return new
            {
                kind = "code",
                found = true,
                code = entry.Code,
                severity = entry.Severity,
                meaning = entry.Meaning,
                area = entry.Area,
                href = Lsp.DocumentationHref(_options.DocsBaseUrl, entry.Code),
            };
        }

        if (System.Text.RegularExpressions.Regex.IsMatch(code, @"^ICE\d+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant))
        {
            return new
            {
                kind = "code",
                found = true,
                code = code.ToUpperInvariant(),
                severity = (string?)null,
                meaning = "A rule of Microsoft's ICE validation (the same checks that Orca runs). The message of the finding carries the rule's own text and severity; Microsoft documents each rule in the Windows Installer ICE reference.",
                area = "ICE codes",
                href = Lsp.DocumentationHref(_options.DocsBaseUrl, "ice-codes"),
            };
        }

        return new { kind = "code", found = false, code = code.ToUpperInvariant() };
    }

    // ---- installo/quickFixes --------------------------------------------------------------------------------

    private object QuickFixList(JsonElement p)
    {
        var source = ResolveProject(p);
        var document = new TextDocument(source.Text);
        var analysis = DocumentAnalyzer.Analyze(source.Text, source.YamlPath);
        var fixes = QuickFixes.For(document, analysis.Diagnostics);
        return new
        {
            fixes = fixes.Select(f => new
            {
                code = f.Code,
                title = f.Title,
                diagnostic = DiagnosticJson.ToDto(f.Diagnostic, document, _options.DocsBaseUrl),
                edits = f.Edits.Select(e => new { range = Lsp.ToJson(e.Range), newText = e.NewText }).ToList(),
            }).ToList(),
        };
    }

    // ---- installo/suggest -----------------------------------------------------------------------------------

    private async Task<object> SuggestAsync(JsonElement p, CancellationToken ct)
    {
        var folder = BaseFolder(p);
        var publishDir = Resolve(folder, RequireText(p, "publishDir"));
        var projectPath = p.GetString("projectPath") is { Length: > 0 } project ? Resolve(folder, project) : null;
        var yamlDir = p.GetString("uri") is not null ? folder : null;
        try
        {
            var suggestions = await Task.Run(() => SuggestionEngine.Suggest(publishDir, projectPath, yamlDir), ct).ConfigureAwait(false);
            return new { suggestions };
        }
        catch (ProjectInspectionException ex)
        {
            throw new RpcException(RpcErrors.InvalidParams, ex.Message);
        }
    }
}
