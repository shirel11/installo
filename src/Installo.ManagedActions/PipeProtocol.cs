using System.Buffers.Binary;
using System.Text;

namespace Installo.ManagedActions;

/// <summary>
/// The wire format between the native custom action (server) and this host (client), over a local named pipe. It must match <c>managed.cpp</c>.
/// </summary>
/// <remarks>
/// Every frame is a u32 payload length followed by the payload: one op byte, then the fields. A string field is a u32 byte length and UTF-8 bytes; an
/// int field is a little endian i32. The server sends <see cref="Start"/> first. Then the host sends requests and reads one reply per request
/// (<see cref="Ok"/> with the result fields, or <see cref="Fail"/> with a Win32 code and a message), and ends with <see cref="Done"/>, which has no reply.
/// </remarks>
internal static class PipeProtocol
{
    /// <summary>Server to host: assembly file name, entry, CustomActionData, flags (1 deferred, 2 rollback, 4 commit).</summary>
    public const byte Start = 0x01;

    public const byte GetProperty = 0x10;
    public const byte SetProperty = 0x11;
    public const byte Log = 0x12;
    public const byte Message = 0x13;
    public const byte GetMode = 0x14;
    public const byte SetMode = 0x15;
    public const byte Format = 0x16;
    public const byte EvaluateCondition = 0x17;
    public const byte GetTargetPath = 0x18;
    public const byte SetTargetPath = 0x19;
    public const byte GetFeatureState = 0x1A;
    public const byte GetComponentState = 0x1B;
    public const byte SetFeatureState = 0x1C;

    /// <summary>Host to server: the result code of the action. No reply; the host exits.</summary>
    public const byte Done = 0x7F;

    public const byte Ok = 0x80;
    public const byte Fail = 0x81;

    /// <summary>Largest frame either side accepts.</summary>
    public const int MaxFrame = 64 * 1024 * 1024;

    /// <summary>Builds a frame payload.</summary>
    public sealed class Writer
    {
        private readonly MemoryStream _buffer = new();

        public Writer(byte op) => _buffer.WriteByte(op);

        public Writer Add(string value)
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            Add(bytes.Length);
            _buffer.Write(bytes);
            return this;
        }

        public Writer Add(int value)
        {
            Span<byte> bytes = stackalloc byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
            _buffer.Write(bytes);
            return this;
        }

        public void SendTo(Stream stream)
        {
            Span<byte> length = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(length, (uint)_buffer.Length);
            stream.Write(length);
            stream.Write(_buffer.GetBuffer(), 0, (int)_buffer.Length);
            stream.Flush();
        }
    }

    /// <summary>Reads the fields of one frame.</summary>
    public sealed class Reader(byte[] payload)
    {
        private int _at = 1;

        public byte Op => payload[0];

        public static Reader ReceiveFrom(Stream stream)
        {
            var length = BinaryPrimitives.ReadUInt32LittleEndian(ReadExactly(stream, 4));
            if (length is 0 or > MaxFrame)
            {
                throw new InvalidDataException($"Invalid frame length {length}.");
            }

            return new Reader(ReadExactly(stream, (int)length));
        }

        public int Int()
        {
            var value = BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(_at, 4));
            _at += 4;
            return value;
        }

        public string String()
        {
            var length = Int();
            if (length < 0 || length > payload.Length - _at)
            {
                throw new InvalidDataException("String field runs past the frame.");
            }

            var value = Encoding.UTF8.GetString(payload, _at, length);
            _at += length;
            return value;
        }

        private static byte[] ReadExactly(Stream stream, int count)
        {
            var bytes = new byte[count];
            stream.ReadExactly(bytes);
            return bytes;
        }
    }
}
