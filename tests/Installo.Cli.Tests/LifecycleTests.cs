using Installo.Cli;
using Installo.Cli.Sandbox;
using Installo.Core.Diagnostics;
using Installo.Core.Lifecycle;

namespace Installo.Cli.Tests;

/// <summary>
/// Main paths of the lifecycle test: how results are judged and reported, and the errors of <c>installo test</c>.
/// Every command here stops before Windows Sandbox would start.
/// </summary>
public sealed class LifecycleTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-cli-lifecycle-" + Guid.NewGuid().ToString("N"));

    public LifecycleTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, true);

    private static SandboxResult Result(int exit = 0, string[]? leftovers = null, string error = "") =>
        new([new SandboxStep("install", exit, "install.log")], 1, leftovers ?? [], error);

    private static async Task<(int Code, string Err)> Run(params string[] args)
    {
        var err = new StringWriter();
        var code = await Program.RunAsync(args, new StringWriter(), err, false, _ => null);
        return (code, err.ToString());
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(3010, true)]
    [InlineData(1603, false)]
    [InlineData(1618, false)]
    public void StepExitCodesDecideSuccess(int exit, bool success) => Assert.Equal(success, Result(exit).Success);

    [Fact]
    public void NoStepsLeftoversOrAScriptErrorFailTheTest()
    {
        Assert.False(new SandboxResult([], 0, [], "").Success);
        Assert.False(Result(leftovers: ["file:C:\\x"]).Success);
        Assert.False(Result(error: "boom").Success);
    }

    [Theory]
    [InlineData("pass", null, false)]
    [InlineData("fail", SandboxCodes.AssertionFailed, true)]
    [InlineData("error", SandboxCodes.AssertionError, true)]
    [InlineData("skip", SandboxCodes.AssertionSkipped, false)]
    public void AssertionOutcomesMapToDiagnostics(string status, string? code, bool fails)
    {
        var assertion = new SandboxAssertion(0, "file x", "install", status, "nothing", "why");

        var diagnostic = assertion.ToDiagnostic();

        Assert.Equal(code, diagnostic?.Code);
        Assert.Equal(fails, assertion.Failed);
        if (diagnostic is not null)
        {
            Assert.Equal(fails ? Severity.Error : Severity.Warning, diagnostic.Severity);
        }
    }

    [Fact]
    public async Task AMissingMsiStopsBeforeTheSandbox()
    {
        var (code, err) = await Run("test", Path.Combine(_dir, "nope.msi"));

        Assert.Equal(1, code);
        Assert.Contains("file not found", err);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("soon")]
    public async Task ABadTimeoutStopsBeforeTheSandbox(string timeout)
    {
        var msi = Path.Combine(_dir, "a.msi");
        File.WriteAllText(msi, "never opened");

        var (code, err) = await Run("test", msi, "--timeout", timeout);

        Assert.Equal(1, code);
        Assert.Contains("--timeout", err);
    }

    [Fact]
    public async Task AProjectThatDoesNotParseStopsBeforeTheSandbox()
    {
        var yaml = Path.Combine(_dir, "installo.yaml");
        File.WriteAllText(yaml, "product: {}");

        var (code, _) = await Run("test", yaml);

        Assert.Equal(1, code);
    }
}
