namespace Installo.Core.Msi;

/// <summary>Marks a statement argument as a binary stream column value read from a file.</summary>
/// <param name="FilePath">Path of the file whose bytes become the stream. It must exist until the statement has executed.</param>
public sealed record MsiStream(string FilePath);
