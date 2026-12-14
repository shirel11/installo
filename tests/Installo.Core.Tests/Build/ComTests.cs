using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Model;

namespace Installo.Core.Tests.Build;

/// <summary>Registry rows planned for the <c>com</c> section.</summary>
public sealed class ComTests : BuildTestBase
{
    private static readonly Guid Clsid = Guid.Parse("6C0F7A1E-3D52-4B8A-9E14-0A7B5C2D8F31");
    private static readonly Guid Lib = Guid.Parse("1B2C3D4E-5F60-4718-8A9B-0C1D2E3F4A5B");
    private static readonly Guid Iid = Guid.Parse("2C3D4E5F-6071-4829-9BAC-1D2E3F4A5B6C");

    public ComTests()
    {
        var app = Path.Combine(Project, "app");
        File.WriteAllText(Path.Combine(app, "Server.dll"), "not a real dll");
        File.WriteAllText(Path.Combine(app, "Server.tlb"), "not a real tlb");
        Directory.CreateDirectory(Path.Combine(app, "help"));
        File.WriteAllText(Path.Combine(app, "help", "server.chm"), "help");
    }

    private InstalloProject WithCom(ComSpec com, Func<InstalloProject, InstalloProject>? change = null) =>
        NewProject(p => (change is null ? p : change(p)) with { Com = com });

    private static string Braced(Guid id) => "{" + id.ToString().ToUpperInvariant() + "}";

    /// <summary>Registry rows as "root|key|name|value|component", sorted.</summary>
    private static List<string> Registry(string msi) =>
        Query(msi, "SELECT `Root`, `Key`, `Name`, `Value`, `Component_` FROM `Registry`", 5)
            .Select(r => $"{r[0]}|{r[1]}|{r[2]}|{r[3]}|{r[4]}").Where(r => r.Contains("CLSID", StringComparison.Ordinal) || r.Contains("TypeLib", StringComparison.Ordinal)
                || r.Contains("Interface", StringComparison.Ordinal) || r.Contains("Acme.", StringComparison.Ordinal)).Order().ToList();

    private static string? Value(List<string> rows, string key, string name)
    {
        var match = rows.Select(r => r.Split('|')).Where(p => p[1] == key && p[2] == name).ToList();
        return match.Count == 0 ? null : match.Single()[3];
    }

    private static ComClassSpec Class() =>
        new(Clsid, "Server.dll", ComServerType.InprocServer32, ComThreadingModel.Both, "Acme.Widget.1", "Acme.Widget", "Widget class", Lib);

    private static ComTypeLibSpec TypeLib() => new(Lib, "Server.tlb", 2, 10, 1033, "Widgets", "help");

    [Fact]
    public void InprocClassRows()
    {
        var msi = BuildOk(WithCom(new ComSpec { Classes = [Class()] })).OutputPath!;
        var rows = Registry(msi);
        var key = $@"CLSID\{Braced(Clsid)}";

        Assert.All(rows, r => Assert.StartsWith("0|", r, StringComparison.Ordinal)); // HKCR
        Assert.Equal("Widget class", Value(rows, key, "@"));
        var component = rows.Single(r => r.Contains(key + @"\InprocServer32|@|", StringComparison.Ordinal)).Split('|')[4];
        var fileKey = Query(msi, "SELECT `File` FROM `File` WHERE `Component_` = '" + component + "'", 1).Single()[0];
        Assert.Equal($"[#{fileKey}]", Value(rows, key + @"\InprocServer32", "@"));
        Assert.Equal("Both", Value(rows, key + @"\InprocServer32", "ThreadingModel"));
        Assert.Equal(Braced(Lib), Value(rows, key + @"\TypeLib", "@"));
        Assert.Equal("Acme.Widget.1", Value(rows, key + @"\ProgID", "@"));
        Assert.Equal("Acme.Widget", Value(rows, key + @"\VersionIndependentProgID", "@"));
        Assert.Equal(Braced(Clsid), Value(rows, "Acme.Widget.1\\CLSID", "@"));
        Assert.Equal(Braced(Clsid), Value(rows, "Acme.Widget\\CLSID", "@"));
        Assert.Equal("Acme.Widget.1", Value(rows, "Acme.Widget\\CurVer", "@"));
        // All rows live in the component of the server file, so they follow the file's install and uninstall.
        Assert.All(rows, r => Assert.Equal(component, r.Split('|')[4]));
    }

    [Fact]
    public void LocalServerIsQuoted()
    {
        var local = new ComClassSpec(Clsid, "Tool.exe", ComServerType.LocalServer32);
        var rows = Registry(BuildOk(WithCom(new ComSpec { Classes = [local] })).OutputPath!);
        var value = Value(rows, $@"CLSID\{Braced(Clsid)}\LocalServer32", "@")!;
        Assert.StartsWith("\"[#", value, StringComparison.Ordinal);
        Assert.EndsWith("]\"", value, StringComparison.Ordinal);
        Assert.DoesNotContain(rows, r => r.Contains("InprocServer32", StringComparison.Ordinal));
    }

    [Fact]
    public void DotNetClassUsesMscoree()
    {
        var net = new ComClassSpec(Clsid, "Server.dll", ComServerType.InprocServer32, ComThreadingModel.Apartment, "Acme.Net.1", null, null, null,
            true, "Acme, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null", "Acme.Widget");
        var result = BuildOk(WithCom(new ComSpec { Classes = [net] }));
        var rows = Registry(result.OutputPath!);
        var server = $@"CLSID\{Braced(Clsid)}\InprocServer32";

        Assert.Equal("mscoree.dll", Value(rows, server, "@"));
        Assert.Equal("Apartment", Value(rows, server, "ThreadingModel"));
        Assert.Equal("Acme.Widget", Value(rows, server, "Class"));
        Assert.Equal("Acme, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null", Value(rows, server, "Assembly"));
        Assert.Equal("v4.0.30319", Value(rows, server, "RuntimeVersion"));
        Assert.StartsWith("file:///[#", Value(rows, server, "CodeBase"), StringComparison.Ordinal);
        Assert.Contains(rows, r => r.Contains(@"Implemented Categories\{62C8FE65-4EBB-45E7-B440-6E39B2CDBF29}|+|", StringComparison.Ordinal));
        Assert.Contains(result.Diagnostics, d => d.Code == ComCodes.DotNetClass && d.Severity == Severity.Info);
    }

    [Fact]
    public void TypeLibAndInterfaceRows()
    {
        var msi = BuildOk(WithCom(new ComSpec
        {
            TypeLibs = [TypeLib()],
            Interfaces = [new ComInterfaceSpec(Iid, "IWidget", Lib)],
        })).OutputPath!;
        var rows = Registry(msi);
        var key = $@"TypeLib\{Braced(Lib)}\2.A";

        Assert.Equal("Widgets", Value(rows, key, "@"));
        Assert.StartsWith("[#", Value(rows, key + @"\409\win64", "@"), StringComparison.Ordinal);
        Assert.Equal("0", Value(rows, key + @"\FLAGS", "@"));
        Assert.Equal(@"[INSTALLDIR]help\", Value(rows, key + @"\HELPDIR", "@"));

        var iface = $@"Interface\{Braced(Iid)}";
        Assert.Equal("IWidget", Value(rows, iface, "@"));
        Assert.Equal("{00020424-0000-0000-C000-000000000046}", Value(rows, iface + @"\ProxyStubClsid32", "@"));
        Assert.Equal(Braced(Lib), Value(rows, iface + @"\TypeLib", "@"));
        Assert.Equal("2.A", Value(rows, iface + @"\TypeLib", "Version"));
    }

    [Fact]
    public void X86UsesWin32AndCustomProxyStub()
    {
        var custom = Guid.Parse("3D4E5F60-7182-493A-ACBD-2E3F4A5B6C7D");
        var msi = BuildOk(WithCom(
            new ComSpec { TypeLibs = [TypeLib()], Interfaces = [new ComInterfaceSpec(Iid, "IWidget", Lib, custom)] },
            p => p with { Platform = Platform.X86 })).OutputPath!;
        var rows = Registry(msi);
        Assert.NotNull(Value(rows, $@"TypeLib\{Braced(Lib)}\2.A\409\win32", "@"));
        Assert.Equal(Braced(custom), Value(rows, $@"Interface\{Braced(Iid)}\ProxyStubClsid32", "@"));
    }

    [Fact]
    public void PerUserWritesHkcuSoftwareClasses()
    {
        var result = BuildOk(WithCom(new ComSpec { Classes = [Class()], TypeLibs = [TypeLib()] },
            p => p with { Scope = InstallScope.PerUser, InstallDir = @"[ProgramFiles]\Test App" }));
        var rows = Registry(result.OutputPath!);
        Assert.All(rows, r => Assert.StartsWith("1|Software\\Classes\\", r, StringComparison.Ordinal));
        Assert.Contains(rows, r => r.Contains($@"Software\Classes\CLSID\{Braced(Clsid)}\InprocServer32", StringComparison.Ordinal));
        Assert.Contains(result.Diagnostics, d => d.Code == ComCodes.PerUserCom && d.Severity == Severity.Info);
    }

    [Fact]
    public void DualUsesHkmu()
    {
        var rows = Registry(BuildOk(WithCom(new ComSpec { Classes = [Class()] }, p => p with { Scope = InstallScope.Dual })).OutputPath!);
        Assert.All(rows, r => Assert.StartsWith("-1|Software\\Classes\\", r, StringComparison.Ordinal));
    }

    [Fact]
    public void PerMachineHasNoPerUserInfo()
    {
        var result = BuildOk(WithCom(new ComSpec { Classes = [Class()] }));
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == ComCodes.PerUserCom);
    }

    [Fact]
    public void NoComMeansNoRows()
    {
        var msi = BuildOk(NewProject()).OutputPath!;
        Assert.True(!MsiHasTable(msi, "Registry") || Registry(msi).Count == 0);
    }

    [Fact]
    public void ServerFileMustBeInstalled()
    {
        var missing = new ComClassSpec(Clsid, "missing.dll", ComServerType.InprocServer32);
        Assert.Contains(Errors(Build(WithCom(new ComSpec { Classes = [missing] }))), d => d.Code == ComCodes.FileNotInstalled);

        var lib = new ComTypeLibSpec(Lib, "missing.tlb", 1, 0);
        Assert.Contains(Errors(Build(WithCom(new ComSpec { TypeLibs = [lib] }))), d => d.Code == ComCodes.FileNotInstalled);
    }

    [Fact]
    public void DuplicateProgIdIsAnError()
    {
        var a = new ComClassSpec(Clsid, "Server.dll", ComServerType.InprocServer32, ProgId: "Acme.Widget.1");
        var b = new ComClassSpec(Guid.NewGuid(), "Server.dll", ComServerType.InprocServer32, ProgId: "acme.widget.1");
        Assert.Contains(Errors(Build(WithCom(new ComSpec { Classes = [a, b] }))), d => d.Code == ComCodes.DuplicateProgId);
    }
}
