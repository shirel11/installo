using System.Security.Cryptography;
using System.Text;
using Installo.Core.Model;

namespace Installo.Core.Build.Permissions;

/// <summary>Permission level of one grant.</summary>
internal enum GrantLevel
{
    /// <summary>Read only.</summary>
    Read = 1,

    /// <summary>Service: query, start and stop.</summary>
    StartStop = 2,

    /// <summary>Files and registry: read, write, delete (no ownership or permission changes).</summary>
    Modify = 3,

    /// <summary>Full control.</summary>
    Full = 4,
}

/// <summary>A grant after the account name was resolved to an SDDL trustee.</summary>
/// <param name="Trustee">SID string, SDDL alias (<c>BU</c>) or <c>&lt;DOMAIN\user&gt;</c> for the installer to look up.</param>
/// <param name="Level">Granted level.</param>
internal sealed record ResolvedGrant(string Trustee, GrantLevel Level);

/// <summary>
/// Builds the <c>SDDLText</c> of an <c>MsiLockPermissionsEx</c> row from a friendly grant map.
/// </summary>
/// <remarks>
/// Format: <c>D:(A;flags;rights;;;SY)(A;flags;rights;;;BA)(A;flags;rights;;;trustee)...</c>. The DACL is not protected, so
/// permissions inherited from the parent folder or key stay, and SYSTEM and Administrators always get full control.
/// Trustees: well-known names become SDDL aliases (Users BU, Administrators BA, SYSTEM SY, Everyone WD, Authenticated Users AU,
/// LocalService LS, NetworkService NS). <c>NT SERVICE\name</c> becomes the service SID (S-1-5-80 plus the SHA-1 of the upper-case
/// name), which Windows derives the same way, so it resolves even before the service exists. SID strings pass through. Any other
/// account is written as <c>&lt;DOMAIN\user&gt;</c>, which Windows Installer resolves with LookupAccountName at install time
/// (documented for the FormattedSDDLText type; the account must exist when the object is secured). SDDLText does not support properties.
/// Rights: files and folders read and execute <c>FRFX</c>, modify <c>0x1301bf</c>, full <c>FA</c>; registry <c>KR</c>, <c>KRKWSD</c>, <c>KA</c>;
/// services read <c>CCLCSWLOCRRC</c>, start-stop <c>CCLCSWRPWPLOCRRC</c>, full <c>GA</c>. Folders and keys inherit (<c>OICI</c>, <c>CI</c>).
/// </remarks>
internal static class SddlBuilder
{
    private const string FullFile = "FA";

    /// <summary>Resolves an account name to an SDDL trustee.</summary>
    public static string Trustee(string account)
    {
        var name = account.Trim();
        var key = name.ToLowerInvariant();
        switch (key)
        {
            case "users" or @"builtin\users":
                return "BU";
            case "administrators" or @"builtin\administrators":
                return "BA";
            case "system" or "localsystem" or "local system" or @"nt authority\system":
                return "SY";
            case "everyone":
                return "WD";
            case "authenticated users" or @"nt authority\authenticated users":
                return "AU";
            case "localservice" or "local service" or @"nt authority\localservice":
                return "LS";
            case "networkservice" or "network service" or @"nt authority\networkservice":
                return "NS";
            case "creator owner":
                return "CO";
        }

        if (name.StartsWith("S-1-", StringComparison.OrdinalIgnoreCase))
        {
            return name.ToUpperInvariant();
        }

        if (name.StartsWith(@"NT SERVICE\", StringComparison.OrdinalIgnoreCase) && name.Length > 11)
        {
            return ServiceSid(name[11..]);
        }

        return "<" + name + ">";
    }

    /// <summary>The virtual account SID of a service: S-1-5-80 plus five 32-bit values from the SHA-1 of the upper-case name.</summary>
    public static string ServiceSid(string serviceName)
    {
        var hash = SHA1.HashData(Encoding.Unicode.GetBytes(serviceName.ToUpperInvariant()));
        var sb = new StringBuilder("S-1-5-80");
        for (var i = 0; i < 5; i++)
        {
            sb.Append('-').Append(BitConverter.ToUInt32(hash, i * 4));
        }

        return sb.ToString();
    }

    /// <summary>Parses read, modify, full or start-stop; null when unknown.</summary>
    public static GrantLevel? ParseLevel(string text) => text.Trim().ToLowerInvariant() switch
    {
        "read" => GrantLevel.Read,
        "modify" => GrantLevel.Modify,
        "full" => GrantLevel.Full,
        "start-stop" or "startstop" => GrantLevel.StartStop,
        _ => null,
    };

    /// <summary>Builds the SDDL string. Grants that resolve to the same trustee are merged (the highest level wins).</summary>
    public static string Build(PermissionTarget target, bool isContainer, IEnumerable<ResolvedGrant> grants)
    {
        var flags = target switch
        {
            PermissionTarget.Service => "",
            PermissionTarget.Registry => isContainer ? "CI" : "",
            _ => isContainer ? "OICI" : "",
        };

        var sb = new StringBuilder("D:");
        sb.Append(Ace(flags, target == PermissionTarget.Service ? "GA" : target == PermissionTarget.Registry ? "KA" : FullFile, "SY"));
        sb.Append(Ace(flags, target == PermissionTarget.Service ? "GA" : target == PermissionTarget.Registry ? "KA" : FullFile, "BA"));
        foreach (var group in grants.GroupBy(g => g.Trustee, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            if (group.Key is "SY" or "BA")
            {
                continue;
            }

            sb.Append(Ace(flags, Rights(target, group.Max(g => g.Level)), group.Key));
        }

        return sb.ToString();
    }

    private static string Ace(string flags, string rights, string trustee) => $"(A;{flags};{rights};;;{trustee})";

    private static string Rights(PermissionTarget target, GrantLevel level) => target switch
    {
        PermissionTarget.Service => level switch
        {
            GrantLevel.Read => "CCLCSWLOCRRC",
            GrantLevel.StartStop or GrantLevel.Modify => "CCLCSWRPWPLOCRRC",
            _ => "GA",
        },
        PermissionTarget.Registry => level switch
        {
            GrantLevel.Read => "KR",
            GrantLevel.Modify or GrantLevel.StartStop => "KRKWSD",
            _ => "KA",
        },
        _ => level switch
        {
            GrantLevel.Read => "FRFX",
            GrantLevel.Modify or GrantLevel.StartStop => "0x1301bf",
            _ => FullFile,
        },
    };
}
