using System.Text;

namespace Installo.Core.Msi;

/// <summary>An MSI database opened through msi.dll. Dispose to release handles; uncommitted changes are discarded.</summary>
public sealed class MsiDatabase : IDisposable
{
    private readonly MsiHandle _handle;
    private readonly bool _writable;
    private SummaryInformation? _summary;

    private MsiDatabase(MsiHandle handle, bool writable)
    {
        _handle = handle;
        _writable = writable;
    }

    /// <summary>Creates a new, empty database file (MSIDBOPEN_CREATE). Call <see cref="Commit"/> to write it.</summary>
    public static MsiDatabase Create(string path) => Open(path, NativeMethods.DbOpenCreate, true);

    /// <summary>Opens an existing database read-only.</summary>
    public static MsiDatabase OpenReadOnly(string path) => Open(path, NativeMethods.DbOpenReadOnly, false);

    /// <summary>Opens an existing database for modification (MSIDBOPEN_TRANSACT). Call <see cref="Commit"/> to save.</summary>
    public static MsiDatabase OpenTransact(string path) => Open(path, NativeMethods.DbOpenTransact, true);

    /// <summary>Opens a patch package (.msp) read-only (MSIDBOPEN_READONLY with MSIDBOPEN_PATCHFILE).</summary>
    public static MsiDatabase OpenPatchReadOnly(string path) => Open(path, NativeMethods.DbOpenReadOnly | 32, false);

    /// <summary>The native handle, for msi.dll calls that take a database (transforms, patching).</summary>
    internal MsiHandle Handle => _handle;

    /// <summary>Summary information of this database. Opened for writing unless the database is read-only.</summary>
    public SummaryInformation SummaryInfo
    {
        get
        {
            if (_summary is null)
            {
                MsiException.ThrowIfFailed(
                    NativeMethods.MsiGetSummaryInformation(_handle, null, _writable ? 20u : 0u, out uint raw),
                    "MsiGetSummaryInformation");
                _summary = new SummaryInformation(MsiHandle.FromRaw(raw), _writable);
            }

            return _summary;
        }
    }

    /// <summary>
    /// Runs a statement that returns no rows. Each <c>?</c> marker binds to the next argument:
    /// string, int, null, <see cref="MsiStream"/> or <see cref="FileInfo"/> (stream column).
    /// </summary>
    public void Execute(string sql, params object?[] args)
    {
        using MsiHandle view = RunView(sql, args);
    }

    /// <summary>
    /// Runs a query and returns its rows lazily. The statement runs immediately (syntax errors throw here);
    /// the caller disposes each record. Arguments bind like in <see cref="Execute"/>.
    /// </summary>
    public IEnumerable<MsiRecord> Query(string sql, params object?[] args)
    {
        MsiHandle view = RunView(sql, args);
        return Fetch(view);
    }

    /// <summary>True when a persistent table with this name exists.</summary>
    public bool TableExists(string table)
    {
        // MSICONDITION: 0 false, 1 true (persistent), 2 none, 3 error.
        int state = NativeMethods.MsiDatabaseIsTablePersistent(_handle, table);
        if (state == 3)
        {
            throw new MsiException(0, $"MsiDatabaseIsTablePersistent({table}) reported an error.");
        }

        return state != 2;
    }

    /// <summary>Returns the primary key column names of a table, in order.</summary>
    public IReadOnlyList<string> GetPrimaryKeys(string table)
    {
        MsiException.ThrowIfFailed(NativeMethods.MsiDatabaseGetPrimaryKeys(_handle, table, out uint raw), "MsiDatabaseGetPrimaryKeys");
        using var record = new MsiRecord(MsiHandle.FromRaw(raw));
        var keys = new List<string>();
        for (int i = 1; i <= record.FieldCount; i++)
        {
            keys.Add(record.GetString(i) ?? string.Empty);
        }

        return keys;
    }

    /// <summary>Persists summary information and all pending changes.</summary>
    public void Commit()
    {
        _summary?.Persist();
        MsiException.ThrowIfFailed(NativeMethods.MsiDatabaseCommit(_handle), "MsiDatabaseCommit");
    }

    /// <summary>
    /// Sets the database codepage. Windows Installer has no direct API for this, so a temporary
    /// <c>_ForceCodepage.idt</c> file (an empty header followed by the codepage and the table name
    /// <c>_ForceCodepage</c>) is imported with MsiDatabaseImport, which is what msidb.exe -c does.
    /// Call it on an empty database before adding any tables. Use 0 for the neutral codepage.
    /// </summary>
    public void SetCodepage(int codepage)
    {
        string folder = Path.Combine(Path.GetTempPath(), "installo-cp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(
                Path.Combine(folder, "_ForceCodepage.idt"),
                "\r\n\r\n" + codepage.ToString(System.Globalization.CultureInfo.InvariantCulture) + "\t_ForceCodepage\r\n",
                Encoding.ASCII);
            MsiException.ThrowIfFailed(
                NativeMethods.MsiDatabaseImport(_handle, folder, "_ForceCodepage.idt"),
                "MsiDatabaseImport(_ForceCodepage)");
        }
        finally
        {
            // Best effort: a failed cleanup must not replace the exception of the import.
            try
            {
                Directory.Delete(folder, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>Exports a table to <c>folder\table.idt</c>. Intended for debugging.</summary>
    public void Export(string table, string folder)
    {
        Directory.CreateDirectory(folder);
        MsiException.ThrowIfFailed(NativeMethods.MsiDatabaseExport(_handle, table, folder, table + ".idt"), $"MsiDatabaseExport({table})");
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _summary?.Dispose();
        _handle.Dispose();
    }

    private static MsiDatabase Open(string path, nint mode, bool writable)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        MsiException.ThrowIfFailed(NativeMethods.MsiOpenDatabase(path, mode, out uint raw), $"MsiOpenDatabase({path})");
        return new MsiDatabase(MsiHandle.FromRaw(raw), writable);
    }

    private MsiHandle RunView(string sql, object?[] args)
    {
        MsiException.ThrowIfFailed(NativeMethods.MsiDatabaseOpenView(_handle, sql, out uint rawView), "MsiDatabaseOpenView");
        MsiHandle view = MsiHandle.FromRaw(rawView);
        try
        {
            if (args.Length == 0)
            {
                MsiException.ThrowIfFailed(NativeMethods.MsiViewExecuteNoRecord(view, 0), "MsiViewExecute");
            }
            else
            {
                using MsiRecord parameters = BuildParameters(args);
                MsiException.ThrowIfFailed(NativeMethods.MsiViewExecute(view, parameters.Handle), "MsiViewExecute");
            }

            return view;
        }
        catch
        {
            view.Dispose();
            throw;
        }
    }

    private static MsiRecord BuildParameters(object?[] args)
    {
        MsiRecord record = MsiRecord.Create(args.Length);
        try
        {
            for (int i = 0; i < args.Length; i++)
            {
                int field = i + 1;
                switch (args[i])
                {
                    case null: break;
                    case string s: record.SetString(field, s); break;
                    case int n: record.SetInt32(field, n); break;
                    case MsiStream stream: record.SetStream(field, stream.FilePath); break;
                    case FileInfo file: record.SetStream(field, file.FullName); break;
                    default:
                        throw new ArgumentException($"Unsupported argument type {args[i]!.GetType().Name} at index {i}.", nameof(args));
                }
            }

            return record;
        }
        catch
        {
            record.Dispose();
            throw;
        }
    }

    private static IEnumerable<MsiRecord> Fetch(MsiHandle view)
    {
        using (view)
        {
            while (true)
            {
                uint rc = NativeMethods.MsiViewFetch(view, out uint raw);
                if (rc == NativeMethods.ErrorNoMoreItems)
                {
                    yield break;
                }

                MsiException.ThrowIfFailed(rc, "MsiViewFetch");
                yield return new MsiRecord(MsiHandle.FromRaw(raw));
            }
        }
    }
}
