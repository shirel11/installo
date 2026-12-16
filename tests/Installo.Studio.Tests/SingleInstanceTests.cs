using Installo.Studio.Shell;

namespace Installo.Studio.Tests;

public class SingleInstanceTests
{
    private static string UniqueName() => "Installo.Studio.Tests." + Guid.NewGuid().ToString("N");

    [Fact]
    public async Task SecondInstanceForwardsItsFiles()
    {
        string name = UniqueName();
        using var first = new SingleInstance(name);
        Assert.True(first.TryBecomePrimary());
        var received = new TaskCompletionSource<StartupArguments>();
        first.ArgumentsReceived += a => received.TrySetResult(a);

        using var second = new SingleInstance(name);
        Assert.False(second.TryBecomePrimary());
        Assert.True(second.Forward(new StartupArguments([@"C:\proj\one.yaml", @"C:\proj\two.yaml"]), TimeSpan.FromSeconds(20)));

        Task done = await Task.WhenAny(received.Task, Task.Delay(TimeSpan.FromSeconds(30)));
        Assert.Same(received.Task, done);
        Assert.Equal([@"C:\proj\one.yaml", @"C:\proj\two.yaml"], (await received.Task).Files);
    }

    [Fact]
    public async Task PrimaryKeepsListeningForMoreForwards()
    {
        string name = UniqueName();
        using var first = new SingleInstance(name);
        Assert.True(first.TryBecomePrimary());
        var all = new System.Collections.Concurrent.ConcurrentQueue<string?>();
        var two = new TaskCompletionSource();
        first.ArgumentsReceived += a =>
        {
            all.Enqueue(a.FileToOpen);
            if (all.Count == 2)
            {
                two.TrySetResult();
            }
        };

        using var other = new SingleInstance(name);
        Assert.True(other.Forward(new StartupArguments([@"C:\a.yaml"]), TimeSpan.FromSeconds(20)));
        Assert.True(other.Forward(new StartupArguments([@"C:\b.yaml"]), TimeSpan.FromSeconds(20)));
        await Task.WhenAny(two.Task, Task.Delay(TimeSpan.FromSeconds(30)));
        Assert.Equal(new string?[] { @"C:\a.yaml", @"C:\b.yaml" }, all.ToArray());
    }

    [Fact]
    public void Forward_WithNoPrimaryReturnsFalse()
    {
        using var lonely = new SingleInstance(UniqueName());
        Assert.False(lonely.Forward(new StartupArguments([@"C:\a.yaml"]), TimeSpan.FromMilliseconds(300)));
    }

    [Fact]
    public void DifferentNamesDoNotInterfere()
    {
        using var a = new SingleInstance(UniqueName());
        using var b = new SingleInstance(UniqueName());
        Assert.True(a.TryBecomePrimary());
        Assert.True(b.TryBecomePrimary());
    }
}
