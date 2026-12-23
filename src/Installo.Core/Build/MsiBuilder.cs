using Installo.Core.Cab;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Msi;

namespace Installo.Core.Build;

/// <summary>Options for one MSI build.</summary>
/// <param name="OutputPath">Full path of the .msi to write. Overwritten if it exists.</param>
/// <param name="IntermediateDirectory">Scratch folder for cabinets and temp files. Created if missing.</param>
public sealed record BuildOptions(string OutputPath, string IntermediateDirectory)
{
    /// <summary>
    /// The previously released MSI. Files that already exist in it keep their File.Sequence numbers and new files are
    /// numbered after the highest one, which minor upgrades and patches need. Null keeps the plain deterministic order.
    /// </summary>
    public string? BaselineMsi { get; init; }

    /// <summary>Folder with the built updater (<c>Installo.Updater.exe</c> and its files) for products with <c>updates:</c>. Null searches the default places (see <see cref="UpdaterLocator"/>).</summary>
    public string? UpdaterDirectory { get; init; }

    /// <summary>Cancels the build. <see cref="MsiBuilder.Build"/> then throws <see cref="OperationCanceledException"/> and leaves the output path untouched.</summary>
    public CancellationToken CancellationToken { get; init; }
}

/// <summary>Result of a build.</summary>
/// <param name="Success">True when the MSI was written and no error diagnostic was produced.</param>
/// <param name="OutputPath">The written MSI, or null on failure.</param>
/// <param name="Diagnostics">Everything found while building.</param>
public sealed record BuildResult(bool Success, string? OutputPath, IReadOnlyList<Diagnostic> Diagnostics);

/// <summary>Turns an <see cref="InstalloProject"/> into an MSI package.</summary>
/// <remarks>
/// The work is done in two steps: <c>PackagePlanner</c> resolves the project into table rows without touching msi.dll
/// (so all user mistakes surface as diagnostics before anything is written), then <c>MsiPackageWriter</c> creates the
/// cabinet and the database in a temporary file that is moved to the output path only when everything succeeded.
/// </remarks>
public static partial class MsiBuilder
{
    /// <summary>Builds the MSI. Never throws for user mistakes; they come back as diagnostics. Throws <see cref="OperationCanceledException"/> when cancelled.</summary>
    public static BuildResult Build(InstalloProject project, BuildOptions options)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.OutputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.IntermediateDirectory);

        var diagnostics = new List<Diagnostic>();
        string? temporary = null;
        PackagePlanner? planner = null;
        try
        {
            var scratch = Path.GetFullPath(options.IntermediateDirectory);
            planner = new PackagePlanner(project, diagnostics, scratch) { BaselineMsi = options.BaselineMsi, UpdaterDirectory = options.UpdaterDirectory, CancellationToken = options.CancellationToken };
            var plan = planner.Plan();
            if (plan is null)
            {
                return new BuildResult(false, null, diagnostics);
            }

            var intermediate = Path.GetFullPath(options.IntermediateDirectory);
            var output = Path.GetFullPath(options.OutputPath);
            Directory.CreateDirectory(intermediate);
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);

            temporary = Path.Combine(intermediate, "installo-" + Guid.NewGuid().ToString("N") + ".msi");
            if (project.Module is null)
            {
                MsiPackageWriter.Write(plan, temporary, intermediate, options.CancellationToken);
            }
            else if (!MergeModuleWriter.Write(plan, project, temporary, intermediate, diagnostics, options.CancellationToken))
            {
                return new BuildResult(false, null, diagnostics);
            }

            options.CancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, output, overwrite: true);
            temporary = null;
            return new BuildResult(true, output, diagnostics);
        }
        catch (OperationCanceledException) when (options.CancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (CabinetException ex)
        {
            return Fail(diagnostics, BuildCodes.CabinetFailed, "The cabinet could not be created: " + ex.Message);
        }
        catch (InstanceTransformException ex)
        {
            return Fail(diagnostics, InstanceCodes.TransformFailed, "An instance transform could not be created: " + ex.Message);
        }
        catch (MsiException ex)
        {
            return Fail(diagnostics, BuildCodes.MsiWriteFailed, "The MSI database could not be written: " + ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Fail(diagnostics, BuildCodes.MsiWriteFailed, "A file operation failed: " + ex.Message);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return Fail(diagnostics, BuildCodes.InternalError, $"Unexpected error ({ex.GetType().Name}): {ex.Message}");
        }
        finally
        {
            foreach (var scratchFile in planner?.TemporaryFiles ?? [])
            {
                try
                {
                    File.Delete(scratchFile);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Scratch file stays in the intermediate folder; harmless.
                }
            }

            foreach (var scratchDirectory in planner?.TemporaryDirectories ?? [])
            {
                try
                {
                    if (Directory.Exists(scratchDirectory))
                    {
                        Directory.Delete(scratchDirectory, recursive: true);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Scratch folder stays in the intermediate folder; harmless.
                }
            }

            if (temporary is not null)
            {
                try
                {
                    File.Delete(temporary);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // The half-written file stays in the scratch folder; the output path was never touched.
                }
            }
        }
    }

    private static BuildResult Fail(List<Diagnostic> diagnostics, string code, string message)
    {
        diagnostics.Add(new Diagnostic(code, Severity.Error, message));
        return new BuildResult(false, null, diagnostics);
    }
}
