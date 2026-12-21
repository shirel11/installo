using Installo.Core.Authoring;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Patching;
using Installo.Core.Transforms;

namespace Installo.Core.Pipeline;

/// <summary>Builds the transforms (YAML <c>transforms:</c>) and the patch (YAML <c>patch:</c>) of a project from its built MSI.</summary>
public static class AdminOutputs
{
    /// <summary>Writes every transform next to the MSI, then the patch. Returns false when something failed (the diagnostics say what).</summary>
    /// <param name="project">The project.</param>
    /// <param name="msi">The built (and signed) MSI.</param>
    /// <param name="validate">Check the transforms with ICE and the patch on administrative images.</param>
    /// <param name="progress">Receives one line per output.</param>
    /// <param name="diagnostics">Receives everything found.</param>
    /// <param name="written">Receives the files written.</param>
    /// <returns>True when all outputs were written.</returns>
    public static bool Write(InstalloProject project, string msi, bool validate, Action<string> progress, List<Diagnostic> diagnostics, List<string> written)
    {
        var folder = Path.GetDirectoryName(msi)!;
        foreach (var transform in project.Transforms)
        {
            var mst = Path.Combine(folder, transform.Name + ".mst");
            progress($"      Building transform {Path.GetFileName(mst)}");
            var (found, created) = AdminOperations.CreateTransform(ToRequest(transform, msi, mst), validate, null);
            diagnostics.AddRange(found.Select(d => d.Location is null ? d with { Location = project.Locations.Find(transform) } : d));
            if (!created)
            {
                return false;
            }

            written.Add(mst);
        }

        if (project.Patch is not { } patch)
        {
            return true;
        }

        var baselines = patch.Baselines.Select(b => Path.GetFullPath(Path.Combine(project.ProjectDirectory, b))).ToList();
        var output = patch.Output is { } given
            ? Path.GetFullPath(Path.Combine(project.ProjectDirectory, given))
            : Path.ChangeExtension(msi, ".msp");
        progress($"      Building patch {Path.GetFileName(output)} against {baselines.Count} baseline(s)");
        var (result, all) = AdminOperations.CreatePatch(
            new PatchRequest(baselines[0], msi, output)
            {
                AdditionalBaselines = baselines.Skip(1).ToList(),
                Family = patch.Family,
                Sequence = patch.Sequence,
                Supersede = patch.Supersede,
                Classification = patch.Classification,
                AlignProductCode = patch.AlignProductCode,
                AllowRemoval = patch.AllowRemoval,
                DisplayName = patch.DisplayName,
                Description = patch.Description,
                MoreInfoUrl = patch.MoreInfoUrl,
            },
            validate,
            progress);
        diagnostics.AddRange(all.Select(d => d.Location is null ? d with { Location = project.Locations.Find(patch) } : d));
        if (!result.Success)
        {
            return false;
        }

        written.Add(result.OutputPath!);
        return true;
    }

    /// <summary>The transform request for one YAML transform.</summary>
    public static TransformRequest ToRequest(TransformSpec spec, string msi, string mst) => new(msi, mst)
    {
        Properties = spec.Properties.ToList(),
        FeatureLevels = spec.Features.ToList(),
        SetRegistry = spec.SetRegistry,
        RemoveRegistry = spec.RemoveRegistry,
        RemoveShortcuts = spec.RemoveShortcuts,
        DisableFiles = spec.DisableFiles,
        Scope = AdminOperations.ParseTransformScope(spec.AppliesTo) ?? TransformScope.Exact,
    };
}
