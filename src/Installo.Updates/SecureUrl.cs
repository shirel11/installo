namespace Installo.Updates;

/// <summary>The https-only rule for every address the updater uses.</summary>
public static class SecureUrl
{
    /// <summary>Checks that the text is an absolute https URL without user name or password. http, ftp and file are refused.</summary>
    /// <param name="text">The URL.</param>
    /// <param name="what">Name of the field, for the message.</param>
    /// <returns>The parsed URL.</returns>
    /// <exception cref="UpdateException">The URL is not an absolute https URL.</exception>
    public static Uri Require(string? text, string what)
    {
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new UpdateException(UpdateError.InsecureUrl, $"'{what}' must be an https URL, but it is '{text}'. Plain http is never used for updates.");
        }

        if (uri.UserInfo.Length > 0 || uri.Host.Length == 0)
        {
            throw new UpdateException(UpdateError.InsecureUrl, $"'{what}' must not contain a user name or password.");
        }

        return uri;
    }

    /// <summary>True when the text is an absolute https URL without credentials.</summary>
    /// <param name="text">The URL.</param>
    public static bool IsValid(string? text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0 && uri.Host.Length > 0;
}
