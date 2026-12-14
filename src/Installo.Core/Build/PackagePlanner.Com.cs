using Installo.Core.Diagnostics;
using Installo.Core.Model;
using Installo.Core.Msi.Schema;

namespace Installo.Core.Build;

/// <summary>COM classes, type libraries and interfaces (<c>com:</c> in the YAML file).</summary>
/// <remarks>
/// Registered the way WiX <c>heat</c> does it: plain Registry rows, no SelfReg table and no <c>regsvr32</c> at install time. Every row belongs to the
/// component of the server file (the file of the class, or of the type library), so the registration is installed, repaired and removed together
/// with the file, and <c>[#fileKey]</c> always points to the installed file. Per-machine packages write under <c>HKEY_CLASSES_ROOT</c> (root 0),
/// per-user packages under <c>HKCU\Software\Classes</c>, dual-purpose packages under <c>HKMU\Software\Classes</c> (follows ALLUSERS).
/// Bitness: a 64-bit package (x64, arm64) has 64-bit components and writes the 64-bit registry view, with <c>win64</c> type library keys; an x86 package
/// writes the 32-bit view (on 64-bit Windows: <c>Wow6432Node</c>) with <c>win32</c> keys, so only 32-bit clients see it.
/// A .NET class is registered like <c>regasm /codebase</c>: <c>InprocServer32</c> is <c>mscoree.dll</c> with Class, Assembly, RuntimeVersion and CodeBase.
/// </remarks>
internal sealed partial class PackagePlanner
{
    private const string ComDotNetCategory = "{62C8FE65-4EBB-45E7-B440-6E39B2CDBF29}";

    private int _comRows;

    private (int Root, string Prefix) ComRoot => _project.Scope switch
    {
        InstallScope.PerUser => (1, @"Software\Classes\"),
        InstallScope.Dual => (-1, @"Software\Classes\"),
        _ => (0, ""),
    };

    private void BuildCom()
    {
        var com = _project.Com;
        if (com.IsEmpty)
        {
            return;
        }

        if (_project.Scope != InstallScope.PerMachine)
        {
            Report(Severity.Info, ComCodes.PerUserCom,
                "COM entries of a per-user package are written under HKEY_CURRENT_USER\\Software\\Classes: only the installing user (and processes that run as that user) can create these objects. Services, other users and elevated processes of another account do not see them. Use a per-machine package for a server that others must use.");
        }

        CheckComProgIds(com);
        foreach (var spec in com.Classes)
        {
            BuildComClass(spec);
        }

        foreach (var spec in com.TypeLibs)
        {
            BuildComTypeLib(spec);
        }

        foreach (var spec in com.Interfaces)
        {
            BuildComInterface(spec);
        }
    }

    private void CheckComProgIds(ComSpec com)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var spec in com.Classes)
        {
            foreach (var progId in new[] { spec.ProgId, spec.VersionIndependentProgId }.Where(p => p is not null))
            {
                if (!seen.Add(progId!))
                {
                    Report(Severity.Error, ComCodes.DuplicateProgId, $"The ProgId '{progId}' is registered by more than one COM class. Each ProgId and version independent ProgId can name one class.");
                }
            }
        }
    }

    private void BuildComClass(ComClassSpec spec)
    {
        var what = $"The COM class {Braced(spec.Clsid)}";
        if (!FindComFile(spec.File, what, out var file))
        {
            return;
        }

        var (root, prefix) = ComRoot;
        var rows = new ComRows(this, root, file.ComponentId);
        var clsid = Braced(spec.Clsid);
        var key = $@"{prefix}CLSID\{clsid}";
        var path = $"[#{file.Key}]";

        if (spec.Description is not null)
        {
            rows.Add(key, null, ShellText(spec.Description));
        }

        if (spec.Type == ComServerType.LocalServer32)
        {
            rows.Add(key + @"\LocalServer32", null, $"\"{path}\"");
        }
        else if (spec.DotNet)
        {
            var server = key + @"\InprocServer32";
            rows.Add(server, null, "mscoree.dll");
            rows.Add(server, "ThreadingModel", spec.ThreadingModel.ToString());
            rows.Add(server, "Class", ShellText(spec.Class!));
            rows.Add(server, "Assembly", ShellText(spec.Assembly!));
            rows.Add(server, "RuntimeVersion", ShellText(spec.RuntimeVersion ?? "v4.0.30319"));
            rows.Add(server, "CodeBase", "file:///" + path);
            rows.Add($@"{key}\Implemented Categories\{ComDotNetCategory}", null, null);
            Report(Severity.Info, ComCodes.DotNetClass,
                $"{what} is a .NET class registered through mscoree.dll with a CodeBase. The type must be COM visible ([ComVisible(true)]) and 'assembly' and 'class' must match the assembly exactly; Installo does not read the assembly.");
        }
        else
        {
            var server = key + @"\InprocServer32";
            rows.Add(server, null, path);
            rows.Add(server, "ThreadingModel", spec.ThreadingModel.ToString());
        }

        if (spec.TypeLib is { } typeLib)
        {
            rows.Add(key + @"\TypeLib", null, Braced(typeLib));
        }

        if (spec.ProgId is not null)
        {
            rows.Add(key + @"\ProgID", null, spec.ProgId);
            AddProgId(rows, prefix + spec.ProgId, spec.Description, clsid);
        }

        if (spec.VersionIndependentProgId is not null)
        {
            rows.Add(key + @"\VersionIndependentProgID", null, spec.VersionIndependentProgId);
            AddProgId(rows, prefix + spec.VersionIndependentProgId, spec.Description, clsid);
            if (spec.ProgId is not null)
            {
                rows.Add($@"{prefix}{spec.VersionIndependentProgId}\CurVer", null, spec.ProgId);
            }
        }
    }

    private static void AddProgId(ComRows rows, string key, string? description, string clsid)
    {
        if (description is not null)
        {
            rows.Add(key, null, ShellText(description));
        }

        rows.Add(key + @"\CLSID", null, clsid);
    }

    private void BuildComTypeLib(ComTypeLibSpec spec)
    {
        if (!FindComFile(spec.File, $"The type library {Braced(spec.Id)}", out var file))
        {
            return;
        }

        var (root, prefix) = ComRoot;
        var rows = new ComRows(this, root, file.ComponentId);
        var version = TypeLibVersion(spec.Major, spec.Minor);
        var key = $@"{prefix}TypeLib\{Braced(spec.Id)}\{version}";
        if (spec.Description is not null)
        {
            rows.Add(key, null, ShellText(spec.Description));
        }

        rows.Add($@"{key}\{spec.Language:X}\{(Is64Bit ? "win64" : "win32")}", null, $"[#{file.Key}]");
        rows.Add(key + @"\FLAGS", null, "0");
        if (spec.HelpDirectory is not null)
        {
            rows.Add(key + @"\HELPDIR", null, "[INSTALLDIR]" + Names.EscapeFormatted(Names.NormalizeRelative(spec.HelpDirectory)) + @"\");
        }
    }

    private void BuildComInterface(ComInterfaceSpec spec)
    {
        var library = _project.Com.TypeLibs.First(t => t.Id == spec.TypeLib);
        if (FindFile(library.File) is not { } file)
        {
            return; // the type library reports the missing file
        }

        var (root, prefix) = ComRoot;
        var rows = new ComRows(this, root, file.ComponentId);
        var key = $@"{prefix}Interface\{Braced(spec.Iid)}";
        var proxy = Braced(spec.ProxyStub ?? ComInterfaceSpec.AutomationProxyStub);
        rows.Add(key, null, ShellText(spec.Name));
        rows.Add(key + @"\ProxyStubClsid", null, proxy);
        rows.Add(key + @"\ProxyStubClsid32", null, proxy);
        rows.Add(key + @"\TypeLib", null, Braced(spec.TypeLib));
        rows.Add(key + @"\TypeLib", "Version", TypeLibVersion(library.Major, library.Minor));
    }

    private bool FindComFile(string path, string what, out FileEntry file)
    {
        file = FindFile(path)!;
        if (file is null)
        {
            Report(Severity.Error, ComCodes.FileNotInstalled,
                $"{what} uses '{path}', which is not among the installed files. Use the path relative to the install folder (for example bin\\Server.dll) and make sure it is part of 'files'.");
            return false;
        }

        return true;
    }

    private static string Braced(Guid id) => "{" + id.ToString().ToUpperInvariant() + "}";

    // Type library versions are hexadecimal in the registry.
    private static string TypeLibVersion(int major, int minor) => $"{major:X}.{minor:X}";

    /// <summary>Adds the Registry rows of one COM entry to the component of its file.</summary>
    private sealed class ComRows(PackagePlanner planner, int root, string componentId)
    {
        public void Add(string key, string? valueName, string? value)
        {
            // A null value without a name is the "+" row that creates the key (and removes it again when empty).
            var name = valueName ?? (value is null ? "+" : "@");
            var id = planner.Claim(planner._otherIds, "reg_com_" + ++planner._comRows);
            planner._rows.Add(MsiTables.Registry, id, root, key, name, value, componentId);
        }
    }
}
