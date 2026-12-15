using System.Text;

namespace Installo.Core.Authoring;

/// <summary>One starter project: the id used by <c>installo init --template</c>, a short title and a one line description.</summary>
/// <param name="Name">Template id.</param>
/// <param name="Title">Short title for a picker.</param>
/// <param name="Description">One line description.</param>
public readonly record struct TemplateInfo(string Name, string Title, string Description)
{
    /// <summary>Deconstructs to the id and the description (the form <c>installo init --list-templates</c> prints).</summary>
    public void Deconstruct(out string name, out string description)
    {
        name = Name;
        description = Description;
    }
}

/// <summary>The project templates of <c>installo init --template</c>, stored as embedded installo.yaml texts. Shared by the CLI and the server.</summary>
public static class ProjectTemplates
{
    private const string ResourcePrefix = "Installo.Core.Authoring.Templates.";

    /// <summary>The id of the minimal commented starter that <see cref="Render"/> does not handle (use <see cref="RenderBlank"/>).</summary>
    public const string BlankId = "blank";

    /// <summary>Templates in display order.</summary>
    public static readonly IReadOnlyList<TemplateInfo> All =
    [
        new("wpf", "WPF desktop app", "WPF desktop app (.NET), with the .NET Desktop Runtime prerequisite"),
        new("winforms", "Windows Forms desktop app", "Windows Forms desktop app (.NET)"),
        new("winui3", "WinUI 3 app", "WinUI 3 app, with the Windows App SDK prerequisite"),
        new("service", "Windows service", "Windows service with an optional firewall rule"),
        new("aspnetcore-iis", "ASP.NET Core in IIS", "ASP.NET Core website hosted in IIS (iis section)"),
        new("aspnetcore-kestrel", "ASP.NET Core on Kestrel", "ASP.NET Core on Kestrel as a service, with URL reservation and firewall"),
        new("worker", "Worker service", "Worker service (.NET Generic Host) as a Windows service"),
        new("console", "Console tool", "Console tool added to PATH"),
        new("vsto", "VSTO / Office add-in", "VSTO / Office add-in registered through the registry"),
        new("cpp", "Native C++ app", "Native C++ app, with the Visual C++ redistributable prerequisite"),
    ];

    /// <summary>True when <paramref name="name"/> is a known template.</summary>
    public static bool Exists(string name) => All.Any(t => t.Name == name);

    /// <summary>Renders a template with the given values.</summary>
    /// <param name="template">Template name, one of <see cref="All"/>.</param>
    /// <param name="name">Product name.</param>
    /// <param name="manufacturer">Manufacturer.</param>
    /// <param name="upgradeCode">New upgrade code.</param>
    /// <param name="exe">Executable file name, for example MyApp.exe.</param>
    public static string Render(string template, string name, string manufacturer, Guid upgradeCode, string exe)
    {
        var resource = ResourcePrefix + template + ".yaml";
        using var stream = typeof(ProjectTemplates).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Template resource '{resource}' is missing.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var text = reader.ReadToEnd().Replace("\r\n", "\n");
        return text
            .Replace("{{name}}", Escape(name))
            .Replace("{{manufacturer}}", Escape(manufacturer))
            .Replace("{{upgradeCode}}", upgradeCode.ToString().ToUpperInvariant())
            .Replace("{{exe}}", exe)
            .Replace("{{id}}", Identifier(name));
    }

    /// <summary>Renders the minimal commented starter file that <c>installo init</c> writes without a template.</summary>
    public static string RenderBlank(string name, string manufacturer, Guid upgradeCode) => InitTemplate.Render(name, manufacturer, upgradeCode);

    /// <summary>Letters and digits of the name, usable as a service name, pool name or add-in id.</summary>
    public static string Identifier(string name)
    {
        var id = new string(name.Where(char.IsAsciiLetterOrDigit).ToArray());
        return id.Length == 0 ? "App" : id;
    }

    private static string Escape(string value) => value.Replace("\\", "\\\\").Replace("\"", "\\\"");
}

/// <summary>The commented starter file written by <c>installo init</c> without a template.</summary>
internal static class InitTemplate
{
    /// <summary>Renders the starter YAML.</summary>
    public static string Render(string name, string manufacturer, Guid upgradeCode) => $"""
        # yaml-language-server: $schema=schema/installo.schema.json
        # Installo project file. Build with: installo build
        schemaVersion: 1

        product:
          name: {Quote(name)}
          manufacturer: {Quote(manufacturer)}
          version: 1.0.0
          # Identifies this product family across versions. Never change it.
          upgradeCode: {upgradeCode.ToString().ToUpperInvariant()}

        platform: x64
        scope: perMachine

        # Folders or files to install. Paths are relative to this file.
        files:
          - source: ./bin/Release/publish

        # Uncomment to add a Start menu shortcut.
        # shortcuts:
        #   - name: {name}
        #     target: App.exe
        #     location: startMenu
        """.Replace("\r\n", "\n") + "\n";

    private static string Quote(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
}
