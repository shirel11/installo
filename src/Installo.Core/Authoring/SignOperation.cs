using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Pipeline;
using Installo.Core.Signing;

namespace Installo.Core.Authoring;

/// <summary>Outcome of <see cref="SignOperation.Run"/>.</summary>
/// <param name="HasSigningSection">False when the project has no <c>signing</c> section (nothing was attempted).</param>
/// <param name="Provider">The signing provider that was used, or null.</param>
/// <param name="Files">The files that were passed to the signer (full paths).</param>
/// <param name="Diagnostics">Problems found while signing; empty on success.</param>
public sealed record SignOutcome(bool HasSigningSection, string? Provider, IReadOnlyList<string> Files, IReadOnlyList<Diagnostic> Diagnostics)
{
    /// <summary>True when the files were signed without an error.</summary>
    public bool Success => HasSigningSection && Diagnostics.All(d => d.Severity != Severity.Error);
}

/// <summary>Signs files with the <c>signing</c> section of a project. Shared by <c>installo sign</c> and the server method <c>installo/sign</c>.</summary>
public static class SignOperation
{
    /// <summary>Signs <paramref name="files"/> with the signing settings of <paramref name="project"/>.</summary>
    /// <param name="project">The parsed project.</param>
    /// <param name="yamlDirectory">Folder of the YAML file (relative PFX paths resolve against it).</param>
    /// <param name="files">The files to sign.</param>
    /// <param name="signer">The signer; null uses the default signtool based one.</param>
    public static SignOutcome Run(InstalloProject project, string yamlDirectory, IEnumerable<string> files, CodeSigner? signer = null)
    {
        var list = files.Select(Path.GetFullPath).ToList();
        if (project.Signing is null)
        {
            return new SignOutcome(false, null, list, []);
        }

        var (options, error) = SigningMapper.Map(project.Signing, yamlDirectory);
        if (error is not null || options is null)
        {
            return new SignOutcome(true, null, list, error is null ? [] : [error]);
        }

        return new SignOutcome(true, options.Provider.ToString(), list, (signer ?? new CodeSigner()).Sign(list, options));
    }
}
