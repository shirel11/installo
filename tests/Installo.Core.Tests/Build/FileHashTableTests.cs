using Installo.Core.Msi;

namespace Installo.Core.Tests.Build;

public sealed class FileHashTableTests : BuildTestBase
{
    [Fact]
    public void MsiFileHash_MatchesWindowsInstaller_ForEmptySmallAndLargeFiles()
    {
        var app = Path.Combine(Project, "app");
        File.WriteAllBytes(Path.Combine(app, "empty.dat"), []);
        File.WriteAllBytes(Path.Combine(app, "large.dat"), Enumerable.Range(0, 200_000).Select(i => (byte)(i * 7)).ToArray());

        var msi = BuildOk(NewProject(), "hash.msi").OutputPath!;

        using var db = MsiDatabase.OpenReadOnly(msi);
        var names = new Dictionary<string, string>();
        foreach (var record in db.Query("SELECT `File`, `FileName` FROM `File`"))
        {
            using (record)
            {
                names[record.GetString(1)!] = record.GetString(2)!.Split('|')[^1];
            }
        }

        var seen = new List<string>();
        foreach (var record in db.Query("SELECT `File_`, `HashPart1`, `HashPart2`, `HashPart3`, `HashPart4` FROM `MsiFileHash`"))
        {
            using (record)
            {
                var name = names[record.GetString(1)!];
                var (h1, h2, h3, h4) = FileInfoReader.GetFileHash(Directory.EnumerateFiles(app, name, SearchOption.AllDirectories).Single());
                Assert.Equal(
                    [h1, h2, h3, h4],
                    Enumerable.Range(2, 4).Select(i => int.Parse(record.GetString(i)!, System.Globalization.CultureInfo.InvariantCulture)));
                seen.Add(name);
            }
        }

        Assert.Contains("empty.dat", seen);
        Assert.Contains("large.dat", seen);
    }
}
