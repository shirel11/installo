using Installo.Core.Bundle;

namespace Installo.Core.Tests.Bundle;

public class CatalogTests
{
    private static readonly string[] Families =
    [
        "dotnet-runtime-8", "dotnet-runtime-9", "dotnet-runtime-10",
        "dotnet-desktop-8", "dotnet-desktop-9", "dotnet-desktop-10",
        "aspnetcore-8", "aspnetcore-9", "aspnetcore-10",
        "vcredist-2015-2022", "webview2",
    ];

    [Fact]
    public void Catalog_loads_with_all_required_entries()
    {
        var ids = PrerequisiteCatalog.Default.Entries.Select(e => e.Id).ToList();
        foreach (var id in Families)
        {
            Assert.Contains(id, ids);
        }

        Assert.Contains(ids, id => id.StartsWith("windows-app-sdk", StringComparison.Ordinal));
        Assert.Equal(ids.Count, ids.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(PrerequisiteCatalog.Default.AllIds.Count(), PrerequisiteCatalog.Default.AllIds.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void Every_entry_is_complete()
    {
        foreach (var e in PrerequisiteCatalog.Default.Entries)
        {
            Assert.False(string.IsNullOrWhiteSpace(e.DisplayName), e.Id);
            Assert.False(string.IsNullOrWhiteSpace(e.SilentArgs), e.Id);
            Assert.Contains(0L, e.SuccessExitCodes);
            Assert.All(e.RebootExitCodes, c => Assert.Contains(c, e.SuccessExitCodes));
            Assert.NotEmpty(e.Signers);
            Assert.StartsWith("https://", e.Docs, StringComparison.Ordinal);
            Assert.NotEmpty(e.Platforms);
            foreach (var (arch, p) in e.Platforms)
            {
                var where = $"{e.Id}/{arch}";
                Assert.Contains(arch, new[] { "x64", "x86", "arm64" });
                Assert.StartsWith("https://", p.Url, StringComparison.Ordinal);
                Assert.True(Uri.TryCreate(p.Url, UriKind.Absolute, out _), where);
                Assert.True(p.Sha256 is not null || e.Signers.Count > 0, where);
                if (p.Sha256 is not null)
                {
                    Assert.Matches("^[0-9a-f]{64}$", p.Sha256);
                }

                Assert.EndsWith(".exe", p.FileName, StringComparison.OrdinalIgnoreCase);
                Assert.NotEmpty(p.Detection.Rules);
                Assert.Contains(p.Detection.Match, new[] { "all", "any" });
                foreach (var rule in p.Detection.Rules)
                {
                    Assert.Contains(rule.Type, new[] { "registryValue", "dotnetSharedFramework", "appxPackageFamily" });
                    switch (rule.Type)
                    {
                        case "registryValue":
                            Assert.False(string.IsNullOrEmpty(rule.Key), where);
                            Assert.Contains(rule.Hive, new[] { "HKLM", "HKCU" });
                            break;
                        case "dotnetSharedFramework":
                            Assert.False(string.IsNullOrEmpty(rule.Framework), where);
                            Assert.NotNull(rule.Major);
                            break;
                        default:
                            Assert.False(string.IsNullOrEmpty(rule.PackageFamily), where);
                            break;
                    }
                }
            }
        }
    }

    [Fact]
    public void Entries_with_unpinned_downloads_name_the_product_family_setup_exe_must_find_in_the_file()
    {
        foreach (var e in PrerequisiteCatalog.Default.Entries)
        {
            var unpinned = e.Platforms.Values.Any(p => p.Sha256 is null);
            if (unpinned)
            {
                Assert.False(string.IsNullOrWhiteSpace(e.ExpectedProduct), e.Id);
                Assert.NotEmpty(e.Signers);
            }

            if (e.ExpectedProduct is not null)
            {
                // '|' separated alternatives; none empty (an empty one would match any file)
                Assert.All(e.ExpectedProduct.Split('|'), a => Assert.False(string.IsNullOrWhiteSpace(a), e.Id));
            }
        }

        Assert.Contains("Visual C++", PrerequisiteCatalog.Default.Find("vcredist")!.ExpectedProduct!, StringComparison.Ordinal);
        Assert.Contains("WebView2", PrerequisiteCatalog.Default.Find("webview2")!.ExpectedProduct!, StringComparison.Ordinal);
    }

    [Fact]
    public void Dotnet_entries_cover_three_architectures()
    {
        foreach (var id in Families.Where(i => i.StartsWith("dotnet", StringComparison.Ordinal) || i.StartsWith("aspnet", StringComparison.Ordinal)))
        {
            Assert.Equal(["arm64", "x64", "x86"], PrerequisiteCatalog.Default.Find(id)!.Platforms.Keys.Order(StringComparer.Ordinal));
        }
    }

    [Fact]
    public void Find_accepts_aliases_case_insensitively()
    {
        Assert.Equal("vcredist-2015-2022", PrerequisiteCatalog.Default.Find("VCRedist")!.Id);
        Assert.Null(PrerequisiteCatalog.Default.Find("nope"));
    }
}
