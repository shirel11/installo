using Installo.Core.Build.CustomActions;
using Installo.Core.Msi.Schema;

namespace Installo.Core.Tests.Build.CustomActions;

public sealed class NativeCustomActionsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "installo-nca-" + Guid.NewGuid().ToString("N"));
    private readonly FileInfo _dll;

    public NativeCustomActionsTests()
    {
        Directory.CreateDirectory(_dir);
        _dll = new FileInfo(Path.Combine(_dir, NativeCustomActions.DllFileName));
        File.WriteAllBytes(_dll.FullName, [0x4D, 0x5A]);
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static NativeCustomActionSpecs AllFeatures() => new()
    {
        FirewallRules = [new FirewallRuleSpec("Fw1", "MainComp", "Acme agent", Program: "[#Agent]", Port: "8080", Profiles: FirewallProfiles.Private | FirewallProfiles.Domain)],
        ServiceRights = [new ServiceRightSpec("Sr1", "MainComp", "[SERVICEACCOUNT]")],
        UrlAcls = [new UrlAclSpec("Ua1", "MainComp", "http://+:8080/", Account: "NT SERVICE\\Acme")],
        ScheduledTasks = [new ScheduledTaskSpec("Tk1", "MainComp", "\\Acme\\Updater", "<Task xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\"></Task>")],
        JsonEdits = [new JsonEditSpec("Js1", "MainComp", "[#Json1]", "/Logging/LogLevel/Default", "Debug")],
        XmlEdits = [new XmlEditSpec("Xm1", "MainComp", "[#Xml1]", "/configuration/appSettings/add[@key='x']/@value", "1")],
    };

    [Fact]
    public void NoSpecsProduceNoRows()
    {
        var plan = NativeCustomActions.Build(new NativeCustomActionSpecs(), new FileInfo(Path.Combine(_dir, "missing.dll")));

        Assert.True(plan.IsEmpty);
    }

    [Fact]
    public void MissingDllIsAClearError()
    {
        var ex = Assert.Throws<FileNotFoundException>(() => NativeCustomActions.Build(AllFeatures(), new FileInfo(Path.Combine(_dir, "missing.dll"))));

        Assert.Contains("build-native.ps1", ex.Message);
    }

    [Fact]
    public void InheritInstallLocationAloneAddsOnlyTheImmediateActionInBothSequences()
    {
        var plan = NativeCustomActions.Build(new NativeCustomActionSpecs { InheritInstallLocation = true }, _dll);

        Assert.Equal(NativeCustomActions.BinaryName, Assert.Single(plan.Find("Binary")!.Rows)[0]);
        var action = Assert.Single(plan.Find("CustomAction")!.Rows);
        Assert.Equal(new object?[] { NativeCustomActions.InheritInstallDirAction, NativeCustomActions.TypeImmediate, NativeCustomActions.BinaryName, NativeCustomActions.InheritInstallDirExport, null }, action);
        foreach (var table in new[] { "InstallExecuteSequence", "InstallUISequence" })
        {
            var row = Assert.Single(plan.Find(table)!.Rows);
            Assert.Equal(new object?[] { NativeCustomActions.InheritInstallDirAction, NativeCustomActions.InheritInstallDirCondition, NativeCustomActions.InheritInstallDirSequence }, row);
        }

        Assert.Equal("INSTALLO_OLDER_FOUND AND NOT INSTALLDIR AND NOT Installed", NativeCustomActions.InheritInstallDirCondition);
        Assert.DoesNotContain(plan.Tables, t => t.IsCustomTable);
    }

    [Fact]
    public void InheritInstallLocationRunsAfterFindRelatedProductsAndBeforeCostingAndSharesTheBinaryRow()
    {
        var specs = AllFeatures() with { InheritInstallLocation = true };
        var plan = NativeCustomActions.Build(specs, _dll);

        Assert.Single(plan.Find("Binary")!.Rows);
        Assert.Contains(plan.Find("CustomAction")!.Rows, r => (string)r[0]! == NativeCustomActions.InheritInstallDirAction);
        Assert.InRange(NativeCustomActions.InheritInstallDirSequence, 26, 49); // FindRelatedProducts is 25, AppSearch 50, CostInitialize 800
        Assert.Contains(NativeCustomActions.InheritInstallDirExport, NativeCustomActions.ExportedFunctionNames);
        Assert.Contains(plan.Find("InstallExecuteSequence")!.Rows, r => (string)r[0]! == NativeCustomActions.CommitAction);
    }

    [Fact]
    public void NoInheritActionByDefault()
    {
        var plan = NativeCustomActions.Build(AllFeatures(), _dll);

        Assert.Null(plan.Find("InstallUISequence"));
        Assert.DoesNotContain(plan.Find("CustomAction")!.Rows, r => (string)r[0]! == NativeCustomActions.InheritInstallDirAction);
    }

    [Fact]
    public void ProducesBinaryRowForTheDll()
    {
        var plan = NativeCustomActions.Build(AllFeatures(), _dll);

        var binary = Assert.Single(plan.Find("Binary")!.Rows);
        Assert.Equal(NativeCustomActions.BinaryName, binary[0]);
        Assert.Equal(_dll.FullName, Assert.IsType<FileInfo>(binary[1]).FullName);
    }

    [Fact]
    public void CustomActionTypesAndTargets()
    {
        var plan = NativeCustomActions.Build(AllFeatures(), _dll);
        var rows = plan.Find("CustomAction")!.Rows.ToDictionary(r => (string)r[0]!);

        Assert.Equal(19, rows.Count);
        foreach (var feature in new[] { "Firewall", "ServiceRight", "UrlAcl", "ScheduledTask", "JsonEdit", "XmlEdit" })
        {
            var schedule = rows[$"Installo{feature}Schedule"];
            var rollback = rows[$"Installo{feature}Rollback"];
            var execute = rows[$"Installo{feature}Exec"];

            Assert.Equal(1, schedule[1]);
            Assert.Equal(1 + 256 + 1024 + 2048 + 8192, rollback[1]);
            Assert.Equal(1 + 1024 + 2048 + 8192, execute[1]);
            Assert.Equal($"Installo_{feature}Schedule", schedule[3]);
            Assert.Equal($"Installo_{feature}Rollback", rollback[3]);
            Assert.Equal($"Installo_{feature}Execute", execute[3]);
            Assert.All(new[] { schedule, rollback, execute }, r => Assert.Equal(NativeCustomActions.BinaryName, r[2]));
            Assert.All(new[] { schedule, rollback, execute }, r => Assert.Null(r[4]));
        }

        Assert.Equal(1 + 512 + 1024 + 2048 + 8192, rows[NativeCustomActions.CommitAction][1]);
        Assert.All(rows.Values, r => Assert.Contains((string)r[3]!, NativeCustomActions.ExportedFunctionNames));
    }

    [Fact]
    public void SequenceOrdersSchedulerRollbackExecuteBetweenInstallFilesAndFinalize()
    {
        var plan = NativeCustomActions.Build(AllFeatures(), _dll);
        var rows = plan.Find("InstallExecuteSequence")!.Rows;
        var installFiles = StandardActions.InstallExecuteSequence.Single(a => a.Name == "InstallFiles").Sequence;
        var finalize = StandardActions.InstallExecuteSequence.Single(a => a.Name == "InstallFinalize").Sequence;
        var installServices = StandardActions.InstallExecuteSequence.Single(a => a.Name == "InstallServices").Sequence;
        var startServices = StandardActions.InstallExecuteSequence.Single(a => a.Name == "StartServices").Sequence;

        Assert.Equal(19, rows.Count);
        Assert.Equal(rows.Count, rows.Select(r => (int)r[2]!).Distinct().Count());
        Assert.All(rows, r => Assert.InRange((int)r[2]!, installFiles + 1, finalize - 1));

        foreach (var feature in new[] { "Firewall", "ServiceRight", "UrlAcl", "ScheduledTask", "JsonEdit", "XmlEdit" })
        {
            var schedule = (int)rows.Single(r => (string)r[0]! == $"Installo{feature}Schedule")[2]!;
            var rollback = (int)rows.Single(r => (string)r[0]! == $"Installo{feature}Rollback")[2]!;
            var execute = (int)rows.Single(r => (string)r[0]! == $"Installo{feature}Exec")[2]!;
            Assert.True(schedule < rollback && rollback < execute, $"{feature}: scheduler < rollback < execute");
        }

        // Rights, reservations and rules must be in place before the service is installed; the task is registered after services start.
        Assert.True(Seq(rows, "InstalloServiceRightExec") < installServices);
        Assert.True(Seq(rows, "InstalloUrlAclExec") < installServices);
        Assert.True(Seq(rows, "InstalloFirewallExec") < installServices);
        Assert.True(Seq(rows, "InstalloScheduledTaskSchedule") > startServices);
        Assert.Equal(NativeCustomActions.CommitSequence, Seq(rows, NativeCustomActions.CommitAction));
        Assert.True(Seq(rows, "InstalloScheduledTaskExec") < NativeCustomActions.CommitSequence);
    }

    private static int Seq(IReadOnlyList<object?[]> rows, string action) => (int)rows.Single(r => (string)r[0]! == action)[2]!;

    [Fact]
    public void ExecuteAndRollbackRunOnlyWhenTheSchedulerSetTheirData()
    {
        var plan = NativeCustomActions.Build(AllFeatures(), _dll);
        var rows = plan.Find("InstallExecuteSequence")!.Rows.ToDictionary(r => (string)r[0]!);

        Assert.Null(rows["InstalloFirewallSchedule"][1]);
        Assert.Equal("InstalloFirewallExec<>\"\"", rows["InstalloFirewallExec"][1]);
        Assert.Equal("InstalloFirewallRollback<>\"\"", rows["InstalloFirewallRollback"][1]);
        Assert.Equal("InstalloCommit<>\"\"", rows[NativeCustomActions.CommitAction][1]);
    }

    [Fact]
    public void OnlyRequestedFeaturesGetRowsAndTables()
    {
        var specs = new NativeCustomActionSpecs
        {
            FirewallRules = [new FirewallRuleSpec("Fw1", "C", "Rule", Port: "80")],
        };

        var plan = NativeCustomActions.Build(specs, _dll);

        Assert.Equal(["Binary", "CustomAction", "InstallExecuteSequence", "InstalloFirewall"], plan.Tables.Select(t => t.Name));
        Assert.Equal(4, plan.Find("CustomAction")!.Rows.Count);
        Assert.Equal(4, plan.Find("InstallExecuteSequence")!.Rows.Count);
        Assert.True(plan.Find("InstalloFirewall")!.IsCustomTable);
        Assert.False(plan.Find("Binary")!.IsCustomTable);
        Assert.Null(plan.Find("InstalloUrlAcl"));
    }

    [Fact]
    public void RowsMatchTheirTableDefinitions()
    {
        var plan = NativeCustomActions.Build(AllFeatures(), _dll);

        foreach (var table in plan.Tables)
        {
            Assert.All(table.Rows, row =>
            {
                Assert.Equal(table.Table.Columns.Count, row.Length);
                for (var i = 0; i < row.Length; i++)
                {
                    if (row[i] is null)
                    {
                        Assert.True(table.Table.Columns[i].Nullable, $"{table.Name}.{table.Table.Columns[i].Name} is null but not nullable");
                    }
                }
            });
        }
    }

    [Fact]
    public void FirewallRowCarriesAllSettings()
    {
        var spec = new FirewallRuleSpec(
            "Fw1", "Comp", "Acme agent", Program: "[#A]", Port: "443", Protocol: FirewallProtocol.Udp,
            Direction: FirewallDirection.Out, Allow: false, Profiles: FirewallProfiles.Public, RemoteAddresses: "LocalSubnet", Description: "d");

        var plan = NativeCustomActions.Build(new NativeCustomActionSpecs { FirewallRules = [spec] }, _dll);

        var row = Assert.Single(plan.Find("InstalloFirewall")!.Rows);
        Assert.Equal(
            new object?[] { "Fw1", "Comp", "Acme agent", "d", "[#A]", "443", "UDP", "Out", "Block", "Public", "LocalSubnet", null, null, null, "All", "No" },
            row);
    }

    [Fact]
    public void FirewallRowCarriesIcmpServiceScopeAndEdgeSettings()
    {
        var icmp = new FirewallRuleSpec("Fw1", "Comp", "ping", Protocol: FirewallProtocol.IcmpV6, IcmpTypes: "128:*", InterfaceTypes: "Lan,Wireless");
        var service = new FirewallRuleSpec("Fw2", "Comp", "svc", Port: "443", Service: "AcmeSvc", LocalAddresses: "[LOCAL_NET]", EdgeTraversal: true);

        var rows = NativeCustomActions.Build(new NativeCustomActionSpecs { FirewallRules = [icmp, service] }, _dll).Find("InstalloFirewall")!.Rows;

        Assert.Equal(new object?[] { "ICMPv6", "128:*", null, null, "Lan,Wireless", "No" }, new[] { rows[0][6], rows[0][11], rows[0][12], rows[0][13], rows[0][14], rows[0][15] });
        Assert.Equal(new object?[] { "TCP", null, "AcmeSvc", "[LOCAL_NET]", "All", "Yes" }, new[] { rows[1][6], rows[1][11], rows[1][12], rows[1][13], rows[1][14], rows[1][15] });
    }

    [Theory]
    [InlineData(FirewallProtocol.Any, "80", null, false, true)]
    [InlineData(FirewallProtocol.IcmpV4, "80", null, false, true)]
    [InlineData(FirewallProtocol.Tcp, "80", "8:*", false, true)]
    [InlineData(FirewallProtocol.Tcp, "80", null, true, false)]
    public void InvalidFirewallCombinationsAreRefused(FirewallProtocol protocol, string port, string? icmpTypes, bool edge, bool allow)
    {
        var spec = new FirewallRuleSpec("Fw1", "Comp", "r", Port: port, Protocol: protocol, Allow: allow, IcmpTypes: icmpTypes, EdgeTraversal: edge);
        Assert.Throws<ArgumentException>(() => NativeCustomActions.Build(new NativeCustomActionSpecs { FirewallRules = [spec] }, _dll));
    }

    [Fact]
    public void FirewallProfilesAreWrittenAsList()
    {
        var spec = new FirewallRuleSpec("Fw1", "Comp", "r", Port: "1", Profiles: FirewallProfiles.Domain | FirewallProfiles.Private);

        var row = Assert.Single(NativeCustomActions.Build(new NativeCustomActionSpecs { FirewallRules = [spec] }, _dll).Find("InstalloFirewall")!.Rows);

        Assert.Equal("Domain,Private", row[9]);
    }

    [Fact]
    public void ServiceRightAndUrlAclRows()
    {
        var specs = new NativeCustomActionSpecs
        {
            ServiceRights = [new ServiceRightSpec("Sr", "C", "DOMAIN\\svc", AccountRight.BatchLogon)],
            UrlAcls = [new UrlAclSpec("Ua", "C", "https://+:443/", Sddl: "D:(A;;GX;;;WD)", Rights: UrlAclRights.Both)],
        };

        var plan = NativeCustomActions.Build(specs, _dll);

        Assert.Equal(new object?[] { "Sr", "C", "DOMAIN\\svc", "SeBatchLogonRight" }, Assert.Single(plan.Find("InstalloServiceRight")!.Rows));
        Assert.Equal(new object?[] { "Ua", "C", "https://+:443/", null, "Both", "D:(A;;GX;;;WD)" }, Assert.Single(plan.Find("InstalloUrlAcl")!.Rows));
    }

    [Fact]
    public void JsonAndXmlRows()
    {
        var specs = new NativeCustomActionSpecs
        {
            JsonEdits = [new JsonEditSpec("J", "C", "f.json", "/a/b", "5", JsonValueType.Number)],
            XmlEdits = [new XmlEditSpec("X", "C", "f.xml", "//a:b", "v", "a=urn:x")],
        };

        var plan = NativeCustomActions.Build(specs, _dll);

        Assert.Equal(new object?[] { "J", "C", "f.json", "/a/b", "5", "Number", "Set" }, Assert.Single(plan.Find("InstalloJsonEdit")!.Rows));
        Assert.Equal(new object?[] { "X", "C", "f.xml", "//a:b", "v", "a=urn:x", "Set" }, Assert.Single(plan.Find("InstalloXmlEdit")!.Rows));
    }

    [Fact]
    public void Edit_actions_reach_the_rows_and_unknown_ones_are_refused()
    {
        var plan = NativeCustomActions.Build(new NativeCustomActionSpecs
        {
            JsonEdits = [new JsonEditSpec("J", "C", "f.json", "/a", "x", Action: "Add")],
            XmlEdits = [new XmlEditSpec("X", "C", "f.xml", "/a/@b", "", Action: "Remove")],
        }, _dll);
        Assert.Equal("Add", Assert.Single(plan.Find("InstalloJsonEdit")!.Rows)[6]);
        Assert.Equal("Remove", Assert.Single(plan.Find("InstalloXmlEdit")!.Rows)[6]);

        var e = Assert.Throws<ArgumentException>(() => NativeCustomActions.Build(new NativeCustomActionSpecs
        {
            XmlEdits = [new XmlEditSpec("X", "C", "f.xml", "/a", "", Action: "Merge")],
        }, _dll));
        Assert.Contains("Merge", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RowsCanBeEncodedAsCustomActionData()
    {
        // The scheduler turns rows into records; make sure typical values survive the wire format.
        var plan = NativeCustomActions.Build(AllFeatures(), _dll);
        var task = Assert.Single(plan.Find("InstalloScheduledTask")!.Rows);
        var record = new Dictionary<string, string>
        {
            ["TaskPath"] = (string)task[2]!,
            ["Definition"] = (string)task[3]!,
        };

        var decoded = Assert.Single(CustomActionData.Decode(CustomActionData.Encode([record])));

        Assert.Equal(record, decoded);
    }

    public static TheoryData<string> InvalidSpecs() => new()
    {
        "firewall-nothing",
        "firewall-any-port",
        "firewall-bad-id",
        "firewall-bad-component",
        "urlacl-no-slash",
        "urlacl-no-account",
        "task-bad-xml",
        "json-bad-pointer",
        "json-bad-number",
        "json-bad-fragment",
        "xml-bad-xpath",
    };

    [Theory]
    [MemberData(nameof(InvalidSpecs))]
    public void InvalidSpecsAreRejected(string kind)
    {
        var specs = kind switch
        {
            "firewall-nothing" => new NativeCustomActionSpecs { FirewallRules = [new("F", "C", "r")] },
            "firewall-any-port" => new NativeCustomActionSpecs { FirewallRules = [new("F", "C", "r", Port: "80", Protocol: FirewallProtocol.Any)] },
            "firewall-bad-id" => new NativeCustomActionSpecs { FirewallRules = [new("1 bad", "C", "r", Port: "80")] },
            "firewall-bad-component" => new NativeCustomActionSpecs { FirewallRules = [new("F", "bad comp", "r", Port: "80")] },
            "urlacl-no-slash" => new NativeCustomActionSpecs { UrlAcls = [new("U", "C", "http://+:80", Account: "x")] },
            "urlacl-no-account" => new NativeCustomActionSpecs { UrlAcls = [new("U", "C", "http://+:80/")] },
            "task-bad-xml" => new NativeCustomActionSpecs { ScheduledTasks = [new("T", "C", "\\a\\b", "<Task>")] },
            "json-bad-pointer" => new NativeCustomActionSpecs { JsonEdits = [new("J", "C", "f", "a/b", "v")] },
            "json-bad-number" => new NativeCustomActionSpecs { JsonEdits = [new("J", "C", "f", "/a", "abc", JsonValueType.Number)] },
            "json-bad-fragment" => new NativeCustomActionSpecs { JsonEdits = [new("J", "C", "f", "/a", "{", JsonValueType.Json)] },
            "xml-bad-xpath" => new NativeCustomActionSpecs { XmlEdits = [new("X", "C", "f", "//[", "v")] },
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        Assert.Throws<ArgumentException>(() => NativeCustomActions.Build(specs, _dll));
    }

    [Fact]
    public void CustomTablesProduceValidCreateSqlAndValidationRows()
    {
        foreach (var table in NativeTables.All)
        {
            Assert.StartsWith($"CREATE TABLE `{table.Name}`", table.ToCreateSql());
            Assert.Equal(table.Columns.Count, table.ValidationRows().Count);
            Assert.Contains(table.Columns, c => c.Name == "Component_" && c.KeyTable == "Component");
            Assert.True(table.Columns[0].PrimaryKey);
        }
    }
}
