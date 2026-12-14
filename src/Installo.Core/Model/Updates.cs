namespace Installo.Core.Model;

/// <summary>Built-in updates (<c>updates:</c>): the product is installed together with a small updater that reads a signed JSON feed.</summary>
/// <param name="Feed">https address of the feed (JSON). The signature is read from the same address plus <c>.sig</c>.</param>
/// <param name="PublicKey">Public key file (PEM, ECDSA P-256 or RSA), relative to the YAML file. Its content is stored in the updater configuration.</param>
public sealed record UpdatesSpec(string Feed, string PublicKey)
{
    /// <summary>Channel the product follows (default <c>stable</c>).</summary>
    public string Channel { get; init; } = "stable";

    /// <summary>True when the application is meant to ask the updater at start (default true). The updater never starts by itself.</summary>
    public bool CheckOnStart { get; init; } = true;
}
