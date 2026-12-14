using System.Text;

namespace Installo.Core.Build.CustomActions;

/// <summary>
/// Wire format of the data handed to the native custom actions (and read back by
/// <c>common.cpp</c> in <c>src/Native/CustomActions</c>).
/// <code>
/// data   = record *( U+001E record )
/// record = pair *( U+001F pair )
/// pair   = key "=" value
/// </code>
/// The pair is split at the first '='. Keys contain no '=', U+001E or U+001F; values contain no control character below U+0020 except tab,
/// CR and LF (so never U+001E or U+001F). A key may appear only once per record (the native parser fails on a repeat).
/// Nothing else needs escaping, so quotes, newlines, backslashes, brackets and any other Unicode text round trip.
/// </summary>
public static class CustomActionData
{
    /// <summary>Separates the key=value pairs of one record (unit separator).</summary>
    public const char FieldSeparator = '\u001F';

    /// <summary>Separates records (record separator).</summary>
    public const char RecordSeparator = '\u001E';

    /// <summary>Encodes records into the wire format.</summary>
    /// <exception cref="ArgumentException">A record is empty, or a key or value contains a reserved character.</exception>
    public static string Encode(IEnumerable<IReadOnlyDictionary<string, string>> records)
    {
        ArgumentNullException.ThrowIfNull(records);
        var sb = new StringBuilder();
        var firstRecord = true;
        foreach (var record in records)
        {
            if (record.Count == 0)
            {
                throw new ArgumentException("A custom action data record needs at least one key.", nameof(records));
            }

            if (!firstRecord)
            {
                sb.Append(RecordSeparator);
            }

            firstRecord = false;
            var firstPair = true;
            foreach (var (key, value) in record)
            {
                if (string.IsNullOrEmpty(key) || key.Contains('=') || HasSeparator(key))
                {
                    throw new ArgumentException($"Invalid custom action data key '{key}'.", nameof(records));
                }

                if (value is null || HasSeparator(value))
                {
                    throw new ArgumentException($"The value of '{key}' contains a control character (U+001E, U+001F or another below U+0020 except tab, CR and LF) or is null.", nameof(records));
                }

                if (!firstPair)
                {
                    sb.Append(FieldSeparator);
                }

                firstPair = false;
                sb.Append(key).Append('=').Append(value);
            }
        }

        return sb.ToString();
    }

    /// <summary>Decodes the wire format. Pairs without '=' are ignored, like the native parser does; a repeated key in one record is an error, like there.</summary>
    /// <exception cref="FormatException">A record repeats a key.</exception>
    public static IReadOnlyList<IReadOnlyDictionary<string, string>> Decode(string data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var records = new List<IReadOnlyDictionary<string, string>>();
        if (data.Length == 0)
        {
            return records;
        }

        foreach (var recordText in data.Split(RecordSeparator))
        {
            var record = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var pair in recordText.Split(FieldSeparator))
            {
                var eq = pair.IndexOf('=');
                if (eq > 0)
                {
                    if (!record.TryAdd(pair[..eq], pair[(eq + 1)..]))
                    {
                        throw new FormatException($"The custom action data repeats the key '{pair[..eq]}'.");
                    }
                }
            }

            records.Add(record);
        }

        return records;
    }

    private static bool HasSeparator(string text) => text.Any(c => c < ' ' && c is not ('\t' or '\r' or '\n'));
}
