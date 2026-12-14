using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Model;

namespace Installo.Core.Tests.Build;

public sealed class GlobHarvesterTests : BuildTestBase
{
    [Theory]
    [InlineData("*.pdb", "a.pdb", true)]
    [InlineData("*.pdb", "x/y/a.PDB", true)]
    [InlineData("*.pdb", "a.dll", false)]
    [InlineData("obj", "obj/a.txt", true)]
    [InlineData("obj", "src/obj/a.txt", true)]
    [InlineData("data/*.json", "data/a.json", true)]
    [InlineData("data/*.json", "data/sub/a.json", false)]
    [InlineData("data", "data/sub/a.json", true)]
    [InlineData("**/test/**", "a/test/b.txt", true)]
    public void Exclude_Matches(string pattern, string path, bool expected) =>
        Assert.Equal(expected, Glob.Exclude(pattern).IsMatch(path));

    [Theory]
    [InlineData("*.dll", "a.dll", true)]
    [InlineData("*.dll", "sub/a.dll", false)]
    [InlineData("**/*.dll", "a.dll", true)]
    [InlineData("**/*.dll", "x/y/a.dll", true)]
    [InlineData("**", "x/y/a.dll", true)]
    [InlineData("a?.txt", "ab.txt", true)]
    [InlineData("a?.txt", "abc.txt", false)]
    [InlineData("*/bin/*.exe", "app/bin/x.exe", true)]
    public void Include_Matches(string pattern, string path, bool expected) =>
        Assert.Equal(expected, Glob.Include(pattern).IsMatch(path));

    private List<string> Harvest(params FileSet[] sets)
    {
        var diagnostics = new List<Diagnostic>();
        var files = Harvester.Harvest(NewProject(p => p with { Files = sets }), "Main", new HashSet<string> { "Main" }, diagnostics.Add);
        Assert.Empty(diagnostics);
        return files.Select(f => f.RelPath).ToList();
    }

    [Fact]
    public void Harvest_FolderIsRecursiveAndSorted()
    {
        Assert.Equal(
            [@"data\config.json", @"data\deep\inner.txt", "debug.pdb", "readme.txt", "Tool.exe"],
            Harvest(new FileSet("app", "", [])));
    }

    [Fact]
    public void Harvest_GlobKeepsStructureBelowTheFixedPart()
    {
        Assert.Equal(["config.json"], Harvest(new FileSet("app/data/*.json", "", [])));
        Assert.Equal(["config.json", @"deep\inner.txt"], Harvest(new FileSet("app/data/**/*.*", "", [])));
        Assert.Equal(["readme.txt"], Harvest(new FileSet("app/*.txt", "", [])));
    }

    [Fact]
    public void Harvest_SingleFileAndTarget()
    {
        Assert.Equal([@"docs\more\readme.txt"], Harvest(new FileSet("app/readme.txt", "docs/more", [])));
        Assert.Equal(["readme.txt"], Harvest(new FileSet(Path.Combine(Project, "app", "readme.txt"), "", [])));
    }

    [Fact]
    public void Harvest_ExcludesFilesAndFolders()
    {
        Assert.Equal(
            ["readme.txt", "Tool.exe"],
            Harvest(new FileSet("app", "", ["*.pdb", "data"])));
    }

    [Fact]
    public void Harvest_FileSetsAreCombinedWithTargets()
    {
        Assert.Equal(
            [@"config\config.json", "readme.txt"],
            Harvest(new FileSet("app/data/config.json", "config", []), new FileSet("app/readme.txt", "", [])));
    }
}
