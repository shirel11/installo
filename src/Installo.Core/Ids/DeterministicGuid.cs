using System.Security.Cryptography;
using System.Text;

namespace Installo.Core.Ids;

/// <summary>Name-based GUIDs (RFC 9562 UUIDv5, SHA-1) so the same input always yields the same GUID.</summary>
public static class DeterministicGuid
{
    /// <summary>Creates a UUIDv5 from a namespace GUID and a name (UTF-8).</summary>
    public static Guid Create(Guid ns, string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var nameBytes = Encoding.UTF8.GetBytes(name);
        var data = new byte[16 + nameBytes.Length];
        ns.TryWriteBytes(data.AsSpan(0, 16), bigEndian: true, out _);
        nameBytes.CopyTo(data, 16);

        var hash = SHA1.HashData(data);
        var bytes = hash.AsSpan(0, 16).ToArray();
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x50); // version 5
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80); // RFC variant
        return new Guid(bytes, bigEndian: true);
    }

    /// <summary>Creates a UUIDv5 and formats it for MSI tables: uppercase and braced.</summary>
    public static string CreateMsiString(Guid ns, string name) => ToMsiString(Create(ns, name));

    /// <summary>Formats a GUID the way MSI expects: <c>{XXXXXXXX-XXXX-XXXX-XXXX-XXXXXXXXXXXX}</c>.</summary>
    public static string ToMsiString(Guid guid) => guid.ToString("B").ToUpperInvariant();
}
