namespace Installo.Core.Model;

/// <summary>Kind of value an ADMX policy sets (YAML <c>outputs.admx.policies[].type</c>).</summary>
public enum AdmxPolicyType
{
    /// <summary>On or off: writes 1 or 0 (DWORD) when enabled or disabled.</summary>
    Boolean,

    /// <summary>A text box; writes a string (REG_SZ).</summary>
    Text,

    /// <summary>A number box; writes a DWORD.</summary>
    Number,

    /// <summary>A drop-down list; writes the value of the chosen item.</summary>
    Enum,
}

/// <summary>Where an ADMX policy writes (YAML <c>outputs.admx.policies[].registry</c>).</summary>
public enum AdmxScope
{
    /// <summary>Computer policy, written under HKEY_LOCAL_MACHINE.</summary>
    Machine,

    /// <summary>User policy, written under HKEY_CURRENT_USER.</summary>
    User,

    /// <summary>Both a computer and a user policy.</summary>
    Both,
}

/// <summary>One item of an enum policy.</summary>
/// <param name="DisplayName">Text shown in the drop-down list.</param>
/// <param name="Value">Value written to the registry. A whole number is written as a DWORD, anything else as a string.</param>
public sealed record AdmxEnumItem(string DisplayName, string Value);

/// <summary>One Group Policy setting of an application (YAML <c>outputs.admx.policies[]</c>).</summary>
/// <param name="Name">Policy id: letters, digits and underscores, starting with a letter or underscore.</param>
/// <param name="Scope">Machine, user or both.</param>
/// <param name="ValueName">Registry value name.</param>
/// <param name="Type">Kind of value.</param>
/// <param name="DisplayName">Name shown in the Group Policy editor.</param>
public sealed record AdmxPolicy(string Name, AdmxScope Scope, string ValueName, AdmxPolicyType Type, string DisplayName)
{
    /// <summary>Registry key below the hive; null uses the default <c>Software\Policies\&lt;Manufacturer&gt;\&lt;Product&gt;</c>.</summary>
    public string? Key { get; init; }

    /// <summary>Help text shown in the Group Policy editor.</summary>
    public string? Explain { get; init; }

    /// <summary>Default text or number shown in the editor (text and number policies).</summary>
    public string? Default { get; init; }

    /// <summary>Smallest allowed number (number policies).</summary>
    public long? Min { get; init; }

    /// <summary>Largest allowed number (number policies).</summary>
    public long? Max { get; init; }

    /// <summary>Items of an enum policy.</summary>
    public IReadOnlyList<AdmxEnumItem> Items { get; init; } = [];
}

/// <summary>Group Policy templates (ADMX and ADML) for the settings of the application (YAML <c>outputs.admx</c>).</summary>
/// <param name="Policies">The policies.</param>
public sealed record AdmxSpec(IReadOnlyList<AdmxPolicy> Policies)
{
    /// <summary>Category name shown in the Group Policy editor; null uses the product name.</summary>
    public string? Category { get; init; }

    /// <summary>Default registry key for policies without their own key; null uses <c>Software\Policies\&lt;Manufacturer&gt;\&lt;Product&gt;</c>.</summary>
    public string? Key { get; init; }
}
