using System.Security.AccessControl;
using Installo.Core.Build.Permissions;
using Installo.Core.Model;

namespace Installo.Core.Tests.Build.Permissions;

public sealed class PermissionRightsTests
{
    private const PermissionTarget P = PermissionTarget.Path;
    private const PermissionTarget R = PermissionTarget.Registry;
    private const PermissionTarget S = PermissionTarget.Service;

    public static TheoryData<PermissionTarget, string, uint> Masks() => new()
    {
        // generic and standard: every target
        { P, "genericAll", 0x10000000 }, { P, "genericRead", 0x80000000 }, { P, "genericWrite", 0x40000000 }, { P, "genericExecute", 0x20000000 },
        { R, "genericAll", 0x10000000 }, { S, "genericRead", 0x80000000 },
        { P, "delete", 0x10000 }, { P, "readPermissions", 0x20000 }, { P, "changePermissions", 0x40000 }, { P, "takeOwnership", 0x80000 },
        { P, "synchronize", 0x100000 }, { R, "delete", 0x10000 }, { S, "changePermissions", 0x40000 },
        // file and folder
        { P, "readData", 0x1 }, { P, "listDirectory", 0x1 }, { P, "writeData", 0x2 }, { P, "createFiles", 0x2 }, { P, "appendData", 0x4 },
        { P, "createSubdirectories", 0x4 }, { P, "readExtendedAttributes", 0x8 }, { P, "writeExtendedAttributes", 0x10 }, { P, "execute", 0x20 },
        { P, "traverse", 0x20 }, { P, "deleteChild", 0x40 }, { P, "readAttributes", 0x80 }, { P, "writeAttributes", 0x100 },
        { P, "read", 0x1200a9 }, { P, "modify", 0x1301bf }, { P, "full", 0x1f01ff },
        // registry
        { R, "queryValue", 0x1 }, { R, "setValue", 0x2 }, { R, "createSubkeys", 0x4 }, { R, "enumerateSubkeys", 0x8 }, { R, "notify", 0x10 },
        { R, "createLink", 0x20 }, { R, "keyRead", 0x20019 }, { R, "keyWrite", 0x20006 }, { R, "keyAll", 0xf003f },
        { R, "read", 0x20019 }, { R, "modify", 0x3001f }, { R, "full", 0xf003f },
        // service
        { S, "serviceQueryConfig", 0x1 }, { S, "serviceChangeConfig", 0x2 }, { S, "serviceQueryStatus", 0x4 }, { S, "serviceEnumerateDependents", 0x8 },
        { S, "serviceStart", 0x10 }, { S, "serviceStop", 0x20 }, { S, "servicePauseContinue", 0x40 }, { S, "serviceInterrogate", 0x80 },
        { S, "serviceUserDefinedControl", 0x100 }, { S, "start-stop", 0x201bd }, { S, "full", 0x10000000 },
    };

    [Theory]
    [MemberData(nameof(Masks))]
    public void Mask_PerRightPerTarget(PermissionTarget target, string right, uint expected)
    {
        Assert.True(PermissionRights.TryGetMask(target, right, out var mask));
        Assert.Equal(expected, mask);
        Assert.True(PermissionRights.TryGetMask(target, right.ToUpperInvariant(), out var upper));
        Assert.Equal(expected, upper);
    }

    [Theory]
    [InlineData(R, "readData")]
    [InlineData(R, "execute")]
    [InlineData(S, "writeData")]
    [InlineData(S, "keyRead")]
    [InlineData(S, "modify")]
    [InlineData(P, "setValue")]
    [InlineData(P, "serviceStart")]
    [InlineData(P, "start-stop")]
    [InlineData(P, "keyAll")]
    [InlineData(R, "serviceStop")]
    [InlineData(P, "nonsense")]
    public void Right_ThatDoesNotApplyToTheTarget_IsRejected(PermissionTarget target, string right)
    {
        Assert.False(PermissionRights.TryGetMask(target, right, out _));
        Assert.Null(PermissionRights.Canonical(target, right));
    }

    [Fact]
    public void Canonical_FixesCase() => Assert.Equal("genericRead", PermissionRights.Canonical(P, "GENERICREAD"));

    [Fact]
    public void ValidRights_ListsTheTargetVocabulary()
    {
        Assert.Contains("readData", PermissionRights.ValidRights(P));
        Assert.Contains("genericAll", PermissionRights.ValidRights(P));
        Assert.DoesNotContain("setValue", PermissionRights.ValidRights(P));
        Assert.Contains("setValue", PermissionRights.ValidRights(R));
        Assert.Contains("start-stop", PermissionRights.ValidRights(S));
    }

    [Theory]
    [InlineData(P, 0x1200a9u, "FRFX")]
    [InlineData(P, 0x1f01ffu, "FA")]
    [InlineData(P, 0x1301bfu, "0x1301bf")]
    [InlineData(P, 0x80000000u, "GR")]
    [InlineData(P, 0xC0010000u, "SDGWGR")]
    [InlineData(P, 0x100003u, "0x100003")]
    [InlineData(P, 0x10000u, "SD")]
    [InlineData(R, 0x20019u, "KR")]
    [InlineData(R, 0x3001fu, "KRKWSD")]
    [InlineData(R, 0xf003fu, "KA")]
    [InlineData(R, 0x6u, "0x6")]
    [InlineData(S, 0x201bdu, "CCLCSWRPWPLOCRRC")]
    [InlineData(S, 0x10000000u, "GA")]
    [InlineData(S, 0x30u, "RPWP")]
    [InlineData(S, 0x100000u, "0x100000")]
    public void ToSddl_ExactStringOrHex(PermissionTarget target, uint mask, string expected) =>
        Assert.Equal(expected, PermissionRights.ToSddl(target, mask));

    [Theory]
    [InlineData(P, 0x1200a9u)]
    [InlineData(P, 0xC0010000u)]
    [InlineData(P, 0x100003u)]
    [InlineData(R, 0x6u)]
    [InlineData(R, 0x3001fu)]
    [InlineData(S, 0x201bdu)]
    [InlineData(S, 0x30u)]
    public void ToSddl_RoundTripsThroughTheWindowsParser(PermissionTarget target, uint mask)
    {
        var sddl = SddlBuilder.Build(target, false, [new ResolvedGrant("BU", mask)]);
        var descriptor = new RawSecurityDescriptor(sddl);
        var ace = descriptor.DiscretionaryAcl!.OfType<CommonAce>().Single(a => a.SecurityIdentifier.Value == "S-1-5-32-545");
        Assert.Equal(mask, (uint)ace.AccessMask);
    }

    [Fact]
    public void Build_CombinesMixedListsPerAccount()
    {
        var sddl = SddlBuilder.Build(P, true,
        [
            new ResolvedGrant("WD", 0x80000000), new ResolvedGrant("WD", 0x40000000), new ResolvedGrant("WD", 0x10000),
            new ResolvedGrant("BU", 0x1), new ResolvedGrant("BU", 0x20),
        ]);
        Assert.Equal("D:(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x21;;;BU)(A;OICI;SDGWGR;;;WD)", sddl);
        _ = new RawSecurityDescriptor(sddl);
    }

    [Fact]
    public void Build_RegistryKeepsCiFlag()
    {
        var sddl = SddlBuilder.Build(R, true, [new ResolvedGrant("BU", 0x1 | 0x2 | 0x4)]);
        Assert.Equal("D:(A;CI;KA;;;SY)(A;CI;KA;;;BA)(A;CI;0x7;;;BU)", sddl);
    }

    [Theory]
    [InlineData("D:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)")]
    [InlineData("D:(A;;FA;;;SY)")]
    [InlineData("D:(A;;FA;;;<CONTOSO\\ops>)")]
    public void ValidateRaw_AcceptsGoodSddl(string sddl) => Assert.Null(SddlBuilder.ValidateRaw(sddl));

    [Theory]
    [InlineData("not sddl")]
    [InlineData("D:(A;;FA;;;)")]
    [InlineData("D:(Q;;FA;;;SY)")]
    public void ValidateRaw_ReturnsTheParserMessage(string sddl) => Assert.False(string.IsNullOrWhiteSpace(SddlBuilder.ValidateRaw(sddl)));

    [Theory]
    [InlineData("D:(A;;FA;;;[ACCOUNT])")]
    [InlineData("D:(A;;FA;;;SY)[X]")]
    public void ValidateRaw_RejectsPropertyReferences(string sddl) => Assert.Contains("'['", SddlBuilder.ValidateRaw(sddl));

    [Fact]
    public void NonAdminWriters_NamesTheTrusteesThatCanChangeWhatPrivilegedCodeUses()
    {
        Assert.Empty(SddlBuilder.NonAdminWriters("D:(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;FRFX;;;BU)"));
        Assert.Empty(SddlBuilder.NonAdminWriters($"D:(A;OICI;FA;;;SY)(A;OICI;FA;;;{SddlBuilder.ServiceSid("Svc")})(A;OICI;FA;;;LS)(A;OICI;FA;;;NS)"));
        Assert.Equal(["Users or a named account"], SddlBuilder.NonAdminWriters("D:(A;OICI;0x1301bf;;;BU)"));
        Assert.Equal(["Everyone", "Authenticated Users", "Interactive"], SddlBuilder.NonAdminWriters("D:(A;OICI;FA;;;WD)(A;OICI;GW;;;AU)(A;OICI;FA;;;IU)"));
        Assert.Equal(["Users or a named account"], SddlBuilder.NonAdminWriters(@"D:(A;OICI;FA;;;<CONTOSO\ops>)"));
        Assert.Empty(SddlBuilder.NonAdminWriters("D:(D;OICI;FA;;;BU)"));
        Assert.Empty(SddlBuilder.NonAdminWriters("not sddl"));
    }

    [Theory]
    [InlineData("SY", false)]
    [InlineData("BA", false)]
    [InlineData("LS", false)]
    [InlineData("NS", false)]
    [InlineData("S-1-5-18", false)]
    [InlineData("S-1-5-80-1-2-3-4-5", false)]
    [InlineData("BU", true)]
    [InlineData("WD", true)]
    [InlineData("AU", true)]
    [InlineData("IU", true)]
    [InlineData(@"<CONTOSO\ops>", true)]
    [InlineData("S-1-5-21-1-2-3-1001", true)]
    public void IsNonAdminTrustee_CoversUsersEveryoneAndExplicitAccounts(string trustee, bool expected) =>
        Assert.Equal(expected, SddlBuilder.IsNonAdminTrustee(trustee));

    [Fact]
    public void LockoutRisk_ProtectedDaclNeedsSystemAndAdministrators()
    {
        Assert.Null(SddlBuilder.LockoutRisk(P, "D:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)"));
        Assert.Equal("Administrators", SddlBuilder.LockoutRisk(P, "D:P(A;OICI;FA;;;SY)"));
        Assert.Equal("SYSTEM and Administrators", SddlBuilder.LockoutRisk(P, "D:P(A;OICI;FRFX;;;SY)(A;OICI;FRFX;;;BA)"));
        Assert.Null(SddlBuilder.LockoutRisk(P, "D:(A;OICI;FA;;;BU)"));
        Assert.Null(SddlBuilder.LockoutRisk(P, "D:P(A;;FA;;;[ACCOUNT])"));
        Assert.Null(SddlBuilder.LockoutRisk(S, "D:P(A;;GA;;;SY)(A;;GA;;;BA)"));
    }
}
