namespace Installo.Core.Model;

/// <summary>
/// Bootstrapper (setup.exe) settings (YAML <c>bundle:</c>). A build produces only the MSI unless the project asks for a setup.exe:
/// <c>bundle.enabled: true</c>, or a <c>bundle:</c> section that sets offline, fileName or accent. A setup.exe also needs prerequisites.
/// </summary>
/// <param name="Enabled">True when the project asks for a setup.exe next to the MSI.</param>
/// <param name="Offline">Embed every prerequisite payload so setup.exe works without internet.</param>
/// <param name="FileName">Output name, default <c>&lt;ProductName&gt;-&lt;Version&gt;-&lt;platform&gt;-setup.exe</c>.</param>
public sealed record BundleSpec(bool Offline = false, string? FileName = null, string? Accent = null, bool Enabled = false);
