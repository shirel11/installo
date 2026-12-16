using Installo.Studio.Shell;

namespace Installo.Studio.Tests;

public class ExplorerLauncherTests
{
    [Fact]
    public void Select_quotes_only_the_path_so_explorer_selects_the_file_instead_of_opening_Documents()
    {
        // A path with a space passed as one quoted argument ("/select,C:\\a b\\x.msi") makes Explorer open Documents.
        var args = ExplorerLauncher.SelectArguments(@"C:\Open MSI\out\App 1.0.0.msi");
        Assert.Equal("/select,\"C:\\Open MSI\\out\\App 1.0.0.msi\"", args);
        Assert.StartsWith("/select,\"", args);
    }

    [Fact]
    public void Open_folder_quotes_the_folder()
    {
        Assert.Equal("\"C:\\Open MSI\\out\"", ExplorerLauncher.OpenFolderArguments(@"C:\Open MSI\out"));
    }
}
