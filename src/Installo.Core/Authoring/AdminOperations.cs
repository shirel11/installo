using Installo.Core.Diagnostics;
using Installo.Core.Patching;
using Installo.Core.Transforms;

namespace Installo.Core.Authoring;

/// <summary>Creates transforms (MST) and patches (MSP). Shared by <c>installo transform</c>, <c>installo patch</c> and the server.</summary>
public static class AdminOperations
{
    /// <summary>Parses <c>exact</c>, <c>family</c> or <c>any</c> (case insensitive); null for anything else.</summary>
    public static TransformScope? ParseTransformScope(string? text) => (text ?? "exact").ToLowerInvariant() switch
    {
        "exact" => TransformScope.Exact,
        "family" => TransformScope.Family,
        "any" => TransformScope.None,
        _ => null,
    };

    /// <summary>Creates a transform and, unless <paramref name="validateWithIce"/> is false, checks it with the ICE rules on a temporary copy.</summary>
    /// <param name="request">What to create.</param>
    /// <param name="validateWithIce">Run the ICE check after the transform was written.</param>
    /// <param name="cubPath">Alternative ICE .cub file, or null.</param>
    /// <returns>The diagnostics and whether the transform file was written without errors.</returns>
    public static (IReadOnlyList<Diagnostic> Diagnostics, bool Created) CreateTransform(TransformRequest request, bool validateWithIce, string? cubPath)
    {
        var all = new List<Diagnostic>(TransformBuilder.Create(request));
        var created = all.All(d => d.Severity != Severity.Error);
        if (created && validateWithIce)
        {
            all.AddRange(TransformInspector.ValidateWithIce(request.BaseMsi, request.OutputMst, cubPath));
        }

        return (all, created);
    }

    /// <summary>Creates a patch and, unless <paramref name="validate"/> is false, validates it on temporary administrative images (nothing is installed).</summary>
    /// <param name="request">What to create.</param>
    /// <param name="validate">Run the validation after the patch was written.</param>
    /// <param name="progress">Receives a line before the slow validation starts, or null.</param>
    /// <returns>The result of the builder and all diagnostics including the validation.</returns>
    public static (PatchResult Result, IReadOnlyList<Diagnostic> Diagnostics) CreatePatch(PatchRequest request, bool validate, Action<string>? progress = null)
    {
        var result = PatchBuilder.Create(request);
        var all = new List<Diagnostic>(result.Diagnostics);
        if (result.Success && validate)
        {
            progress?.Invoke("Validating on temporary administrative images (nothing is installed)...");
            foreach (var baseline in request.Baselines)
            {
                all.AddRange(PatchValidator.Validate(baseline, result.OutputPath!, request.TargetMsi));
            }
        }

        return (result, all);
    }
}
