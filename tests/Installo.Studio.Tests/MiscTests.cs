using System.Globalization;
using System.Text.Json;
using Installo.Studio.Documents;
using Installo.Studio.Server;
using Installo.Studio.Shell;

namespace Installo.Studio.Tests;

public class LocTests
{
    [Fact]
    public void EveryKeyHasEnglishAndHebrew() => Assert.True(Loc.IsComplete);

    [Theory]
    [InlineData("he-IL", "he")]
    [InlineData("iw", "he")]
    [InlineData("en-US", "en")]
    [InlineData("fr-FR", "en")]
    public void HebrewDisplayLanguageSelectsHebrew(string culture, string expected) =>
        Assert.Equal(expected, Loc.FromCulture(CultureInfo.GetCultureInfo(culture)));

    [Fact]
    public void FormatsArguments()
    {
        try
        {
            Loc.Use("en");
            Assert.Equal("Built a.msi", Loc.T("buildOk", "a.msi"));
            Loc.Use("he");
            Assert.True(Loc.IsHebrew);
            Assert.Contains("a.msi", Loc.T("buildOk", "a.msi"));
        }
        finally
        {
            Loc.Use("en");
        }
    }

    [Fact]
    public void UnknownKeyReturnsTheKey() => Assert.Equal("nope", Loc.T("nope"));
}

public class ProjectTemplateTests
{
    [Fact]
    public void New_file_has_no_project_so_Studio_opens_the_setup_wizard()
    {
        Assert.All(ProjectTemplate.Empty.Split('\n', StringSplitOptions.RemoveEmptyEntries), line => Assert.StartsWith("#", line));
        Assert.DoesNotContain("\u2014", ProjectTemplate.Empty);
    }
}

public class RecentFilesTests
{
    [Fact]
    public void AddsNewestFirstWithoutDuplicatesAndPersists()
    {
        using var dir = new TempFolder();
        string store = dir.File("recent.json");
        var recent = new RecentFiles(store);
        recent.Add(@"C:\a.yaml");
        recent.Add(@"C:\b.yaml");
        recent.Add(@"c:\A.yaml");
        Assert.Equal([Path.GetFullPath(@"c:\A.yaml"), Path.GetFullPath(@"C:\b.yaml")], recent.Items);
        Assert.Equal(recent.Items, new RecentFiles(store).Items);
    }

    [Fact]
    public void KeepsAtMostTenAndSurvivesACorruptFile()
    {
        using var dir = new TempFolder();
        string store = dir.File("recent.json");
        var recent = new RecentFiles(store);
        for (int i = 0; i < 15; i++)
        {
            recent.Add($@"C:\p{i}.yaml");
        }

        Assert.Equal(RecentFiles.MaxEntries, recent.Items.Count);
        File.WriteAllText(store, "{ not json");
        Assert.Empty(new RecentFiles(store).Items);
    }
}

public class ResultSummaryTests
{
    [Fact]
    public void CountsErrorsAndListsMessages()
    {
        using JsonDocument doc = JsonDocument.Parse("""
            {"success":false,"diagnostics":[
              {"code":"INS1006","severity":"error","message":"bad value","line":6},
              {"code":"INS4001","severity":"warning","message":"careful"}]}
            """);
        (int errors, string text) = ResultSummary.Summarize(doc.RootElement);
        Assert.Equal(1, errors);
        Assert.Contains("error INS1006 (line 6): bad value", text);
        Assert.Contains("warning INS4001: careful", text);
    }

    [Fact]
    public void TruncatesLongLists()
    {
        string items = string.Join(",", Enumerable.Range(0, 20).Select(i => $$"""{"code":"X{{i}}","severity":"error","message":"m"}"""));
        using JsonDocument doc = JsonDocument.Parse($$"""{"diagnostics":[{{items}}]}""");
        (int errors, string text) = ResultSummary.Summarize(doc.RootElement, max: 5);
        Assert.Equal(20, errors);
        Assert.Contains("and 15 more", text);
    }

    [Fact]
    public void NoDiagnosticsGivesEmptyText()
    {
        using JsonDocument doc = JsonDocument.Parse("{}");
        Assert.Equal((0, string.Empty), ResultSummary.Summarize(doc.RootElement));
    }
}

public class TextPositionsTests
{
    [Theory]
    [InlineData("ab\ncd\nef", 0, 1, 1)]
    [InlineData("ab\ncd\nef", 2, 1, 3)]
    [InlineData("ab\ncd\nef", 3, 2, 1)]
    [InlineData("ab\ncd\nef", 7, 3, 2)]
    [InlineData("ab\ncd\nef", 99, 3, 3)]
    [InlineData("ab", -4, 1, 1)]
    public void LineAndColumn(string text, int offset, int line, int column) =>
        Assert.Equal((line, column), TextPositions.LineAndColumn(text, offset));
}
