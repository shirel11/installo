using System.Reflection;
using System.Text;

namespace Installo.Cli;

/// <summary>The project templates of <c>installo init --template</c>, stored as embedded installo.yaml texts.</summary>
internal static class ProjectTemplates
{
    private const string ResourcePrefix = "Installo.Cli.Templates.";

    /// <summary>Template names with a one line description, in display order.</summary>
    public static readonly IReadOnlyList<(string Name, string Description)> All =
    [
        ("wpf", "WPF desktop app (.NET), with the .NET Desktop Runtime prerequisite"),
        ("winforms", "Windows Forms desktop app (.NET)"),
        ("winui3", "WinUI 3 app, with the Windows App SDK prerequisite"),
        ("service", "Windows service with an optional firewall rule"),
        ("aspnetcore-iis", "ASP.NET Core website hosted in IIS (iis section)"),
        ("aspnetcore-kestrel", "ASP.NET Core on Kestrel as a service, with URL reservation and firewall"),
        ("worker", "Worker service (.NET Generic Host) as a Windows service"),
        ("console", "Console tool added to PATH"),
        ("vsto", "VSTO / Office add-in registered through the registry"),
        ("cpp", "Native C++ app, with the Visual C++ redistributable prerequisite"),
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

    /// <summary>Letters and digits of the name, usable as a service name, pool name or add-in id.</summary>
    internal static string Identifier(string name)
    {
        var id = new string(name.Where(char.IsAsciiLetterOrDigit).ToArray());
        return id.Length == 0 ? "App" : id;
    }

    private static string Escape(string value) => value.Replace("\\", "\\\\").Replace("\"", "\\\"");
}
