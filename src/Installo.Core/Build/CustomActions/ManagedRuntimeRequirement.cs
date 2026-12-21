using System.Text.RegularExpressions;
using Installo.Core.Diagnostics;
using Installo.Core.Model;

namespace Installo.Core.Build.CustomActions;

/// <summary>Makes sure the .NET runtime that the <c>dotnet</c> custom actions need is installed by the bundle.</summary>
public static partial class ManagedRuntimeRequirement
{
    /// <summary>
    /// With <c>bundle.enabled</c>, adds the catalog prerequisite for the newest runtime the .NET actions need, unless a listed prerequisite already
    /// provides it (the same or a newer major version; the desktop and ASP.NET Core runtimes include the base runtime). Without a bundle it warns,
    /// because nothing then installs the runtime. Returns the project to bundle.
    /// </summary>
    public static InstalloProject Apply(InstalloProject project, List<Diagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(diagnostics);
        var needed = Needed(project);
        if (needed is null || project.Prerequisites.Any(p => !p.IsCustom && Provides(p.Id, needed)))
        {
            return project;
        }

        if (!project.Bundle.Enabled)
        {
            diagnostics.Add(new Diagnostic(CustomActionCodes.RuntimeNotBundled, Severity.Warning,
                $"The .NET custom actions need the .NET runtime ({needed.PrerequisiteId}), and nothing installs it. Set bundle.enabled: true so setup.exe installs it, or make sure the target machines have it."));
            return project;
        }

        diagnostics.Add(new Diagnostic(CustomActionCodes.RuntimeAdded, Severity.Info,
            $"Added the prerequisite {needed.PrerequisiteId}: the .NET custom actions need it. List it under prerequisites to choose another version or make it optional."));
        return project with { Prerequisites = [.. project.Prerequisites, new PrerequisiteSpec(needed.PrerequisiteId)] };
    }

    /// <summary>The runtime the .NET actions need (highest major, widest framework), or null without .NET actions or when it cannot be read.</summary>
    internal static ManagedRuntime? Needed(InstalloProject project)
    {
        ManagedRuntime? result = null;
        foreach (var spec in project.CustomActions.Where(a => a.Kind == CustomActionKind.DotNet))
        {
            var path = Path.GetFullPath(Path.IsPathRooted(spec.Source) ? spec.Source : Path.Combine(project.ProjectDirectory, spec.Source));
            ManagedRuntime runtime;
            try
            {
                runtime = ManagedActionPayload.ReadRuntime(path, spec.DotNetVersion);
            }
            catch (Exception ex) when (ex is ManagedPayloadException or IOException or UnauthorizedAccessException)
            {
                continue; // the MSI build reports it
            }

            result = result is null
                ? runtime
                : new ManagedRuntime(Math.Max(result.Major, runtime.Major), result.Frameworks.Union(runtime.Frameworks).ToList());
        }

        return result;
    }

    /// <summary>True when the catalog prerequisite installs a runtime that runs the needed frameworks.</summary>
    internal static bool Provides(string id, ManagedRuntime needed)
    {
        var match = CatalogId().Match(id);
        if (!match.Success || int.Parse(match.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) < needed.Major)
        {
            return false;
        }

        return match.Groups[1].Value switch
        {
            "dotnet-desktop" => !needed.Frameworks.Contains(ManagedActionPayload.AspNetFramework),
            "aspnetcore" => !needed.Frameworks.Contains(ManagedActionPayload.DesktopFramework),
            _ => needed.Frameworks.All(f => f == ManagedActionPayload.BaseFramework),
        };
    }

    [GeneratedRegex("^(dotnet-runtime|dotnet-desktop|aspnetcore)-(\\d+)$", RegexOptions.CultureInvariant)]
    private static partial Regex CatalogId();
}
