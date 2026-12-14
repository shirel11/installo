namespace Installo.Core.Msi.Schema;

/// <summary>One column of an MSI table, including its <c>_Validation</c> metadata.</summary>
/// <param name="Name">Column name.</param>
/// <param name="Type">Storage type.</param>
/// <param name="Size">Maximum string length for <see cref="ColumnType.Char"/>; 0 for every other type.</param>
/// <param name="Nullable">Whether the column accepts null.</param>
/// <param name="PrimaryKey">Whether the column is part of the primary key.</param>
/// <param name="Localizable">Whether the column is marked LOCALIZABLE.</param>
/// <param name="MinValue">Minimum permitted value (validation), if any.</param>
/// <param name="MaxValue">Maximum permitted value (validation), if any.</param>
/// <param name="KeyTable">Foreign-key target table(s), semicolon separated, if any.</param>
/// <param name="KeyColumn">1-based column number in <paramref name="KeyTable"/>, if any.</param>
/// <param name="Category">Validation category, if any.</param>
/// <param name="Set">Semicolon-separated list of permitted values, if any.</param>
/// <param name="Description">Optional human-readable description.</param>
public sealed record ColumnDefinition(
    string Name,
    ColumnType Type,
    int Size,
    bool Nullable,
    bool PrimaryKey,
    bool Localizable,
    long? MinValue = null,
    long? MaxValue = null,
    string? KeyTable = null,
    int? KeyColumn = null,
    ColumnCategory? Category = null,
    string? Set = null,
    string? Description = null)
{
    /// <summary>Gets the MSI SQL type name, for example <c>CHAR(72)</c> or <c>SHORT</c>.</summary>
    public string SqlType => Type switch
    {
        ColumnType.Char => $"CHAR({Size})",
        ColumnType.LongChar => "LONGCHAR",
        ColumnType.Short => "SHORT",
        ColumnType.Long => "LONG",
        ColumnType.Object => "OBJECT",
        _ => throw new InvalidOperationException($"Unknown column type {Type}."),
    };
}
