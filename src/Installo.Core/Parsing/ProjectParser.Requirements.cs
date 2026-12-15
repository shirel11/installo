using System.Globalization;
using System.Text.RegularExpressions;
using Installo.Core.Build;
using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

// Reader for the optional 'requirements' section.
public static partial class ProjectParser
{
    private static readonly Regex DottedVersion = new(@"^\d{1,9}(\.\d{1,9}){0,3}$", RegexOptions.CultureInvariant);

    private static readonly Dictionary<string, RegistryRoot> RequirementHives = new(StringComparer.OrdinalIgnoreCase)
    {
        ["HKLM"] = RegistryRoot.Hklm,
        ["HKEY_LOCAL_MACHINE"] = RegistryRoot.Hklm,
        ["HKCU"] = RegistryRoot.Hkcu,
        ["HKEY_CURRENT_USER"] = RegistryRoot.Hkcu,
        ["HKCR"] = RegistryRoot.Hkcr,
        ["HKEY_CLASSES_ROOT"] = RegistryRoot.Hkcr,
    };

    private const int MaxMemoryMb = 4_194_304;

    private static RequirementsSpec ReadRequirements(ParseContext ctx, YamlMappingNode? node, InstallScope scope)
    {
        if (node is null)
        {
            return new RequirementsSpec();
        }

        var map = new MapReader(ctx, node, "requirements", "windows", "architecture", "admin", "memoryMb", "installed", "custom");

        WindowsRequirement? windows = null;
        if (map.String("windows") is { } windowsText && map.Get("windows") is { } windowsNode)
        {
            if (!WindowsRequirement.TryParse(windowsText, out windows))
            {
                ctx.Error(RequirementCodes.InvalidWindows,
                    $"Invalid Windows version '{windowsText}' in 'requirements.windows'. Use a version such as 10.0.17763 or 6.1, or one of: {string.Join(", ", WindowsRequirement.AliasNames)}.", windowsNode);
            }
        }

        Platform? architecture = map.Get("architecture") is null ? null : map.Enum("architecture", Platform.X64);

        var admin = map.Bool("admin", false);
        if (admin && scope == InstallScope.PerUser)
        {
            ctx.Error(RequirementCodes.AdminNeedsPerMachine,
                "'requirements.admin' cannot be true for a per-user package: it never runs elevated. Use 'scope: perMachine' (or dual) or remove 'admin'.", map.Get("admin")!);
        }

        int? memory = null;
        if (map.Get("memoryMb") is { } memoryNode)
        {
            // A negative number is a number out of range (INS1078), not text that is not a number (INS1004): one error either way.
            if (memoryNode is YamlScalarNode { Value: { } t } && int.TryParse(t, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value))
            {
                if (value is < 1 or > MaxMemoryMb)
                {
                    ctx.Error(RequirementCodes.InvalidMemory, $"'requirements.memoryMb' must be between 1 and {MaxMemoryMb}, not {value}.", memoryNode);
                }
                else
                {
                    memory = value;
                }
            }
            else
            {
                _ = map.Int("memoryMb", 0); // reports text that is not a number
            }
        }

        var installed = ReadList(map.Seq("installed"), n => ReadInstalledRequirement(ctx, n));
        var custom = ReadList(map.Seq("custom"), n => ReadCustomRequirement(ctx, n));

        return new RequirementsSpec { Windows = windows, Architecture = architecture, Admin = admin, MemoryMb = memory, Installed = installed, Custom = custom };
    }

    private static InstalledRequirement? ReadInstalledRequirement(ParseContext ctx, YamlNode item)
    {
        if (!AsMap(ctx, item, "requirements.installed", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "requirements.installed[]", "name", "registry", "file", "product", "minVersion", "present", "message");
        var name = map.String("name", required: true);
        var registry = map.String("registry");
        var file = map.String("file");
        var product = map.String("product");
        var minVersion = map.String("minVersion");
        var present = map.Bool("present", true);
        var message = map.String("message");
        var ok = name is not null;

        var given = new[] { registry, file, product }.Count(s => s is not null);
        RequirementSource source = RequirementSource.Registry;
        string? location = null;
        if (given != 1)
        {
            ctx.Error(RequirementCodes.InstalledSource,
                given == 0
                    ? "An 'installed' requirement needs one of 'registry', 'file' or 'product' to find the thing it checks."
                    : "An 'installed' requirement can use only one of 'registry', 'file' and 'product'.", node);
            ok = false;
        }
        else if (registry is not null)
        {
            source = RequirementSource.Registry;
            location = registry;
            if (!TryParseRequirementRegistry(registry, out var problem))
            {
                ctx.Error(RequirementCodes.InvalidLocation,
                    $"Invalid registry location '{registry}': {problem}. Use HKLM\\Software\\Vendor\\Product@ValueName (without @ValueName the key itself is checked).", map.Get("registry")!);
                ok = false;
            }
        }
        else if (file is not null)
        {
            source = RequirementSource.File;
            location = file;
            if (!TryParseRequirementFile(file, out var problem))
            {
                ctx.Error(RequirementCodes.InvalidLocation,
                    $"Invalid file location '{file}': {problem}. Use a full path such as [ProgramFilesFolder]Vendor\\tool.exe.", map.Get("file")!);
                ok = false;
            }
        }
        else
        {
            source = RequirementSource.Product;
            location = product;
            if (!Guid.TryParse(product, out var guid) || guid == Guid.Empty)
            {
                ctx.Error(RequirementCodes.InvalidLocation,
                    $"Invalid product upgrade code '{product}': 'product' must be the upgrade code (a GUID) of the other product.", map.Get("product")!);
                ok = false;
            }
            else
            {
                location = guid.ToString("B").ToUpperInvariant();
            }
        }

        if (minVersion is not null && !DottedVersion.IsMatch(minVersion))
        {
            ctx.Error(RequirementCodes.InvalidMinVersion,
                $"Invalid minVersion '{minVersion}': use up to four numbers separated by dots, for example 2.0 or 6.0.36.", map.Get("minVersion")!);
            ok = false;
        }

        return ok ? ctx.At(new InstalledRequirement(name!, source, location!, minVersion, message, present), item) : null;
    }

    private static CustomRequirement? ReadCustomRequirement(ParseContext ctx, YamlNode item)
    {
        if (!AsMap(ctx, item, "requirements.custom", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "requirements.custom[]", "condition", "message");
        var condition = map.String("condition");
        var message = map.String("message");
        if (condition is null)
        {
            ctx.Error(RequirementCodes.InvalidCustomCondition, "A 'custom' requirement needs a 'condition' (an MSI condition that must be true).", node);
            return null;
        }

        if (!IsWellFormedCondition(condition, out var problem))
        {
            ctx.Error(RequirementCodes.InvalidCustomCondition, $"Invalid condition '{condition}' in 'requirements.custom[].condition': {problem}.", map.Get("condition")!);
            return null;
        }

        ctx.Conditions.Add((condition, map.Get("condition")!));
        return ctx.At(new CustomRequirement(condition.Trim(), message), item);
    }

    /// <summary>Splits <c>HKLM\Software\Vendor\Product@Value</c> into hive, key and optional value name.</summary>
    internal static bool TryParseRequirementRegistry(string text, out string problem) =>
        TrySplitRequirementRegistry(text, out _, out _, out _, out problem);

    internal static bool TrySplitRequirementRegistry(string text, out RegistryRoot root, out string key, out string? value, out string problem)
    {
        root = RegistryRoot.Hklm;
        key = "";
        value = null;
        problem = "";
        var at = text.LastIndexOf('@');
        var path = (at >= 0 ? text[..at] : text).Replace('/', '\\').Trim();
        value = at >= 0 ? text[(at + 1)..].Trim() : null;
        if (value is { Length: 0 })
        {
            problem = "the value name after '@' is empty";
            return false;
        }

        var slash = path.IndexOf('\\');
        if (slash <= 0 || !RequirementHives.TryGetValue(path[..slash], out root))
        {
            problem = "it must start with HKLM\\, HKCU\\ or HKCR\\";
            return false;
        }

        key = path[(slash + 1)..].Trim('\\');
        if (key.Length == 0 || key.Contains("\\\\", StringComparison.Ordinal) || key.Any(char.IsControl))
        {
            problem = "the key path is empty or malformed";
            return false;
        }

        return true;
    }

    /// <summary>Splits a file location into folder and file name. The folder may use [PROPERTY] references.</summary>
    internal static bool TrySplitRequirementFile(string text, out string folder, out string fileName, out string problem)
    {
        folder = "";
        fileName = "";
        problem = "";
        var path = text.Replace('/', '\\').Trim();
        var slash = path.LastIndexOf('\\');
        if (slash <= 0 || slash == path.Length - 1)
        {
            problem = "it needs a folder and a file name";
            return false;
        }

        folder = path[..slash];
        fileName = path[(slash + 1)..];
        if (fileName.IndexOfAny(['*', '?', '"', '<', '>', '|', ':', '[', ']']) >= 0 || fileName.Any(char.IsControl))
        {
            problem = "the file name cannot contain wildcards or any of : \" < > | [ ]";
            return false;
        }

        if (folder.Any(char.IsControl) || folder.IndexOfAny(['*', '?', '"', '<', '>', '|']) >= 0 || folder.Contains("..", StringComparison.Ordinal))
        {
            problem = "the folder cannot contain wildcards, '..' or any of \" < > |";
            return false;
        }

        var rooted = folder.StartsWith('[') || (folder.Length >= 2 && char.IsAsciiLetter(folder[0]) && folder[1] == ':');
        if (!rooted)
        {
            problem = "the folder must start with a [PROPERTY] such as [ProgramFilesFolder], or a drive letter";
            return false;
        }

        return true;
    }

    private static bool TryParseRequirementFile(string text, out string problem) =>
        TrySplitRequirementFile(text, out _, out _, out problem);
}
