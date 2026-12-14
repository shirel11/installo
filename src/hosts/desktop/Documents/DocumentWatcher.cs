namespace Installo.Studio.Documents;

/// <summary>
/// Watches the folder of a file and reports, debounced, that something happened to it. The callback runs on a
/// thread pool thread; the owner decides what the change means with <see cref="StudioDocument.DetectExternalChange"/>.
/// </summary>
internal sealed class DocumentWatcher : IDisposable
{
    private readonly FileSystemWatcher _watcher;
    private readonly Timer _timer;
    private readonly Action _onChanged;
    private readonly TimeSpan _debounce;

    /// <summary>Starts watching <paramref name="path"/>.</summary>
    /// <param name="path">Full path of the file.</param>
    /// <param name="onChanged">Called once after a burst of changes settles.</param>
    /// <param name="debounce">Quiet time to wait for; defaults to 300 ms.</param>
    public DocumentWatcher(string path, Action onChanged, TimeSpan? debounce = null)
    {
        _onChanged = onChanged;
        _debounce = debounce ?? TimeSpan.FromMilliseconds(300);
        _timer = new Timer(_ => _onChanged(), null, Timeout.Infinite, Timeout.Infinite);
        string folder = Path.GetDirectoryName(path) ?? ".";
        _watcher = new FileSystemWatcher(folder, Path.GetFileName(path))
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName | NotifyFilters.CreationTime,
        };
        _watcher.Changed += Poke;
        _watcher.Created += Poke;
        _watcher.Deleted += Poke;
        _watcher.Renamed += Poke;
        _watcher.EnableRaisingEvents = true;
    }

    private void Poke(object sender, FileSystemEventArgs e) => _timer.Change(_debounce, Timeout.InfiniteTimeSpan);

    /// <inheritdoc />
    public void Dispose()
    {
        _watcher.EnableRaisingEvents = false;
        _watcher.Dispose();
        _timer.Dispose();
    }
}
