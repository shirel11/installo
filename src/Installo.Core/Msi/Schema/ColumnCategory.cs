namespace Installo.Core.Msi.Schema;

/// <summary>
/// The data category of a column, as stored in the <c>Category</c> column of the
/// <c>_Validation</c> table. The enum member name is the exact text stored in the table.
/// </summary>
public enum ColumnCategory
{
    /// <summary>Unrestricted text.</summary>
    Text,

    /// <summary>Upper-case text.</summary>
    UpperCase,

    /// <summary>Lower-case text.</summary>
    LowerCase,

    /// <summary>Integer.</summary>
    Integer,

    /// <summary>Double integer (32-bit).</summary>
    DoubleInteger,

    /// <summary>Date and time.</summary>
    TimeDate,

    /// <summary>Identifier (letters, digits, underscore, period).</summary>
    Identifier,

    /// <summary>Property name.</summary>
    Property,

    /// <summary>File name (short|long).</summary>
    Filename,

    /// <summary>File name with wildcards.</summary>
    WildCardFilename,

    /// <summary>Path.</summary>
    Path,

    /// <summary>Semicolon-delimited list of paths.</summary>
    Paths,

    /// <summary>Path or property reference.</summary>
    AnyPath,

    /// <summary>Directory default string.</summary>
    DefaultDir,

    /// <summary>Registry path.</summary>
    RegPath,

    /// <summary>Formatted string.</summary>
    Formatted,

    /// <summary>Formatted string containing SDDL text.</summary>
    FormattedSDDLText,

    /// <summary>Template string.</summary>
    Template,

    /// <summary>Conditional expression.</summary>
    Condition,

    /// <summary>GUID in registry format.</summary>
    Guid,

    /// <summary>Version string.</summary>
    Version,

    /// <summary>Language identifier list.</summary>
    Language,

    /// <summary>Binary data.</summary>
    Binary,

    /// <summary>Custom action source.</summary>
    CustomSource,

    /// <summary>Cabinet name.</summary>
    Cabinet,

    /// <summary>Shortcut target.</summary>
    Shortcut,

    /// <summary>Formatted string used as a key.</summary>
    KeyFormatted,
}
