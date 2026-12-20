using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Parsing;

public class ExtensionSectionsTests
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

    private static void AssertError(string extra, string code, int line)
    {
        var d = Single(Parse(extra), code);
        Assert.Equal(line, d.Location!.Line);
    }

    [Fact]
    public void Defaults_when_sections_are_absent()
    {
        var p = Parse("").Project!;
        Assert.Equal(UiSpec.Default, p.Ui);
        Assert.Null(p.Signing);
        Assert.False(p.Outputs.Intune);
        Assert.True(p.Outputs.Guide);
        Assert.Empty(p.Firewall);
        Assert.Empty(p.Permissions);
        Assert.Null(p.Upgrade.Baseline);
    }

    [Fact]
    public void Ui_and_upgrade_baseline_parse()
    {
        var r = Parse("ui: { style: classic, logo: assets/logo.png, launchAfterInstall: App.exe }\nupgrade: { baseline: releases/acme-1.4.0.msi }");
        Assert.Empty(r.Diagnostics);
        Assert.Equal(new UiSpec(UiStyle.Classic, "assets/logo.png", "App.exe"), r.Project!.Ui);
        Assert.Equal("releases/acme-1.4.0.msi", r.Project.Upgrade.Baseline);
    }

    [Fact]
    public void Signing_providers_parse()
    {
        var store = Parse("signing: { provider: certificateStore, thumbprint: ABCD, machineStore: true }").Project!.Signing!;
        Assert.Equal("certificateStore", store.Provider);
        Assert.Equal("ABCD", store.Thumbprint);
        Assert.True(store.MachineStore);
        Assert.True(store.SignFiles);

        var pfx = Parse("signing: { provider: pfxFile, pfxFile: certs/sign.pfx, pfxPasswordEnv: SIGN_PFX_PASSWORD, signFiles: false, timestampUrl: 'http://ts' }").Project!.Signing!;
        Assert.Equal("certs/sign.pfx", pfx.PfxFile);
        Assert.Equal("SIGN_PFX_PASSWORD", pfx.PfxPasswordEnv);
        Assert.False(pfx.SignFiles);
        Assert.Equal("http://ts", pfx.TimestampUrl);

        var azure = Parse("signing: { provider: azureArtifactSigning, endpoint: 'https://eus.codesigning.azure.net', account: acme, certificateProfile: public }").Project!.Signing!;
        Assert.Equal("acme", azure.Account);
        Assert.Equal("public", azure.CertificateProfile);

        var cmd = Parse("signing: { provider: command, command: 'mysign.exe {file}' }").Project!.Signing!;
        Assert.Equal("mysign.exe {file}", cmd.Command);
    }

    [Fact]
    public void Signing_missing_fields_are_reported_per_provider()
    {
        foreach (var yaml in new[]
        {
            "signing: { provider: certificateStore }",
            "signing: { provider: pfxFile, pfxFile: a.pfx }",
            "signing: { provider: azureArtifactSigning, endpoint: e, account: a }",
            "signing: { provider: command }",
            "signing: { machineStore: true }",
        })
        {
            var r = Parse(yaml);
            Assert.Null(r.Project);
            Assert.Contains(r.Diagnostics, d => d.Code == ParseCodes.MissingField && d.Location!.Line == 8);
        }
    }

    [Fact]
    public void Signing_unknown_provider_is_invalid_enum() =>
        AssertError("signing: { provider: magic }", ParseCodes.InvalidEnum, 8);

    [Fact]
    public void Signing_literal_password_is_rejected()
    {
        var r = Parse("signing:\n  provider: pfxFile\n  pfxFile: a.pfx\n  pfxPasswordEnv: X\n  pfxPassword: hunter2");
        var d = Single(r, ParseCodes.LiteralSecret);
        Assert.Equal(12, d.Location!.Line);
        Assert.Contains("pfxPasswordEnv", d.Message);
        Assert.Null(r.Project);
    }

    [Fact]
    public void Signing_command_without_placeholder_is_rejected() =>
        AssertError("signing:\n  provider: command\n  command: mysign.exe", ParseCodes.SigningCommandPlaceholder, 10);

    [Fact]
    public void Outputs_parse()
    {
        var r = Parse("outputs: { intune: true, winget: true, wingetPackageId: Acme.Agent, wingetInstallerUrl: 'https://x/a.msi', guide: false }");
        Assert.Empty(r.Diagnostics);
        Assert.Equal(new OutputsSpec(true, true, "Acme.Agent", "https://x/a.msi", false), r.Project!.Outputs);
    }

    [Fact]
    public void Winget_without_url_warns_but_parses()
    {
        var r = Parse("outputs:\n  winget: true");
        var d = Single(r, ParseCodes.WingetUrlMissing);
        Assert.Equal(Severity.Warning, d.Severity);
        Assert.Equal(9, d.Location!.Line);
        Assert.NotNull(r.Project);
    }

    [Fact]
    public void Ui_none_with_logo_warns_but_parses()
    {
        var r = Parse("ui:\n  style: none\n  logo: a.png");
        var d = Single(r, ParseCodes.UiLogoIgnored);
        Assert.Equal(Severity.Warning, d.Severity);
        Assert.Equal(10, d.Location!.Line);
        Assert.Equal(UiStyle.None, r.Project!.Ui.Style);
    }

    [Fact]
    public void Firewall_rules_parse_with_defaults_and_values()
    {
        var r = Parse("""
            firewall:
              - { name: Acme Agent, program: AcmeAgent.Service.exe, port: 8080, protocol: tcp, direction: out, profiles: "Domain, private", remoteAddresses: LocalSubnet }
              - { name: Prog only, program: a.exe }
              - { name: Ports, port: "80,443,5000-5010", protocol: udp }
            """);
        Assert.Empty(r.Diagnostics);
        var fw = r.Project!.Firewall;
        Assert.Equal(new FirewallSpec("Acme Agent", "AcmeAgent.Service.exe", "8080", "tcp", "out", "domain,private", "LocalSubnet"), fw[0]);
        Assert.Equal(new FirewallSpec("Prog only", "a.exe"), fw[1]);
        Assert.Equal("udp", fw[2].Protocol);
        Assert.Equal("80,443,5000-5010", fw[2].Port);
    }

    [Fact]
    public void Firewall_without_program_or_port_is_rejected() =>
        AssertError("firewall:\n  - { name: X }", ParseCodes.FirewallNeedsTarget, 9);

    [Theory]
    [InlineData("0")]
    [InlineData("70000")]
    [InlineData("abc")]
    [InlineData("100-50")]
    [InlineData("80,")]
    public void Firewall_invalid_port_is_rejected(string port) =>
        AssertError($"firewall:\n  - {{ name: X, port: \"{port}\" }}", ParseCodes.InvalidPort, 9);

    [Fact]
    public void Firewall_protocol_any_with_port_is_rejected() =>
        AssertError("firewall:\n  - { name: X, port: 80, protocol: any }", ParseCodes.ProtocolAnyWithPort, 9);

    [Fact]
    public void Firewall_invalid_profiles_are_rejected() =>
        AssertError("firewall:\n  - { name: X, port: 80, profiles: \"home\" }", ParseCodes.InvalidProfiles, 9);

    [Fact]
    public void Firewall_block_icmp_service_and_scope_parse()
    {
        var r = Parse("firewall:\n  - { name: Ping, protocol: ICMPv4, icmpTypes: '8:*, 0:*', action: block, interfaceTypes: 'lan,remoteaccess' }\n"
            + "  - { name: Svc, service: AcmeSvc, port: 443, localAddresses: LocalSubnet, edgeTraversal: true }");
        Assert.Empty(r.Diagnostics);
        var ping = r.Project!.Firewall[0];
        Assert.Equal(("icmpv4", "block", "8:*,0:*", "lan,remoteAccess"), (ping.Protocol, ping.Action, ping.IcmpTypes, ping.InterfaceTypes));
        var svc = r.Project.Firewall[1];
        Assert.Equal(("AcmeSvc", "LocalSubnet", true, "allow", "all"), (svc.Service, svc.LocalAddresses, svc.EdgeTraversal, svc.Action, svc.InterfaceTypes));
    }

    [Fact]
    public void Firewall_service_or_remote_addresses_alone_are_a_target()
    {
        Assert.Empty(Parse("firewall:\n  - { name: X, service: Spooler }").Diagnostics);
        Assert.Empty(Parse("firewall:\n  - { name: X, action: block, protocol: any, remoteAddresses: 10.0.0.0/8 }").Diagnostics);
        Assert.Empty(Parse("firewall:\n  - { name: X, protocol: icmpv6 }").Diagnostics);
    }

    [Theory]
    [InlineData("{ name: X, port: 80, icmpTypes: '8:*' }")]
    [InlineData("{ name: X, protocol: icmpv4, icmpTypes: '300:*' }")]
    [InlineData("{ name: X, protocol: icmpv4, icmpTypes: '8' }")]
    public void Firewall_bad_icmp_types_are_rejected(string rule) =>
        AssertError($"firewall:\n  - {rule}", ParseCodes.FirewallIcmpTypes, 9);

    [Fact]
    public void Firewall_port_with_icmp_is_rejected() =>
        AssertError("firewall:\n  - { name: X, port: 80, protocol: icmpv4 }", ParseCodes.ProtocolAnyWithPort, 9);

    [Theory]
    [InlineData("bluetooth")]
    [InlineData("all,lan")]
    public void Firewall_bad_interface_types_are_rejected(string types) =>
        AssertError($"firewall:\n  - {{ name: X, port: 80, interfaceTypes: '{types}' }}", ParseCodes.FirewallInterfaceTypes, 9);

    [Theory]
    [InlineData("direction: out")]
    [InlineData("action: block")]
    public void Firewall_edge_traversal_needs_inbound_allow(string extra) =>
        AssertError($"firewall:\n  - {{ name: X, port: 80, edgeTraversal: true, {extra} }}", ParseCodes.FirewallEdgeTraversal, 9);

    [Fact]
    public void Firewall_unknown_feature_is_rejected() =>
        AssertError("firewall:\n  - { name: X, port: 80, feature: Nope }", ParseCodes.UnknownFeature, 9);

    [Fact]
    public void Url_reservations_parse()
    {
        var r = Parse("urlReservations:\n  - { url: 'http://+:8080/', account: 'NT SERVICE\\AcmeAgent' }\n  - { url: 'https://+:8443/' }");
        Assert.Empty(r.Diagnostics);
        Assert.Equal(new UrlReservationSpec("http://+:8080/", "NT SERVICE\\AcmeAgent"), r.Project!.UrlReservations[0]);
        Assert.Null(r.Project.UrlReservations[1].Account);
    }

    [Theory]
    [InlineData("ftp://+:80/")]
    [InlineData("http://+:8080")]
    public void Url_reservation_invalid_url_is_rejected(string url) =>
        AssertError($"urlReservations:\n  - {{ url: '{url}' }}", ParseCodes.InvalidUrlReservation, 9);

    [Fact]
    public void Scheduled_tasks_parse()
    {
        var r = Parse("scheduledTasks:\n  - { path: '\\Acme\\Updater', definition: tasks/updater.xml }");
        Assert.Empty(r.Diagnostics);
        Assert.Equal(new ScheduledTaskModel("\\Acme\\Updater", "tasks/updater.xml"), Assert.Single(r.Project!.ScheduledTasks));
    }

    [Fact]
    public void Scheduled_task_requires_definition() =>
        AssertError("scheduledTasks:\n  - { path: '\\Acme\\Updater' }", ParseCodes.MissingField, 9);

    [Fact]
    public void Config_edits_parse_and_infer_format()
    {
        var r = Parse("""
            configEdits:
              - { file: appsettings.json, path: /Logging/LogLevel/Default, value: "[LOG_LEVEL]", type: string }
              - { file: App.exe.config, path: "/configuration/appSettings/add[@key='Server']/@value", value: "[SERVER]" }
              - { file: settings.txt, format: xml, path: /a, value: x }
              - { file: appsettings.json, path: /Retries, value: 3, type: number }
              - { file: appsettings.json, path: /Old, type: "null" }
            """);
        Assert.Empty(r.Diagnostics);
        var e = r.Project!.ConfigEdits;
        Assert.Equal(new ConfigEditSpec("appsettings.json", ConfigFormat.Json, "/Logging/LogLevel/Default", "[LOG_LEVEL]"), e[0]);
        Assert.Equal(ConfigFormat.Xml, e[1].Format);
        Assert.Equal(ConfigFormat.Xml, e[2].Format);
        Assert.Equal("number", e[3].Type);
        Assert.Equal("null", e[4].Type);
    }

    [Fact]
    public void Config_edit_format_that_cannot_be_inferred_is_rejected() =>
        AssertError("configEdits:\n  - { file: settings.ini, path: /a, value: x }", ParseCodes.ConfigFormatUnknown, 9);

    [Fact]
    public void Config_edit_json_pointer_must_start_with_slash() =>
        AssertError("configEdits:\n  - { file: a.json, path: Logging/Level, value: x }", ParseCodes.InvalidJsonPointer, 9);

    [Fact]
    public void Config_edit_number_type_validates_value() =>
        AssertError("configEdits:\n  - { file: a.json, path: /n, value: abc, type: number }", ParseCodes.InvalidValue, 9);

    [Fact]
    public void Config_edit_actions_and_namespaces_parse()
    {
        var r = Parse("""
            configEdits:
              - { file: web.config, path: "/configuration/appSettings/add[@key='Mode']/@value", value: Live, action: ensure }
              - { file: web.config, path: /configuration/modules, value: '<add name="A" />', action: add }
              - { file: web.config, path: //compilation/@debug, action: remove }
              - { file: a.json, path: /Urls, value: http://x, action: add }
              - file: app.config
                path: /p:config/p:item[@id='1']
                value: x
                action: ensure
                namespaces: { p: "urn:acme" }
            """);
        Assert.Empty(r.Diagnostics);
        var e = r.Project!.ConfigEdits;
        Assert.Equal(["ensure", "add", "remove", "add", "ensure"], e.Select(c => c.Action));
        Assert.Equal("", e[2].Value);
        Assert.Equal("urn:acme", e[4].Namespaces!["p"]);
    }

    [Theory]
    [InlineData("configEdits:\n  - { file: a.json, path: /a, value: x, namespaces: { p: urn:x } }")]
    [InlineData("configEdits:\n  - { file: a.xml, path: /a, value: x, namespaces: { xmlns: urn:x } }")]
    [InlineData("configEdits:\n  - { file: a.xml, path: /a, value: x, namespaces: { p: 'urn:x;y' } }")]
    public void Config_edit_bad_namespaces_are_rejected(string yaml) =>
        AssertError(yaml, ParseCodes.ConfigNamespaces, 9);

    [Theory]
    [InlineData("configEdits:\n  - { file: a.json, path: /a/-, value: x, action: add }")]
    [InlineData("configEdits:\n  - { file: a.xml, path: //a, value: x, action: ensure }")]
    [InlineData("configEdits:\n  - { file: a.xml, path: /a, value: '<b/><c/>', action: add }")]
    [InlineData("configEdits:\n  - { file: a.xml, path: /a, value: text, action: add }")]
    public void Config_edit_action_that_does_not_fit_is_rejected(string yaml) =>
        AssertError(yaml, ParseCodes.ConfigEditAction, 9);

    [Fact]
    public void Permissions_parse_for_each_target()
    {
        var r = Parse("""
            permissions:
              - { path: logs, grant: { Users: modify, "NT SERVICE\\AcmeAgent": full } }
              - { registry: "HKLM\\Software\\Acme", grant: { Users: read } }
              - { service: AcmeAgent, grant: { Users: start-stop } }
            """);
        Assert.Empty(r.Diagnostics);
        var p = r.Project!.Permissions;
        Assert.Equal(PermissionTarget.Path, p[0].Target);
        Assert.Equal("logs", p[0].Name);
        Assert.Equal(["full"], p[0].Grants["NT SERVICE\\AcmeAgent"]);
        Assert.Equal(PermissionTarget.Registry, p[1].Target);
        Assert.Equal("HKLM\\Software\\Acme", p[1].Name);
        Assert.Equal(PermissionTarget.Service, p[2].Target);
        Assert.Equal(["start-stop"], p[2].Grants["Users"]);
    }

    [Theory]
    [InlineData("permissions:\n  - { grant: { Users: read } }")]
    [InlineData("permissions:\n  - { path: a, service: B, grant: { Users: read } }")]
    public void Permission_needs_exactly_one_target(string yaml) =>
        AssertError(yaml, ParseCodes.PermissionTargetCount, 9);

    [Fact]
    public void Permission_empty_grant_is_rejected() =>
        AssertError("permissions:\n  - { path: a, grant: {} }", ParseCodes.MissingField, 9);

    [Theory]
    [InlineData("{ path: a, grant: { Users: start-stop } }")]
    [InlineData("{ service: S, grant: { Users: modify } }")]
    [InlineData("{ registry: HKLM\\\\X, grant: { Users: write } }")]
    public void Permission_right_must_fit_the_target(string entry) =>
        AssertError($"permissions:\n  - {entry}", ParseCodes.InvalidPermissionRight, 9);

    [Fact]
    public void Permissions_parse_detailed_rights_and_raw_sddl()
    {
        var r = Parse("""
            permissions:
              - { path: logs, grant: { Users: modify } }
              - { path: data, grant: { Everyone: [genericRead, GENERICWRITE, delete] } }
              - { registry: "HKLM\\Software\\Acme", grant: { Users: [keyRead, setValue, createSubkeys] } }
              - { service: AcmeAgent, grant: { Users: [serviceStart, serviceStop, serviceQueryStatus] } }
              - { path: secrets, sddl: "D:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)" }
              - path: block
                grant:
                  Users:
                    - readData
                    - execute
                    - readData
            """);
        Assert.Empty(r.Diagnostics);
        var p = r.Project!.Permissions;
        Assert.Equal(["modify"], p[0].Grants["Users"]);
        Assert.Equal(["genericRead", "genericWrite", "delete"], p[1].Grants["Everyone"]);
        Assert.Null(p[1].Sddl);
        Assert.Equal(["keyRead", "setValue", "createSubkeys"], p[2].Grants["Users"]);
        Assert.Equal(["serviceStart", "serviceStop", "serviceQueryStatus"], p[3].Grants["Users"]);
        Assert.Equal(PermissionTarget.Path, p[4].Target);
        Assert.Empty(p[4].Grants);
        Assert.Equal("D:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)", p[4].Sddl);
        Assert.Equal(["readData", "execute"], p[5].Grants["Users"]);
    }

    [Theory]
    [InlineData("{ path: a, grant: { Users: [readData, setValue] } }", 9)]
    [InlineData("{ registry: HKLM\\X, grant: { Users: [keyRead, readData] } }", 9)]
    [InlineData("{ service: S, grant: { Users: [serviceStart, keyRead] } }", 9)]
    [InlineData("{ path: a, grant: { Users: [bogus] } }", 9)]
    public void Detailed_right_must_fit_the_target(string entry, int line)
    {
        var d = Single(Parse($"permissions:\n  - {entry}"), ParseCodes.InvalidPermissionRight);
        Assert.Equal(line, d.Location!.Line);
        Assert.Contains("Allowed:", d.Message);
    }

    [Fact]
    public void Invalid_right_in_a_block_list_reports_its_own_line()
    {
        var r = Parse("permissions:\n  - path: a\n    grant:\n      Users:\n        - readData\n        - keyRead");
        var d = Single(r, ParseCodes.InvalidPermissionRight);
        Assert.Equal(13, d.Location!.Line);
        Assert.StartsWith("Invalid right 'keyRead'", d.Message);
    }

    [Fact]
    public void Invalid_right_message_lists_the_valid_rights_for_the_target()
    {
        var d = Single(Parse("permissions:\n  - { service: S, grant: { Users: [readData] } }"), ParseCodes.InvalidPermissionRight);
        Assert.Contains("serviceStart", d.Message);
        Assert.Contains("genericAll", d.Message);
        Assert.DoesNotContain("setValue", d.Message);
    }

    [Fact]
    public void Permission_grant_and_sddl_are_mutually_exclusive() =>
        AssertError("permissions:\n  - path: a\n    sddl: \"D:(A;;FA;;;SY)\"\n    grant: { Users: read }", ParseCodes.PermissionGrantAndSddl, 11);

    [Fact]
    public void Permission_invalid_sddl_reports_the_parser_message()
    {
        var d = Single(Parse("permissions:\n  - path: a\n    sddl: \"not sddl\""), ParseCodes.InvalidSddl);
        Assert.Equal(10, d.Location!.Line);
        Assert.True(d.Message.Length > "'permissions[].sddl' is not valid SDDL: ".Length);
    }

    [Fact]
    public void Permission_sddl_with_property_reference_is_an_error()
    {
        var d = Single(Parse("permissions:\n  - { path: a, sddl: \"D:(A;;FA;;;[SVC_SID])\" }"), ParseCodes.InvalidSddl);
        Assert.Contains("property references are not supported", d.Message);
    }

    [Fact]
    public void Permission_grant_account_with_property_reference_is_an_error()
    {
        var d = Single(Parse("permissions:\n  - { path: a, grant: { \"[APP_ADMINS]\": full } }"), ParseCodes.InvalidSddl);
        Assert.Contains("property references are not supported", d.Message);
    }

    [Fact]
    public void Permission_needs_grant_or_sddl() =>
        AssertError("permissions:\n  - { path: a }", ParseCodes.MissingField, 9);

    [Theory]
    [InlineData("{ path: a, grant: { Users: [] } }")]
    [InlineData("{ path: a, grant: { Users: [[read]] } }")]
    [InlineData("{ path: a, grant: { Users: { x: y } } }")]
    public void Permission_grant_value_must_be_a_right_or_a_list_of_rights(string entry) =>
        AssertError($"permissions:\n  - {entry}", ParseCodes.WrongType, 9);

    [Fact]
    public void Sample_declares_new_sections()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "samples", "basic", "installo.yaml");
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "samples", "basic", "installo.yaml");
            if (File.Exists(candidate))
            {
                path = candidate;
                break;
            }
        }

        var r = ProjectParser.ParseFile(path);
        Assert.DoesNotContain(r.Diagnostics, d => d.Severity == Severity.Error);
        var p = r.Project!;
        Assert.NotEmpty(p.Firewall);
        Assert.NotEmpty(p.Permissions);
        Assert.Contains(p.Permissions, x => x.Grants.Values.Any(rights => rights.Count > 1));
        Assert.Contains(p.Permissions, x => x.Sddl is not null);
        Assert.NotEmpty(p.ConfigEdits);
        Assert.True(p.Outputs.Winget);
    }
}
