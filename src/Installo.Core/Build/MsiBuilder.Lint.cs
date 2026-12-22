using Installo.Core.Diagnostics;
using Installo.Core.Model;

namespace Installo.Core.Build;

public static partial class MsiBuilder
{
    /// <summary>Info code of <see cref="Check"/>: the payload is not on disk, so errors about installed files were left to the build.</summary>
    public const string PayloadNotPresent = "INS4183";

    /// <summary>Errors that do not depend on which files are installed, so they are reported even without a payload.</summary>
    private static readonly HashSet<string> PayloadIndependentErrors = new(StringComparer.Ordinal)
    {
        BuildCodes.InvalidProduct, BuildCodes.InvalidInstallDir, BuildCodes.InvalidProperty, BuildCodes.InvalidTarget,
        BuildCodes.DuplicateTarget, BuildCodes.FileTooLarge,
    };

    /// <summary>
    /// Runs the rules of the build on a project without writing anything (<c>installo lint</c>). When every file set matches
    /// files, the diagnostics are those of the planning step of <see cref="Build"/>. When the payload is not there (not published
    /// yet), only warnings, infos and errors that do not depend on the files are returned, plus <see cref="PayloadNotPresent"/>.
    /// </summary>
    /// <param name="project">The project.</param>
    /// <param name="baselineMsi">The released MSI, as in <see cref="BuildOptions.BaselineMsi"/>, or null.</param>
    /// <returns>The diagnostics.</returns>
    public static IReadOnlyList<Diagnostic> Check(InstalloProject project, string? baselineMsi = null)
    {
        ArgumentNullException.ThrowIfNull(project);

        var diagnostics = new List<Diagnostic>();
        var scratch = Path.Combine(Path.GetTempPath(), "installo-lint-" + Guid.NewGuid().ToString("N"));
        var planner = new PackagePlanner(project, diagnostics, scratch) { LintOnly = true, BaselineMsi = baselineMsi };
        try
        {
            planner.Plan();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            diagnostics.Add(new Diagnostic(BuildCodes.InternalError, Severity.Error, $"The package checks could not finish ({ex.GetType().Name}): {ex.Message}"));
        }
        finally
        {
            try
            {
                if (Directory.Exists(scratch))
                {
                    Directory.Delete(scratch, recursive: true);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A leftover scratch folder in the temp directory is harmless.
            }
        }

        if (!planner.PayloadMissing)
        {
            return diagnostics;
        }

        // A permission on a service whose executable is missing would be reported as "the package does not install it".
        var servicePermissions = project.Permissions.Any(p => p.Target == PermissionTarget.Service);
        var kept = diagnostics
            .Where(d => d.Severity != Severity.Error
                || PayloadIndependentErrors.Contains(d.Code)
                || (d.Code == BuildCodes.InvalidPermission && !servicePermissions))
            .ToList();
        kept.Add(new Diagnostic(PayloadNotPresent, Severity.Info,
            "Some 'files' sources are not there, so errors that depend on the installed files were not checked. Publish the program first, or run 'installo build', to check everything."));
        return kept;
    }
}
