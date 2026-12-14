using Installo.Core.Parsing;

namespace Installo.Core.Tests.Parsing;

public class EditDistanceTests
{
    [Theory]
    [InlineData("kitten", "sitting", 3)]
    [InlineData("abc", "ABC", 0)]
    [InlineData("", "abc", 3)]
    public void Computes_levenshtein(string a, string b, int expected) => Assert.Equal(expected, EditDistance.Between(a, b));

    [Fact]
    public void Closest_picks_best_or_null()
    {
        Assert.Equal("upgradeCode", EditDistance.Closest("upgradecod", ["name", "upgradeCode"]));
        Assert.Null(EditDistance.Closest("qqqqqqqq", ["name", "upgradeCode"]));
    }
}
