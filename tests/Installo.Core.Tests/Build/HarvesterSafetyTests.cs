using System.Diagnostics;
using Installo.Core.Build;
using Installo.Core.Cab;
using Installo.Core.Diagnostics;
using Installo.Core.Model;

namespace Installo.Core.Tests.Build;

public sealed class HarvesterSafetyTests : BuildTestBase
{
    private readonly List<string> _junctions = [];

    // Junctions need no administrator rights, unlike symbolic links.
    private string Junction(string link, string target)
    {
        var start = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        foreach (var argument in new[] { "/c", "mklink", "/J", link, target })
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        _junctions.Add(link);
        return link;
    }

    private (List<string> Files, List<Diagnostic> Diagnostics) Harvest(FileSet set)
    {
        var diagnostics = new List<Diagnostic>();
        var files = Harvester.Harvest(NewProject(p => p with { Files = [set] }), "Main", new HashSet<string> { "Main" },
            diagnostics.Add, warnOutsideProject: true);
        return (files.Select(f => f.RelPath).ToList(), diagnostics);
    }

    private string Outside()
    {
        var outside = Path.Combine(Root, "outside");
        Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "secret.txt"), "not part of the app");
        return outside;
    }

    [Theory]
    [InlineData("app")]
    [InlineData("app/**/*")]
    public void Harvest_DoesNotFollowLinkedFolders_AndWarnsForEach(string source)
    {
        try
        {
            var app = Path.Combine(Project, "app");
            Junction(Path.Combine(app, "linked"), Outside());
            Junction(Path.Combine(app, "data", "loop"), app);

            var (files, diagnostics) = Harvest(new FileSet(source, "", []));

            Assert.Equal(5, files.Count);
            Assert.DoesNotContain(files, f => f.Contains("linked", StringComparison.Ordinal) || f.Contains("loop", StringComparison.Ordinal));
            Assert.Equal(2, diagnostics.Count);
            Assert.All(diagnostics, d => Assert.Equal((BuildCodes.LinkSkipped, Severity.Warning), (d.Code, d.Severity)));
        }
        finally
        {
            RemoveJunctions();
        }
    }

    [Fact]
    public void Harvest_SaysNothingAboutLinksThatCannotMatter()
    {
        try
        {
            Junction(Path.Combine(Project, "app", "linked"), Outside());

            Assert.Empty(Harvest(new FileSet("app", "", ["linked"])).Diagnostics);
            Assert.Empty(Harvest(new FileSet("app/*.txt", "", [])).Diagnostics);
            Assert.Empty(Harvest(new FileSet("app/readme.txt", "", [])).Diagnostics);
        }
        finally
        {
            RemoveJunctions();
        }
    }

    [Fact]
    public void Harvest_FollowsASourceThatIsItselfALink()
    {
        try
        {
            Junction(Path.Combine(Project, "shared"), Outside());

            var (files, diagnostics) = Harvest(new FileSet("shared", "", []));

            Assert.Equal(["secret.txt"], files);
            Assert.Empty(diagnostics);
        }
        finally
        {
            RemoveJunctions();
        }
    }

    [Theory]
    [InlineData("../outside")]
    [InlineData("../outside/*.txt")]
    [InlineData("../outside/secret.txt")]
    public void Harvest_WarnsForASourceOutsideTheProject(string source)
    {
        var outside = Outside();

        var (files, diagnostics) = Harvest(new FileSet(source, "", []));

        Assert.Equal(["secret.txt"], files);
        var warning = Assert.Single(diagnostics);
        Assert.Equal((BuildCodes.SourceOutsideProject, Severity.Warning), (warning.Code, warning.Severity));
        Assert.Contains(outside, warning.Message);
    }

    [Theory]
    [InlineData(65535, 0L, null)]
    [InlineData(65536, 0L, "65536 files")]
    [InlineData(1, 2147483647L, "2147483647 bytes")]
    public void CabinetLimits(int count, long bytes, string? expected)
    {
        var problem = CabinetBuilder.DescribeLimitProblem(bytes, count);
        if (expected is null)
        {
            Assert.Null(problem);
        }
        else
        {
            Assert.Contains(expected, problem);
        }
    }

    // Removed before the temp folder is deleted, so nothing is ever reached through a junction.
    private void RemoveJunctions()
    {
        foreach (var junction in _junctions)
        {
            Directory.Delete(junction);
        }

        _junctions.Clear();
    }
}
