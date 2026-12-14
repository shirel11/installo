using Installo.Core.Build.CustomActions;

namespace Installo.Core.Tests.Build.CustomActions;

/// <summary>Security rules of the data channel to the elevated custom actions and of the native table texts.</summary>
public sealed class NativeSecurityTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-nsec-" + Guid.NewGuid().ToString("N"));
    private readonly FileInfo _dll;

    public NativeSecurityTests()
    {
        Directory.CreateDirectory(_dir);
        _dll = new FileInfo(Path.Combine(_dir, NativeCustomActions.DllFileName));
        File.WriteAllBytes(_dll.FullName, [0x4D, 0x5A]);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    // ---------------------------------------------------------------- CustomActionData (C1)

    [Theory]
    [InlineData('\u001F')]
    [InlineData('\u001E')]
    [InlineData('\u0001')]
    [InlineData('\u0000')]
    [InlineData('\u001B')]
    public void Encode_RejectsControlCharactersInValues(char bad)
    {
        var record = new Dictionary<string, string> { ["Value"] = "a" + bad + "b" };

        var ex = Assert.Throws<ArgumentException>(() => CustomActionData.Encode([record]));

        Assert.Contains("control character", ex.Message);
    }

    [Fact]
    public void Encode_RejectsAValueThatTriesToInjectAKey()
    {
        var injected = "x" + CustomActionData.FieldSeparator + @"Token=..\..\Users\me\p" + CustomActionData.FieldSeparator + @"File=C:\Windows\System32\evil.dll";

        Assert.Throws<ArgumentException>(() => CustomActionData.Encode([new Dictionary<string, string> { ["Value"] = injected }]));
    }

    [Fact]
    public void Encode_AllowsTabCarriageReturnAndLineFeed()
    {
        var record = new Dictionary<string, string> { ["Value"] = "a\tb\r\nc" };

        Assert.Equal(record, Assert.Single(CustomActionData.Decode(CustomActionData.Encode([record]))));
    }

    [Fact]
    public void Decode_FailsOnARepeatedKey()
    {
        var data = "Token=A" + CustomActionData.FieldSeparator + "Token=B";

        var ex = Assert.Throws<FormatException>(() => CustomActionData.Decode(data));

        Assert.Contains("Token", ex.Message);
    }

    [Fact]
    public void Decode_AllowsTheSameKeyInDifferentRecords()
    {
        var data = "Op=install" + CustomActionData.RecordSeparator + "Op=remove";

        Assert.Equal(2, CustomActionData.Decode(data).Count);
    }

    // ---------------------------------------------------------------- Native text validation (H2 b, C1)

    [Fact]
    public void Validate_AcceptsXPathAndPointerWithBrackets()
    {
        var specs = new NativeCustomActionSpecs
        {
            XmlEdits = [new("X", "C", "[#Cfg]", "//add[@key='Port']/@value", "[PORT]")],
            JsonEdits = [new("J", "C", "[#Js]", "/Servers/0/Url", "{\"a\":[1,2]}", JsonValueType.Json)],
        };

        Assert.Empty(NativeCustomActions.Validate(specs));
        Assert.Equal("//add[@key='Port']/@value", Assert.Single(NativeCustomActions.Build(specs, _dll).Find("InstalloXmlEdit")!.Rows)[3]);
    }

    [Theory]
    [InlineData("xpath", "//add[@key='[HTTP_PORT]']/@value")]
    [InlineData("pointer", "/Kestrel/[HTTP_PORT]")]
    [InlineData("name", "Acme [HTTP_PORT]")]
    [InlineData("sddl", "D:(A;;GX;;;[ACCOUNT])")]
    [InlineData("task", "<Task><Actions><Exec><Command>[INSTALLDIR]a.exe</Command></Exec></Actions></Task>")]
    [InlineData("namespaces", "a=[URI]")]
    [InlineData("file", "[INSTALLDIR]app.json")]
    [InlineData("program", "[#A][B]")]
    public void Validate_RejectsReferencesInColumnsThatAreNeverExpanded(string column, string text)
    {
        var specs = column switch
        {
            "xpath" => new NativeCustomActionSpecs { XmlEdits = [new("X", "C", "[#F]", text, "v")] },
            "pointer" => new NativeCustomActionSpecs { JsonEdits = [new("J", "C", "[#F]", text, "v")] },
            "name" => new NativeCustomActionSpecs { FirewallRules = [new("F", "C", text, Port: "80")] },
            "sddl" => new NativeCustomActionSpecs { UrlAcls = [new("U", "C", "http://+:80/", Sddl: text)] },
            "task" => new NativeCustomActionSpecs { ScheduledTasks = [new("T", "C", "\\a", text)] },
            "namespaces" => new NativeCustomActionSpecs { XmlEdits = [new("X", "C", "[#F]", "/a", "v", text)] },
            "file" => new NativeCustomActionSpecs { JsonEdits = [new("J", "C", text, "/a", "v")] },
            _ => new NativeCustomActionSpecs { FirewallRules = [new("F", "C", "r", Program: text)] },
        };

        var problems = NativeCustomActions.Validate(specs);

        Assert.NotEmpty(problems);
        Assert.Throws<ArgumentException>(() => NativeCustomActions.Build(specs, _dll));
    }

    [Fact]
    public void Validate_AcceptsReferencesInTheColumnsThatAreExpanded()
    {
        var specs = new NativeCustomActionSpecs
        {
            FirewallRules = [new("F", "C", "r", Port: "80", RemoteAddresses: "[ALLOWED_NET]", Description: "Port [HTTP_PORT]")],
            ServiceRights = [new("S", "C", "[SERVICEACCOUNT]")],
            UrlAcls = [new("U", "C", "http://+:[HTTP_PORT]/", Account: "[SERVICEACCOUNT]")],
            JsonEdits = [new("J", "C", "[#F]", "/a", "[A]")],
            XmlEdits = [new("X", "C", "[#F]", "/a", "[A]")],
        };

        Assert.Empty(NativeCustomActions.Validate(specs));
    }

    [Fact]
    public void Validate_RejectsControlCharactersInAnyColumn()
    {
        var us = CustomActionData.FieldSeparator;
        var specs = new NativeCustomActionSpecs
        {
            JsonEdits =
            [
                new("J1", "C", "[#F]", "/a", "x" + us + "y"),
                new("J2", "C", "[#F]", "/a" + CustomActionData.RecordSeparator, "y"),
            ],
        };

        var problems = NativeCustomActions.Validate(specs);

        Assert.Equal(2, problems.Count);
        Assert.All(problems, p => Assert.Contains("control character", p));
    }

    [Fact]
    public void Validate_AcceptsTabAndLineBreaksInTextAndTaskXml()
    {
        var specs = new NativeCustomActionSpecs
        {
            ScheduledTasks = [new("T", "C", "\\a", "<Task>\r\n\t<A/>\n</Task>")],
            JsonEdits = [new("J", "C", "[#F]", "/a", "line1\r\nline2\tx")],
        };

        Assert.Empty(NativeCustomActions.Validate(specs));
    }

    [Fact]
    public void Validate_RejectsTheInternalMarkerCharactersInExpandedColumns()
    {
        var specs = new NativeCustomActionSpecs { JsonEdits = [new("J", "C", "[#F]", "/a", "x\uE000y")] };

        Assert.Single(NativeCustomActions.Validate(specs));
    }

    // ---------------------------------------------------------------- Types and hidden properties (M1)

    [Fact]
    public void CustomActionTypes_HideTheTarget()
    {
        Assert.Equal(11265, NativeCustomActions.TypeDeferred);
        Assert.Equal(11521, NativeCustomActions.TypeRollback);
        Assert.Equal(11777, NativeCustomActions.TypeCommit);
        Assert.Equal(1, NativeCustomActions.TypeImmediate);
        Assert.All(new[] { NativeCustomActions.TypeDeferred, NativeCustomActions.TypeRollback, NativeCustomActions.TypeCommit },
            t => Assert.Equal(NativeCustomActions.HideTarget, t & NativeCustomActions.HideTarget));
    }

    [Fact]
    public void HiddenPropertyNames_ListEveryDeferredRollbackAndCommitAction()
    {
        var specs = new NativeCustomActionSpecs
        {
            FirewallRules = [new("F", "C", "r", Port: "1")],
            ServiceRights = [new("S", "C", "a")],
            UrlAcls = [new("U", "C", "http://+:1/", Account: "a")],
            ScheduledTasks = [new("T", "C", "\\a", "<Task/>")],
            JsonEdits = [new("J", "C", "[#F]", "/a", "v")],
            XmlEdits = [new("X", "C", "[#F]", "/a", "v")],
        };
        var plan = NativeCustomActions.Build(specs, _dll);

        var hidden = NativeCustomActions.HiddenPropertyNames(plan);

        var expected = new[] { "Firewall", "ServiceRight", "UrlAcl", "ScheduledTask", "JsonEdit", "XmlEdit" }
            .SelectMany(f => new[] { $"Installo{f}Exec", $"Installo{f}Rollback" })
            .Append(NativeCustomActions.CommitAction);
        Assert.Equal(expected.Order(StringComparer.Ordinal), hidden.Order(StringComparer.Ordinal));
        Assert.DoesNotContain(hidden, n => n.EndsWith("Schedule", StringComparison.Ordinal));
    }

    [Fact]
    public void HiddenPropertyNames_OnlyForTheRequestedFeatures()
    {
        var plan = NativeCustomActions.Build(new NativeCustomActionSpecs { FirewallRules = [new("F", "C", "r", Port: "1")] }, _dll);

        Assert.Equal(["InstalloCommit", "InstalloFirewallExec", "InstalloFirewallRollback"], NativeCustomActions.HiddenPropertyNames(plan).Order(StringComparer.Ordinal));
        Assert.Empty(NativeCustomActions.HiddenPropertyNames(new NativeCustomActionPlan([])));
    }
}
