using Installo.Core.Ids;

namespace Installo.Core.Tests.Ids;

public class ShortNameGeneratorTests
{
    [Theory]
    [InlineData("app.exe", true)]
    [InlineData("README", true)]
    [InlineData("config.json", false)]
    [InlineData("verylongname.txt", false)]
    [InlineData("has space.txt", false)]
    [InlineData("a.b.c", false)]
    public void IsValidShortName_follows_8_3(string name, bool expected) =>
        Assert.Equal(expected, ShortNameGenerator.IsValidShortName(name));

    [Fact]
    public void Valid_names_are_emitted_without_short_part()
    {
        Assert.Equal("app.exe", new ShortNameGenerator().Add("app.exe"));
    }

    [Fact]
    public void Long_names_get_short_pipe_long()
    {
        var result = new ShortNameGenerator().Add("Configuration.Default.json");
        var parts = result.Split('|');
        Assert.Equal(2, parts.Length);
        Assert.Equal("Configuration.Default.json", parts[1]);
        Assert.True(ShortNameGenerator.IsValidShortName(parts[0]), parts[0]);
        Assert.StartsWith("CO", parts[0]);
        Assert.EndsWith(".JSO", parts[0]);
    }

    [Fact]
    public void Same_name_is_deterministic_and_repeatable()
    {
        var g1 = new ShortNameGenerator();
        var g2 = new ShortNameGenerator();
        Assert.Equal(g1.Add("Some Long File.txt"), g2.Add("Some Long File.txt"));
        Assert.Equal(g1.Add("Some Long File.txt"), g1.Add("Some Long File.txt"));
    }

    [Fact]
    public void Many_similar_names_never_collide()
    {
        var names = Enumerable.Range(0, 2000).Select(i => $"Localization.Resources.{i}.dat").ToList();
        var result = ShortNameGenerator.AssignAll(names);
        var shorts = result.Values.Select(v => v.Split('|')[0]).ToList();
        Assert.Equal(names.Count, shorts.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(shorts, s => Assert.True(ShortNameGenerator.IsValidShortName(s), s));
    }

    [Fact]
    public void Generated_short_name_never_steals_an_existing_valid_name()
    {
        var generator = new ShortNameGenerator();
        var generated = generator.Add("Some Long File.txt").Split('|')[0];
        // A later file whose real name equals the generated short name must still get a distinct entry.
        var clash = generator.Add(generated);
        Assert.Contains('|', clash);
        Assert.NotEqual(generated, clash.Split('|')[0], StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void AssignAll_is_independent_of_input_order()
    {
        string[] names = ["b long name.txt", "a long name.txt", "x.txt", "c long name.txt"];
        var forward = ShortNameGenerator.AssignAll(names);
        var reversed = ShortNameGenerator.AssignAll(names.Reverse());
        foreach (var name in names)
        {
            Assert.Equal(forward[name], reversed[name]);
        }
    }

    [Fact]
    public void Case_only_duplicates_map_to_one_entry()
    {
        var result = ShortNameGenerator.AssignAll(["Readme.TXT", "readme.txt"]);
        Assert.Single(result);
    }

    [Fact]
    public void Names_without_usable_characters_still_work()
    {
        var result = new ShortNameGenerator().Add("שלום עולם.txt");
        Assert.True(ShortNameGenerator.IsValidShortName(result.Split('|')[0]));
    }
}
