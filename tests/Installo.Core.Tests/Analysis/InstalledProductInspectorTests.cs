using Installo.Core.Analysis;

namespace Installo.Core.Tests.Analysis;

public sealed class InstalledProductInspectorTests
{
    [Fact]
    public void Unknown_product_code_is_reported_as_not_installed()
    {
        var r = InstalledProductInspector.Inspect("{00000000-1111-2222-3333-444444444444}");
        Assert.False(r.Found);
        Assert.False(r.Healthy);
        Assert.Equal("NOT INSTALLED", r.State);
        Assert.Contains(r.Diagnostics, d => d.Code == "INS8101");
    }

    [Fact]
    public void Unknown_name_is_reported_as_not_installed()
    {
        var r = InstalledProductInspector.Inspect("No Such Product " + Guid.NewGuid().ToString("N"));
        Assert.False(r.Found);
        Assert.Contains(r.Diagnostics, d => d.Code == "INS8101");
    }

    [Fact]
    public void Installed_product_can_be_inspected_read_only()
    {
        var codes = InstalledProductInspector.ListInstalledProductCodes();
        if (codes.Count == 0)
            return; // No MSI products on this machine: nothing to inspect.

        var r = InstalledProductInspector.Inspect(codes[0]);
        Assert.True(r.Found);
        Assert.Equal(codes[0], r.ProductCode, ignoreCase: true);
        Assert.NotNull(r.State);
        Assert.NotEqual(ProductInstallContext.Unknown, r.Context);
    }
}
