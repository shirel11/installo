using System.Text;
using Installo.Core.Model;

namespace Installo.Core.Build.Permissions;

/// <summary>
/// The vocabulary of YAML permission rights (<c>grant: { Users: [readData, execute] }</c>) and its mapping to Win32 access mask bits.
/// </summary>
/// <remarks>
/// Right names are camelCase and case-insensitive. Generic and standard rights apply to every target. File rights (<c>FILE_*</c>), registry
/// rights (<c>KEY_*</c>) and service rights (<c>SERVICE_*</c>) only apply to their own target. The simple levels <c>read</c>, <c>modify</c>,
/// <c>full</c> (files and registry) and <c>start-stop</c>, <c>full</c> (services) are aliases for a precomputed mask.
/// </remarks>
internal static class PermissionRights
{
    /// <summary>DELETE.</summary>
    public const uint Delete = 0x10000;

    /// <summary>READ_CONTROL.</summary>
    public const uint ReadControl = 0x20000;

    /// <summary>WRITE_DAC.</summary>
    public const uint WriteDac = 0x40000;

    /// <summary>WRITE_OWNER.</summary>
    public const uint WriteOwner = 0x80000;

    /// <summary>SYNCHRONIZE.</summary>
    public const uint Synchronize = 0x100000;

    /// <summary>GENERIC_ALL.</summary>
    public const uint GenericAll = 0x10000000;

    /// <summary>GENERIC_EXECUTE.</summary>
    public const uint GenericExecute = 0x20000000;

    /// <summary>GENERIC_WRITE.</summary>
    public const uint GenericWrite = 0x40000000;

    /// <summary>GENERIC_READ.</summary>
    public const uint GenericRead = 0x80000000;

    /// <summary>FILE_WRITE_DATA (create files in a folder).</summary>
    public const uint FileWriteData = 0x2;

    /// <summary>FILE_APPEND_DATA (create subfolders).</summary>
    public const uint FileAppendData = 0x4;

    private const uint FileAll = 0x1f01ff;
    private const uint KeyAll = 0xf003f;

    private static readonly (string Name, uint Mask)[] Common =
    [
        ("genericAll", GenericAll), ("genericRead", GenericRead), ("genericWrite", GenericWrite), ("genericExecute", GenericExecute),
        ("delete", Delete), ("readPermissions", ReadControl), ("changePermissions", WriteDac), ("takeOwnership", WriteOwner),
        ("synchronize", Synchronize),
    ];

    private static readonly (string Name, uint Mask)[] File =
    [
        ("readData", 0x1), ("listDirectory", 0x1), ("writeData", 0x2), ("createFiles", 0x2), ("appendData", 0x4), ("createSubdirectories", 0x4),
        ("readExtendedAttributes", 0x8), ("writeExtendedAttributes", 0x10), ("execute", 0x20), ("traverse", 0x20), ("deleteChild", 0x40),
        ("readAttributes", 0x80), ("writeAttributes", 0x100),
        ("read", 0x1200a9), ("modify", 0x1301bf), ("full", FileAll),
    ];

    private static readonly (string Name, uint Mask)[] Registry =
    [
        ("queryValue", 0x1), ("setValue", 0x2), ("createSubkeys", 0x4), ("enumerateSubkeys", 0x8), ("notify", 0x10), ("createLink", 0x20),
        ("keyRead", 0x20019), ("keyWrite", 0x20006), ("keyAll", KeyAll),
        ("read", 0x20019), ("modify", 0x3001f), ("full", KeyAll),
    ];

    private static readonly (string Name, uint Mask)[] Service =
    [
        ("serviceQueryConfig", 0x1), ("serviceChangeConfig", 0x2), ("serviceQueryStatus", 0x4), ("serviceEnumerateDependents", 0x8),
        ("serviceStart", 0x10), ("serviceStop", 0x20), ("servicePauseContinue", 0x40), ("serviceInterrogate", 0x80),
        ("serviceUserDefinedControl", 0x100),
        ("start-stop", 0x201bd), ("full", GenericAll),
    ];

    // Exact SDDL right strings that are not a plain concatenation of the single-bit tokens below.
    private static readonly Dictionary<PermissionTarget, (uint Mask, string Sddl)[]> Composites = new()
    {
        [PermissionTarget.Path] = [(0x1200a9, "FRFX"), (FileAll, "FA")],
        [PermissionTarget.Registry] = [(0x20019, "KR"), (0x20006, "KW"), (0x3001f, "KRKWSD"), (KeyAll, "KA")],
        [PermissionTarget.Service] = [],
    };

    private static readonly (uint Mask, string Token)[] ServiceTokens =
    [
        (0x1, "CC"), (0x2, "DC"), (0x4, "LC"), (0x8, "SW"), (0x10, "RP"), (0x20, "WP"), (0x40, "DT"), (0x80, "LO"), (0x100, "CR"),
    ];

    private static readonly (uint Mask, string Token)[] StandardTokens =
    [
        (Delete, "SD"), (ReadControl, "RC"), (WriteDac, "WD"), (WriteOwner, "WO"),
        (GenericAll, "GA"), (GenericExecute, "GX"), (GenericWrite, "GW"), (GenericRead, "GR"),
    ];

    private static (string Name, uint Mask)[] Specific(PermissionTarget target) => target switch
    {
        PermissionTarget.Registry => Registry,
        PermissionTarget.Service => Service,
        _ => File,
    };

    /// <summary>Looks up a right (case-insensitive) for the target kind. Returns false when it does not apply to that kind.</summary>
    public static bool TryGetMask(PermissionTarget target, string right, out uint mask)
    {
        var name = right.Trim();
        foreach (var (n, m) in Specific(target).Concat(Common))
        {
            if (n.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                mask = m;
                return true;
            }
        }

        if (target == PermissionTarget.Service && name.Equals("startstop", StringComparison.OrdinalIgnoreCase))
        {
            mask = 0x201bd;
            return true;
        }

        mask = 0;
        return false;
    }

    /// <summary>The canonical spelling of a right (for example <c>GENERICREAD</c> becomes <c>genericRead</c>), or null when unknown.</summary>
    public static string? Canonical(PermissionTarget target, string right)
    {
        var name = right.Trim();
        if (target == PermissionTarget.Service && name.Equals("startstop", StringComparison.OrdinalIgnoreCase))
        {
            return "start-stop";
        }

        return Specific(target).Concat(Common).Select(r => r.Name).FirstOrDefault(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>All right names valid for the target kind, as listed in error messages.</summary>
    public static string ValidRights(PermissionTarget target) => string.Join(", ", Specific(target).Concat(Common).Select(r => r.Name));

    /// <summary>True when the mask is full control for the target kind.</summary>
    public static bool IsFull(PermissionTarget target, uint mask) => (mask & GenericAll) != 0 || target switch
    {
        PermissionTarget.Registry => (mask & KeyAll) == KeyAll,
        PermissionTarget.Service => (mask & 0xf01ff) == 0xf01ff,
        _ => (mask & FileAll) == FileAll,
    };

    /// <summary>True when the mask lets a folder or file be changed or replaced (write, append, delete, change permissions, take ownership).</summary>
    public static bool CanTamper(uint mask) =>
        (mask & (GenericAll | GenericWrite | FileWriteData | FileAppendData | Delete | WriteDac | WriteOwner)) != 0;

    /// <summary>True when the mask lets the holder change permissions or take ownership.</summary>
    public static bool CanChangeSecurity(uint mask) => (mask & (GenericAll | WriteDac | WriteOwner)) != 0;

    /// <summary>The SDDL rights field for a mask: an exact string when one exists, otherwise a hex mask such as <c>0x1301bf</c>.</summary>
    public static string ToSddl(PermissionTarget target, uint mask)
    {
        foreach (var (m, sddl) in Composites[target])
        {
            if (m == mask)
            {
                return sddl;
            }
        }

        var sb = new StringBuilder();
        var rest = mask;
        if (target == PermissionTarget.Service)
        {
            foreach (var (m, token) in ServiceTokens)
            {
                if ((rest & m) != 0)
                {
                    sb.Append(token);
                    rest &= ~m;
                }
            }
        }

        foreach (var (m, token) in StandardTokens)
        {
            if ((rest & m) != 0)
            {
                sb.Append(token);
                rest &= ~m;
            }
        }

        return rest == 0 && sb.Length > 0 ? sb.ToString() : $"0x{mask:x}";
    }
}
