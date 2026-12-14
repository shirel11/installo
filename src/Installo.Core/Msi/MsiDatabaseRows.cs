namespace Installo.Core.Msi;

/// <summary>Convenience reader shared by the importer and the explainer.</summary>
internal static class MsiDatabaseRows
{
    /// <summary>Reads the given columns of every row of a table. Returns no rows when the table does not exist.</summary>
    public static List<string?[]> ReadRows(this MsiDatabase db, string table, params string[] columns)
    {
        var rows = new List<string?[]>();
        if (!db.TableExists(table))
        {
            return rows;
        }

        var sql = $"SELECT {string.Join(", ", columns.Select(c => $"`{c}`"))} FROM `{table}`";
        foreach (var record in db.Query(sql))
        {
            using (record)
            {
                rows.Add(Enumerable.Range(1, columns.Length).Select(record.GetString).ToArray());
            }
        }

        return rows;
    }
}
