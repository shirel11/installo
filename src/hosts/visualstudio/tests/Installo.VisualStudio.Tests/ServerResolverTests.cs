using System.Collections.Generic;
using System.IO;
using System.Linq;
using Installo.VisualStudio.Core;
using Xunit;

namespace Installo.VisualStudio.Tests
{
    public class ServerResolverTests
    {
        private static ServerResolver With(params string[] existing)
        {
            var set = new HashSet<string>(existing, System.StringComparer.OrdinalIgnoreCase);
            return new ServerResolver(set.Contains);
        }

        private static readonly string[] NoRoots = new string[0];

        [Fact]
        public void SettingWinsOverPath()
        {
            var r = With(@"C:\tools\installo.exe", @"C:\bin\installo.exe");
            var cmd = r.Resolve(@"C:\tools\installo.exe", @"C:\bin", NoRoots);
            Assert.NotNull(cmd);
            Assert.Equal(ServerSource.Setting, cmd!.Source);
            Assert.Equal(@"C:\tools\installo.exe", cmd.Command);
            Assert.Equal(new[] { "serve", "--stdio" }, cmd.ServeArguments());
        }

        [Fact]
        public void KnownInstallUsedAfterPathBeforeRepo()
        {
            var known = ServerResolver.KnownInstallPaths(@"C:\Users\me", @"C:\Program Files");
            var studioCli = @"C:\Program Files\Installo\Installo Studio\cli\installo.exe";
            Assert.Contains(@"C:\Users\me\.dotnet\tools\installo.exe", known);
            Assert.Contains(studioCli, known);

            var repoDll = Path.Combine(@"D:\repo", ServerResolver.RepoDllRelative);
            var cmd = With(studioCli, repoDll).Resolve(null, @"C:\bin", new[] { @"D:\repo" }, known);
            Assert.Equal(ServerSource.Installed, cmd!.Source);
            Assert.Equal(studioCli, cmd.Command);

            Assert.Equal(ServerSource.Path, With(studioCli, @"C:\bin\installo.exe").Resolve(null, @"C:\bin", NoRoots, known)!.Source);
        }

        [Fact]
        public void SettingToMissingFileDoesNotFallBack()
        {
            var r = With(@"C:\bin\installo.exe");
            Assert.Null(r.Resolve(@"C:\nope\installo.exe", @"C:\bin", NoRoots));
        }

        [Fact]
        public void SettingToDllRunsThroughDotnet()
        {
            var r = With(@"D:\repo\installo.dll");
            var cmd = r.Resolve("  \"D:\\repo\\installo.dll\" ", string.Empty, NoRoots);
            Assert.NotNull(cmd);
            Assert.Equal("dotnet", cmd!.Command);
            Assert.Equal(new[] { @"D:\repo\installo.dll", "serve", "--stdio" }, cmd.ServeArguments());
            Assert.Equal(new[] { @"D:\repo\installo.dll", "build", "x" }, cmd.Arguments("build", "x"));
        }

        [Fact]
        public void PathIsSearchedWhenSettingIsEmpty()
        {
            var r = With(@"C:\two\installo.exe");
            var cmd = r.Resolve(string.Empty, "C:\\one;\"C:\\two\";;C:\\three", NoRoots);
            Assert.NotNull(cmd);
            Assert.Equal(ServerSource.Path, cmd!.Source);
            Assert.Equal(@"C:\two\installo.exe", cmd.Command);
        }

        [Fact]
        public void RepoBuildIsFoundWalkingUpFromTheRoot()
        {
            var dll = Path.GetFullPath(@"C:\work\Open MSI\" + ServerResolver.RepoDllRelative);
            var r = With(dll);
            var cmd = r.Resolve(null, @"C:\none", new[] { @"C:\work\Open MSI\samples\app" });
            Assert.NotNull(cmd);
            Assert.Equal(ServerSource.Repo, cmd!.Source);
            Assert.Equal("dotnet", cmd.Command);
            Assert.Equal(dll, cmd.PrefixArgs.Single());
        }

        [Fact]
        public void NothingFoundReturnsNull()
        {
            Assert.Null(With().Resolve(string.Empty, @"C:\a;C:\b", new[] { @"C:\work" }));
        }

        [Fact]
        public void BadRootsAndPathEntriesAreIgnored()
        {
            Assert.Null(With().Resolve(string.Empty, "C:\\a|b;\"\"", new[] { "", "   ", "bad|root" }));
        }
    }
}

namespace Installo.VisualStudio.Tests
{
    public class InstalloFilesTests
    {
        [Theory]
        [InlineData(@"C:\a\installo.yaml", true)]
        [InlineData(@"C:\a\INSTALLO.YAML", true)]
        [InlineData(@"C:\a\app.installo.yaml", true)]
        [InlineData(@"C:\a\.installo.yaml", false)]
        [InlineData(@"C:\a\docker-compose.yaml", false)]
        [InlineData(@"C:\a\installo.yaml.bak", false)]
        [InlineData(@"C:\a\myinstallo.yaml", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void Recognizes(string? path, bool expected)
        {
            Assert.Equal(expected, Installo.VisualStudio.Core.InstalloFiles.IsInstalloYaml(path));
        }
    }
}
