namespace Installo.Core.Model;

/// <summary>Bootstrapper (setup.exe) settings (YAML <c>bundle:</c>). A bundle is produced when prerequisites exist.</summary>
/// <param name="Offline">Embed every prerequisite payload so setup.exe works without internet.</param>
/// <param name="FileName">Output name, default <c>&lt;ProductName&gt;-&lt;Version&gt;-&lt;platform&gt;-setup.exe</c>.</param>
public sealed record BundleSpec(bool Offline = false, string? FileName = null, string? Accent = null);
