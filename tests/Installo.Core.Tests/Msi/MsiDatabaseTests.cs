using Installo.Core.Msi;

namespace Installo.Core.Tests.Msi;

public sealed class MsiDatabaseTests : IDisposable
{
    private const string PropertyTable =
        "CREATE TABLE `Property` (`Property` CHAR(72) NOT NULL, `Value` LONGCHAR NOT NULL LOCALIZABLE PRIMARY KEY `Property`)";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-tests-" + Guid.NewGuid().ToString("N"));

    public MsiDatabaseTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, true);

    private string TempPath(string name) => Path.Combine(_dir, name);

    [Fact]
    public void PropertiesAndSummaryInfoRoundTrip()
    {
        string path = TempPath("a.msi");
        string packageCode = "{" + Guid.NewGuid().ToString().ToUpperInvariant() + "}";
        var created = new DateTime(2026, 12, 14, 10, 30, 0, DateTimeKind.Utc);

        using (MsiDatabase db = MsiDatabase.Create(path))
        {
            db.SetCodepage(1252);
            db.Execute(PropertyTable);
            db.Execute("INSERT INTO `Property` (`Property`, `Value`) VALUES (?, ?)", "ProductName", "Demo");
            db.Execute("INSERT INTO `Property` (`Property`, `Value`) VALUES (?, ?)", "Answer", "42");

            SummaryInformation s = db.SummaryInfo;
            s.Codepage = 1252;
            s.Title = "Installation Database";
            s.Subject = "Demo";
            s.Author = "Installo";
            s.Keywords = "Installer";
            s.Comments = "comments";
            s.Template = "x64;1033";
            s.LastSavedBy = "me";
            s.RevisionNumber = packageCode;
            s.CreateTime = created;
            s.LastSaveTime = created;
            s.PageCount = 500;
            s.WordCount = 2;
            s.CharCount = 0;
            s.CreatingApplication = "Installo";
            s.Security = 2;
            db.Commit();
        }

        using MsiDatabase ro = MsiDatabase.OpenReadOnly(path);
        Assert.True(ro.TableExists("Property"));
        Assert.False(ro.TableExists("Nope"));
        Assert.Equal(new[] { "Property" }, ro.GetPrimaryKeys("Property"));

        var rows = new Dictionary<string, string?>();
        foreach (MsiRecord r in ro.Query("SELECT `Property`, `Value` FROM `Property`"))
        {
            using (r)
            {
                rows[r.GetString(1)!] = r.GetString(2);
            }
        }

        Assert.Equal("Demo", rows["ProductName"]);
        Assert.Equal("42", rows["Answer"]);

        SummaryInformation sum = ro.SummaryInfo;
        Assert.Equal(1252, sum.Codepage);
        Assert.Equal("Installation Database", sum.Title);
        Assert.Equal("Demo", sum.Subject);
        Assert.Equal("Installo", sum.Author);
        Assert.Equal("Installer", sum.Keywords);
        Assert.Equal("comments", sum.Comments);
        Assert.Equal("x64;1033", sum.Template);
        Assert.Equal("me", sum.LastSavedBy);
        Assert.Equal(packageCode, sum.RevisionNumber);
        Assert.Equal(created, sum.CreateTime);
        Assert.Equal(created, sum.LastSaveTime);
        Assert.Equal(500, sum.PageCount);
        Assert.Equal(2, sum.WordCount);
        Assert.Equal(0, sum.CharCount);
        Assert.Equal("Installo", sum.CreatingApplication);
        Assert.Equal(2, sum.Security);

        // Exporting _ForceCodepage reports the database codepage (as "1252<TAB>_ForceCodepage").
        string exportDir = TempPath("export");
        ro.Export("_ForceCodepage", exportDir);
        string text = File.ReadAllText(Path.Combine(exportDir, "_ForceCodepage.idt"));
        Assert.Contains("1252\t_ForceCodepage", text);
    }

    [Fact]
    public void IntegerAndNullParametersRoundTrip()
    {
        string path = TempPath("b.msi");
        using (MsiDatabase db = MsiDatabase.Create(path))
        {
            db.Execute("CREATE TABLE `T` (`K` CHAR(32) NOT NULL, `N` INT, `S` CHAR(32) PRIMARY KEY `K`)");
            db.Execute("INSERT INTO `T` (`K`, `N`, `S`) VALUES (?, ?, ?)", "a", 7, null);
            db.Commit();
        }

        using MsiDatabase ro = MsiDatabase.OpenReadOnly(path);
        using MsiRecord row = ro.Query("SELECT `K`, `N`, `S` FROM `T`").Single();
        Assert.Equal(7, row.GetInt32(2));
        Assert.True(row.IsNull(3));
        Assert.Null(row.GetString(3));
    }

    [Fact]
    public void BinaryStreamRoundTrips()
    {
        string path = TempPath("c.msi");
        string data = TempPath("data.bin");
        byte[] bytes = new byte[200_000];
        new Random(1).NextBytes(bytes);
        File.WriteAllBytes(data, bytes);

        using (MsiDatabase db = MsiDatabase.Create(path))
        {
            db.Execute("CREATE TABLE `Binary` (`Name` CHAR(72) NOT NULL, `Data` OBJECT NOT NULL PRIMARY KEY `Name`)");
            db.Execute("INSERT INTO `Binary` (`Name`, `Data`) VALUES (?, ?)", "one", new MsiStream(data));
            db.Execute("INSERT INTO `Binary` (`Name`, `Data`) VALUES (?, ?)", "two", new FileInfo(data));
            db.Commit();
        }

        using MsiDatabase ro = MsiDatabase.OpenReadOnly(path);
        int count = 0;
        foreach (MsiRecord r in ro.Query("SELECT `Name`, `Data` FROM `Binary`"))
        {
            using (r)
            {
                Assert.Equal(bytes, r.ReadStream(2));
                count++;
            }
        }

        Assert.Equal(2, count);
    }

    [Fact]
    public void InvalidSqlThrowsMsiException()
    {
        using MsiDatabase db = MsiDatabase.Create(TempPath("d.msi"));
        MsiException ex = Assert.Throws<MsiException>(() => db.Execute("NOT VALID SQL"));
        Assert.NotEqual(0u, ex.ErrorCode);
    }

    [Fact]
    public void FileVersionOfVersionedAndUnversionedFiles()
    {
        (string? version, _) = FileInfoReader.GetFileVersion(@"C:\Windows\System32\kernel32.dll");
        Assert.NotNull(version);
        Assert.Matches(@"^\d+\.\d+\.\d+\.\d+$", version);

        string txt = TempPath("x.txt");
        File.WriteAllText(txt, "hello");
        Assert.Equal((null, null), FileInfoReader.GetFileVersion(txt));
    }

    [Fact]
    public void FileHashIsStable()
    {
        string txt = TempPath("h.txt");
        File.WriteAllText(txt, "hello world");
        var first = FileInfoReader.GetFileHash(txt);
        Assert.Equal(first, FileInfoReader.GetFileHash(txt));
        Assert.NotEqual((0, 0, 0, 0), first);
    }
}
