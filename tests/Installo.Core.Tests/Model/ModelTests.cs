using Installo.Core.Model;

namespace Installo.Core.Tests.Model;

public class ModelTests
{
    [Fact]
    public void Defaults_match_the_documented_values()
    {
        Assert.Equal(@"[ProgramFiles]\[Manufacturer]\[ProductName]", InstalloProject.DefaultInstallDir);
        Assert.Equal("LocalService", ServiceSpec.DefaultAccount);
        Assert.Equal("Main", FeatureSpec.ImplicitId);
        var upgrade = new UpgradeSpec();
        Assert.False(upgrade.AllowDowngrade);
        Assert.False(upgrade.AllowSameVersionUpgrade);
    }

    [Fact]
    public void Records_have_value_equality()
    {
        Assert.Equal(new UpgradeSpec(true), new UpgradeSpec(true));
        Assert.Equal(new EnvironmentSpec("A", "b", EnvironmentAction.Set), new EnvironmentSpec("A", "b", EnvironmentAction.Set));
    }
}
