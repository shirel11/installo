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
        // The certificate checks use a throw-away certificate and PFX made now (nothing is committed, nothing is installed:
        // the native code works on an in-memory store here).
        var folder = Path.Combine(Path.GetTempPath(), "installo-selftest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            using var rsa = System.Security.Cryptography.RSA.Create(2048);
            var request = new System.Security.Cryptography.X509Certificates.CertificateRequest(
                "CN=Installo self test", rsa, System.Security.Cryptography.HashAlgorithmName.SHA256, System.Security.Cryptography.RSASignaturePadding.Pkcs1);
            using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
            var cer = Path.Combine(folder, "test.cer");
            var pfx = Path.Combine(folder, "test.pfx");
            const string password = "SelfTest-pw 1";
            File.WriteAllBytes(cer, certificate.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Cert));
            File.WriteAllBytes(pfx, certificate.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pfx, password));

            var info = new ProcessStartInfo(Find(platform)!)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (var argument in new[] { "--cer", cer, "--pfx", pfx, "--password", password })
            {
                info.ArgumentList.Add(argument);
            }

            // The .NET actions of the timeout checks; the native program skips those checks without them.
            if (new DotNetCaFactAttribute().Skip is null)
            {
                var assembly = CustomActionBuildTests.TestActionsAssembly()!;
                var payload = Path.Combine(folder, "managed.bin");
                ManagedActionPayload.Pack(assembly, ManagedActionPayload.ReadRuntime(assembly, null), payload);
                info.ArgumentList.Add("--managed");
                info.ArgumentList.Add(payload);
            }

            using var process = Process.Start(info)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            Assert.True(process.WaitForExit(300_000), "The native self test did not finish in 300 seconds.");
            Assert.True(process.ExitCode == 0, $"{platform} self test failed with exit code {process.ExitCode}:{Environment.NewLine}{output.Result}{error.Result}");
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
