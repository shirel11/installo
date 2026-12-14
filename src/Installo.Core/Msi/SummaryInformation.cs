namespace Installo.Core.Msi;

/// <summary>
/// Typed access to the MSI summary information stream. Setters ignore null (the property is left untouched);
/// getters return null for properties that are not present. Call <see cref="Persist"/> (done by
/// <see cref="MsiDatabase.Commit"/>) to write changes.
/// </summary>
public sealed class SummaryInformation : IDisposable
{
    private const uint PidCodepage = 1, PidTitle = 2, PidSubject = 3, PidAuthor = 4, PidKeywords = 5, PidComments = 6,
        PidTemplate = 7, PidLastSavedBy = 8, PidRevisionNumber = 9, PidCreateTime = 12, PidLastSaveTime = 13,
        PidPageCount = 14, PidWordCount = 15, PidCharCount = 16, PidCreatingApplication = 18, PidSecurity = 19;

    private readonly MsiHandle _handle;
    private readonly bool _writable;

    internal SummaryInformation(MsiHandle handle, bool writable)
    {
        _handle = handle;
        _writable = writable;
    }

    /// <summary>Summary codepage (property 1, VT_I2).</summary>
    public int? Codepage { get => GetInt(PidCodepage); set => SetInt(PidCodepage, NativeMethods.VtI2, value); }

    /// <summary>Title (property 2), e.g. "Installation Database".</summary>
    public string? Title { get => GetString(PidTitle); set => SetString(PidTitle, value); }

    /// <summary>Subject (property 3), usually the product name.</summary>
    public string? Subject { get => GetString(PidSubject); set => SetString(PidSubject, value); }

    /// <summary>Author (property 4), usually the manufacturer.</summary>
    public string? Author { get => GetString(PidAuthor); set => SetString(PidAuthor, value); }

    /// <summary>Keywords (property 5).</summary>
    public string? Keywords { get => GetString(PidKeywords); set => SetString(PidKeywords, value); }

    /// <summary>Comments (property 6).</summary>
    public string? Comments { get => GetString(PidComments); set => SetString(PidComments, value); }

    /// <summary>Template (property 7): platform and languages, e.g. "x64;1033".</summary>
    public string? Template { get => GetString(PidTemplate); set => SetString(PidTemplate, value); }

    /// <summary>Last saved by (property 8).</summary>
    public string? LastSavedBy { get => GetString(PidLastSavedBy); set => SetString(PidLastSavedBy, value); }

    /// <summary>Revision number (property 9): the package code GUID as a string, e.g. "{...}".</summary>
    public string? RevisionNumber { get => GetString(PidRevisionNumber); set => SetString(PidRevisionNumber, value); }

    /// <summary>Create time (property 12, FILETIME), in UTC.</summary>
    public DateTime? CreateTime { get => GetTime(PidCreateTime); set => SetTime(PidCreateTime, value); }

    /// <summary>Last save time (property 13, FILETIME), in UTC.</summary>
    public DateTime? LastSaveTime { get => GetTime(PidLastSaveTime); set => SetTime(PidLastSaveTime, value); }

    /// <summary>Page count (property 14, VT_I4): the minimum Windows Installer version, e.g. 500.</summary>
    public int? PageCount { get => GetInt(PidPageCount); set => SetInt(PidPageCount, NativeMethods.VtI4, value); }

    /// <summary>Word count (property 15, VT_I4): source image flags, e.g. 2 for compressed.</summary>
    public int? WordCount { get => GetInt(PidWordCount); set => SetInt(PidWordCount, NativeMethods.VtI4, value); }

    /// <summary>Character count (property 16, VT_I4). Used by transforms.</summary>
    public int? CharCount { get => GetInt(PidCharCount); set => SetInt(PidCharCount, NativeMethods.VtI4, value); }

    /// <summary>Creating application (property 18).</summary>
    public string? CreatingApplication { get => GetString(PidCreatingApplication); set => SetString(PidCreatingApplication, value); }

    /// <summary>Security (property 19, VT_I4): 0 none, 2 read-only recommended, 4 read-only enforced.</summary>
    public int? Security { get => GetInt(PidSecurity); set => SetInt(PidSecurity, NativeMethods.VtI4, value); }

    /// <summary>Writes pending changes to the database stream. Does nothing for read-only databases.</summary>
    public void Persist()
    {
        if (_writable)
        {
            MsiException.ThrowIfFailed(NativeMethods.MsiSummaryInfoPersist(_handle), "MsiSummaryInfoPersist");
        }
    }

    /// <inheritdoc />
    public void Dispose() => _handle.Dispose();

    private unsafe string? GetString(uint pid)
    {
        uint size = 0;
        uint rc = NativeMethods.MsiSummaryInfoGetProperty(_handle, pid, out uint type, out _, null, null, ref size);
        if (rc == 0 && type == NativeMethods.VtEmpty)
        {
            return null;
        }

        if (rc != 0 && rc != NativeMethods.ErrorMoreData)
        {
            throw MsiException.Create(rc, "MsiSummaryInfoGetProperty");
        }

        if (type != NativeMethods.VtLpstr)
        {
            return null;
        }

        return NativeMethods.ReadString(
            (char* buffer, ref uint len) => NativeMethods.MsiSummaryInfoGetProperty(_handle, pid, out _, out _, null, buffer, ref len),
            "MsiSummaryInfoGetProperty");
    }

    private unsafe int? GetInt(uint pid)
    {
        uint size = 0;
        uint rc = NativeMethods.MsiSummaryInfoGetProperty(_handle, pid, out uint type, out int value, null, null, ref size);
        MsiException.ThrowIfFailed(rc, "MsiSummaryInfoGetProperty");
        return type is NativeMethods.VtI2 or NativeMethods.VtI4 ? value : null;
    }

    private unsafe DateTime? GetTime(uint pid)
    {
        long ft = 0;
        uint size = 0;
        uint rc = NativeMethods.MsiSummaryInfoGetProperty(_handle, pid, out uint type, out _, &ft, null, ref size);
        MsiException.ThrowIfFailed(rc, "MsiSummaryInfoGetProperty");
        return type == NativeMethods.VtFileTime ? DateTime.FromFileTimeUtc(ft) : null;
    }

    private unsafe void SetString(uint pid, string? value)
    {
        if (value is not null)
        {
            MsiException.ThrowIfFailed(
                NativeMethods.MsiSummaryInfoSetProperty(_handle, pid, NativeMethods.VtLpstr, 0, null, value),
                "MsiSummaryInfoSetProperty");
        }
    }

    private unsafe void SetInt(uint pid, uint vt, int? value)
    {
        if (value is not null)
        {
            MsiException.ThrowIfFailed(
                NativeMethods.MsiSummaryInfoSetProperty(_handle, pid, vt, value.Value, null, null),
                "MsiSummaryInfoSetProperty");
        }
    }

    private unsafe void SetTime(uint pid, DateTime? value)
    {
        if (value is not null)
        {
            long ft = value.Value.ToUniversalTime().ToFileTimeUtc();
            MsiException.ThrowIfFailed(
                NativeMethods.MsiSummaryInfoSetProperty(_handle, pid, NativeMethods.VtFileTime, 0, &ft, null),
                "MsiSummaryInfoSetProperty");
        }
    }
}
