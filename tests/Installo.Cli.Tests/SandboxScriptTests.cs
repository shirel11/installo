using Installo.Cli.Sandbox;

namespace Installo.Cli.Tests;

/// <summary>Text checks of the generated Sandbox script (nothing is started).</summary>
public sealed class SandboxScriptTests
{
    [Fact]
    public void Script_applies_offline_trust_settings_before_the_first_install_step()
    {
        var script = SandboxFiles.BuildScript("App.msi", null, "Test Co", keepOpen: false);
        var call = script.IndexOf("\nSet-OfflineTrust\n", StringComparison.Ordinal);
        Assert.True(call > 0);
        Assert.True(call < script.IndexOf("Invoke-Step -Name", StringComparison.Ordinal));
        Assert.Contains("WTPF_IGNOREREVOKATION", script, StringComparison.Ordinal);
        Assert.Contains("ChainUrlRetrievalTimeoutMilliseconds", script, StringComparison.Ordinal);
        Assert.Contains("DisableRootAutoUpdate", script, StringComparison.Ordinal);
    }
}
