using System.Text.Json;
using System.Text.RegularExpressions;
using Installo.Server.Operations;

namespace Installo.Server.Tests;

/// <summary><c>installo/references</c>: the catalog of everything a field can refer to.</summary>
public sealed class ReferencesTests
{
    private const string Yaml = """
        variables:
          env: dev
        profiles:
          prod:
            server: example.com
        assets:
          logo: assets/logo.png
          terms:
            path: assets/license.txt
            description: The license
          appicon: assets/app.ico
          data: assets/data.bin
        texts:
          greeting: { en: Welcome, he: Shalom }
          brand: Acme
        product:
          name: App
          manufacturer: Acme
          version: 1.0.0
          upgradeCode: 8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93
        ui:
          languages: [he, en]
        features:
          - id: Core
            title: Core files
            features:
              - id: Tools
                title: Tools
        services:
          - name: AcmeSvc
            executable: svc.exe
            account: NetworkService
        requirements:
          installed:
            - name: .NET 8
              registry: HKLM\Software\Dotnet
        pages:
          - id: database
            title: Database
            blocks:
              - columns:
                  - - field: { id: DB_SERVER, label: Server, default: localhost }
                  - - field: { id: DB_PORT, label: Port, type: port }
              - group: Sign in
                blocks:
                  - field: { id: DB_USER, label: User }
          - id: simple
            title: Simple
            fields:
              - { id: OPT_NAME, label: Name }
        """;

    private static ReferenceGroup Group(ReferenceCatalogResult result, string id) => result.Groups.Single(g => g.Id == id);

    [Fact]
    public void Catalog_lists_every_kind_of_reference_with_the_text_to_insert()
    {
        var r = ReferenceCatalog.Build(Yaml.ReplaceLineEndings("\n"));

        var variables = Group(r, "variables").Items;
        Assert.Contains(variables, i => i.Name == "env" && i.Insert == "${env}" && i.Value == "dev");
        Assert.Contains(variables, i => i.Name == "server" && i.Insert == "${server}");
        Assert.Contains(variables, i => i.Insert == "${git.tag}");

        var assets = Group(r, "assets").Items;
        Assert.Equal("image", assets.Single(i => i.Name == "logo").Type);
        Assert.Equal("${asset:logo}", assets.Single(i => i.Name == "logo").Insert);
        Assert.Equal("text", assets.Single(i => i.Name == "terms").Type);
        Assert.Equal("The license", assets.Single(i => i.Name == "terms").Description);
        Assert.Equal("icon", assets.Single(i => i.Name == "appicon").Type);
        Assert.Equal("other", assets.Single(i => i.Name == "data").Type);

        var texts = Group(r, "texts").Items;
        Assert.Equal("${text:greeting}", texts.Single(i => i.Name == "greeting").Insert);
        Assert.Equal("Shalom", texts.Single(i => i.Name == "greeting").Value); // he is the default language
        Assert.Equal("Acme", texts.Single(i => i.Name == "brand").Value);

        var builtin = Group(r, "builtin").Items;
        foreach (var name in new[] { "INSTALLDIR", "ProductName", "ProductVersion", "Manufacturer", "ProgramFiles64Folder", "CommonAppDataFolder", "LocalAppDataFolder", "AppDataFolder", "WindowsFolder", "TempFolder" })
        {
            Assert.Contains(builtin, i => i.Name == name && i.Insert == $"[{name}]" && i.Description.Length > 0);
        }

        var fields = Group(r, "fields").Items;
        Assert.Equal(["DB_SERVER", "DB_PORT", "DB_USER", "OPT_NAME"], fields.Select(i => i.Name).ToArray());
        var server = fields[0];
        Assert.Equal("[DB_SERVER]", server.Insert);
        Assert.Equal("property", server.Type);
        Assert.Equal("database", server.Page);
        Assert.Equal("Server", server.Label);
        Assert.Equal("localhost", server.Value);

        Assert.Equal("[INSTALLO_REQ1]", Group(r, "searches").Items.Single().Insert);
        Assert.Equal(["Core", "Tools"], Group(r, "features").Items.Select(i => i.Name).ToArray());
        var service = Group(r, "services").Items.Single();
        Assert.Equal("AcmeSvc", service.Insert);
        Assert.Equal("NetworkService", service.Value);

        var accounts = Group(r, "accounts").Items.Select(i => i.Insert).ToList();
        foreach (var name in new[] { "Users", "Administrators", "Everyone", "SYSTEM", "Local Service", "Network Service", "Authenticated Users", @"NT SERVICE\AcmeSvc" })
        {
            Assert.Contains(name, accounts);
        }

        Assert.All(r.Groups.SelectMany(g => g.Items), i => Assert.False(string.IsNullOrEmpty(i.Insert)));
    }

    [Fact]
    public void Catalog_survives_broken_or_empty_yaml()
    {
        foreach (var text in new[] { "", "{{{ not yaml", "texts: [1, 2]\nassets: 5\npages: x" })
        {
            var r = ReferenceCatalog.Build(text);
            Assert.NotEmpty(Group(r, "builtin").Items);
            Assert.NotEmpty(Group(r, "accounts").Items);
            Assert.Empty(Group(r, "fields").Items);
        }
    }

    [Fact]
    public void Property_name_rule_is_the_strict_field_id_rule()
    {
        var rule = new Regex(ReferenceCatalog.Build("").Rules.PropertyName);
        foreach (var good in new[] { "DB_SERVER", "_X", "A", "PORT2", new string('A', 40) })
        {
            Assert.Matches(rule, good);
        }

        foreach (var bad in new[] { "db_server", "2PORT", "DB-SERVER", "DB SERVER", "", "INSTALLO_PORT", new string('A', 41) })
        {
            Assert.DoesNotMatch(rule, bad);
        }
    }

    [Fact]
    public async Task Rpc_returns_the_catalog_for_text_and_for_an_open_document()
    {
        await using var client = new TestClient();
        await client.InitializeAsync();

        var result = TestClient.Result(await client.RequestAsync("installo/references", $$"""{"text":{{JsonSerializer.Serialize(Yaml)}}}"""));
        var groups = result.GetProperty("groups").EnumerateArray().Select(g => g.GetProperty("id").GetString()!).ToArray();
        Assert.Equal(["variables", "assets", "texts", "builtin", "fields", "searches", "features", "services", "accounts"], groups);
        var logo = result.GetProperty("groups")[1].GetProperty("items").EnumerateArray().Single(i => i.GetProperty("name").GetString() == "logo");
        Assert.Equal("${asset:logo}", logo.GetProperty("insert").GetString());
        Assert.Equal("asset", logo.GetProperty("kind").GetString());
        Assert.Equal("image", logo.GetProperty("type").GetString());
        Assert.Equal("assets/logo.png", logo.GetProperty("value").GetString());
        Assert.Equal(@"^(?!INSTALLO_)[A-Z_][A-Z0-9_]{0,39}$", result.GetProperty("rules").GetProperty("propertyName").GetString());

        var none = await client.RequestAsync("installo/references", "{}");
        Assert.Equal(-32602, none.GetProperty("error").GetProperty("code").GetInt32());
    }
}
