using Installo.Server.Operations;

namespace Installo.Server.Tests;

public sealed class ReferenceCatalogLimitTests
{
    [Theory]
    [InlineData("variables: {a: 1}\ncycle: &c [*c]")]
    [InlineData("variables: {a: 1, b: DEEP}")]
    public void A_document_over_the_limits_gives_only_the_built_in_groups(string yaml)
    {
        var deep = new string('[', 200) + new string(']', 200);
        var result = ReferenceCatalog.Build(yaml.Replace("DEEP", deep, StringComparison.Ordinal));

        Assert.DoesNotContain(result.Groups.Single(g => g.Id == "variables").Items, i => i.Name == "a");
        Assert.NotEmpty(result.Groups.Single(g => g.Id == "builtin").Items);
    }

    [Fact]
    public void Deep_nesting_does_not_crash()
    {
        var yaml = "files: " + new string('[', 100_000);

        Assert.NotEmpty(ReferenceCatalog.Build(yaml).Groups);
    }
}
