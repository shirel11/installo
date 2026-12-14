using Installo.Studio.Shell;

namespace Installo.Studio.Tests;

public class StartupArgumentsTests
{
    private const string Cwd = @"C:\work";

    [Fact]
    public void NoArguments_NoFile()
    {
        StartupArguments a = StartupArguments.Parse([], Cwd);
        Assert.Empty(a.Files);
        Assert.Null(a.FileToOpen);
    }

    [Fact]
    public void RelativePathsResolveAgainstTheWorkingDirectory()
    {
        StartupArguments a = StartupArguments.Parse(["sub\\installo.yaml"], Cwd);
        Assert.Equal(@"C:\work\sub\installo.yaml", a.FileToOpen);
    }

    [Fact]
    public void AbsolutePathsAndQuotesAreKept()
    {
        StartupArguments a = StartupArguments.Parse(["\"D:\\My Projects\\app.installo.yaml\""], Cwd);
        Assert.Equal(@"D:\My Projects\app.installo.yaml", a.FileToOpen);
    }

    [Fact]
    public void OptionsAreIgnored()
    {
        StartupArguments a = StartupArguments.Parse(["--new-window", "/x", "-v", "p.yaml"], Cwd);
        Assert.Equal([@"C:\work\p.yaml"], a.Files);
    }

    [Fact]
    public void WindowsAbsolutePathWithSlashIsNotAnOption()
    {
        StartupArguments a = StartupArguments.Parse(["C:/proj/installo.yaml"], Cwd);
        Assert.Equal(@"C:\proj\installo.yaml", a.FileToOpen);
    }

    [Fact]
    public void SeveralFilesKeepTheirOrder()
    {
        StartupArguments a = StartupArguments.Parse(["a.yaml", "b.yaml"], Cwd);
        Assert.Equal([@"C:\work\a.yaml", @"C:\work\b.yaml"], a.Files);
        Assert.Equal(@"C:\work\a.yaml", a.FileToOpen);
    }

    [Fact]
    public void BlankArgumentsAreSkipped() =>
        Assert.Empty(StartupArguments.Parse(["", "  ", "\"\""], Cwd).Files);
}
