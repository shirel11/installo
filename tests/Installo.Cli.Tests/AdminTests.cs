using Installo.Core.Patching;

namespace Installo.Cli.Tests;

public sealed class AdminTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-admin-" + Guid.NewGuid().ToString("N"));

    public AdminTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static async Task<(int Code, string Out, string Err)> Run(params string[] args)
    {
        var o = new StringWriter();
        var e = new StringWriter();
        var code = await Program.RunAsync(args, o, e, false, _ => null);
        return (code, o.ToString(), e.ToString());
    }

    /// <summary>Builds the project in a folder of its own with the given version and returns the MSI path.</summary>
    private async Task<string> BuildVersion(string version, params string[] extraFiles)
    {
        var project = Path.Combine(_dir, "proj");
        if (!Directory.Exists(project))
        {
            await Run("init", "--dir", project, "--name", "Admin Demo");
            Directory.CreateDirectory(Path.Combine(project, "bin", "Release", "publish"));
            File.WriteAllText(Path.Combine(project, "bin", "Release", "publish", "App.exe"), "first");
        }

        foreach (var extra in extraFiles)
            File.WriteAllText(Path.Combine(project, "bin", "Release", "publish", extra), "new " + extra);
        var yaml = Path.Combine(project, "installo.yaml");
        File.WriteAllText(yaml, System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(yaml), @"version: \d+\.\d+\.\d+", "version: " + version));
        var msi = Path.Combine(_dir, $"demo-{version}.msi");
        var build = await Run("build", project, "-o", msi, "--no-validate", "--no-outputs", "--no-sign");
        Assert.True(build.Code == 0, build.Out + build.Err);
        return msi;
    }

    [Fact]
    public async Task Transform_creates_an_mst_and_show_lists_the_changed_rows()
    {
        var msi = await BuildVersion("1.0.0");
        var mst = Path.Combine(_dir, "custom.mst");
        var create = await Run("transform", msi, "-o", mst, "--set", "ARPNOREMOVE=1", "--set", "SERVERURL=https://example.test/a=b", "--no-ice");
        Assert.True(create.Code == 0, create.Out + create.Err);
        Assert.True(File.Exists(mst));
        Assert.Contains("INS6103", create.Out);

        var show = await Run("transform", "show", mst, "--msi", msi);
        Assert.Equal(0, show.Code);
        Assert.Contains("ARPNOREMOVE", show.Out);
        Assert.Contains("https://example.test/a=b", show.Out);
        Assert.Contains("change(s).", show.Out);

        var json = await Run("transform", "show", mst, "--msi", msi, "--format", "json");
        Assert.Equal(0, json.Code);
        Assert.StartsWith("[", json.Out.TrimStart());
    }

    [Fact]
    public async Task Transform_rejects_private_property_and_bad_usage()
    {
        var msi = await BuildVersion("1.0.0");
        var bad = await Run("transform", msi, "-o", Path.Combine(_dir, "x.mst"), "--set", "ProductName=Nope", "--no-ice");
        Assert.Equal(1, bad.Code);
        Assert.Contains("INS6101", bad.Out);

        Assert.Equal(1, (await Run("transform", msi)).Code);
        Assert.Equal(1, (await Run("transform", msi, "-o", "x.mst", "--set", "NOEQUALS")).Code);
        Assert.Equal(1, (await Run("transform", msi, "-o", "x.mst", "--set", "A=1", "--applies-to", "bogus")).Code);
    }

    [Fact]
    public async Task Patch_without_alignment_explains_the_product_code_problem()
    {
        var v1 = await BuildVersion("1.0.0");
        var v2 = await BuildVersion("1.0.1", "zz-new.txt");
        var r = await Run("patch", "--baseline", v1, "--target", v2, "-o", Path.Combine(_dir, "u.msp"));
        Assert.Equal(1, r.Code);
        Assert.Contains("INS6201", r.Out);
        Assert.Contains("--align-product-code", r.Out);
        Assert.Equal(1, (await Run("patch", "--baseline", v1)).Code);
    }

    [Fact]
    public async Task Patch_is_created_validated_and_shown()
    {
        if (PatchWizLocator.TryLocate() is null)
            return; // PatchWiz.dll ships with the Windows SDK; nothing to test without it.

        var v1 = await BuildVersion("1.0.0");
        var v2 = await BuildVersion("1.0.1", "zz-new.txt");
        var msp = Path.Combine(_dir, "update.msp");
        var r = await Run("patch", "--baseline", v1, "--target", v2, "-o", msp, "--align-product-code");
        Assert.True(r.Code == 0, r.Out + r.Err);
        Assert.True(File.Exists(msp));

        var show = await Run("patch", "show", msp);
        Assert.Equal(0, show.Code);
        Assert.Contains("Classification: Update", show.Out);
        Assert.Contains("Targets (ProductCode):", show.Out);
        Assert.Contains("sequence 1.0.1.0", show.Out);
    }
}
