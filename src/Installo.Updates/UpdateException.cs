namespace Installo.Updates;

/// <summary>Why an update check or install stopped.</summary>
public enum UpdateError
{
    /// <summary>A URL is not an absolute https URL.</summary>
    InsecureUrl,

    /// <summary>The updater configuration file is missing or not valid.</summary>
    ConfigInvalid,

    /// <summary>The feed or the signature could not be downloaded.</summary>
    DownloadFailed,

    /// <summary>The feed is not valid JSON or a field is missing or wrong.</summary>
    FeedInvalid,

    /// <summary>The public key is not an ECDSA P-256 or RSA (2048 bits or more) public key.</summary>
    KeyInvalid,

    /// <summary>The signature file is missing or is not base64.</summary>
    SignatureMissing,

    /// <summary>The signature does not match the feed and the public key.</summary>
    SignatureInvalid,

    /// <summary>The feed belongs to another product.</summary>
    ProductMismatch,

    /// <summary>The feed is for another channel.</summary>
    ChannelMismatch,

    /// <summary>The feed version is older than the installed version and the feed does not allow a rollback.</summary>
    Downgrade,

    /// <summary>The installed version is older than the <c>minimumVersion</c> of the feed.</summary>
    VersionTooOld,

    /// <summary>The downloaded MSI does not have the size the feed promises.</summary>
    SizeMismatch,

    /// <summary>The SHA-256 of the downloaded MSI is not the one in the feed.</summary>
    HashMismatch,

    /// <summary>The MSI has no valid Authenticode signature, but the product requires one.</summary>
    NotSigned,

    /// <summary>The installer could not be started.</summary>
    LaunchFailed,

    /// <summary>The feed is past its <c>expires</c> time.</summary>
    FeedExpired,

    /// <summary>The feed is older than one this computer has already seen (lower <c>sequence</c>, or none where there was one before).</summary>
    FeedReplayed,

    /// <summary>The downloaded MSI is signed by another publisher than the installed product.</summary>
    PublisherMismatch,

    /// <summary>The publisher of the installed product cannot be read, so the downloaded MSI cannot be compared with it.</summary>
    PublisherUnknown,

    /// <summary>The feed has no <c>sequence</c> or no <c>expires</c>, and the product requires both.</summary>
    FeedNotNumbered,
}

/// <summary>An update check or install failed a check. The message says what happened and is safe to show to a user.</summary>
public sealed class UpdateException : Exception
{
    /// <summary>Creates the exception.</summary>
    /// <param name="error">What failed.</param>
    /// <param name="message">Explanation for the user.</param>
    /// <param name="inner">The exception that caused this one, if any.</param>
    public UpdateException(UpdateError error, string message, Exception? inner = null)
        : base(message, inner) => Error = error;

    /// <summary>What failed.</summary>
    public UpdateError Error { get; }
}
