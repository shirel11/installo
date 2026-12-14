using Installo.Studio.Hosting;
using Installo.Studio.Theming;

namespace Installo.Studio.Tests;

public class StudioPageTests
{
    private static readonly ThemeMessage Theme = ThemeMapper.Build(ThemeKind.Light, "#0078D4");

    private const string Index = """
        <!doctype html><html><head><meta charset="utf-8">
        <meta http-equiv="Content-Security-Policy" content="default-src *">
        <script type="module" crossorigin src="/assets/app.js"></script>
        <script nonce="old" src="/x.js"></script>
        <style>a{}</style>
        <link rel="stylesheet" href="/assets/app.css"></head><body><div id="root"></div></body></html>
        """;

    [Fact]
    public void Csp_IsStrictAndUsesTheNonce()
    {
        string csp = StudioPage.BuildCsp("N0nce");
        Assert.Contains("default-src 'none'", csp);
        Assert.Contains("script-src 'nonce-N0nce' https://studio.installo", csp);
        Assert.Contains("style-src 'nonce-N0nce' https://studio.installo", csp);
        Assert.DoesNotContain("unsafe-inline", csp);
        Assert.DoesNotContain("unsafe-eval", csp);
        Assert.Contains("frame-ancestors 'none'", csp);
        Assert.Contains("base-uri 'none'", csp);
    }

    [Fact]
    public void Nonce_IsRandomPerCall()
    {
        string a = StudioPage.MakeNonce();
        Assert.NotEqual(a, StudioPage.MakeNonce());
        Assert.True(a.Length >= 40);
    }

    [Fact]
    public void Build_AddsNonceCspMetaAndThemeAndReplacesTheOldCsp()
    {
        string html = StudioPage.Build(Index, "ABC", Theme, "en");
        Assert.DoesNotContain("default-src *", html);
        Assert.Contains("<meta property=\"csp-nonce\" content=\"ABC\">", html);
        Assert.Contains("http-equiv=\"Content-Security-Policy\"", html);
        Assert.Contains("<script nonce=\"ABC\" type=\"module\" crossorigin src=\"/assets/app.js\">", html);
        Assert.DoesNotContain("nonce=\"old\"", html);
        Assert.Contains("<style nonce=\"ABC\">a{}", html);
        Assert.Contains("--installo-accent: #0078D4;", html);
        Assert.True(html.IndexOf("--installo-accent", StringComparison.Ordinal) < html.IndexOf("</head>", StringComparison.Ordinal));
    }

    [Fact]
    public void Build_WithoutIndexGivesAPlaceholderThatSpeaksTheProtocol()
    {
        string html = StudioPage.Build(null, "XYZ", Theme, "en");
        Assert.Contains("not part of this build", html);
        Assert.Contains("installoHost.postMessage({ type: \"ready\" })", html);
        Assert.Contains("<script nonce=\"XYZ\">", html);
        Assert.Contains("dir=\"ltr\"", html);
    }

    [Fact]
    public void Placeholder_IsRightToLeftInHebrew()
    {
        string html = StudioPage.Build(null, "XYZ", Theme, "he");
        Assert.Contains("dir=\"rtl\"", html);
        Assert.Contains("lang=\"he\"", html);
    }

    [Fact]
    public void HostShim_ExposesPostMessageAndForwardsMessages()
    {
        Assert.Contains("window.installoHost", StudioPage.HostShim);
        Assert.Contains("wv.postMessage", StudioPage.HostShim);
        Assert.Contains("new MessageEvent('message'", StudioPage.HostShim);
    }
}

public class BundleFilesTests
{
    [Fact]
    public void IsIndex()
    {
        Assert.True(BundleFiles.IsIndex("/"));
        Assert.True(BundleFiles.IsIndex("/index.html"));
        Assert.True(BundleFiles.IsIndex("/INDEX.HTML"));
        Assert.False(BundleFiles.IsIndex("/assets/index.html"));
    }

    [Fact]
    public void Resolve_FindsFilesInsideTheBundle()
    {
        using var dir = new TempFolder();
        Directory.CreateDirectory(dir.File("assets"));
        File.WriteAllText(dir.File("assets\\app.js"), "x");
        Assert.Equal(dir.File("assets\\app.js"), BundleFiles.Resolve(dir.Path, "/assets/app.js"));
        Assert.Null(BundleFiles.Resolve(dir.Path, "/assets/missing.js"));
    }

    [Theory]
    [InlineData("/../secret.txt")]
    [InlineData("/assets/../../secret.txt")]
    [InlineData("/%2e%2e/secret.txt")]
    [InlineData("/..%5Csecret.txt")]
    [InlineData("/C:/Windows/win.ini")]
    [InlineData("/assets/app.js:stream")]
    [InlineData("/")]
    public void Resolve_RefusesAnythingOutsideTheBundle(string url)
    {
        using var dir = new TempFolder();
        string bundle = dir.File("bundle");
        Directory.CreateDirectory(bundle);
        File.WriteAllText(dir.File("secret.txt"), "s");
        Assert.Null(BundleFiles.Resolve(bundle, url));
    }

    [Theory]
    [InlineData("a.js", "text/javascript; charset=utf-8")]
    [InlineData("a.CSS", "text/css; charset=utf-8")]
    [InlineData("a.woff2", "font/woff2")]
    [InlineData("a.bin", "application/octet-stream")]
    public void ContentType(string file, string expected) => Assert.Equal(expected, BundleFiles.ContentType(file));
}
