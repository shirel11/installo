using System.Diagnostics;

namespace Installo.Core.Tests.Bundle;

/// <summary>
/// Runs the native detection self test (src/Native/Bootstrapper/SelfTest.cpp, built by build-native.ps1). It feeds fake probes to the native
/// Detect.cpp and checks the same truth table as <c>DetectionEvaluatorTests</c>; it touches no registry, file, service or driver.
/// </summary>
public sealed class NativeDetectionSelfTests
{
    private const string SelfTestExe = "BootstrapperSelfTest.exe";

    [NativeStubFact("x86", SelfTestExe)]
    public void X86_native_detection_matches_the_truth_table() => Run("x86");

    [NativeStubFact("x64", SelfTestExe)]
    public void X64_native_detection_matches_the_truth_table() => Run("x64");

    private static void Run(string arch)
    {
        var info = new ProcessStartInfo(NativeStub.Find(arch, SelfTestExe)!)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        Assert.True(process.WaitForExit(60_000), "The native self test did not finish in 60 seconds.");
        Assert.True(process.ExitCode == 0, $"{arch} self test failed with exit code {process.ExitCode}:{Environment.NewLine}{output.Result}{error.Result}");
    }
}
