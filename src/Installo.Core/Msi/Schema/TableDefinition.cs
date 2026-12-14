using System.Text;

namespace Installo.Core.Msi.Schema;

/// <summary>An MSI table: its name and ordered columns.</summary>
/// <param name="Name">Table name.</param>
/// <param name="Columns">Columns in database order (the builder inserts values by position).</param>
public sealed record TableDefinition(string Name, IReadOnlyList<ColumnDefinition> Columns)
{
    /// <summary>Creates a table from its columns.</summary>
    public TableDefinition(string name, params ColumnDefinition[] columns)
        : this(name, (IReadOnlyList<ColumnDefinition>)columns)
    {
    }

    /// <summary>Builds the MSI SQL <c>CREATE TABLE</c> statement for this table.</summary>
    public string ToCreateSql()
    {
        var sb = new StringBuilder();
        sb.Append("CREATE TABLE `").Append(Name).Append("` (");
        for (var i = 0; i < Columns.Count; i++)
        {
            var c = Columns[i];
            if (i > 0)
            {
                sb.Append(", ");
            }

            sb.Append('`').Append(c.Name).Append("` ").Append(c.SqlType);
            if (!c.Nullable)
            {
                sb.Append(" NOT NULL");
            }

            if (c.Localizable)
            {
                sb.Append(" LOCALIZABLE");
            }
        }

        sb.Append(" PRIMARY KEY ");
        sb.Append(string.Join(", ", Columns.Where(c => c.PrimaryKey).Select(c => $"`{c.Name}`")));
        sb.Append(')');
        return sb.ToString();
    }

    /// <summary>Returns one <c>_Validation</c> row per column.</summary>
    public IReadOnlyList<ValidationRow> ValidationRows() =>
        Columns.Select(c => new ValidationRow(
            Name,
            c.Name,
            c.Nullable ? "Y" : "N",
            c.MinValue,
            c.MaxValue,
            c.KeyTable,
            c.KeyColumn,
            c.Category?.ToString(),
            c.Set,
            c.Description)).ToList();
}
