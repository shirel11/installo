namespace Installo.Core.Msi.Schema;

/// <summary>One row of the <c>_Validation</c> table.</summary>
/// <param name="Table">Table name.</param>
/// <param name="Column">Column name.</param>
/// <param name="Nullable"><c>"Y"</c> or <c>"N"</c>.</param>
/// <param name="MinValue">Minimum value, or null.</param>
/// <param name="MaxValue">Maximum value, or null.</param>
/// <param name="KeyTable">Foreign-key table(s), or null.</param>
/// <param name="KeyColumn">Foreign-key column number, or null.</param>
/// <param name="Category">Category name, or null.</param>
/// <param name="Set">Permitted values, or null.</param>
/// <param name="Description">Description, or null.</param>
public sealed record ValidationRow(
    string Table,
    string Column,
    string Nullable,
    long? MinValue,
    long? MaxValue,
    string? KeyTable,
    int? KeyColumn,
    string? Category,
    string? Set,
    string? Description);
