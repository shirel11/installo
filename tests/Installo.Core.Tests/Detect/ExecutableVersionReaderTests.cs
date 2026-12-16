using Installo.Core.Detect;

namespace Installo.Core.Tests.Detect;

public sealed class ExecutableVersionReaderTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-ver-" + Guid.NewGuid().ToString("N"));

    public ExecutableVersionReaderTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Reads_the_win32_version_resource()
    {
        var found = ExecutableVersionReader.Read(typeof(object).Assembly.Location);
        Assert.NotNull(found);
        Assert.Equal(VersionSource.FileVersion, found.Source);
        Assert.False(found.Version.StartsWith("0.0.0", StringComparison.Ordinal));
    }

    [Fact]
    public void A_managed_apphost_without_a_version_falls_back_to_the_dll_next_to_it()
    {
        // The apphost has no usable version resource; the dll of the same name is the real program.
        File.WriteAllText(Path.Combine(_dir, "App.exe"), "apphost without a version resource");
        File.Copy(typeof(ExecutableVersionReader).Assembly.Location, Path.Combine(_dir, "App.dll"));

        var found = ExecutableVersionReader.Read(Path.Combine(_dir, "App.exe"));
        Assert.NotNull(found);
        Assert.EndsWith("App.dll", found.File);
        Assert.NotEqual("0.0.0.0", found.Version);
    }

    [Fact]
    public void A_file_without_any_version_gives_null_not_zeros()
    {
        File.WriteAllText(Path.Combine(_dir, "plain.exe"), "no resource, no dll");
        Assert.Null(ExecutableVersionReader.Read(Path.Combine(_dir, "plain.exe")));
        Assert.Null(ExecutableVersionReader.Read(Path.Combine(_dir, "missing.exe")));
    }
}
