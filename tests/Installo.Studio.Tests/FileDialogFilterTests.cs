using Installo.Studio.Shell;
using Xunit;

namespace Installo.Studio.Tests;

public sealed class FileDialogFilterTests
{
    [Fact]
    public void NoExtensions_OffersAllFiles() => Assert.Null(FileDialogFilter.FromExtensions(null));

    [Fact]
    public void Images_AreOneEntryPlusAllFiles()
    {
        string? filter = FileDialogFilter.FromExtensions(["png", "ico", "jpg", "jpeg", "bmp"]);
        Assert.NotNull(filter);
        string[] parts = filter!.Split('|');
        Assert.Equal(4, parts.Length);
        Assert.Equal("*.png;*.ico;*.jpg;*.jpeg;*.bmp", parts[1]);
        Assert.Equal("*.*", parts[3]);
    }

    [Fact]
    public void UnsafeExtensions_AreDropped() => Assert.Null(FileDialogFilter.FromExtensions(["*.exe", "a|b", ""]));
}
