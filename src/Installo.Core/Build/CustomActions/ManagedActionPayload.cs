using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Installo.Core.Build.CustomActions;

/// <summary>A problem with a .NET custom action, with the diagnostic code to report.</summary>
public sealed class ManagedPayloadException(string code, string message) : Exception(message)
{
    /// <summary>Gets the diagnostic code.</summary>
    public string Code { get; } = code;
}

/// <summary>The shared frameworks a .NET custom action runs on.</summary>
/// <param name="Major">The .NET major version (at least 8, the version of the managed host).</param>
/// <param name="Frameworks">Shared framework names, <c>Microsoft.NETCore.App</c> first.</param>
public sealed record ManagedRuntime(int Major, IReadOnlyList<string> Frameworks)
{
    /// <summary>The prerequisite catalog id that installs this runtime (desktop and ASP.NET Core include the base runtime).</summary>
    public string PrerequisiteId =>
        Frameworks.Contains(ManagedActionPayload.DesktopFramework) ? $"dotnet-desktop-{Major}"
        : Frameworks.Contains(ManagedActionPayload.AspNetFramework) ? $"aspnetcore-{Major}"
        : $"dotnet-runtime-{Major}";
}

/// <summary>
/// Packs a .NET custom action: the assembly's folder plus the Installo managed host, into one Binary stream the native DLL unpacks at install time.
/// </summary>
/// <remarks>
/// Format (must match <c>managed.cpp</c>): the ASCII magic <c>INSTMA01</c>, the UTF-8 relative path of the user assembly (u16 byte length, then the bytes),
/// a u32 file count, then per file its UTF-8 relative path (u16 length, then bytes, '\' separators) and its content (u32 length, then bytes). All
/// integers are little endian. Files are sorted by path (ordinal), so the same inputs give the same bytes. The host files of the user folder
/// (<c>Installo.ManagedActions.*</c>) are replaced by the ones Installo ships and a generated <c>Installo.ManagedActions.runtimeconfig.json</c>, so
/// <c>dotnet Installo.ManagedActions.dll</c> starts on the runtime the action needs and probes the user's dependencies from the same folder.
/// </remarks>
public static class ManagedActionPayload
{
    /// <summary>The managed host and SDK assembly.</summary>
    public const string HostFileName = "Installo.ManagedActions.dll";

    /// <summary>Environment variable with the folder holding <see cref="HostFileName"/> (default: the folder of the running program).</summary>
    public const string HostDirectoryVariable = "INSTALLO_MANAGED_HOST_DIR";

    /// <summary>Largest packed payload (it travels through CustomActionData for deferred actions).</summary>
    public const long MaxPayloadBytes = 16L * 1024 * 1024;

    internal const string BaseFramework = "Microsoft.NETCore.App";
    internal const string DesktopFramework = "Microsoft.WindowsDesktop.App";
    internal const string AspNetFramework = "Microsoft.AspNetCore.App";

    private const string HostPrefix = "Installo.ManagedActions.";

    /// <summary>Files of the host in a build output folder; the user's copies are replaced by the ones Installo ships.</summary>
    private static readonly HashSet<string> HostFiles = new(
        new[] { "dll", "pdb", "xml", "deps.json", "runtimeconfig.json", "runtimeconfig.dev.json" }.Select(e => HostPrefix + e), StringComparer.OrdinalIgnoreCase);
    private const int MinimumMajor = 8;
    private static readonly byte[] Magic = "INSTMA01"u8.ToArray();
    private static readonly Regex NetCoreTfm = new(@"^\.NETCoreApp,Version=v(\d+)\.", RegexOptions.CultureInvariant);

    /// <summary>Finds the managed host shipped with Installo, or null.</summary>
    public static FileInfo? FindHost()
    {
        var folders = new[] { Environment.GetEnvironmentVariable(HostDirectoryVariable), AppContext.BaseDirectory };
        return folders.Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => new FileInfo(Path.Combine(f!, HostFileName))).FirstOrDefault(f => f.Exists);
    }

    /// <summary>The files of the assembly folder that go into the payload (full paths), without the user's copy of the host.</summary>
    public static IReadOnlyList<string> SourceFiles(string assemblyPath)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(assemblyPath))!;
        return Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Where(f => !(Path.GetDirectoryName(f) == folder && HostFiles.Contains(Path.GetFileName(f))))
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>Reads which runtime the assembly needs: its <c>.runtimeconfig.json</c> when present, else its target framework attribute.</summary>
    /// <param name="assemblyPath">The user assembly.</param>
    /// <param name="majorOverride">A major version given in the YAML (<c>dotnetVersion</c>), or null.</param>
    /// <exception cref="ManagedPayloadException">The file is not a .NET (Core) assembly.</exception>
    public static ManagedRuntime ReadRuntime(string assemblyPath, int? majorOverride)
    {
        var frameworks = new List<string> { BaseFramework };
        int? major = null;
        var config = Path.ChangeExtension(assemblyPath, ".runtimeconfig.json");
        if (File.Exists(config))
        {
            try
            {
                var options = JsonNode.Parse(File.ReadAllText(config))?["runtimeOptions"];
                var listed = options?["frameworks"]?.AsArray().Select(n => n) ?? (options?["framework"] is { } single ? [single] : []);
                foreach (var framework in listed)
                {
                    var name = framework?["name"]?.GetValue<string>();
                    if (name is not null && !frameworks.Contains(name))
                    {
                        frameworks.Add(name);
                    }

                    if (int.TryParse(framework?["version"]?.GetValue<string>()?.Split('.')[0], out var m))
                    {
                        major = Math.Max(major ?? 0, m);
                    }
                }
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
            {
                throw new ManagedPayloadException(CustomActionCodes.BadAssembly, $"'{Path.GetFileName(config)}' is not a valid runtime configuration: {ex.Message}");
            }
        }

        var targetFramework = ReadTargetFramework(assemblyPath);
        if (targetFramework?.StartsWith(".NETFramework", StringComparison.Ordinal) == true)
        {
            throw new ManagedPayloadException(CustomActionCodes.BadAssembly,
                $"'{Path.GetFileName(assemblyPath)}' targets {targetFramework}. .NET custom actions need .NET {MinimumMajor} or later (or .NET Standard 2.0); retarget the project.");
        }

        if (major is null && targetFramework is not null && NetCoreTfm.Match(targetFramework) is { Success: true } match)
        {
            major = int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        }

        return new ManagedRuntime(Math.Max(majorOverride ?? major ?? MinimumMajor, MinimumMajor), frameworks);
    }

    /// <summary>The runtime configuration written next to the host: the action's frameworks, rolling forward to newer major versions.</summary>
    public static string RuntimeConfig(ManagedRuntime runtime)
    {
        var frameworks = new JsonArray(runtime.Frameworks.Select(f => (JsonNode)new JsonObject { ["name"] = f, ["version"] = $"{runtime.Major}.0.0" }).ToArray());
        var root = new JsonObject
        {
            ["runtimeOptions"] = new JsonObject
            {
                ["tfm"] = $"net{runtime.Major}.0",
                ["rollForward"] = "LatestMajor",
                ["frameworks"] = frameworks,
            },
        };
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>Writes the payload file.</summary>
    /// <exception cref="ManagedPayloadException">The host is missing, the assembly is invalid, or the payload is too large.</exception>
    public static void Pack(string assemblyPath, ManagedRuntime runtime, string outputPath)
    {
        var host = FindHost() ?? throw new ManagedPayloadException(CustomActionCodes.HostMissing,
            $"the managed host {HostFileName} was not found next to Installo. Reinstall Installo or set {HostDirectoryVariable}.");
        var folder = Path.GetDirectoryName(Path.GetFullPath(assemblyPath))!;

        var entries = SourceFiles(assemblyPath).Select(f => (Name: Path.GetRelativePath(folder, f), Content: (Func<byte[]>)(() => File.ReadAllBytes(f)))).ToList();
        entries.Add((HostFileName, () => File.ReadAllBytes(host.FullName)));
        entries.Add((HostPrefix + "runtimeconfig.json", () => Encoding.UTF8.GetBytes(RuntimeConfig(runtime))));
        entries.Sort((a, b) => StringComparer.Ordinal.Compare(a.Name, b.Name));

        using (var stream = File.Create(outputPath))
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(Magic);
            WriteName(writer, Path.GetFileName(assemblyPath));
            writer.Write((uint)entries.Count);
            foreach (var (name, content) in entries)
            {
                var bytes = content();
                WriteName(writer, name.Replace('/', '\\'));
                writer.Write((uint)bytes.Length);
                writer.Write(bytes);
                if (stream.Length > MaxPayloadBytes)
                {
                    break;
                }
            }
        }

        if (new FileInfo(outputPath).Length > MaxPayloadBytes)
        {
            throw new ManagedPayloadException(CustomActionCodes.PayloadTooLarge,
                $"the folder of '{Path.GetFileName(assemblyPath)}' packs to more than {MaxPayloadBytes / (1024 * 1024)} MB. Put the custom action in its own small project, with only the dependencies it uses.");
        }
    }

    /// <summary>Reads a payload back (for tests and <c>installo explain</c>): the assembly name and the files with their contents.</summary>
    public static (string Assembly, IReadOnlyList<(string Name, byte[] Content)> Files) Read(string path)
    {
        using var reader = new BinaryReader(File.OpenRead(path));
        if (!reader.ReadBytes(Magic.Length).AsSpan().SequenceEqual(Magic))
        {
            throw new InvalidDataException("Not an Installo managed action payload.");
        }

        var assembly = ReadName(reader);
        var count = reader.ReadUInt32();
        var files = new List<(string, byte[])>();
        for (var i = 0; i < count; i++)
        {
            var name = ReadName(reader);
            files.Add((name, reader.ReadBytes((int)reader.ReadUInt32())));
        }

        return (assembly, files);
    }

    private static string? ReadTargetFramework(string assemblyPath)
    {
        try
        {
            using var stream = File.OpenRead(assemblyPath);
            using var pe = new PEReader(stream);
            if (!pe.HasMetadata)
            {
                throw new ManagedPayloadException(CustomActionCodes.BadAssembly, $"'{Path.GetFileName(assemblyPath)}' is not a .NET assembly. Use 'dll:' for native DLLs.");
            }

            var md = pe.GetMetadataReader();
            foreach (var handle in md.GetAssemblyDefinition().GetCustomAttributes())
            {
                var attribute = md.GetCustomAttribute(handle);
                if (attribute.Constructor.Kind != HandleKind.MemberReference)
                {
                    continue;
                }

                var type = md.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent;
                if (type.Kind == HandleKind.TypeReference && md.GetString(md.GetTypeReference((TypeReferenceHandle)type).Name) == "TargetFrameworkAttribute")
                {
                    var blob = md.GetBlobReader(attribute.Value);
                    blob.ReadUInt16(); // prolog
                    return blob.ReadSerializedString();
                }
            }

            return null;
        }
        catch (BadImageFormatException)
        {
            throw new ManagedPayloadException(CustomActionCodes.BadAssembly, $"'{Path.GetFileName(assemblyPath)}' is not a valid .NET assembly.");
        }
    }

    private static void WriteName(BinaryWriter writer, string name)
    {
        var bytes = Encoding.UTF8.GetBytes(name);
        writer.Write((ushort)bytes.Length);
        writer.Write(bytes);
    }

    private static string ReadName(BinaryReader reader) => Encoding.UTF8.GetString(reader.ReadBytes(reader.ReadUInt16()));
}
