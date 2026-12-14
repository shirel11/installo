using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Parsing;

public class IisParsingTests
{
    private const string Code = "8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93";

    // Header is 7 lines, so the first line of the extra text is line 8.
    private static ParseResult Parse(string extra) =>
        ProjectParser.Parse(($"""
            product:
              name: App
              manufacturer: Acme
              version: 1.0.0
              upgradeCode: {Code}
            files:
              - source: bin
            {extra}
            """).ReplaceLineEndings("\n"), Path.Combine(Path.GetTempPath(), "installo-tests", "installo.yaml"));

    private static Diagnostic Single(ParseResult r, string code)
    {
        var matches = r.Diagnostics.Where(d => d.Code == code).ToList();
        Assert.True(matches.Count == 1, $"Expected one {code}, got: {string.Join(" | ", r.Diagnostics)}");
        return matches[0];
    }

    private static void AssertError(string extra, string code, int line) => Assert.Equal(line, Single(Parse(extra), code).Location!.Line);

    [Fact]
    public void Absent_section_is_empty() => Assert.True(Parse("").Project!.Iis.IsEmpty);

    [Fact]
    public void Full_section_parses_with_defaults_and_normalised_values()
    {
        var r = Parse("""
            iis:
              appPools:
                - name: AcmePool
                  idleTimeoutMinutes: 0
                  recycleMinutes: 1740
                  recycleAt: ["03:00", "15:30"]
                - name: Svc
                  identity: ACME\svc
                  password: "[POOL_PASSWORD]"
                  managedRuntime: V4.0
                  pipeline: Classic
                  startMode: alwaysRunning
                  existing: reuse
                - name: Net
                  identity: networkservice
              sites:
                - name: Acme
                  path: "[INSTALLDIR]web"
                  appPool: AcmePool
                  bindings:
                    - { port: 8080 }
                    - { protocol: https, host: acme.example.com, certificate: "[CERT_THUMBPRINT]", requireSni: true }
                    - { protocol: https, port: 8443, ip: "::1", certificate: "0123456789abcdef0123456789abcdef01234567" }
              applications:
                - { site: Default Web Site, path: /acme, physicalPath: web, appPool: AcmePool }
                - { site: Default Web Site, path: /files, physicalPath: ., type: virtualDirectory }
            """);
        Assert.Empty(r.Diagnostics);
        var iis = r.Project!.Iis;
        var pool = iis.AppPools[0];
        Assert.Equal(("none", "integrated", "ApplicationPoolIdentity", "onDemand", "fail"), (pool.ManagedRuntime, pool.Pipeline, pool.Identity, pool.StartMode, pool.Existing));
        Assert.Equal(0, pool.IdleTimeoutMinutes);
        Assert.Equal(1740, pool.RecycleMinutes);
        Assert.Equal(["03:00", "15:30"], pool.RecycleAt);

        var svc = iis.AppPools[1];
        Assert.Equal(@"ACME\svc", svc.Identity);
        Assert.Equal("POOL_PASSWORD", svc.PasswordProperty);
        Assert.Equal(("v4.0", "classic", "alwaysRunning", "reuse"), (svc.ManagedRuntime, svc.Pipeline, svc.StartMode, svc.Existing));
        Assert.Equal("NetworkService", iis.AppPools[2].Identity);

        var site = iis.Sites.Single();
        Assert.Equal("web", site.Path);
        Assert.Equal("8080", site.Bindings[0].Port);
        Assert.Equal("443", site.Bindings[1].Port);
        Assert.Equal("[CERT_THUMBPRINT]", site.Bindings[1].Certificate);
        Assert.True(site.Bindings[1].RequireSni);
        Assert.Equal("::1", site.Bindings[2].Ip);

        Assert.Equal(("application", "web"), (iis.Applications[0].Type, iis.Applications[0].PhysicalPath));
        Assert.Equal(("virtualDirectory", "."), (iis.Applications[1].Type, iis.Applications[1].PhysicalPath));
    }

    [Fact]
    public void Unknown_key_gets_a_suggestion()
    {
        var d = Single(Parse("iis:\n  appPools:\n    - { name: P, managedRuntim: none }"), ParseCodes.UnknownKey);
        Assert.Contains("Did you mean 'managedRuntime'?", d.Message);
        Assert.Equal(10, d.Location!.Line);
        Assert.Contains("Did you mean 'sites'?", Single(Parse("iis:\n  site: []"), ParseCodes.UnknownKey).Message);
    }

    [Fact]
    public void Misspelled_top_level_section_is_suggested() =>
        Assert.Contains("Did you mean 'iis'?", Single(Parse("is:\n  sites: []"), ParseCodes.UnknownKey).Message);

    [Theory]
    [InlineData("{ name: P, managedRuntime: v2.0 }")]
    [InlineData("{ name: P, pipeline: fast }")]
    [InlineData("{ name: P, startMode: sometimes }")]
    [InlineData("{ name: 'bad/name' }")]
    [InlineData("{ name: P, recycleAt: ['25:00'] }")]
    [InlineData("{ name: P, identity: justaname, password: '[X]' }")]
    [InlineData("{ name: P, idleTimeoutMinutes: 999999 }")]
    public void Invalid_pool_values_are_rejected(string pool) =>
        AssertError($"iis:\n  appPools:\n    - {pool}", IisParseCodes.InvalidAppPool, 10);

    [Fact]
    public void Invalid_enum_for_existing_uses_the_shared_enum_diagnostic() =>
        AssertError("iis:\n  appPools:\n    - { name: P, existing: replace }", ParseCodes.InvalidEnum, 10);

    [Theory]
    [InlineData("{ name: P, identity: 'ACME\\svc' }")]
    [InlineData("{ name: P, identity: 'ACME\\svc', password: hunter2 }")]
    [InlineData("{ name: P, identity: LocalService, password: '[X]' }")]
    public void Password_rules(string pool) =>
        AssertError($"iis:\n  appPools:\n    - {pool}", IisParseCodes.InvalidPoolPassword, 10);

    [Fact]
    public void Local_system_pool_is_a_warning_not_an_error()
    {
        var r = Parse("iis:\n  appPools:\n    - { name: P, identity: LocalSystem }");
        Assert.Equal(Severity.Warning, Single(r, IisParseCodes.PoolRunsAsLocalSystem).Severity);
        Assert.NotNull(r.Project);
    }

    [Theory]
    [InlineData("{ name: S, path: web }")]
    [InlineData("{ name: S, path: web, bindings: [] }")]
    public void Site_needs_a_binding(string site) =>
        Assert.Single(Parse($"iis:\n  sites:\n    - {site}").Diagnostics, d => d.Code == IisParseCodes.InvalidBinding);

    [Theory]
    [InlineData("{ protocol: ftp }")]
    [InlineData("{ port: 0 }")]
    [InlineData("{ port: 70000 }")]
    [InlineData("{ port: abc }")]
    [InlineData("{ ip: not-an-ip }")]
    [InlineData("{ host: 'bad host' }")]
    [InlineData("{ protocol: https }")]
    [InlineData("{ protocol: https, certificate: 1234 }")]
    [InlineData("{ certificate: '0123456789abcdef0123456789abcdef01234567' }")]
    [InlineData("{ protocol: https, certificate: '[C]', requireSni: true }")]
    [InlineData("{ requireSni: true }")]
    public void Invalid_bindings_are_rejected(string binding) =>
        Assert.Contains(Parse($"iis:\n  sites:\n    - name: S\n      path: web\n      bindings: [ {binding} ]").Diagnostics, d => d.Code == IisParseCodes.InvalidBinding);

    [Theory]
    [InlineData("C:\\inetpub\\site")]
    [InlineData("..\\\\up")]
    [InlineData("a/../b")]
    [InlineData("\\\\server\\share")]
    public void Physical_paths_must_stay_below_the_install_folder(string path) =>
        AssertError($"iis:\n  sites:\n    - name: S\n      path: '{path}'\n      bindings: [ {{ port: 80 }} ]", IisParseCodes.InvalidSite, 11);

    [Theory]
    [InlineData("acme")]
    [InlineData("/acme/")]
    [InlineData("/a b/../c")]
    public void Application_url_paths_are_checked(string path) =>
        Assert.Contains(Parse($"iis:\n  applications:\n    - {{ site: Default Web Site, path: '{path}', physicalPath: web }}").Diagnostics, d => d.Code == IisParseCodes.InvalidSite);

    [Fact]
    public void Virtual_directory_has_no_pool() =>
        AssertError("iis:\n  applications:\n    - { site: Default Web Site, path: /a, physicalPath: web, type: virtualDirectory, appPool: P }", IisParseCodes.InvalidSite, 10);

    [Fact]
    public void Duplicate_names_are_reported_once_each()
    {
        var r = Parse("iis:\n  appPools:\n    - { name: P }\n    - { name: p }\n  sites:\n    - { name: S, path: w, bindings: [{ port: 80 }] }\n    - { name: S, path: w, bindings: [{ port: 81 }] }");
        Assert.Equal(2, r.Diagnostics.Count(d => d.Code == IisParseCodes.DuplicateIisItem));
    }

    [Fact]
    public void Unknown_feature_is_rejected() =>
        AssertError("iis:\n  appPools:\n    - { name: P, feature: Nope }", ParseCodes.UnknownFeature, 10);
}
