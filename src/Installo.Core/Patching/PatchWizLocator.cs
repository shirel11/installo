using System.Runtime.InteropServices;
using Installo.Core.Validation;

namespace Installo.Core.Patching;

/// <summary>
/// Finds PatchWiz.dll. It is not part of Windows: it ships with the Windows SDK in
/// <c>Windows Kits\10\bin\&lt;version&gt;\&lt;arch&gt;\PatchWiz.dll</c> (installed by the SDK component "MSI Tools").
/// </summary>
public static class PatchWizLocator
{
    /// <summary>Environment variable that overrides the search with the full path of PatchWiz.dll.</summary>
    public const string EnvironmentVariable = "INSTALLO_PATCHWIZ";

    private const string DllName = "PatchWiz.dll";

    /// <summary>Returns the path of PatchWiz.dll for this process architecture, or null when it is not installed.</summary>
    public static string? TryLocate()
    {
        string? env = Environment.GetEnvironmentVariable(EnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(env))
        {
            return File.Exists(env) ? env : null;
        }

        string? kits = IceCubLocator.KitsBin();
        if (kits is null)
        {
            return null;
        }

        string arch = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.Arm64 => "arm64",
            Architecture.X86 => "x86",
            _ => "x64",
        };
        foreach (string version in IceCubLocator.VersionDirs(kits))
        {
            string candidate = Path.Combine(version, arch, DllName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>The message shown when PatchWiz.dll cannot be found, with the steps to get it.</summary>
    public static string MissingMessage =>
        $"{DllName} was not found. It is not part of Windows; it comes with the Windows SDK. Install the Windows SDK (any 10.0.x version) and select the component \"MSI Tools\", "
        + $"or set the {EnvironmentVariable} environment variable to the full path of the {DllName} that matches this process ({RuntimeInformation.ProcessArchitecture}). "
        + @"It is installed to C:\Program Files (x86)\Windows Kits\10\bin\<version>\<arch>\PatchWiz.dll.";
}
