using System.IO.Pipes;

namespace Installo.Studio.Tests;

/// <summary>
/// A one-way in-process pipe with overlapped I/O. Anonymous pipes are synchronous: each waiting read holds a
/// thread pool thread, and on a small CI machine that starved the pool until the tests timed out.
/// </summary>
internal sealed class PipePair : IDisposable
{
    private PipePair(NamedPipeServerStream writer, NamedPipeClientStream reader)
    {
        Writer = writer;
        Reader = reader;
    }

    public Stream Writer { get; }

    public Stream Reader { get; }

    public static async Task<PipePair> CreateAsync()
    {
        string name = "installo-studio-tests-" + Guid.NewGuid().ToString("N");
        var writer = new NamedPipeServerStream(
            name, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        var reader = new NamedPipeClientStream(".", name, PipeDirection.In, PipeOptions.Asynchronous);
        Task connected = writer.WaitForConnectionAsync();
        reader.Connect(10_000);
        await connected.WaitAsync(TimeSpan.FromSeconds(10));
        return new PipePair(writer, reader);
    }

    public void Dispose()
    {
        Writer.Dispose();
        Reader.Dispose();
    }
}
