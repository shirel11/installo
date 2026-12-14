using System.Globalization;
using Installo.Core.Msi.Schema;

namespace Installo.Core.Build;

/// <summary>In-memory rows per MSI table, checked against the table definition. Insertion order is preserved.</summary>
internal sealed class RowSet
{
    private readonly Dictionary<string, List<object?[]>> _rows = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _keys = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TableDefinition> _custom = new(StringComparer.Ordinal);

    /// <summary>Adds a row. Values must be string, int or null; empty text counts as null.</summary>
    /// <exception cref="InvalidOperationException">The row breaks the table definition (a bug in the builder).</exception>
    public void Add(TableDefinition table, params object?[] values)
    {
        if (values.Length != table.Columns.Count)
        {
            throw new InvalidOperationException($"Table {table.Name} has {table.Columns.Count} columns but a row with {values.Length} values was added.");
        }

        var row = new object?[values.Length];
        var key = new List<string>();
        for (var i = 0; i < values.Length; i++)
        {
            var column = table.Columns[i];
            var value = values[i] is string { Length: 0 } ? null : values[i];
            if (value is not (null or string or int or FileInfo))
            {
                throw new InvalidOperationException($"{table.Name}.{column.Name}: unsupported value type {value.GetType().Name}.");
            }

            if (value is null && !column.Nullable)
            {
                throw new InvalidOperationException($"{table.Name}.{column.Name} must not be null.");
            }

            row[i] = value;
            if (column.PrimaryKey)
            {
                key.Add(value switch { null => "\u0002", FileInfo f => f.FullName, _ => Convert.ToString(value, CultureInfo.InvariantCulture)! });
            }
        }

        if (!_keys.TryGetValue(table.Name, out var keys))
        {
            if (!MsiTables.All.Contains(table))
            {
                _custom[table.Name] = table;
            }

            _keys[table.Name] = keys = new HashSet<string>(StringComparer.Ordinal);
            _rows[table.Name] = [];
        }

        if (!keys.Add(string.Join('\u0001', key)))
        {
            throw new InvalidOperationException($"Duplicate primary key in table {table.Name}: {string.Join(", ", key)}.");
        }

        _rows[table.Name].Add(row);
    }

    /// <summary>Finds the row that has the same primary key as <paramref name="values"/>, or null when there is none.</summary>
    public object?[]? FindByKey(TableDefinition table, object?[] values)
    {
        if (!_rows.TryGetValue(table.Name, out var rows))
        {
            return null;
        }

        var keyColumns = Enumerable.Range(0, table.Columns.Count).Where(i => table.Columns[i].PrimaryKey).ToList();
        return rows.FirstOrDefault(row => keyColumns.All(i => KeyText(row[i]) == KeyText(values[i] is string { Length: 0 } ? null : values[i])));
    }

    private static string KeyText(object? value) =>
        value switch { null => "\u0002", FileInfo f => f.FullName, _ => Convert.ToString(value, CultureInfo.InvariantCulture)! };

    /// <summary>Creates a table with no rows, for tables Windows Installer reads even when empty (AppSearch needs Signature).</summary>
    public void Ensure(TableDefinition table)
    {
        if (_keys.TryAdd(table.Name, new HashSet<string>(StringComparer.Ordinal)))
        {
            _rows[table.Name] = [];
        }
    }

    /// <summary>True when the table has rows or was created with <see cref="Ensure"/>.</summary>
    public bool Has(TableDefinition table) => _rows.ContainsKey(table.Name);

    /// <summary>Rows of a table (empty when none).</summary>
    public IReadOnlyList<object?[]> Rows(TableDefinition table) =>
        _rows.TryGetValue(table.Name, out var rows) ? rows : [];

    /// <summary>Tables that have rows: standard ones in creation order, then custom tables (such as InstalloFirewall) in first-use order.</summary>
    public IEnumerable<TableDefinition> UsedTables => MsiTables.All.Where(Has).Concat(_custom.Values);
}
