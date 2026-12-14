using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Installo.Core.Bundle;

/// <summary>Reads a bundle container written by <see cref="BundleBuilder"/> (the C# twin of the native reader).</summary>
public sealed class BundleReader : IDisposable
{
    private readonly FileStream _file;

    private BundleReader(FileStream file, IReadOnlyList<BundleEntry> entries, long containerOffset)
    {
        _file = file;
        Entries = entries;
        ContainerOffset = containerOffset;
    }

    /// <summary>All entries in file order.</summary>
    public IReadOnlyList<BundleEntry> Entries { get; }

    /// <summary>File offset of the first entry (the stub length).</summary>
    public long ContainerOffset { get; }

    /// <summary>Opens a bundle. Throws <see cref="InvalidDataException"/> when the container is missing or damaged.</summary>
    public static BundleReader Open(string path)
    {
        var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            var end = BundleFormat.FindDataEnd(file, out _);
            if (end < 0)
            {
                throw new InvalidDataException("The file is not a PE file.");
            }

            var window = (int)Math.Min(BundleFormat.FooterSearchWindow, end);
            var tail = new byte[window];
            file.Position = end - window;
            file.ReadExactly(tail);
            var magic = Encoding.ASCII.GetBytes(BundleFormat.Magic);
            var at = tail.AsSpan().LastIndexOf(magic);
            if (at < 24)
            {
                throw new InvalidDataException("The bundle footer was not found.");
            }

            var fields = tail.AsSpan(at - 24, 24);
            var containerOffset = (long)BinaryPrimitives.ReadUInt64LittleEndian(fields);
            var manifestOffset = (long)BinaryPrimitives.ReadUInt64LittleEndian(fields[8..]);
            var count = (int)BinaryPrimitives.ReadUInt32LittleEndian(fields[16..]);
            var footerStart = end - window + at - 24;
            if (containerOffset <= 0 || containerOffset > footerStart || count is < 1 or > 4096)
            {
                throw new InvalidDataException("The bundle footer is damaged.");
            }

            var entries = new List<BundleEntry>(count);
            var position = containerOffset;
            for (var i = 0; i < count; i++)
            {
                entries.Add(ReadHeader(file, position, footerStart));
                position = entries[^1].DataOffset + entries[^1].Size;
            }

            if (position != footerStart)
            {
                throw new InvalidDataException("The bundle entries do not end at the footer.");
            }

            if (entries.All(e => e.Offset != manifestOffset))
            {
                throw new InvalidDataException("The manifest entry offset does not match an entry.");
            }

            return new BundleReader(file, entries, containerOffset);
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    /// <summary>Finds an entry by name.</summary>
    public BundleEntry? Find(string name) => Entries.FirstOrDefault(e => e.Name == name);

    /// <summary>Copies the data of an entry to <paramref name="destination"/> and verifies the stored hash.</summary>
    /// <returns>True when the data matches the stored SHA-256.</returns>
    public bool Extract(BundleEntry entry, Stream destination)
    {
        using var sha = SHA256.Create();
        _file.Position = entry.DataOffset;
        var buffer = new byte[81920];
        var left = entry.Size;
        while (left > 0)
        {
            var read = _file.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
            if (read <= 0)
            {
                throw new InvalidDataException($"The entry '{entry.Name}' is truncated.");
            }

            sha.TransformBlock(buffer, 0, read, null, 0);
            destination.Write(buffer, 0, read);
            left -= read;
        }

        sha.TransformFinalBlock([], 0, 0);
        return sha.Hash!.AsSpan().SequenceEqual(entry.Sha256);
    }

    /// <summary>Reads an entry fully into memory; throws when the hash does not match.</summary>
    public byte[] ReadAllBytes(BundleEntry entry)
    {
        using var ms = new MemoryStream();
        if (!Extract(entry, ms))
        {
            throw new InvalidDataException($"The entry '{entry.Name}' does not match its SHA-256.");
        }

        return ms.ToArray();
    }

    /// <summary>Reads and parses the manifest (its hash is verified).</summary>
    public BundleManifest ReadManifest() =>
        BundleManifest.FromJson(ReadAllBytes(Find(BundleFormat.ManifestName) ?? throw new InvalidDataException("The bundle has no manifest.")));

    /// <summary>Verifies the hash of every entry.</summary>
    /// <returns>Names of the entries whose data does not match.</returns>
    public IReadOnlyList<string> VerifyAll()
    {
        var bad = new List<string>();
        foreach (var entry in Entries)
        {
            if (!Extract(entry, Stream.Null))
            {
                bad.Add(entry.Name);
            }
        }

        return bad;
    }

    /// <inheritdoc />
    public void Dispose() => _file.Dispose();

    private static BundleEntry ReadHeader(FileStream file, long position, long limit)
    {
        Span<byte> head = stackalloc byte[4];
        if (position + 4 > limit)
        {
            throw new InvalidDataException("An entry header is beyond the footer.");
        }

        file.Position = position;
        file.ReadExactly(head);
        var nameLength = (int)BinaryPrimitives.ReadUInt32LittleEndian(head);
        if (nameLength is < 1 or > 512 || position + 4 + nameLength + 8 + 32 > limit)
        {
            throw new InvalidDataException("An entry header is damaged.");
        }

        var name = new byte[nameLength];
        file.ReadExactly(name);
        Span<byte> size = stackalloc byte[8];
        file.ReadExactly(size);
        var hash = new byte[32];
        file.ReadExactly(hash);
        var length = (long)BinaryPrimitives.ReadUInt64LittleEndian(size);
        var dataOffset = position + 4 + nameLength + 8 + 32;
        if (length < 0 || dataOffset + length > limit)
        {
            throw new InvalidDataException("An entry is larger than the container.");
        }

        return new BundleEntry(Encoding.UTF8.GetString(name), position, dataOffset, length, hash);
    }
}
