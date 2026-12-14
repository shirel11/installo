namespace Installo.Core.Bundle;

/// <summary>Downloads a prerequisite payload at build time (offline bundles). Tests inject a fake.</summary>
public interface IPayloadDownloader
{
    /// <summary>Downloads <paramref name="url"/> (https only) to <paramref name="destinationPath"/>.</summary>
    void Download(Uri url, string destinationPath);
}

/// <summary>Downloads with <see cref="HttpClient"/> over https.</summary>
public sealed class HttpPayloadDownloader : IPayloadDownloader
{
    /// <inheritdoc />
    public void Download(Uri url, string destinationPath)
    {
        if (url.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException($"Only https downloads are allowed: {url}");
        }

        using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Installo-bundle");
        using var response = client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).GetAwaiter().GetResult();
        response.EnsureSuccessStatusCode();
        using var source = response.Content.ReadAsStream();
        using var target = File.Create(destinationPath);
        source.CopyTo(target);
    }
}
