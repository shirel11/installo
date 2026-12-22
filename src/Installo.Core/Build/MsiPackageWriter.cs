using Installo.Core.Cab;
using Installo.Core.Msi;
using Installo.Core.Msi.Schema;

namespace Installo.Core.Build;

/// <summary>Writes a <see cref="PackagePlan"/> to an MSI file through msi.dll.</summary>
internal static class MsiPackageWriter
{
    /// <summary>Creates the cabinet and the database. The file at <paramref name="msiPath"/> is complete after the call.</summary>
    public static void Write(PackagePlan plan, string msiPath, string intermediateDirectory, CancellationToken cancellationToken = default)
    {
        var cabPath = Path.Combine(intermediateDirectory, "installo-" + Guid.NewGuid().ToString("N") + ".cab");
        try
        {
            var cabinet = new CabinetBuilder();
            foreach (var entry in plan.CabinetFiles)
            {
                cabinet.Add(entry.SourcePath, entry.Key);
            }

            cabinet.Build(cabPath, CabCompression.Mszip, cancellationToken);
            WriteDatabase(plan, msiPath, cabPath);
            cancellationToken.ThrowIfCancellationRequested();
            InstanceTransformWriter.Embed(plan, msiPath, intermediateDirectory);
            FixRootEntryTime(msiPath, plan.Timestamp);
        }
        finally
        {
            try
            {
                File.Delete(cabPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Leftover scratch file in the intermediate folder; harmless.
            }
        }
    }

    /// <summary>
    /// msi.dll stamps the root entry of the OLE compound file with the current time, which is the only thing that
    /// differs between two otherwise identical builds. Overwrite it so the MSI is byte-for-byte reproducible.
    /// Embedded instance transforms are storages inside the file, and msi.dll stamps those with the current time too:
    /// their creation and modification times are cleared. Does nothing when the file does not look like a compound file.
    /// </summary>
    internal static void FixRootEntryTime(string path, DateTime utc)
    {
        const ulong signature = 0xE11AB1A1E011CFD0;
        const int endOfChain = -2;
        using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var header = new byte[512];
        if (stream.Read(header) != header.Length || BitConverter.ToUInt64(header, 0) != signature)
        {
            return;
        }

        var sectorSize = 1L << BitConverter.ToUInt16(header, 0x1E);
        long SectorOffset(int sector) => (sector + 1L) * sectorSize;

        // The FAT: sector numbers come from the header (109 entries) and then from the DIFAT chain.
        var fatSectors = new List<int>();
        for (var i = 0; i < 109; i++)
        {
            var sector = BitConverter.ToInt32(header, 0x4C + (i * 4));
            if (sector >= 0)
            {
                fatSectors.Add(sector);
            }
        }

        var difat = BitConverter.ToInt32(header, 0x44);
        var buffer = new byte[sectorSize];
        var guard = 0;
        while (difat >= 0 && guard++ < 100000)
        {
            stream.Position = SectorOffset(difat);
            if (stream.Read(buffer) != buffer.Length)
            {
                return;
            }

            var entries = (int)(sectorSize / 4) - 1;
            for (var i = 0; i < entries; i++)
            {
                var sector = BitConverter.ToInt32(buffer, i * 4);
                if (sector >= 0)
                {
                    fatSectors.Add(sector);
                }
            }

            difat = BitConverter.ToInt32(buffer, entries * 4);
        }

        var fat = new List<int>();
        foreach (var fatSector in fatSectors)
        {
            stream.Position = SectorOffset(fatSector);
            if (stream.Read(buffer) != buffer.Length)
            {
                return;
            }

            for (var i = 0; i < sectorSize / 4; i++)
            {
                fat.Add(BitConverter.ToInt32(buffer, i * 4));
            }
        }

        var entry = new byte[128];
        var sectorIndex = BitConverter.ToInt32(header, 0x30);
        var first = true;
        guard = 0;
        while (sectorIndex >= 0 && sectorIndex < fat.Count && guard++ < 1000000)
        {
            for (var offset = 0L; offset < sectorSize; offset += 128)
            {
                var position = SectorOffset(sectorIndex) + offset;
                stream.Position = position;
                if (stream.Read(entry) != entry.Length)
                {
                    return;
                }

                var type = entry[0x42];
                if (first)
                {
                    first = false;
                    if (type != 5 /* root storage */)
                    {
                        return;
                    }

                    stream.Position = position + 0x6C; // modification time
                    stream.Write(BitConverter.GetBytes(utc.ToFileTimeUtc()));
                }
                else if (type == 1 /* storage */)
                {
                    stream.Position = position + 0x64; // creation and modification time
                    stream.Write(new byte[16]);
                }
            }

            sectorIndex = fat[sectorIndex];
            if (sectorIndex == endOfChain)
            {
                break;
            }
        }
    }

    private static void WriteDatabase(PackagePlan plan, string msiPath, string cabPath)
    {
        using var db = MsiDatabase.Create(msiPath);
        db.SetCodepage(plan.Codepage);

        var tables = new List<TableDefinition> { MsiTables.Validation };
        tables.AddRange(plan.Rows.UsedTables);
        foreach (var table in tables)
        {
            db.Execute(table.ToCreateSql());
        }

        // _Validation describes every table we created, which is what ICE validation reads.
        const string validationSql =
            "INSERT INTO `_Validation` (`Table`, `Column`, `Nullable`, `MinValue`, `MaxValue`, `KeyTable`, `KeyColumn`, `Category`, `Set`, `Description`) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?)";
        foreach (var table in tables)
        {
            foreach (var v in table.ValidationRows())
            {
                db.Execute(validationSql, v.Table, v.Column, v.Nullable,
                    v.MinValue is null ? null : checked((int)v.MinValue.Value),
                    v.MaxValue is null ? null : checked((int)v.MaxValue.Value),
                    v.KeyTable, v.KeyColumn, v.Category, v.Set, v.Description);
            }
        }

        foreach (var table in plan.Rows.UsedTables)
        {
            var columns = string.Join(", ", table.Columns.Select(c => $"`{c.Name}`"));
            var marks = string.Join(", ", table.Columns.Select(_ => "?"));
            var sql = $"INSERT INTO `{table.Name}` ({columns}) VALUES ({marks})";
            foreach (var row in plan.Rows.Rows(table))
            {
                db.Execute(sql, row);
            }
        }

        if (plan.Ui is not null)
        {
            Ui.UiTablesWriter.Write(db, plan.Ui);
        }

        db.Execute("INSERT INTO `_Streams` (`Name`, `Data`) VALUES (?, ?)", PackagePlan.CabinetStreamName, new FileInfo(cabPath));

        var summary = db.SummaryInfo;
        summary.Codepage = plan.Codepage;
        summary.Title = "Installation Database";
        summary.Subject = plan.Subject;
        summary.Author = plan.Author;
        summary.Comments = plan.Comments;
        summary.Keywords = "Installer";
        summary.Template = plan.Template;
        summary.RevisionNumber = plan.PackageCode;
        summary.CreateTime = plan.Timestamp;
        summary.LastSaveTime = plan.Timestamp;
        summary.PageCount = 500;
        summary.WordCount = plan.WordCount;
        summary.CreatingApplication = "Installo";
        summary.Security = 2;
        db.Commit();
    }
}
