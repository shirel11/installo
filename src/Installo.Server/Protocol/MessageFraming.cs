using System.Text;

namespace Installo.Server.Protocol;

/// <summary>Reads and writes LSP style messages: <c>Content-Length: n</c> header, blank line, n bytes of UTF-8 JSON.</summary>
internal sealed class MessageFraming
{
    private const int MaxMessageBytes = 64 * 1024 * 1024;
    private readonly Stream _input;
    private readonly Stream _output;
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    /// <summary>Creates framing over a pair of streams.</summary>
    public MessageFraming(Stream input, Stream output)
    {
        _input = input;
        _output = output;
    }

    /// <summary>
    /// Reads the next message body. Returns null at end of input. A malformed header block is skipped and reading
    /// continues with the next block, so garbage never kills the server.
    /// </summary>
    public async Task<byte[]?> ReadAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            var length = -1;
            var sawAnyHeader = false;
            while (true)
            {
                var line = await ReadHeaderLineAsync(cancellationToken).ConfigureAwait(false);
                if (line is null)
                {
                    return null;
                }

                if (line.Length == 0)
                {
                    if (sawAnyHeader)
                    {
                        break;
                    }

                    continue;
                }

                sawAnyHeader = true;
                var colon = line.IndexOf(':');
                // EndsWith tolerates a stray byte order mark in front of the first header.
                if (colon > 0 && line[..colon].Trim().EndsWith("Content-Length", StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(line[(colon + 1)..].Trim(), out var parsed) && parsed >= 0)
                {
                    length = parsed;
                }
            }

            if (length < 0 || length > MaxMessageBytes)
            {
                continue;
            }

            var body = new byte[length];
            var read = 0;
            while (read < length)
            {
                var n = await _input.ReadAsync(body.AsMemory(read, length - read), cancellationToken).ConfigureAwait(false);
                if (n == 0)
                {
                    return null;
                }

                read += n;
            }

            return body;
        }
    }

    /// <summary>Writes one message. Safe to call from several threads.</summary>
    public async Task WriteAsync(byte[] body, CancellationToken cancellationToken)
    {
        var header = Encoding.ASCII.GetBytes($"Content-Length: {body.Length}\r\n\r\n");
        await _writeGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _output.WriteAsync(header, cancellationToken).ConfigureAwait(false);
            await _output.WriteAsync(body, cancellationToken).ConfigureAwait(false);
            await _output.FlushAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private async Task<string?> ReadHeaderLineAsync(CancellationToken cancellationToken)
    {
        var bytes = new List<byte>(40);
        var one = new byte[1];
        while (true)
        {
            var n = await _input.ReadAsync(one.AsMemory(0, 1), cancellationToken).ConfigureAwait(false);
            if (n == 0)
            {
                return null;
            }

            if (one[0] == (byte)'\n')
            {
                if (bytes.Count > 0 && bytes[^1] == (byte)'\r')
                {
                    bytes.RemoveAt(bytes.Count - 1);
                }

                return Encoding.ASCII.GetString(bytes.ToArray());
            }

            if (bytes.Count < 8192)
            {
                bytes.Add(one[0]);
            }
        }
    }
}
