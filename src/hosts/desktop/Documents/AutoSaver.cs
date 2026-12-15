namespace Installo.Studio.Documents;

/// <summary>What the status bar says about the file.</summary>
internal enum SaveState
{
    /// <summary>The text is on disk.</summary>
    Saved,

    /// <summary>A save is running.</summary>
    Saving,

    /// <summary>The text differs from the disk and is not being saved.</summary>
    Unsaved,
}

/// <summary>
/// Saves the open document shortly after the last change. The timer is injected so tests do not wait. A failed save is
/// reported once and not retried until the next change; a file changed on disk is never overwritten.
/// </summary>
internal sealed class AutoSaver
{
    /// <summary>Wait after the last change before saving.</summary>
    public static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(800);

    private readonly Func<StudioDocument?> _document;
    private readonly Func<bool> _canWrite;
    private readonly Func<TimeSpan, Action, IDisposable> _schedule;
    private readonly Action<StudioDocument> _saved;
    private readonly Action<StudioDocument, Exception> _failed;
    private readonly Action<SaveState> _state;
    private IDisposable? _pending;
    private bool _failedSinceChange;

    /// <summary>
    /// Creates the saver. <paramref name="canWrite"/> is false for a read-only file; <paramref name="schedule"/> runs an
    /// action once after a delay on the UI thread and returns a handle that cancels it.
    /// </summary>
    public AutoSaver(
        Func<StudioDocument?> document,
        Func<bool> canWrite,
        Func<TimeSpan, Action, IDisposable> schedule,
        Action<StudioDocument> saved,
        Action<StudioDocument, Exception> failed,
        Action<SaveState> state)
    {
        _document = document;
        _canWrite = canWrite;
        _schedule = schedule;
        _saved = saved;
        _failed = failed;
        _state = state;
    }

    /// <summary>Automatic saving is on.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Call after the text changed: restarts the delay.</summary>
    public void Changed()
    {
        _pending?.Dispose();
        _pending = null;
        _failedSinceChange = false;
        if (_document() is not { } d || !d.IsDirty)
        {
            _state(SaveState.Saved);
            return;
        }

        _state(SaveState.Unsaved);
        if (Enabled && _canWrite())
        {
            _pending = _schedule(Delay, Flush);
        }
    }

    /// <summary>Saves now when there is something to save (window deactivated, before build, on turning the setting on).</summary>
    public void Flush()
    {
        _pending?.Dispose();
        _pending = null;
        if (_document() is not { } d)
        {
            return;
        }

        if (!d.IsDirty)
        {
            _state(SaveState.Saved);
            return;
        }

        if (!Enabled || !_canWrite() || _failedSinceChange)
        {
            _state(SaveState.Unsaved);
            return;
        }

        _state(SaveState.Saving);
        try
        {
            AutoSaveResult result = d.TryAutoSave();
            if (result == AutoSaveResult.Saved)
            {
                _saved(d);
            }

            _state(d.IsDirty ? SaveState.Unsaved : SaveState.Saved);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _failedSinceChange = true;
            _state(SaveState.Unsaved);
            _failed(d, e);
        }
    }

    /// <summary>Marks the state after a manual save, a reload or opening a document.</summary>
    public void Refresh()
    {
        _pending?.Dispose();
        _pending = null;
        _failedSinceChange = false;
        _state(_document() is { IsDirty: true } ? SaveState.Unsaved : SaveState.Saved);
    }
}
