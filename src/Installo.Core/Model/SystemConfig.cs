namespace Installo.Core.Model;

/// <summary>Kind of config file edited by <see cref="ConfigEditSpec"/>.</summary>
public enum ConfigFormat
{
    /// <summary>JSON, addressed with a JSON pointer (<c>/Logging/Level</c>).</summary>
    Json,
    /// <summary>XML, addressed with XPath 1.0.</summary>
    Xml,
}

/// <summary>Changes an installed config file (YAML <c>configEdits:</c>).</summary>
/// <param name="File">Installed file relative to INSTALLDIR.</param>
/// <param name="Format">json or xml (inferred from the extension when omitted).</param>
/// <param name="Path">JSON pointer or XPath.</param>
/// <param name="Value">Value; may reference properties like <c>[DB_SERVER]</c>. For an XML add edit, one XML element.</param>
/// <param name="Type">JSON only: string, number, boolean, null or raw.</param>
/// <param name="Action">set (default), ensure, add or remove.</param>
/// <param name="Namespaces">XML only: prefix to namespace URI, for the prefixes the XPath uses.</param>
public sealed record ConfigEditSpec(
    string File,
    ConfigFormat Format,
    string Path,
    string Value,
    string Type = "string",
    string Action = "set",
    IReadOnlyDictionary<string, string>? Namespaces = null);

/// <summary>What a <see cref="PermissionSpec"/> applies to.</summary>
public enum PermissionTarget
{
    /// <summary>An installed folder or file (path relative to INSTALLDIR, or a [Property] path).</summary>
    Path,
    /// <summary>A registry key (<c>HKLM\Software\Acme</c>).</summary>
    Registry,
    /// <summary>A service installed by the package.</summary>
    Service,
}

/// <summary>Permissions granted on install (YAML <c>permissions:</c>).</summary>
/// <param name="Target">Path, Registry or Service.</param>
/// <param name="Name">The path, key or service name.</param>
/// <param name="Grants">
/// Account to rights. Each right is a simple level (read, modify, full for files and registry; start-stop, full for services) or a detailed
/// right such as <c>genericRead</c>, <c>readData</c>, <c>setValue</c> or <c>serviceStart</c>. Empty when <paramref name="Sddl"/> is used.
/// </param>
/// <param name="Sddl">Raw SDDL written as is into MsiLockPermissionsEx; mutually exclusive with <paramref name="Grants"/>. SYSTEM and Administrators are not added.</param>
public sealed record PermissionSpec(PermissionTarget Target, string Name, IReadOnlyDictionary<string, IReadOnlyList<string>> Grants, string? Sddl = null)
{
    /// <summary>Creates a spec where each account has exactly one simple level or right (the original single-right form).</summary>
    public PermissionSpec(PermissionTarget target, string name, IReadOnlyDictionary<string, string> grants, string? sddl = null)
        : this(target, name, grants.ToDictionary(g => g.Key, g => (IReadOnlyList<string>)[g.Value], StringComparer.Ordinal), sddl)
    {
    }
}
