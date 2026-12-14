using System.Windows.Input;

namespace Installo.Studio.Shell;

/// <summary>Commands of the Project menu and the toolbar.</summary>
internal static class StudioCommands
{
    /// <summary>Build the MSI.</summary>
    public static readonly RoutedUICommand Build = Make("Build", Key.B, ModifierKeys.Control);

    /// <summary>Test in Windows Sandbox.</summary>
    public static readonly RoutedUICommand Test = Make("Test", Key.T, ModifierKeys.Control | ModifierKeys.Shift);

    /// <summary>Compare two MSI files.</summary>
    public static readonly RoutedUICommand Diff = Make("Diff", Key.D, ModifierKeys.Control | ModifierKeys.Shift);

    /// <summary>Render an installer page.</summary>
    public static readonly RoutedUICommand Preview = Make("Preview", Key.P, ModifierKeys.Control | ModifierKeys.Shift);

    /// <summary>Restart <c>installo serve</c>.</summary>
    public static readonly RoutedUICommand RestartServer = Make("RestartServer", Key.None, ModifierKeys.None);

    /// <summary>Cancel the running operation.</summary>
    public static readonly RoutedUICommand CancelOperation = Make("CancelOperation", Key.Escape, ModifierKeys.None);

    /// <summary>Exit the app.</summary>
    public static readonly RoutedUICommand Exit = Make("Exit", Key.F4, ModifierKeys.Alt);

    private static RoutedUICommand Make(string name, Key key, ModifierKeys modifiers)
    {
        var c = new RoutedUICommand(name, name, typeof(StudioCommands));
        if (key != Key.None)
        {
            c.InputGestures.Add(new KeyGesture(key, modifiers));
        }

        return c;
    }
}
