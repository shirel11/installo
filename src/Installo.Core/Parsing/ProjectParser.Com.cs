using System.Globalization;
using System.Text.RegularExpressions;
using Installo.Core.Build;
using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

// Reader for the optional 'com' section: classes, typeLibs, interfaces.
public static partial class ProjectParser
{
    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]*(\.[A-Za-z0-9_]+)+$")]
    private static partial Regex ComProgIdRegex();

    private static readonly string[] ComInprocExtensions = [".dll", ".ocx"];

    private static ComSpec ReadCom(ParseContext ctx, YamlMappingNode? node)
    {
        if (node is null)
        {
            return new ComSpec();
        }

        var map = new MapReader(ctx, node, "com", "classes", "typeLibs", "interfaces");
        var typeLibSeq = map.Seq("typeLibs");
        var typeLibIds = new HashSet<Guid>();
        var typeLibs = ReadList(typeLibSeq, n => ReadComTypeLib(ctx, n, typeLibIds));
        var known = typeLibs.Select(t => t.Id).ToHashSet();
        var classIds = new HashSet<Guid>();
        var classes = ReadList(map.Seq("classes"), n => ReadComClass(ctx, n, classIds, known));
        var interfaceIds = new HashSet<Guid>();
        var interfaces = ReadList(map.Seq("interfaces"), n => ReadComInterface(ctx, n, interfaceIds, known));
        return new ComSpec { Classes = classes, TypeLibs = typeLibs, Interfaces = interfaces };
    }

    /// <summary>Reads a GUID field. Returns null (after an error for a bad value, or INS1003 when required) when there is none.</summary>
    private static Guid? ReadComGuid(ParseContext ctx, MapReader map, string key, bool required, ISet<Guid>? seen = null)
    {
        var text = map.String(key, required);
        if (text is null)
        {
            return null;
        }

        if (!Guid.TryParse(text, out var id) || id == Guid.Empty)
        {
            ctx.Error(ComCodes.InvalidOrDuplicateId, $"'{map.Path}.{key}' value '{text}' is not a valid GUID. Example: {Guid.NewGuid().ToString().ToUpperInvariant()}", map.Get(key)!);
            return null;
        }

        if (seen is not null && !seen.Add(id))
        {
            ctx.Error(ComCodes.InvalidOrDuplicateId, $"The id {id.ToString().ToUpperInvariant()} is used more than once in '{map.Path}.{key}'.", map.Get(key)!);
            return null;
        }

        return id;
    }

    private static string? ReadComFile(ParseContext ctx, MapReader map, string key, bool required)
    {
        var file = map.String(key, required);
        if (file is not null && !IsValidIniFile(file))
        {
            ctx.Error(ComCodes.InvalidFile,
                $"Invalid path '{file}' in '{map.Path}.{key}'. Use a path relative to the install folder (for example bin\\Server.dll): no drive, no '..', and none of : * ? \" < > | [ ].", map.Get(key)!);
            return null;
        }

        return file;
    }

    private static ComClassSpec? ReadComClass(ParseContext ctx, YamlNode item, ISet<Guid> seen, ISet<Guid> typeLibs)
    {
        if (!AsMap(ctx, item, "com.classes", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "com.classes[]", "clsid", "file", "type", "threadingModel", "progId", "versionIndependentProgId",
            "description", "typeLib", "dotnet", "assembly", "class", "runtimeVersion");
        var clsid = ReadComGuid(ctx, map, "clsid", true, seen);
        var file = ReadComFile(ctx, map, "file", true);
        var typeLib = ReadComGuid(ctx, map, "typeLib", false);
        if (typeLib is { } lib && !typeLibs.Contains(lib))
        {
            ctx.Error(ComCodes.UnknownTypeLib, $"The typeLib {lib.ToString().ToUpperInvariant()} is not declared in 'com.typeLibs'.", map.Get("typeLib")!);
            typeLib = null;
        }

        var ok = clsid is not null && file is not null && (map.Get("typeLib") is null || typeLib is not null);
        var dotNet = map.Bool("dotnet", false);
        var assembly = map.String("assembly");
        var className = map.String("class");
        var runtime = map.String("runtimeVersion");

        var type = ReadComServerType(ctx, map, file, dotNet, ref ok);
        var threadingNode = map.Get("threadingModel");
        var threading = map.Enum("threadingModel", ComThreadingModel.Apartment);
        if (threadingNode is not null && type == ComServerType.LocalServer32)
        {
            ctx.Error(ComCodes.ThreadingModelOnLocalServer, "'threadingModel' applies to in-process servers (DLL). A local server (EXE) has no threading model.", threadingNode);
            ok = false;
        }

        if (dotNet)
        {
            if (assembly is null || className is null)
            {
                ctx.Error(ComCodes.DotNetFields, "A .NET class ('dotnet: true') needs 'assembly' (full assembly name) and 'class' (full type name).", node);
                ok = false;
            }
        }
        else if (assembly is not null || className is not null || runtime is not null)
        {
            ctx.Error(ComCodes.DotNetFields, "'assembly', 'class' and 'runtimeVersion' are for .NET classes: add 'dotnet: true', or remove them.", (map.Get("assembly") ?? map.Get("class") ?? map.Get("runtimeVersion"))!);
            ok = false;
        }

        var progId = ReadComProgId(ctx, map, "progId", ref ok);
        var viProgId = ReadComProgId(ctx, map, "versionIndependentProgId", ref ok);
        if (viProgId is not null && progId is null && map.Get("progId") is null)
        {
            ctx.Error(ComCodes.InvalidProgId, "'versionIndependentProgId' needs 'progId'.", map.Get("versionIndependentProgId")!);
            ok = false;
        }

        return ok
            ? new ComClassSpec(clsid!.Value, file!, type, threading, progId, viProgId, map.String("description"), typeLib, dotNet, assembly, className, runtime)
            : null;
    }

    private static ComServerType ReadComServerType(ParseContext ctx, MapReader map, string? file, bool dotNet, ref bool ok)
    {
        var extension = file is null ? "" : Path.GetExtension(file).ToLowerInvariant();
        var typeNode = map.Get("type");
        var type = map.Enum("type", ComServerType.InprocServer32);
        if (typeNode is null)
        {
            if (file is null)
            {
                return ComServerType.InprocServer32;
            }

            if (extension == ".exe")
            {
                type = ComServerType.LocalServer32;
            }
            else if (!ComInprocExtensions.Contains(extension))
            {
                ctx.Error(ComCodes.ServerTypeMismatch,
                    $"Cannot tell the server type of '{file}'. Set 'type' to inprocServer32 (.dll, .ocx) or localServer32 (.exe).", map.Get("file")!);
                ok = false;
            }
        }
        else if (file is not null)
        {
            var expected = type == ComServerType.LocalServer32 ? [".exe"] : ComInprocExtensions;
            if (!expected.Contains(extension))
            {
                ctx.Error(ComCodes.ServerTypeMismatch,
                    $"'{MapReader.Display(type)}' needs {string.Join(" or ", expected)} but the file is '{file}'.", typeNode);
                ok = false;
            }
        }

        if (dotNet && type == ComServerType.LocalServer32)
        {
            ctx.Error(ComCodes.DotNetFields, "A .NET class is loaded in process: use an inprocServer32 .dll, not a localServer32.", map.Get("dotnet")!);
            ok = false;
        }

        return type;
    }

    private static string? ReadComProgId(ParseContext ctx, MapReader map, string key, ref bool ok)
    {
        var text = map.String(key);
        if (text is not null && (text.Length > 39 || !ComProgIdRegex().IsMatch(text)))
        {
            ctx.Error(ComCodes.InvalidProgId,
                $"Invalid {key} '{text}'. Use Component.Name: letters, digits, '_' and dots, starting with a letter, at most 39 characters (for example Acme.Widget.1).", map.Get(key)!);
            ok = false;
            return null;
        }

        return text;
    }

    private static ComTypeLibSpec? ReadComTypeLib(ParseContext ctx, YamlNode item, ISet<Guid> seen)
    {
        if (!AsMap(ctx, item, "com.typeLibs", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "com.typeLibs[]", "id", "file", "version", "language", "description", "helpDirectory");
        var id = ReadComGuid(ctx, map, "id", true, seen);
        var file = ReadComFile(ctx, map, "file", true);
        var helpDirectory = ReadComFile(ctx, map, "helpDirectory", false);
        var ok = id is not null && file is not null && (map.Get("helpDirectory") is null || helpDirectory is not null);

        var versionText = map.String("version", required: true);
        var major = 0;
        var minor = 0;
        if (versionText is null)
        {
            ok = false;
        }
        else
        {
            var parts = versionText.Split('.');
            if (parts.Length != 2
                || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out major) || major > 65535
                || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out minor) || minor > 65535)
            {
                ctx.Error(ComCodes.InvalidTypeLibVersion, $"Invalid typeLib version '{versionText}'. Use major.minor, for example 1.0 (each from 0 to 65535).", map.Get("version")!);
                ok = false;
            }
        }

        var language = map.Int("language", 0);
        if (language > 65535)
        {
            ctx.Error(ComCodes.InvalidTypeLibVersion, $"Invalid language {language}: a locale id is at most 65535 (0 is neutral).", map.Get("language")!);
            ok = false;
        }

        return ok ? new ComTypeLibSpec(id!.Value, file!, major, minor, language, map.String("description"), helpDirectory) : null;
    }

    private static ComInterfaceSpec? ReadComInterface(ParseContext ctx, YamlNode item, ISet<Guid> seen, ISet<Guid> typeLibs)
    {
        if (!AsMap(ctx, item, "com.interfaces", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "com.interfaces[]", "iid", "name", "proxyStub", "typeLib");
        var iid = ReadComGuid(ctx, map, "iid", true, seen);
        var proxyStub = ReadComGuid(ctx, map, "proxyStub", false);
        var name = map.String("name", required: true);
        var typeLibText = map.String("typeLib");
        var ok = iid is not null && name is not null && (map.Get("proxyStub") is null || proxyStub is not null);
        if (name is not null && name.Any(char.IsControl))
        {
            ctx.Error(ComCodes.InterfaceIncomplete, "The interface 'name' cannot contain a line break or another control character.", map.Get("name")!);
            ok = false;
        }

        Guid? typeLib = null;
        if (typeLibText is null)
        {
            ctx.Error(ComCodes.InterfaceIncomplete, "An interface needs 'typeLib' (the id of a library in 'com.typeLibs'): the marshaler reads the interface from it.", node);
            ok = false;
        }
        else if (!Guid.TryParse(typeLibText, out var lib) || !typeLibs.Contains(lib))
        {
            ctx.Error(ComCodes.UnknownTypeLib, $"The typeLib '{typeLibText}' is not declared in 'com.typeLibs'.", map.Get("typeLib")!);
            ok = false;
        }
        else
        {
            typeLib = lib;
        }

        return ok ? new ComInterfaceSpec(iid!.Value, name!, typeLib!.Value, proxyStub) : null;
    }
}
