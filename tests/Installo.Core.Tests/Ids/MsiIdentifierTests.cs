using Installo.Core.Ids;

namespace Installo.Core.Tests.Ids;

public class MsiIdentifierTests
{
    [Theory]
    [InlineData("MyFile.exe", "MyFile.exe")]
    [InlineData("my file-1.txt", "my_file_1.txt")]
    [InlineData("1abc", "_1abc")]
    [InlineData(".hidden", "_.hidden")]
    [InlineData("", "_")]
    [InlineData("שלום", "____")]
    public void Sanitizes_hint(string hint, string expected)
    {
        Assert.Equal(expected, MsiIdentifier.Create(hint, new HashSet<string>()));
    }

    [Fact]
    public void Truncates_to_72_characters()
    {
        var id = MsiIdentifier.Create(new string('a', 200), new HashSet<string>());
        Assert.Equal(72, id.Length);
        Assert.True(MsiIdentifier.IsValid(id));
    }

    [Fact]
    public void Collisions_get_a_stable_hash_suffix()
    {
        var used = new HashSet<string>();
        var first = MsiIdentifier.Create("a b", used);
        var second = MsiIdentifier.Create("a-b", used);
        Assert.Equal("a_b", first);
        Assert.NotEqual(first, second);
        Assert.StartsWith("a_b_", second);

        var again = MsiIdentifier.Create("a-b", new HashSet<string> { "a_b" });
        Assert.Equal(second, again);
    }

    [Fact]
    public void Repeated_identical_hints_stay_unique_and_valid()
    {
        var used = new HashSet<string>();
        var ids = Enumerable.Range(0, 10).Select(_ => MsiIdentifier.Create(new string('x', 100), used)).ToList();
        Assert.Equal(10, ids.Distinct().Count());
        Assert.All(ids, id => Assert.True(MsiIdentifier.IsValid(id), id));
    }

    [Theory]
    [InlineData("Abc_1.x", true)]
    [InlineData("_a", true)]
    [InlineData("1a", false)]
    [InlineData("a-b", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void IsValid_checks_rules(string? text, bool expected) => Assert.Equal(expected, MsiIdentifier.IsValid(text));

    [Fact]
    public void IsValid_rejects_73_characters() => Assert.False(MsiIdentifier.IsValid(new string('a', 73)));
}
