using System.Windows;
using Installo.Studio.Shell;

namespace Installo.Studio;

/// <summary>Application entry: single instance with file forwarding, then the main window.</summary>
public partial class App : Application
{
    private SingleInstance? _single;
    private MainWindow? _window;

    /// <inheritdoc />
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var startup = StartupArguments.Parse(e.Args, Environment.CurrentDirectory);
        _single = new SingleInstance(SingleInstance.DefaultName);
        if (!_single.TryBecomePrimary())
        {
            NativeMethods.AllowSetForegroundWindow(NativeMethods.AsfwAny);
            _single.Forward(startup, TimeSpan.FromSeconds(3));
            Shutdown(0);
            return;
        }

        _single.ArgumentsReceived += args => Dispatcher.InvokeAsync(() =>
        {
            if (args.FileToOpen is { } file)
            {
                _window?.OpenFromExternal(file);
            }
            else
            {
                _window?.BringToFront();
            }
        });
        _window = new MainWindow(startup.FileToOpen);
        MainWindow = _window;
        _window.Show();
    }

    /// <inheritdoc />
    protected override void OnExit(ExitEventArgs e)
    {
        _single?.Dispose();
        base.OnExit(e);
    }
}
