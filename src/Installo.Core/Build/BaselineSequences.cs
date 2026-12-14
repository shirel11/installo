using System.Globalization;
using Installo.Core.Msi;

namespace Installo.Core.Build;

/// <summary>Reads the File.Sequence numbers of a released MSI so a rebuild can keep them (needed for minor upgrades and patches).</summary>
internal static class BaselineSequences
{
    /// <summary>Returns the sequence number of every File key in the MSI, or null when it cannot be read.</summary>
    /// <param name="msiPath">The released MSI.</param>
    /// <param name="error">Why it could not be read.</param>
    public static Dictionary<string, int>? TryLoad(string msiPath, out string? error)
    {
        error = null;
        if (!File.Exists(msiPath))
        {
            error = $"The baseline MSI was not found: '{msiPath}'.";
            return null;
        }

        try
        {
            var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            using var db = MsiDatabase.OpenReadOnly(msiPath);
            foreach (var record in db.Query("SELECT `File`, `Sequence` FROM `File`"))
            {
                using (record)
                {
                    if (record.GetString(1) is { Length: > 0 } key
                        && int.TryParse(record.GetString(2), NumberStyles.Integer, CultureInfo.InvariantCulture, out var sequence))
                    {
                        map[key] = sequence;
                    }
                }
            }

            return map;
        }
        catch (MsiException ex)
        {
            error = ex.Message;
            return null;
        }
    }
}
