using Installo.Studio.Server;

namespace Installo.Studio.Tests;

public class ServerLocatorTests
{
    private const string App = @"C:\Apps\Installo Studio";

    private static LocatorEnv Env(string pathVar, IEnumerable<string> existing, params string[] roots) =>
        new(App, pathVar, new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase).Contains, roots);

    [Fact]
    public void Bundled_BeatsPathAndRepo()
    {
        string bundled = Path.Combine(App, "installo.exe");
        ServerCommand? c = ServerLocator.Resolve(Env(@"C:\tools", [bundled, @"C:\tools\installo.exe"], @"C:\repo"));
        Assert.Equal(ServerSource.Bundled, c!.Source);
        Assert.Equal(bundled, c.Command);
    }

    [Fact]
    public void Bundled_CliSubfolderIsFound()
    {
        string bundled = Path.Combine(App, "cli", "installo.exe");
        ServerCommand? c = ServerLocator.Resolve(Env(string.Empty, [bundled]));
        Assert.Equal(bundled, c!.Command);
        Assert.Equal(ServerSource.Bundled, c.Source);
    }

    [Fact]
    public void Path_IsUsedWhenNothingIsBundled()
    {
        ServerCommand? c = ServerLocator.Resolve(Env(@"C:\x;""C:\tools"";C:\y", [@"C:\tools\installo.exe"]));
        Assert.Equal(@"C:\tools\installo.exe", c!.Command);
        Assert.Equal(ServerSource.Path, c.Source);
        Assert.Empty(c.PrefixArgs);
    }

    [Fact]
    public void Repo_RunsTheDllThroughDotnet()
    {
        string dll = Path.Combine(@"C:\repo", ServerLocator.RepoDllRelatives[0]);
        ServerCommand? c = ServerLocator.Resolve(Env(@"C:\nothing", [dll], @"C:\repo\src\hosts\desktop\bin\Debug"));
        Assert.Equal("dotnet", c!.Command);
        Assert.Equal([dll], c.PrefixArgs);
        Assert.Equal(ServerSource.Repo, c.Source);
    }

    [Fact]
    public void Repo_PrefersDebugOverRelease()
    {
        string debug = Path.Combine(@"C:\repo", ServerLocator.RepoDllRelatives[0]);
        string release = Path.Combine(@"C:\repo", ServerLocator.RepoDllRelatives[1]);
        ServerCommand? c = ServerLocator.Resolve(Env(string.Empty, [release, debug], @"C:\repo\a\b"));
        Assert.Equal([debug], c!.PrefixArgs);
    }

    [Fact]
    public void NothingFound_ReturnsNull() => Assert.Null(ServerLocator.Resolve(Env(@"C:\a;C:\b", [], @"C:\repo")));

    [Fact]
    public void Arguments_EndWithServeStdio()
    {
        var c = new ServerCommand("dotnet", ["x.dll"], ServerSource.Repo);
        Assert.Equal(["x.dll", "serve", "--stdio"], c.Arguments);
    }
}
