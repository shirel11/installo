using System.Text;

namespace Installo.Studio.Server;

/// <summary>LSP message framing: <c>Content-Length: n</c> headers followed by n bytes of UTF-8 JSON.</summary>
internal sealed class JsonRpcChannel
{
    private readonly Stream _input;
    private readonly Stream _output;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    /// <summary>Creates a channel over a reading and a writing stream.</summary>
    public JsonRpcChannel(Stream input, Stream output)
    {
        _input = input;
        _output = output;
    }

    /// <summary>Reads the next message. Returns null at the end of the stream.</summary>
    public async Task<string?> ReadAsync(CancellationToken ct = default)
    {
        int length = -1;
        var line = new StringBuilder();
        var one = new byte[1];
        while (true)
        {
            line.Clear();
            while (true)
            {
                int n = await _input.ReadAsync(one, ct).ConfigureAwait(false);
                if (n == 0)
                {
                    return null;
                }

                if (one[0] == (byte)'\n')
                {
                    break;
                }

                if (one[0] != (byte)'\r')
                {
                    line.Append((char)one[0]);
                }
            }

            if (line.Length == 0)
            {
                break; // blank line: end of headers
            }

            const string prefix = "Content-Length:";
            if (line.ToString().StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && int.TryParse(line.ToString(prefix.Length, line.Length - prefix.Length).Trim(), out int parsed))
            {
                length = parsed;
            }
        }

        if (length < 0)
        {
            throw new InvalidDataException("A message had no Content-Length header.");
        }

        var body = new byte[length];
        int read = 0;
        while (read < length)
        {
            int n = await _input.ReadAsync(body.AsMemory(read, length - read), ct).ConfigureAwait(false);
            if (n == 0)
            {
                return null;
            }

            read += n;
        }

        return Encoding.UTF8.GetString(body);
    }

    /// <summary>Writes one message.</summary>
    public async Task WriteAsync(string json, CancellationToken ct = default)
    {
        byte[] body = Encoding.UTF8.GetBytes(json);
        byte[] header = Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n");
        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await _output.WriteAsync(header, ct).ConfigureAwait(false);
            await _output.WriteAsync(body, ct).ConfigureAwait(false);
            await _output.FlushAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }
}
