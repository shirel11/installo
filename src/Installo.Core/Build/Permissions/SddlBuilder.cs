using System.ComponentModel;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Installo.Core.Model;

namespace Installo.Core.Build.Permissions;

/// <summary>A grant after the account name was resolved to an SDDL trustee and the rights to an access mask.</summary>
/// <param name="Trustee">SID string, SDDL alias (<c>BU</c>) or <c>&lt;DOMAIN\user&gt;</c> for the installer to look up.</param>
/// <param name="Mask">Win32 access mask (see <see cref="PermissionRights"/>).</param>
internal sealed record ResolvedGrant(string Trustee, uint Mask);

/// <summary>
/// Builds the <c>SDDLText</c> of an <c>MsiLockPermissionsEx</c> row from a friendly grant map.
/// </summary>
/// <remarks>
/// Format: <c>D:(A;flags;rights;;;SY)(A;flags;rights;;;BA)(A;flags;rights;;;trustee)...</c>. The DACL is not protected, so
/// permissions inherited from the parent folder or key stay, and SYSTEM and Administrators always get full control.
/// Trustees: well-known names become SDDL aliases (Users BU, Administrators BA, SYSTEM SY, Everyone WD, Authenticated Users AU,
/// LocalService LS, NetworkService NS, Interactive IU). <c>NT SERVICE\name</c> becomes the service SID (S-1-5-80 plus the SHA-1 of the upper-case
/// name), which Windows derives the same way, so it resolves even before the service exists. SID strings pass through. Any other
/// account is written as <c>&lt;DOMAIN\user&gt;</c>, which Windows Installer resolves with LookupAccountName at install time
/// (documented for the FormattedSDDLText type; the account must exist when the object is secured). SDDLText does not support properties.
/// Rights: the masks of all rights granted to one trustee are combined with OR and written by <see cref="PermissionRights.ToSddl"/> as an
/// exact SDDL string (for example files read <c>FRFX</c>, full <c>FA</c>; registry <c>KR</c>, <c>KRKWSD</c>, <c>KA</c>; services full <c>GA</c>)
/// or as a hex mask (<c>0x1301bf</c>) when no exact string exists. Folders and keys inherit (<c>OICI</c>, <c>CI</c>).
/// Raw SDDL (<c>sddl:</c> in YAML) bypasses this builder: it is written as is, and SYSTEM and Administrators are NOT added automatically.
/// </remarks>
internal static partial class SddlBuilder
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
            case "interactive" or @"nt authority\interactive":
                return "IU";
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

    /// <summary>Builds the SDDL string. Grants that resolve to the same trustee are merged (their masks are combined).</summary>
    public static string Build(PermissionTarget target, bool isContainer, IEnumerable<ResolvedGrant> grants)
    {
        var flags = target switch
        {
            PermissionTarget.Service => "",
            PermissionTarget.Registry => isContainer ? "CI" : "",
            _ => isContainer ? "OICI" : "",
        };

        var sb = new StringBuilder("D:");
        var admin = target == PermissionTarget.Service ? "GA" : target == PermissionTarget.Registry ? "KA" : FullFile;
        sb.Append(Ace(flags, admin, "SY"));
        sb.Append(Ace(flags, admin, "BA"));
        foreach (var group in grants.GroupBy(g => g.Trustee, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            if (group.Key is "SY" or "BA")
            {
                continue;
            }

            sb.Append(Ace(flags, PermissionRights.ToSddl(target, group.Aggregate(0u, (m, g) => m | g.Mask)), group.Key));
        }

        return sb.ToString();
    }

    private static string Ace(string flags, string rights, string trustee) => $"(A;{flags};{rights};;;{trustee})";

    /// <summary>Replaces <c>&lt;DOMAIN\user&gt;</c> trustees by a dummy SID so the text can be checked by <see cref="RawSecurityDescriptor"/>.</summary>
    private static string ForParsing(string sddl) => AccountPlaceholder().Replace(sddl, "S-1-5-32-545");

    [GeneratedRegex("<[^>]*>")]
    private static partial Regex AccountPlaceholder();

    /// <summary>
    /// True for a trustee that is not SYSTEM, Administrators, LocalService, NetworkService, Creator Owner or a service SID: Users, Everyone,
    /// Authenticated Users, Interactive, any explicit user or group, any other SID.
    /// </summary>
    public static bool IsNonAdminTrustee(string trustee) =>
        trustee is not ("SY" or "BA" or "LS" or "NS" or "CO" or "S-1-5-18" or "S-1-5-32-544" or "S-1-5-19" or "S-1-5-20" or "S-1-3-0")
        && !trustee.StartsWith("S-1-5-80-", StringComparison.Ordinal);

    /// <summary>Describes the non-administrator trustees of the allow entries of a raw SDDL that can write, delete, change permissions or take ownership.</summary>
    /// <returns>Names of the trustees (Users, Everyone, an account or a SID); empty when none, or when the SDDL cannot be parsed.</returns>
    public static IReadOnlyList<string> NonAdminWriters(string sddl)
    {
        if (ValidateRaw(sddl) is not null)
        {
            return [];
        }

        var descriptor = new RawSecurityDescriptor(ForParsing(sddl));
        var names = new List<string>();
        foreach (var ace in descriptor.DiscretionaryAcl?.OfType<CommonAce>() ?? [])
        {
            if (ace.AceQualifier != AceQualifier.AccessAllowed || !PermissionRights.CanTamper((uint)ace.AccessMask))
            {
                continue;
            }

            var sid = ace.SecurityIdentifier.Value;
            if (IsNonAdminTrustee(sid))
            {
                var name = sid switch
                {
                    "S-1-5-32-545" => "Users or a named account",
                    "S-1-1-0" => "Everyone",
                    "S-1-5-11" => "Authenticated Users",
                    "S-1-5-4" => "Interactive",
                    _ => sid,
                };
                if (!names.Contains(name))
                {
                    names.Add(name);
                }
            }
        }

        return names;
    }

    /// <summary>
    /// Checks raw SDDL with <see cref="RawSecurityDescriptor"/>. Property references (<c>[Property]</c>) are not allowed: the text is stored
    /// as is and a property could otherwise decide who gets access. Returns the problem when the SDDL is invalid, otherwise null.
    /// </summary>
    public static string? ValidateRaw(string sddl)
    {
        if (sddl.Contains('['))
        {
            return "it contains '[', but property references are not supported in raw SDDL (a property value must never decide who gets access)";
        }

        try
        {
            _ = new RawSecurityDescriptor(ForParsing(sddl));
            return null;
        }
        catch (Win32Exception ex)
        {
            // .NET reports parse failures of the underlying Win32 conversion as "unexpected error code N"; show the system text instead.
            return $"{new Win32Exception(ex.NativeErrorCode).Message} (error {ex.NativeErrorCode})";
        }
        catch (Exception ex) when (ex is ArgumentException or OverflowException or FormatException)
        {
            return ex.Message;
        }
    }

    /// <summary>
    /// Describes why a raw DACL could lock out servicing: it is protected (<c>D:P</c>, no inheritance from the parent) and SYSTEM or
    /// Administrators lack full control. Returns null when fine or unparseable.
    /// </summary>
    public static string? LockoutRisk(PermissionTarget target, string sddl)
    {
        if (ValidateRaw(sddl) is not null)
        {
            return null;
        }

        var descriptor = new RawSecurityDescriptor(ForParsing(sddl));
        if ((descriptor.ControlFlags & ControlFlags.DiscretionaryAclProtected) == 0)
        {
            return null;
        }

        var missing = new List<string>();
        foreach (var (name, sid) in new[] { ("SYSTEM", "S-1-5-18"), ("Administrators", "S-1-5-32-544") })
        {
            var full = descriptor.DiscretionaryAcl?.OfType<CommonAce>().Any(a =>
                a.AceQualifier == AceQualifier.AccessAllowed && a.SecurityIdentifier.Value == sid
                && PermissionRights.IsFull(target, (uint)a.AccessMask)) ?? false;
            if (!full)
            {
                missing.Add(name);
            }
        }

        return missing.Count == 0 ? null : string.Join(" and ", missing);
    }
}
