using Installo.Updates;

namespace Installo.Updater;

/// <summary>Entry point of <c>Installo.Updater.exe</c>. See docs/updates.md.</summary>
internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Installo-Updater/1");
        using var cancel = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancel.Cancel();
        };
        return await UpdaterApp.RunAsync(args, Console.Out, Console.Error, http, new WinTrustVerifier(), new MsiExecLauncher(), history: FeedHistory.ForCurrentUser(), cancellationToken: cancel.Token).ConfigureAwait(false);
    }
}
