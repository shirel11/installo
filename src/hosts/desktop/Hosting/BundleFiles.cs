namespace Installo.Studio.Hosting;

/// <summary>Maps a URL path of the virtual host to a file inside the bundled <c>studio-web</c> folder.</summary>
internal static class BundleFiles
{
    private static readonly Dictionary<string, string> ContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8",
        [".js"] = "text/javascript; charset=utf-8",
        [".mjs"] = "text/javascript; charset=utf-8",
        [".css"] = "text/css; charset=utf-8",
        [".json"] = "application/json; charset=utf-8",
        [".map"] = "application/json; charset=utf-8",
        [".svg"] = "image/svg+xml",
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".gif"] = "image/gif",
        [".webp"] = "image/webp",
        [".ico"] = "image/x-icon",
        [".woff"] = "font/woff",
        [".woff2"] = "font/woff2",
        [".ttf"] = "font/ttf",
        [".otf"] = "font/otf",
        [".wasm"] = "application/wasm",
        [".txt"] = "text/plain; charset=utf-8",
    };

    /// <summary>True for the paths that mean the page itself: <c>/</c> and <c>/index.html</c>.</summary>
    public static bool IsIndex(string urlPath) =>
        urlPath is "" or "/" || string.Equals(urlPath, "/index.html", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The file for a URL path, or null when it does not exist or would leave the bundle folder
    /// (<c>..</c>, encoded separators, drive letters, alternate streams).
    /// </summary>
    public static string? Resolve(string bundleRoot, string urlPath)
    {
        string relative;
        try
        {
            relative = Uri.UnescapeDataString(urlPath).TrimStart('/', '\\');
        }
        catch (UriFormatException)
        {
            return null;
        }

        if (relative.Length == 0 || relative.Contains(':') || relative.Contains('\0'))
        {
            return null;
        }

        string root = Path.GetFullPath(bundleRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string full = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) && File.Exists(full) ? full : null;
    }

    /// <summary>The Content-Type of a file, by extension (<c>application/octet-stream</c> when unknown).</summary>
    public static string ContentType(string file) =>
        ContentTypes.TryGetValue(Path.GetExtension(file), out string? type) ? type : "application/octet-stream";
}
