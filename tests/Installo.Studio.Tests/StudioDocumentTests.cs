using System.Text;
using Installo.Studio.Documents;

namespace Installo.Studio.Tests;

public class StudioDocumentTests
{
    private static StudioDocument OpenText(TempFolder dir, string text, Encoding? encoding = null, bool bom = false)
    {
        string file = dir.File("installo.yaml");
        encoding ??= new UTF8Encoding(false);
        byte[] body = encoding.GetBytes(text);
        byte[] bytes = bom ? [.. encoding.GetPreamble(), .. body] : body;
        File.WriteAllBytes(file, bytes);
        return StudioDocument.Open(file);
    }

    [Fact]
    public void ApplyEdits_AppliesAllEditsAgainstTheOriginalText()
    {
        using var dir = new TempFolder();
        StudioDocument doc = OpenText(dir, "name: a\nversion: 1\n");
        ApplyResult r = doc.ApplyEdits(doc.Version, [new TextEdit(6, 1, "bb"), new TextEdit(17, 1, "2")]);
        Assert.Equal(ApplyResult.Applied, r);
        Assert.Equal("name: bb\nversion: 2\n", doc.Text);
        Assert.Equal(2, doc.Version);
        Assert.True(doc.IsDirty);
    }

    [Fact]
    public void ApplyEdits_StaleVersionChangesNothing()
    {
        using var dir = new TempFolder();
        StudioDocument doc = OpenText(dir, "abc");
        doc.ApplyEdits(1, [new TextEdit(0, 0, "x")]);
        ApplyResult r = doc.ApplyEdits(1, [new TextEdit(0, 0, "y")]);
        Assert.Equal(ApplyResult.StaleVersion, r);
        Assert.Equal("xabc", doc.Text);
        Assert.Equal(2, doc.Version);
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, -1)]
    [InlineData(2, 5)]
    [InlineData(4, 0)]
    public void ApplyEdits_RejectsOutOfRangeEdits(int offset, int length)
    {
        using var dir = new TempFolder();
        StudioDocument doc = OpenText(dir, "abc");
        Assert.Equal(ApplyResult.InvalidEdits, doc.ApplyEdits(doc.Version, [new TextEdit(offset, length, "x")]));
        Assert.Equal("abc", doc.Text);
        Assert.Equal(1, doc.Version);
    }

    [Fact]
    public void ApplyEdits_RejectsOverlappingEdits()
    {
        using var dir = new TempFolder();
        StudioDocument doc = OpenText(dir, "abcdef");
        Assert.Equal(ApplyResult.InvalidEdits, doc.ApplyEdits(1, [new TextEdit(0, 3, "x"), new TextEdit(2, 2, "y")]));
        Assert.Equal("abcdef", doc.Text);
    }

    [Fact]
    public void ApplyEdits_AdjacentEditsAreAllowed()
    {
        using var dir = new TempFolder();
        StudioDocument doc = OpenText(dir, "abcdef");
        Assert.Equal(ApplyResult.Applied, doc.ApplyEdits(1, [new TextEdit(0, 3, "X"), new TextEdit(3, 3, "Y")]));
        Assert.Equal("XY", doc.Text);
    }

    [Fact]
    public void ApplyEdits_NoChangeKeepsVersionAndHistory()
    {
        using var dir = new TempFolder();
        StudioDocument doc = OpenText(dir, "abc");
        Assert.Equal(ApplyResult.NoChange, doc.ApplyEdits(1, [new TextEdit(1, 1, "b")]));
        Assert.Equal(1, doc.Version);
        Assert.False(doc.CanUndo);
        Assert.False(doc.IsDirty);
    }

    [Fact]
    public void ApplyEdits_CountsUtf16UnitsForSurrogatePairs()
    {
        using var dir = new TempFolder();
        StudioDocument doc = OpenText(dir, "a\U0001F600b");
        Assert.Equal(4, doc.Text.Length);
        Assert.Equal(ApplyResult.Applied, doc.ApplyEdits(1, [new TextEdit(3, 1, "B")]));
        Assert.Equal("a\U0001F600B", doc.Text);
    }

    [Fact]
    public void UndoRedo_OneEntryPerApplyEdits()
    {
        using var dir = new TempFolder();
        StudioDocument doc = OpenText(dir, "abc");
        doc.ApplyEdits(1, [new TextEdit(0, 0, "1"), new TextEdit(3, 0, "2")]);
        doc.ApplyEdits(2, [new TextEdit(0, 1, "X")]);
        Assert.Equal("Xabc2", doc.Text);

        Assert.True(doc.Undo());
        Assert.Equal("1abc2", doc.Text);
        Assert.True(doc.Undo());
        Assert.Equal("abc", doc.Text);
        Assert.False(doc.CanUndo);
        Assert.False(doc.IsDirty);
        Assert.False(doc.Undo());

        Assert.True(doc.Redo());
        Assert.Equal("1abc2", doc.Text);
        Assert.True(doc.Redo());
        Assert.Equal("Xabc2", doc.Text);
        Assert.False(doc.Redo());
    }

    [Fact]
    public void UndoRedo_IncreaseTheVersion()
    {
        using var dir = new TempFolder();
        StudioDocument doc = OpenText(dir, "abc");
        doc.ApplyEdits(1, [new TextEdit(0, 0, "x")]);
        int afterEdit = doc.Version;
        doc.Undo();
        Assert.True(doc.Version > afterEdit);
        int afterUndo = doc.Version;
        doc.Redo();
        Assert.True(doc.Version > afterUndo);
    }

    [Fact]
    public void NewEditClearsTheRedoStack()
    {
        using var dir = new TempFolder();
        StudioDocument doc = OpenText(dir, "abc");
        doc.ApplyEdits(1, [new TextEdit(0, 0, "x")]);
        doc.Undo();
        Assert.True(doc.CanRedo);
        doc.ApplyEdits(doc.Version, [new TextEdit(0, 0, "y")]);
        Assert.False(doc.CanRedo);
    }

    [Fact]
    public void TextChanged_FiresForEditUndoAndRedo()
    {
        using var dir = new TempFolder();
        StudioDocument doc = OpenText(dir, "abc");
        int count = 0;
        doc.TextChanged += (_, _) => count++;
        doc.ApplyEdits(1, [new TextEdit(0, 0, "x")]);
        doc.Undo();
        doc.Redo();
        Assert.Equal(3, count);
    }

    [Fact]
    public void Save_PreservesUtf8BomAndCrlf()
    {
        using var dir = new TempFolder();
        StudioDocument doc = OpenText(dir, "a: 1\r\nb: 2\r\n", new UTF8Encoding(true), bom: true);
        Assert.Equal("a: 1\nb: 2\n", doc.Text);
        doc.ApplyEdits(1, [new TextEdit(3, 1, "9\nc: 3")]);
        doc.Save();

        byte[] bytes = File.ReadAllBytes(doc.Path);
        Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
        Assert.Equal("a: 9\r\nc: 3\r\nb: 2\r\n", new UTF8Encoding(false).GetString(bytes, 3, bytes.Length - 3));
        Assert.False(doc.IsDirty);
    }

    [Fact]
    public void Save_PreservesNoBomAndLf()
    {
        using var dir = new TempFolder();
        StudioDocument doc = OpenText(dir, "a: 1\nb: 2\n");
        doc.ApplyEdits(1, [new TextEdit(3, 1, "7")]);
        doc.Save();
        byte[] bytes = File.ReadAllBytes(doc.Path);
        Assert.Equal("a: 7\nb: 2\n", Encoding.UTF8.GetString(bytes));
        Assert.NotEqual(0xEF, bytes[0]);
    }

    [Fact]
    public void Save_PreservesUtf16WithBom()
    {
        using var dir = new TempFolder();
        StudioDocument doc = OpenText(dir, "a: 1\r\n", new UnicodeEncoding(false, true), bom: true);
        doc.ApplyEdits(1, [new TextEdit(3, 1, "2")]);
        doc.Save();
        byte[] bytes = File.ReadAllBytes(doc.Path);
        Assert.Equal([0xFF, 0xFE], bytes[..2]);
        Assert.Equal("a: 2\r\n", Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2));
    }

    [Fact]
    public void Save_LeavesNoTempFileAndWritesAtomically()
    {
        using var dir = new TempFolder();
        StudioDocument doc = OpenText(dir, "abc");
        doc.ApplyEdits(1, [new TextEdit(0, 0, "x")]);
        doc.Save();
        Assert.Equal(["installo.yaml"], Directory.GetFileSystemEntries(dir.Path).Select(p => Path.GetFileName(p)).ToArray());
    }

    [Fact]
    public void Save_FailureKeepsTheOriginalFile()
    {
        using var dir = new TempFolder();
        StudioDocument doc = OpenText(dir, "original");
        doc.ApplyEdits(1, [new TextEdit(0, 0, "x")]);
        using (new FileStream(doc.Path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() => doc.Save());
        }

        Assert.Equal("original", File.ReadAllText(doc.Path));
        Assert.True(doc.IsDirty);
        Assert.Equal(["installo.yaml"], Directory.GetFileSystemEntries(dir.Path).Select(p => Path.GetFileName(p)).ToArray());
    }

    [Fact]
    public void SaveAs_MovesTheDocumentToTheNewFile()
    {
        using var dir = new TempFolder();
        StudioDocument doc = OpenText(dir, "abc");
        string other = dir.File("other.yaml");
        doc.ApplyEdits(1, [new TextEdit(0, 0, "x")]);
        doc.SaveAs(other);
        Assert.Equal(other, doc.Path);
        Assert.Equal("xabc", File.ReadAllText(other));
        Assert.Equal("abc", File.ReadAllText(dir.File("installo.yaml")));
        Assert.Equal(ExternalChange.None, doc.DetectExternalChange());
    }

    [Fact]
    public void SaveAs_FailureKeepsTheDocumentOnTheOldFile()
    {
        using var dir = new TempFolder();
        StudioDocument doc = OpenText(dir, "abc");
        string original = doc.Path;
        doc.ApplyEdits(1, [new TextEdit(0, 0, "x")]);
        string blocked = dir.File("blocked.yaml");
        Directory.CreateDirectory(blocked); // a folder with that name: the write fails
        Exception? failure = Record.Exception(() => doc.SaveAs(blocked));
        Assert.True(failure is IOException or UnauthorizedAccessException, failure?.ToString());
        Assert.Equal(original, doc.Path);
        Assert.True(doc.IsDirty);
    }

    [Theory]
    [InlineData((int)SaveConflictChoice.Overwrite, true, "xabc", "xabc")]
    [InlineData((int)SaveConflictChoice.Reload, false, "disk", "disk")]
    [InlineData((int)SaveConflictChoice.Cancel, false, "xabc", "disk")]
    public void SaveChecked_AsksWhenTheFileChangedOnDisk(int choice, bool saved, string text, string onDisk)
    {
        using var dir = new TempFolder();
        StudioDocument doc = OpenText(dir, "abc");
        doc.ApplyEdits(1, [new TextEdit(0, 0, "x")]);
        File.WriteAllText(doc.Path, "disk");
        int asked = 0;

        Assert.Equal(saved, doc.SaveChecked(() =>
        {
            asked++;
            return (SaveConflictChoice)choice;
        }));

        Assert.Equal(1, asked);
        Assert.Equal(text, doc.Text);
        Assert.Equal(onDisk, File.ReadAllText(doc.Path));
    }

    [Fact]
    public void SaveChecked_DoesNotAskWhenTheFileIsUnchanged()
    {
        using var dir = new TempFolder();
        StudioDocument doc = OpenText(dir, "abc");
        doc.ApplyEdits(1, [new TextEdit(0, 0, "x")]);
        Assert.True(doc.SaveChecked(() => throw new InvalidOperationException("asked")));
        Assert.Equal("xabc", File.ReadAllText(doc.Path));
    }

    [Fact]
    public void Create_WritesANewFileWithCrlf()
    {
        using var dir = new TempFolder();
        StudioDocument doc = StudioDocument.Create(dir.File("new.yaml"), "a: 1\nb: 2\n");
        Assert.Equal("a: 1\r\nb: 2\r\n", File.ReadAllText(doc.Path));
        Assert.Equal("a: 1\nb: 2\n", doc.Text);
        Assert.False(doc.IsDirty);
    }

    [Fact]
    public void ExternalChange_OwnSaveIsNotReported()
    {
        using var dir = new TempFolder();
        StudioDocument doc = OpenText(dir, "abc");
        doc.ApplyEdits(1, [new TextEdit(0, 0, "x")]);
        doc.Save();
        Assert.Equal(ExternalChange.None, doc.DetectExternalChange());
    }

    [Fact]
    public void ExternalChange_ModifiedAndDeletedAreDetected()
    {
        using var dir = new TempFolder();
        StudioDocument doc = OpenText(dir, "abc");
        File.WriteAllText(doc.Path, "changed");
        Assert.Equal(ExternalChange.Modified, doc.DetectExternalChange());
        File.Delete(doc.Path);
        Assert.Equal(ExternalChange.Deleted, doc.DetectExternalChange());
    }

    [Fact]
    public void Reload_TakesTheDiskTextClearsHistoryAndRaisesTextChanged()
    {
        using var dir = new TempFolder();
        StudioDocument doc = OpenText(dir, "abc");
        doc.ApplyEdits(1, [new TextEdit(0, 0, "x")]);
        File.WriteAllText(doc.Path, "from disk\r\n");
        int raised = 0;
        doc.TextChanged += (_, _) => raised++;

        Assert.Equal(ExternalChange.Modified, doc.DetectExternalChange());
        doc.Reload();

        Assert.Equal("from disk\n", doc.Text);
        Assert.Equal(1, raised);
        Assert.False(doc.IsDirty);
        Assert.False(doc.CanUndo);
        Assert.Equal(3, doc.Version);
        Assert.Equal(ExternalChange.None, doc.DetectExternalChange());
    }

    [Fact]
    public async Task Watcher_ReportsAnExternalWrite()
    {
        using var dir = new TempFolder();
        StudioDocument doc = OpenText(dir, "abc");
        var fired = new TaskCompletionSource();
        using var watcher = new DocumentWatcher(doc.Path, () => fired.TrySetResult(), TimeSpan.FromMilliseconds(50));
        File.WriteAllText(doc.Path, "other");
        Task done = await Task.WhenAny(fired.Task, Task.Delay(TimeSpan.FromSeconds(30)));
        Assert.Same(fired.Task, done);
        Assert.Equal(ExternalChange.Modified, doc.DetectExternalChange());
    }

    [Fact]
    public void Uri_IsAFileUri()
    {
        using var dir = new TempFolder();
        StudioDocument doc = OpenText(dir, "abc");
        Assert.StartsWith("file:///", doc.Uri);
    }
}
