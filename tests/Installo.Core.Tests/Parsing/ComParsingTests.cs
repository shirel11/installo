using Installo.Core.Build;
using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Parsing;

namespace Installo.Core.Tests.Parsing;

public class ComParsingTests
{
    private const string Code = "8F3C2A64-5B1D-4E7A-9C0B-2D6E1A4F7B93";
    private const string Clsid = "6C0F7A1E-3D52-4B8A-9E14-0A7B5C2D8F31";
    private const string Lib = "1B2C3D4E-5F60-4718-8A9B-0C1D2E3F4A5B";
    private const string ClsidBraced = "{" + Clsid + "}";
    private const string ClsidLowerBraced = "{6c0f7a1e-3d52-4b8a-9e14-0a7b5c2d8f31}";
    private const string Iid = "2C3D4E5F-6071-4829-9BAC-1D2E3F4A5B6C";

    private static ParseResult Parse(string extra) =>
        ProjectParser.Parse(($$"""
            product:
              name: App
              manufacturer: Acme
              version: 1.0.0
              upgradeCode: {{Code}}
            files:
              - source: bin
            {{extra}}
            """).ReplaceLineEndings("\n"), Path.Combine(Path.GetTempPath(), "installo-tests", "installo.yaml"));

    private static Diagnostic Single(ParseResult r, string code)
    {
        var matches = r.Diagnostics.Where(d => d.Code == code).ToList();
        Assert.True(matches.Count == 1, $"Expected one {code}, got: {string.Join(" | ", r.Diagnostics)}");
        return matches[0];
    }

    [Fact]
    public void Default_is_empty()
    {
        Assert.True(Parse("").Project!.Com.IsEmpty);
    }

    [Fact]
    public void Full_section()
    {
        var result = Parse($$"""
            com:
              typeLibs:
                - { id: "{{Lib}}", file: Server.dll, version: "2.10", language: 1033, description: Widgets, helpDirectory: help }
              classes:
                - clsid: "{{ClsidBraced}}"
                  file: Server.dll
                  threadingModel: both
                  progId: Acme.Widget.1
                  versionIndependentProgId: Acme.Widget
                  description: Widget class
                  typeLib: {{Lib}}
              interfaces:
                - { iid: "{{Iid}}", name: IWidget, typeLib: "{{Lib}}" }
            """);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);
        var com = result.Project!.Com;
        var cls = Assert.Single(com.Classes);
        Assert.Equal(Guid.Parse(Clsid), cls.Clsid);
        Assert.Equal(ComServerType.InprocServer32, cls.Type);
        Assert.Equal(ComThreadingModel.Both, cls.ThreadingModel);
        Assert.Equal("Acme.Widget.1", cls.ProgId);
        Assert.Equal(Guid.Parse(Lib), cls.TypeLib);
        var lib = Assert.Single(com.TypeLibs);
        Assert.Equal((2, 10, 1033), (lib.Major, lib.Minor, lib.Language));
        Assert.Equal("help", lib.HelpDirectory);
        var iface = Assert.Single(com.Interfaces);
        Assert.Null(iface.ProxyStub);
    }

    [Fact]
    public void Defaults_follow_the_extension_and_threading_model_is_apartment()
    {
        var result = Parse($$"""
            com:
              classes:
                - { clsid: "{{Clsid}}", file: Server.ocx }
                - { clsid: "{{Guid.NewGuid()}}", file: Host.exe }
            """);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);
        var classes = result.Project!.Com.Classes;
        Assert.Equal(ComServerType.InprocServer32, classes[0].Type);
        Assert.Equal(ComThreadingModel.Apartment, classes[0].ThreadingModel);
        Assert.Equal(ComServerType.LocalServer32, classes[1].Type);
    }

    [Fact]
    public void DotNet_class()
    {
        var result = Parse($$"""
            com:
              classes:
                - { clsid: "{{Clsid}}", file: Acme.dll, dotnet: true, assembly: "Acme, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null", class: Acme.Widget, runtimeVersion: v4.0.30319 }
            """);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == Severity.Error);
        var cls = Assert.Single(result.Project!.Com.Classes);
        Assert.True(cls.DotNet);
        Assert.Equal("Acme.Widget", cls.Class);
    }

    [Fact]
    public void DotNet_fields_must_fit()
    {
        Single(Parse($"com:\n  classes:\n    - {{ clsid: \"{Clsid}\", file: A.dll, dotnet: true }}"), ComCodes.DotNetFields);
        Single(Parse($"com:\n  classes:\n    - {{ clsid: \"{Clsid}\", file: A.dll, class: X }}"), ComCodes.DotNetFields);
        Single(Parse($"com:\n  classes:\n    - {{ clsid: \"{Clsid}\", file: A.exe, dotnet: true, assembly: A, class: X }}"), ComCodes.DotNetFields);
    }

    [Fact]
    public void Errors_have_codes()
    {
        Single(Parse("com:\n  classes:\n    - { clsid: nope, file: A.dll }"), ComCodes.InvalidOrDuplicateId);
        Single(Parse($"com:\n  classes:\n    - {{ clsid: \"{Clsid}\", file: '..\\A.dll' }}"), ComCodes.InvalidFile);
        Single(Parse($"com:\n  classes:\n    - {{ clsid: \"{Clsid}\", file: A.dll, progId: NoDot }}"), ComCodes.InvalidProgId);
        Single(Parse($"com:\n  classes:\n    - {{ clsid: \"{Clsid}\", file: A.dll, versionIndependentProgId: Acme.Widget }}"), ComCodes.InvalidProgId);
        Single(Parse($"com:\n  classes:\n    - {{ clsid: \"{Clsid}\", file: A.dll, type: localServer32 }}"), ComCodes.ServerTypeMismatch);
        Single(Parse($"com:\n  classes:\n    - {{ clsid: \"{Clsid}\", file: A.txt }}"), ComCodes.ServerTypeMismatch);
        Single(Parse($"com:\n  classes:\n    - {{ clsid: \"{Clsid}\", file: A.exe, threadingModel: free }}"), ComCodes.ThreadingModelOnLocalServer);
        Single(Parse($"com:\n  classes:\n    - {{ clsid: \"{Clsid}\", file: A.dll, typeLib: \"{Lib}\" }}"), ComCodes.UnknownTypeLib);
        Single(Parse($"com:\n  typeLibs:\n    - {{ id: \"{Lib}\", file: A.tlb, version: \"1\" }}"), ComCodes.InvalidTypeLibVersion);
        Single(Parse($"com:\n  typeLibs:\n    - {{ id: \"{Lib}\", file: A.tlb, version: \"1.70000\" }}"), ComCodes.InvalidTypeLibVersion);
        Single(Parse($"com:\n  interfaces:\n    - {{ iid: \"{Iid}\", name: IX }}"), ComCodes.InterfaceIncomplete);
        Single(Parse($"com:\n  interfaces:\n    - {{ iid: \"{Iid}\", name: IX, typeLib: \"{Lib}\" }}"), ComCodes.UnknownTypeLib);
    }

    [Fact]
    public void Duplicate_ids_are_errors()
    {
        var result = Parse($$"""
            com:
              classes:
                - { clsid: "{{Clsid}}", file: A.dll }
                - { clsid: "{ClsidLowerBraced}", file: B.dll }
            """);
        Single(result, ComCodes.InvalidOrDuplicateId);
    }

    [Fact]
    public void Unknown_keys_and_required_fields()
    {
        Assert.Contains(Parse("com:\n  oops: []").Diagnostics, d => d.Code == ParseCodes.UnknownKey);
        Assert.Contains(Parse("com:\n  classes:\n    - { file: A.dll }").Diagnostics, d => d.Code == ParseCodes.MissingField);
    }
}
