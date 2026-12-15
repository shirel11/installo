namespace Installo.Core.Detect;

/// <summary>The values of <see cref="Suggestion.Kind"/>.</summary>
public static class SuggestionKinds
{
    /// <summary>A prerequisite from the catalog (.NET runtime, Visual C++ redistributable, WebView2, Windows App SDK).</summary>
    public const string Prerequisite = "prerequisite";

    /// <summary>A <c>services</c> entry for an app that is a Windows service.</summary>
    public const string Service = "service";

    /// <summary>A <c>firewall</c> rule for the ports of a web app.</summary>
    public const string Firewall = "firewall";

    /// <summary>A <c>urlReservations</c> entry for a web app.</summary>
    public const string UrlReservation = "urlReservation";

    /// <summary>A <c>product.license</c> value from a license file.</summary>
    public const string License = "license";

    /// <summary>A shortcut (GUI app) or a PATH entry (console tool) for the main executable.</summary>
    public const string MainExecutable = "mainExecutable";

    /// <summary>A <c>product.icon</c> value.</summary>
    public const string Icon = "icon";

    /// <summary>A user editable config file: use <c>configEdits</c> instead of overwriting it on upgrade.</summary>
    public const string ConfigFile = "configFile";

    /// <summary>A <c>signing</c> section because binaries have no Authenticode signature.</summary>
    public const string Signing = "signing";

    /// <summary>A <c>files</c> rule for the publish folder.</summary>
    public const string Files = "files";
}

/// <summary>The values of <see cref="Suggestion.Confidence"/>.</summary>
public static class SuggestionConfidence
{
    /// <summary>Read directly from the files: very unlikely to be wrong.</summary>
    public const string High = "high";

    /// <summary>A strong hint that needs a quick look.</summary>
    public const string Medium = "medium";

    /// <summary>A guess or a default: show it, but do not apply it silently.</summary>
    public const string Low = "low";

    internal static int Rank(string confidence) => confidence switch
    {
        High => 0,
        Medium => 1,
        _ => 2,
    };
}

/// <summary>One thing that the detectors found that the YAML probably wants.</summary>
/// <param name="Kind">One of <see cref="SuggestionKinds"/>.</param>
/// <param name="Title">Short title for a list.</param>
/// <param name="Reason">Why it is suggested: what was found, in plain words.</param>
/// <param name="Yaml">A ready snippet: one top level key with the suggested entry (for example <c>prerequisites:</c> with one item). The client merges it into the file. May be a comment only when the finding has no complete YAML form.</param>
/// <param name="Confidence">One of <see cref="SuggestionConfidence"/>.</param>
/// <param name="Section">The top level YAML key that the snippet belongs to (<c>prerequisites</c>, <c>services</c>, <c>firewall</c>, <c>urlReservations</c>, <c>product</c>, <c>shortcuts</c>, <c>environment</c>, <c>configEdits</c>, <c>signing</c>, <c>files</c>).</param>
public sealed record Suggestion(string Kind, string Title, string Reason, string Yaml, string Confidence, string Section);
