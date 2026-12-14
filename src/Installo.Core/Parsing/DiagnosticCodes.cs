namespace Installo.Core.Parsing;

/// <summary>Diagnostic codes produced by the YAML parser (INS1xxx).</summary>
public static class ParseCodes
{
    /// <summary>The text is not valid YAML (syntax error, duplicate key).</summary>
    public const string YamlSyntax = "INS1001";
    /// <summary>A key is not part of the format.</summary>
    public const string UnknownKey = "INS1002";
    /// <summary>A required field is missing or empty.</summary>
    public const string MissingField = "INS1003";
    /// <summary>A value has the wrong shape (for example a list where text is expected).</summary>
    public const string WrongType = "INS1004";
    /// <summary>A value is not one of the allowed enum names.</summary>
    public const string InvalidEnum = "INS1005";
    /// <summary>A value is not a valid GUID.</summary>
    public const string InvalidGuid = "INS1006";
    /// <summary>A feature reference names a feature that is not declared.</summary>
    public const string UnknownFeature = "INS1007";
    /// <summary>Two features share the same id.</summary>
    public const string DuplicateFeature = "INS1008";
    /// <summary>The product version is malformed or beyond MSI limits.</summary>
    public const string InvalidVersion = "INS1009";
    /// <summary>product.upgradeCode is missing (message contains a fresh GUID).</summary>
    public const string MissingUpgradeCode = "INS1010";
    /// <summary>schemaVersion is not supported.</summary>
    public const string UnsupportedSchema = "INS1011";
    /// <summary>A value is well-formed YAML but not acceptable (bad number, bad identifier).</summary>
    public const string InvalidValue = "INS1012";
    /// <summary>Warning: the 4th version field is ignored by upgrades.</summary>
    public const string RevisionIgnored = "INS1013";
}
