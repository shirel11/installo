namespace Installo.Core.Msi.Schema;

/// <summary>The storage type of an MSI database column.</summary>
public enum ColumnType
{
    /// <summary>Fixed-maximum-length string, <c>CHAR(n)</c>.</summary>
    Char,

    /// <summary>String without a length limit, <c>LONGCHAR</c>.</summary>
    LongChar,

    /// <summary>16-bit integer, <c>SHORT</c> (Microsoft's "Integer" type).</summary>
    Short,

    /// <summary>32-bit integer, <c>LONG</c> (Microsoft's "DoubleInteger" type).</summary>
    Long,

    /// <summary>Binary stream, <c>OBJECT</c>.</summary>
    Object,
}
