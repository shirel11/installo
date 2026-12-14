using System.Diagnostics;
using Installo.Core.Build.CustomActions;

namespace Installo.Core.Tests.Build.CustomActions;

/// <summary>Skips a test with a clear message when the native self test for a platform has not been built.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class NativeSelfTestFactAttribute : FactAttribute
{
    public NativeSelfTestFactAttribute(string platform)
    {
        if (NativeCustomActionsSelfTests.Find(platform) is null)
        {
            Skip = $"CustomActionsSelfTest.exe ({platform}) is not built. Run src\\Native\\CustomActions\\build-native.ps1 to enable this test.";
        }
    }
}

/// <summary>
/// Runs the native self test (src/Native/CustomActions/selftest/SelfTest.cpp, built by build-native.ps1 and never shipped). It covers the data
/// channel (duplicate keys, separators, token and index validation, journal paths), property expansion, the JSON surrogate rule, and the
/// verified file handle (junction and hard link refusal, folder permission check, XML hardening) on files in a fresh temp folder.
/// </summary>
public sealed class NativeCustomActionsSelfTests
{
    private const string Exe = "CustomActionsSelfTest.exe";

    internal static string? Find(string platform)
    {
        var dll = NativeCustomActions.FindDll(platform);
        var candidate = dll is null ? null : Path.Combine(dll.DirectoryName!, Exe);
        return candidate is not null && File.Exists(candidate) ? candidate : null;
    }

    [NativeSelfTestFact("x86")]
    public void X86_native_self_test_passes() => Run("x86");

    [NativeSelfTestFact("x64")]
    public void X64_native_self_test_passes() => Run("x64");

    private static void Run(string platform)
    {
        var info = new ProcessStartInfo(Find(platform)!)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        Assert.True(process.WaitForExit(120_000), "The native self test did not finish in 120 seconds.");
        Assert.True(process.ExitCode == 0, $"{platform} self test failed with exit code {process.ExitCode}:{Environment.NewLine}{output.Result}{error.Result}");
    }
}
