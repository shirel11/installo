using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Installo.Studio.Documents;
using Installo.Studio.Server;
using Installo.Studio.Shell;
using Installo.Studio.Theming;
using Microsoft.Win32;

namespace Installo.Studio;

/// <summary>
/// The main window: chrome (menu, toolbar, status bar), the document lifecycle and the start screen. The WebView2
/// side is in <c>MainWindow.WebView.cs</c> and the server operations in <c>MainWindow.Operations.cs</c>.
/// </summary>
public partial class MainWindow : Window
{
    private readonly RecentFiles _recent = new(RecentFiles.DefaultFile);
    private readonly StudioSettings _settings = new(StudioSettings.DefaultFile);
    private readonly AutoSaver _autoSaver;
    private readonly StudioServer _server;
    private StudioDocument? _doc;
    private DocumentWatcher? _watcher;
    private bool _prompting;
    private bool _readOnly;
    private ThemeMessage _theme = SystemTheme.Read();
    private MenuItem? _recentMenu;
    private readonly string? _initialFile;

    /// <summary>Creates the window. <paramref name="initialFile"/> is opened once the window is loaded.</summary>
    public MainWindow(string? initialFile)
    {
        _initialFile = initialFile;
        InitializeComponent();
        FlowDirection = Loc.IsHebrew ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        _autoSaver = new AutoSaver(() => _doc, () => !_readOnly, ScheduleOnUi, OnAutoSaved, OnAutoSaveFailed, ShowSaveState) { Enabled = _settings.AutoSave };
        _server = new StudioServer(ServerLocator.ResolveDefault, () => Dispatcher.Invoke(CurrentInfo));
        _server.StateChanged += (state, detail) => Dispatcher.InvokeAsync(() => OnServerState(state, detail));
        _server.Notification += (method, p) => Dispatcher.InvokeAsync(() => OnServerNotification(method, p));
        BuildChrome();
        Start.NewRequested += () => _ = NewProjectAsync();
        Start.OpenRequested += () => _ = OpenDialogAsync();
        Start.RecentRequested += p => _ = OpenPathAsync(p);
        Start.SetRecent(_recent.Items);
        StatusText.Text = Loc.T("ready");
        UpdateTitle();
        ApplyThemeToWebBackground();
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        Loaded += async (_, _) => await OnLoadedAsync();
    }

    /// <summary>Brings the window to the front (used when a second instance forwards its arguments).</summary>
    internal void BringToFront()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        Topmost = true;
        Topmost = false;
        Focus();
    }

    /// <summary>Opens a file requested by another instance or by a drop.</summary>
    internal void OpenFromExternal(string path)
    {
        BringToFront();
        _ = OpenPathAsync(path);
    }

    /// <inheritdoc />
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyChrome();
    }

    /// <inheritdoc />
    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        _autoSaver.Flush();
    }

    /// <inheritdoc />
    protected override void OnClosing(CancelEventArgs e)
    {
        if (!ConfirmClose())
        {
            e.Cancel = true;
            return;
        }

        base.OnClosing(e);
    }

    /// <inheritdoc />
    protected override void OnClosed(EventArgs e)
    {
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _watcher?.Dispose();
        _operation?.Cancel();
        _server.Dispose();
        Web.Dispose();
        base.OnClosed(e);
    }

    /// <inheritdoc />
    protected override void OnDragOver(DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    /// <inheritdoc />
    protected override void OnDrop(DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.FirstOrDefault(IsProjectFile) is { } file)
        {
            _ = OpenPathAsync(file);
        }

        e.Handled = true;
    }

    /// <summary>True for <c>.yaml</c> and <c>.yml</c> files.</summary>
    internal static bool IsProjectFile(string path) =>
        path.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".yml", StringComparison.OrdinalIgnoreCase);

    // ----- chrome ------------------------------------------------------------------------------------------------

    private void ApplyChrome()
    {
        nint hwnd = new WindowInteropHelper(this).Handle;
        NativeMethods.ApplyWindowChrome(hwnd, _theme.Kind == ThemeKind.Dark);
    }

    private void OnToolBarLoaded(object sender, RoutedEventArgs e)
    {
        // Hide the overflow button: the toolbar is short enough for the minimum window width.
        if (Tools.Template.FindName("OverflowGrid", Tools) is FrameworkElement overflow)
        {
            overflow.Visibility = Visibility.Collapsed;
        }
    }

    private void BuildChrome()
    {
        void Bind(ICommand command, Action run, Func<bool>? can = null) =>
            CommandBindings.Add(new CommandBinding(command, (_, _) => run(), (_, e) => e.CanExecute = can?.Invoke() ?? true));

        bool HasDoc() => _doc is not null;
        bool Idle() => _doc is not null && _operation is null;
        Bind(ApplicationCommands.New, () => _ = NewProjectAsync());
        Bind(ApplicationCommands.Open, () => _ = OpenDialogAsync());
        Bind(ApplicationCommands.Save, () => SaveCurrent(), HasDoc);
        Bind(ApplicationCommands.SaveAs, () => SaveAsCurrent(), HasDoc);
        Bind(ApplicationCommands.Close, () => CloseDocument(), HasDoc);
        Bind(ApplicationCommands.Undo, UndoRedo(undo: true), () => _doc?.CanUndo == true);
        Bind(ApplicationCommands.Redo, UndoRedo(undo: false), () => _doc?.CanRedo == true);
        Bind(StudioCommands.Build, () => _ = BuildAsync(), Idle);
        Bind(StudioCommands.Test, () => _ = TestAsync(), Idle);
        Bind(StudioCommands.Diff, () => _ = DiffAsync(), () => _operation is null);
        Bind(StudioCommands.Preview, () => _ = PreviewAsync(), () => _operation is null);
        Bind(StudioCommands.RestartServer, () => _ = _server.RestartAsync());
        Bind(StudioCommands.CancelOperation, () => _operation?.Cancel(), () => _operation is not null);
        Bind(StudioCommands.Exit, Close);
        InputBindings.Add(new KeyBinding(ApplicationCommands.Close, Key.W, ModifierKeys.Control));
        InputBindings.Add(new KeyBinding(ApplicationCommands.SaveAs, Key.S, ModifierKeys.Control | ModifierKeys.Shift));

        MenuItem Item(string key, ICommand command) => new() { Header = Loc.T(key), Command = command, CommandTarget = this };
        MenuItem AutoSaveItem()
        {
            var item = new MenuItem { Header = Loc.T("autoSave"), IsCheckable = true, IsChecked = _settings.AutoSave };
            item.Click += (_, _) =>
            {
                _settings.SetAutoSave(item.IsChecked);
                _autoSaver.Enabled = item.IsChecked;
                _autoSaver.Flush();
            };
            return item;
        }

        _recentMenu = new MenuItem { Header = Loc.T("openRecent") };
        _recentMenu.SubmenuOpened += (_, _) => FillRecentMenu();
        _recentMenu.Items.Add(new MenuItem()); // placeholder so the submenu opens
        MainMenu.Items.Add(new MenuItem
        {
            Header = Loc.T("file"),
            Items =
            {
                Item("new", ApplicationCommands.New),
                Item("open", ApplicationCommands.Open),
                _recentMenu,
                new Separator(),
                Item("save", ApplicationCommands.Save),
                Item("saveAs", ApplicationCommands.SaveAs),
                Item("close", ApplicationCommands.Close),
                new Separator(),
                AutoSaveItem(),
                new Separator(),
                Item("exit", StudioCommands.Exit),
            },
        });
        MainMenu.Items.Add(new MenuItem { Header = Loc.T("edit"), Items = { Item("undo", ApplicationCommands.Undo), Item("redo", ApplicationCommands.Redo) } });
        MainMenu.Items.Add(new MenuItem
        {
            Header = Loc.T("project"),
            Items =
            {
                Item("build", StudioCommands.Build),
                Item("test", StudioCommands.Test),
                Item("diff", StudioCommands.Diff),
                Item("preview", StudioCommands.Preview),
                new Separator(),
                Item("restartServer", StudioCommands.RestartServer),
            },
        });

        Button Tool(string key, ICommand command) => new() { Content = Loc.T(key).Replace("_", string.Empty).Replace("...", string.Empty), Command = command, CommandTarget = this, Padding = new Thickness(8, 2, 8, 2) };
        Tools.Items.Add(Tool("new", ApplicationCommands.New));
        Tools.Items.Add(Tool("open", ApplicationCommands.Open));
        Tools.Items.Add(Tool("save", ApplicationCommands.Save));
        Tools.Items.Add(new Separator());
        Tools.Items.Add(Tool("build", StudioCommands.Build));
        Tools.Items.Add(Tool("test", StudioCommands.Test));
        Tools.Items.Add(Tool("diff", StudioCommands.Diff));
        Tools.Items.Add(Tool("preview", StudioCommands.Preview));
        Tools.Items.Add(new Separator());
        Tools.Items.Add(CancelButton = Tool("cancel", StudioCommands.CancelOperation));
        CancelButton.Visibility = Visibility.Collapsed;
        RevealButton.Content = Loc.T("revealMsi");
    }

    private Button CancelButton { get; set; } = null!;

    private Action UndoRedo(bool undo) => () =>
    {
        if (_doc is { } d)
        {
            _ = undo ? d.Undo() : d.Redo();
        }
    };

    private void FillRecentMenu()
    {
        if (_recentMenu is null)
        {
            return;
        }

        _recentMenu.Items.Clear();
        foreach (string path in _recent.Items)
        {
            var item = new MenuItem { Header = path.Replace("_", "__"), ToolTip = path };
            string captured = path;
            item.Click += (_, _) => _ = OpenPathAsync(captured);
            _recentMenu.Items.Add(item);
        }

        if (_recent.Items.Count == 0)
        {
            _recentMenu.Items.Add(new MenuItem { Header = Loc.T("noRecent"), IsEnabled = false });
        }
        else
        {
            _recentMenu.Items.Add(new Separator());
            var clear = new MenuItem { Header = Loc.T("clearRecent") };
            clear.Click += (_, _) =>
            {
                _recent.Clear();
                Start.SetRecent(_recent.Items);
            };
            _recentMenu.Items.Add(clear);
        }
    }

    private void UpdateTitle()
    {
        Title = _doc is null ? Loc.T("app") : $"{_doc.FileName}{(_doc.IsDirty ? "*" : string.Empty)} - {Loc.T("app")}";
        CommandManager.InvalidateRequerySuggested();
    }

    private void SetStatus(string text) => StatusText.Text = text;

    private void ShowSaveState(SaveState state) =>
        SaveStateText.Text = _doc is null ? string.Empty : Loc.T(state switch { SaveState.Saving => "stateSaving", SaveState.Unsaved => "stateUnsaved", _ => "stateSaved" });

    private static IDisposable ScheduleOnUi(TimeSpan delay, Action action)
    {
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = delay };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            action();
        };
        timer.Start();
        return new TimerHandle(timer);
    }

    private sealed class TimerHandle(System.Windows.Threading.DispatcherTimer timer) : IDisposable
    {
        public void Dispose() => timer.Stop();
    }

    private void OnAutoSaved(StudioDocument d)
    {
        _ = _server.DidSaveAsync(new OpenDocumentInfo(d.Uri, d.Text, d.Version));
        UpdateTitle();
    }

    private void OnAutoSaveFailed(StudioDocument d, Exception e) =>
        MessageBox.Show(this, Loc.T("saveFailed", d.FileName) + "\n" + e.Message, Loc.T("app"), MessageBoxButton.OK, MessageBoxImage.Error);

    // ----- documents ---------------------------------------------------------------------------------------------

    private async Task OnLoadedAsync()
    {
        Start.SetRecent(_recent.Items);
        _ = _server.EnsureStartedAsync();
        Task web = InitWebViewAsync();
        if (_initialFile is not null)
        {
            await OpenPathAsync(_initialFile);
        }

        await web;
    }

    private OpenDocumentInfo? CurrentInfo() => _doc is { } d ? new OpenDocumentInfo(d.Uri, d.Text, d.Version) : null;

    /// <summary>Asks about unsaved changes. Returns false when the user cancelled (or a save failed).</summary>
    private bool ConfirmClose()
    {
        _autoSaver.Flush();
        if (_doc is not { IsDirty: true } d)
        {
            return true;
        }

        MessageBoxResult r = MessageBox.Show(this, Loc.T("unsavedText", d.FileName), Loc.T("unsavedTitle"), MessageBoxButton.YesNoCancel, MessageBoxImage.Warning);
        return r switch
        {
            MessageBoxResult.Yes => SaveCurrent(),
            MessageBoxResult.No => true,
            _ => false,
        };
    }

    private async Task OpenDialogAsync()
    {
        if (!ConfirmClose())
        {
            return;
        }

        var dialog = new OpenFileDialog { Filter = Loc.T("yamlFilter"), CheckFileExists = true, InitialDirectory = _doc?.Folder ?? string.Empty };
        if (dialog.ShowDialog(this) == true)
        {
            await OpenPathCoreAsync(dialog.FileName);
        }
    }

    private async Task OpenPathAsync(string path)
    {
        if (_doc is not null && string.Equals(_doc.Path, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (ConfirmClose())
        {
            await OpenPathCoreAsync(path);
        }
    }

    private Task OpenPathCoreAsync(string path)
    {
        try
        {
            AttachDocument(StudioDocument.Open(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            MessageBox.Show(this, Loc.T("openFailed", path) + "\n" + e.Message, Loc.T("app"), MessageBoxButton.OK, MessageBoxImage.Error);
            _recent.Remove(path);
            Start.SetRecent(_recent.Items);
        }

        return Task.CompletedTask;
    }

    private async Task NewProjectAsync()
    {
        if (!ConfirmClose())
        {
            return;
        }

        var save = new SaveFileDialog { Filter = Loc.T("yamlFilter"), FileName = "installo.yaml", DefaultExt = ".yaml", OverwritePrompt = true };
        if (save.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            // The file starts without a project, so the web UI opens its setup wizard (import a .sln/.csproj or pick a template).
            AttachDocument(StudioDocument.Create(save.FileName, ProjectTemplate.Empty));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, Loc.T("saveFailed", save.FileName) + "\n" + e.Message, Loc.T("app"), MessageBoxButton.OK, MessageBoxImage.Error);
        }

        await Task.CompletedTask;
    }

    private void AttachDocument(StudioDocument doc)
    {
        DetachDocument();
        _doc = doc;
        _readOnly = new FileInfo(doc.Path).IsReadOnly;
        doc.TextChanged += OnDocumentTextChanged;
        _watcher = new DocumentWatcher(doc.Path, () => Dispatcher.InvokeAsync(OnDiskChanged));
        _recent.Add(doc.Path);
        Start.SetRecent(_recent.Items);
        Start.Visibility = Visibility.Collapsed;
        if (ErrorPanel.Visibility != Visibility.Visible)
        {
            Web.Visibility = Visibility.Visible;
        }

        UpdateTitle();
        _autoSaver.Refresh();
        SetStatus(Loc.T("ready"));
        _ = OpenInServerAsync(doc);
        OnDocumentAttachedToWeb();
        Web.Focus();
    }

    private async Task OpenInServerAsync(StudioDocument doc)
    {
        if (await _server.EnsureStartedAsync() && ReferenceEquals(_doc, doc))
        {
            await _server.DidOpenAsync(new OpenDocumentInfo(doc.Uri, doc.Text, doc.Version));
        }
    }

    private void DetachDocument()
    {
        if (_doc is null)
        {
            return;
        }

        _doc.TextChanged -= OnDocumentTextChanged;
        _watcher?.Dispose();
        _watcher = null;
        _ = _server.DidCloseAsync(_doc.Uri);
        _diagnostics.Clear();
        _doc = null;
        _autoSaver.Refresh();
    }

    private void CloseDocument()
    {
        if (!ConfirmClose())
        {
            return;
        }

        DetachDocument();
        Web.Visibility = Visibility.Collapsed;
        Start.Visibility = Visibility.Visible;
        Start.SetRecent(_recent.Items);
        UpdateTitle();
    }

    private void OnDocumentTextChanged(object? sender, EventArgs e)
    {
        if (_doc is not { } d)
        {
            return;
        }

        PostToWeb(Protocol.HostMessages.TextChanged(d.Text, d.Version));
        _ = _server.DidChangeAsync(new OpenDocumentInfo(d.Uri, d.Text, d.Version));
        UpdateTitle();
        _autoSaver.Changed();
    }

    private bool SaveCurrent()
    {
        if (_doc is not { } d)
        {
            return true;
        }

        try
        {
            d.Save();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, Loc.T("saveFailed", d.FileName) + "\n" + e.Message, Loc.T("app"), MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }

        _ = _server.DidSaveAsync(new OpenDocumentInfo(d.Uri, d.Text, d.Version));
        UpdateTitle();
        _autoSaver.Refresh();
        return true;
    }

    private void SaveAsCurrent()
    {
        if (_doc is not { } d)
        {
            return;
        }

        var dialog = new SaveFileDialog { Filter = Loc.T("yamlFilter"), FileName = d.FileName, InitialDirectory = d.Folder, DefaultExt = ".yaml", OverwritePrompt = true };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        string oldUri = d.Uri;
        try
        {
            d.SaveAs(dialog.FileName);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, Loc.T("saveFailed", dialog.FileName) + "\n" + e.Message, Loc.T("app"), MessageBoxButton.OK, MessageBoxImage.Error);
            return;
        }

        _watcher?.Dispose();
        _watcher = new DocumentWatcher(d.Path, () => Dispatcher.InvokeAsync(OnDiskChanged));
        _ = _server.DidCloseAsync(oldUri);
        _ = _server.DidOpenAsync(new OpenDocumentInfo(d.Uri, d.Text, d.Version));
        _recent.Add(d.Path);
        UpdateTitle();
        _autoSaver.Refresh();
    }

    // ----- external changes --------------------------------------------------------------------------------------

    private void OnDiskChanged()
    {
        if (_doc is not { } d || _prompting)
        {
            return;
        }

        switch (d.DetectExternalChange())
        {
            case ExternalChange.Modified when !d.IsDirty:
                d.Reload();
                SetStatus(Loc.T("reloadedStatus", d.FileName));
                break;
            case ExternalChange.Modified:
                _prompting = true;
                try
                {
                    if (MessageBox.Show(this, Loc.T("reloadText", d.FileName), Loc.T("reloadTitle"), MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes
                        && ReferenceEquals(_doc, d))
                    {
                        d.Reload();
                        SetStatus(Loc.T("reloadedStatus", d.FileName));
                    }
                }
                finally
                {
                    _prompting = false;
                }

                break;
            case ExternalChange.Deleted:
                SetStatus(Loc.T("deletedStatus", d.FileName));
                break;
        }

        UpdateTitle();
        _autoSaver.Refresh();
    }

    // ----- theme -------------------------------------------------------------------------------------------------

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle or UserPreferenceCategory.Accessibility)
        {
            Dispatcher.InvokeAsync(RefreshTheme);
        }
    }

    private void RefreshTheme()
    {
        ThemeMessage next = SystemTheme.Read();
        if (next.Kind == _theme.Kind && next.ToCss() == _theme.ToCss())
        {
            return;
        }

        _theme = next;
        ApplyChrome();
        ApplyThemeToWebBackground();
        PostToWeb(Protocol.HostMessages.Theme(next));
    }

}
