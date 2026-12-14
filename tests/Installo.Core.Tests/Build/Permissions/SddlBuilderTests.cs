using System.Security.AccessControl;
using Installo.Core.Build.Permissions;
using Installo.Core.Model;

namespace Installo.Core.Tests.Build.Permissions;

public sealed class SddlBuilderTests
{
    [Theory]
    [InlineData("Users", "BU")]
    [InlineData("administrators", "BA")]
    [InlineData("SYSTEM", "SY")]
    [InlineData(@"NT AUTHORITY\SYSTEM", "SY")]
    [InlineData("Everyone", "WD")]
    [InlineData("Authenticated Users", "AU")]
    [InlineData("LocalService", "LS")]
    [InlineData("NetworkService", "NS")]
    [InlineData("S-1-5-32-545", "S-1-5-32-545")]
    [InlineData(@"CONTOSO\svc-acme", @"<CONTOSO\svc-acme>")]
    public void Trustee_MapsWellKnownNames(string account, string expected) =>
        Assert.Equal(expected, SddlBuilder.Trustee(account));

    [Fact]
    public void ServiceSid_MatchesTheWindowsDerivation()
    {
        // Windows derives the virtual account SID from the SHA-1 of the upper-case service name (sc.exe showsid).
        Assert.Equal("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464", SddlBuilder.ServiceSid("TrustedInstaller"));
        Assert.Equal(SddlBuilder.ServiceSid("AcmeAgent"), SddlBuilder.Trustee(@"NT SERVICE\acmeagent"));
    }

    [Fact]
    public void Folder_KeepsSystemAndAdministratorsAndInherits()
    {
        var sddl = SddlBuilder.Build(PermissionTarget.Path, true,
            [new ResolvedGrant("BU", GrantLevel.Modify), new ResolvedGrant("BU", GrantLevel.Read), new ResolvedGrant("BA", GrantLevel.Read)]);
        Assert.Equal("D:(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1301bf;;;BU)", sddl);
        AssertParses(sddl);
    }

    [Fact]
    public void File_HasNoInheritanceFlags()
    {
        var sddl = SddlBuilder.Build(PermissionTarget.Path, false, [new ResolvedGrant("BU", GrantLevel.Read), new ResolvedGrant("WD", GrantLevel.Full)]);
        Assert.Equal("D:(A;;FA;;;SY)(A;;FA;;;BA)(A;;FRFX;;;BU)(A;;FA;;;WD)", sddl);
        AssertParses(sddl);
    }

    [Fact]
    public void Registry_UsesKeyRights()
    {
        var sddl = SddlBuilder.Build(PermissionTarget.Registry, true, [new ResolvedGrant("BU", GrantLevel.Read), new ResolvedGrant("LS", GrantLevel.Full)]);
        Assert.Equal("D:(A;CI;KA;;;SY)(A;CI;KA;;;BA)(A;CI;KR;;;BU)(A;CI;KA;;;LS)", sddl);
        AssertParses(sddl);
    }

    [Fact]
    public void Service_StartStopAndFull()
    {
        var sddl = SddlBuilder.Build(PermissionTarget.Service, false,
            [new ResolvedGrant("BU", GrantLevel.StartStop), new ResolvedGrant(SddlBuilder.ServiceSid("X"), GrantLevel.Full)]);
        Assert.StartsWith("D:(A;;GA;;;SY)(A;;GA;;;BA)(A;;CCLCSWRPWPLOCRRC;;;BU)", sddl);
        Assert.Contains($"(A;;GA;;;{SddlBuilder.ServiceSid("X")})", sddl);
        AssertParses(sddl);
    }

    [Theory]
    [InlineData("read", "Read")]
    [InlineData("MODIFY", "Modify")]
    [InlineData("full", "Full")]
    [InlineData("start-stop", "StartStop")]
    public void ParseLevel(string text, string expected) => Assert.Equal(expected, SddlBuilder.ParseLevel(text)!.Value.ToString());

    [Fact]
    public void ParseLevel_RejectsUnknown() => Assert.Null(SddlBuilder.ParseLevel("owner"));

    private static void AssertParses(string sddl) => _ = new RawSecurityDescriptor(sddl);
}
