using System.Security.Cryptography;

namespace Installo.Studio.Documents;

/// <summary>Result of <see cref="StudioDocument.ApplyEdits"/>.</summary>
internal enum ApplyResult
{
    /// <summary>The edits were applied and the version increased.</summary>
    Applied,

    /// <summary>The message was computed against an older text. Nothing changed.</summary>
    StaleVersion,

    /// <summary>An offset was out of range or two edits overlapped. Nothing changed.</summary>
    InvalidEdits,

    /// <summary>The edits changed nothing.</summary>
    NoChange,
}

/// <summary>What <see cref="StudioDocument.DetectExternalChange"/> found on disk.</summary>
internal enum ExternalChange
{
    /// <summary>The file on disk is the one this document last read or wrote.</summary>
    None,

    /// <summary>Another program changed the file.</summary>
    Modified,

    /// <summary>The file no longer exists.</summary>
    Deleted,
}

/// <summary>The answer to a manual save of a file that another program changed.</summary>
internal enum SaveConflictChoice
{
    /// <summary>Write the document over the file.</summary>
    Overwrite,

    /// <summary>Take the file and drop the unsaved changes.</summary>
    Reload,

    /// <summary>Do nothing.</summary>
    Cancel,
}

/// <summary>Result of <see cref="StudioDocument.TryAutoSave"/>.</summary>
internal enum AutoSaveResult
{
    /// <summary>The text was written to disk.</summary>
    Saved,

    /// <summary>The text equals what is on disk. Nothing was written.</summary>
    NothingToSave,

    /// <summary>The file on disk was changed or deleted by another program. Nothing was written.</summary>
    DiskChanged,
}

/// <summary>
/// The document the Studio edits. The file on disk is the source of truth; the text lives in memory with LF line
/// endings (the web UI and the language server see exactly this text) and is written back with the original
/// encoding, BOM and line endings. Edits and undo history are owned here, not by the web UI.
/// </summary>
internal sealed class StudioDocument
{
    private const int MaxUndo = 500;

    private readonly List<(string Before, string After)> _undo = [];
    private readonly List<(string Before, string After)> _redo = [];
    private string _savedText;
    private byte[] _diskHash;

    private StudioDocument(string path, string text, FileFormat format, byte[] diskHash)
    {
        Path = path;
        Text = text;
        _savedText = text;
        Format = format;
        _diskHash = diskHash;
        Version = 1;
    }

    /// <summary>Raised after the text changed for any reason (edit, undo, redo, reload).</summary>
    public event EventHandler? TextChanged;

    /// <summary>Full path of the file.</summary>
    public string Path { get; private set; }

    /// <summary>The current text, LF line endings.</summary>
    public string Text { get; private set; }

    /// <summary>Document version. Starts at 1 and increases on every text change.</summary>
    public int Version { get; private set; }

    /// <summary>Encoding, BOM and line endings used when saving.</summary>
    public FileFormat Format { get; private set; }

    /// <summary>True when the text differs from what was last read from or written to disk.</summary>
    public bool IsDirty => !string.Equals(Text, _savedText, StringComparison.Ordinal);

    /// <summary>True when there is something to undo.</summary>
    public bool CanUndo => _undo.Count > 0;

    /// <summary>True when there is something to redo.</summary>
    public bool CanRedo => _redo.Count > 0;

    /// <summary>The file name without folders.</summary>
    public string FileName => System.IO.Path.GetFileName(Path);

    /// <summary>The folder that holds the file.</summary>
    public string Folder => System.IO.Path.GetDirectoryName(Path) ?? string.Empty;

    /// <summary>The file URI the language server knows this document by.</summary>
    public string Uri => new Uri(Path).AbsoluteUri;

    /// <summary>Reads a file from disk.</summary>
    public static StudioDocument Open(string path)
    {
        string full = System.IO.Path.GetFullPath(path);
        byte[] bytes = File.ReadAllBytes(full);
        (string text, FileFormat format) = FileFormat.Decode(bytes);
        return new StudioDocument(full, text, format, SHA256.HashData(bytes));
    }

    /// <summary>Creates a document for new text and writes it to disk at once (used by File, New).</summary>
    public static StudioDocument Create(string path, string text)
    {
        string full = System.IO.Path.GetFullPath(path);
        FileFormat format = FileFormat.Default;
        string lf = FileFormat.NormalizeToLf(text);
        var doc = new StudioDocument(full, lf, format, []);
        doc.Save();
        return doc;
    }

    /// <summary>
    /// Applies edits computed against <paramref name="version"/> as one undo step. Offsets refer to the text of that
    /// version, so a stale version is refused and the caller sends the current text back.
    /// </summary>
    public ApplyResult ApplyEdits(int version, IReadOnlyList<TextEdit> edits)
    {
        if (version != Version)
        {
            return ApplyResult.StaleVersion;
        }

        string? updated = TryApply(Text, edits);
        if (updated is null)
        {
            return ApplyResult.InvalidEdits;
        }

        if (string.Equals(updated, Text, StringComparison.Ordinal))
        {
            return ApplyResult.NoChange;
        }

        string before = Text;
        Text = updated;
        _undo.Add((before, updated));
        if (_undo.Count > MaxUndo)
        {
            _undo.RemoveAt(0);
        }

        _redo.Clear();
        Version++;
        TextChanged?.Invoke(this, EventArgs.Empty);
        return ApplyResult.Applied;
    }

    /// <summary>Undoes the last <c>applyEdits</c>. Returns false when there is nothing to undo.</summary>
    public bool Undo()
    {
        if (_undo.Count == 0)
        {
            return false;
        }

        (string before, string after) = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _redo.Add((before, after));
        Text = before;
        Version++;
        TextChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Redoes the last undone step. Returns false when there is nothing to redo.</summary>
    public bool Redo()
    {
        if (_redo.Count == 0)
        {
            return false;
        }

        (string before, string after) = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        _undo.Add((before, after));
        Text = after;
        Version++;
        TextChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Writes the document atomically: a temp file in the same folder, then a replace. The encoding, BOM and line
    /// endings of the original file are kept.
    /// </summary>
    public void Save() => SaveTo(Path);

    /// <summary>
    /// Saves only when the text differs from what is on disk and the file there is still the one this document last
    /// read or wrote, so a newer file from another program is never overwritten silently.
    /// </summary>
    public AutoSaveResult TryAutoSave()
    {
        if (!IsDirty)
        {
            return AutoSaveResult.NothingToSave;
        }

        if (DetectExternalChange() != ExternalChange.None)
        {
            return AutoSaveResult.DiskChanged;
        }

        Save();
        return AutoSaveResult.Saved;
    }

    /// <summary>
    /// The save the user asked for. When another program changed the file since it was last read or written,
    /// <paramref name="ask"/> decides. Returns true when the text was written; false after a reload or a cancel.
    /// </summary>
    public bool SaveChecked(Func<SaveConflictChoice> ask)
    {
        if (DetectExternalChange() == ExternalChange.Modified)
        {
            switch (ask())
            {
                case SaveConflictChoice.Reload:
                    Reload();
                    return false;
                case SaveConflictChoice.Cancel:
                    return false;
            }
        }

        Save();
        return true;
    }

    /// <summary>Saves under another name. The document then belongs to the new file.</summary>
    public void SaveAs(string newPath)
    {
        // The document moves to the new file only after the write succeeded.
        string full = System.IO.Path.GetFullPath(newPath);
        SaveTo(full);
        Path = full;
    }

    /// <summary>
    /// Compares the file on disk with what this document last read or wrote. Own saves are not reported.
    /// </summary>
    public ExternalChange DetectExternalChange()
    {
        if (!File.Exists(Path))
        {
            return ExternalChange.Deleted;
        }

        try
        {
            byte[] hash = SHA256.HashData(ReadShared(Path));
            return hash.AsSpan().SequenceEqual(_diskHash) ? ExternalChange.None : ExternalChange.Modified;
        }
        catch (IOException)
        {
            // Still being written by the other program: the watcher fires again when it is done.
            return ExternalChange.None;
        }
    }

    /// <summary>Re-reads the file from disk. The undo history is dropped because it no longer matches the text.</summary>
    public void Reload()
    {
        byte[] bytes = ReadShared(Path);
        (string text, FileFormat format) = FileFormat.Decode(bytes);
        Format = format;
        _diskHash = SHA256.HashData(bytes);
        _savedText = text;
        _undo.Clear();
        _redo.Clear();
        if (!string.Equals(text, Text, StringComparison.Ordinal))
        {
            Text = text;
            Version++;
            TextChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void SaveTo(string target)
    {
        byte[] bytes = Format.Encode(Text);
        string folder = System.IO.Path.GetDirectoryName(target) ?? ".";
        Directory.CreateDirectory(folder);
        string temp = System.IO.Path.Combine(folder, "." + System.IO.Path.GetFileName(target) + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp");
        try
        {
            File.WriteAllBytes(temp, bytes);
            if (File.Exists(target))
            {
                File.Replace(temp, target, null, ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(temp, target);
            }
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }

        _diskHash = SHA256.HashData(bytes);
        _savedText = Text;
    }

    private static byte[] ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    /// <summary>Applies non-overlapping edits to <paramref name="text"/>. Returns null when an edit is out of range or they overlap.</summary>
    internal static string? TryApply(string text, IReadOnlyList<TextEdit> edits)
    {
        foreach (TextEdit e in edits)
        {
            if (e.Offset < 0 || e.Length < 0 || (long)e.Offset + e.Length > text.Length)
            {
                return null;
            }
        }

        var sorted = edits.Select((e, i) => (Edit: e, Index: i)).OrderBy(x => x.Edit.Offset).ThenBy(x => x.Index).Select(x => x.Edit).ToList();
        for (int i = 1; i < sorted.Count; i++)
        {
            if (sorted[i - 1].Offset + sorted[i - 1].Length > sorted[i].Offset)
            {
                return null;
            }
        }

        var builder = new System.Text.StringBuilder(text.Length);
        int cursor = 0;
        foreach (TextEdit e in sorted)
        {
            builder.Append(text, cursor, e.Offset - cursor);
            builder.Append(FileFormat.NormalizeToLf(e.Text));
            cursor = e.Offset + e.Length;
        }

        builder.Append(text, cursor, text.Length - cursor);
        return builder.ToString();
    }
}
