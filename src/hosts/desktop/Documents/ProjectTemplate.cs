namespace Installo.Studio.Documents;

/// <summary>The starter file for File, New (the same content as <c>installo init</c> and the VS Code extension).</summary>
internal static class ProjectTemplate
{
    /// <summary>Renders the commented starter project.</summary>
    public static string Render(string name, string manufacturer, Guid upgradeCode)
    {
        return $"""
            # yaml-language-server: $schema=https://raw.githubusercontent.com/installo/installo/main/schema/installo.schema.json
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
            #   - name: {name.Replace("\r", " ").Replace("\n", " ")}
            #     target: App.exe
            #     location: startMenu

            """;
    }

    /// <summary>Quotes a string for a YAML double-quoted scalar.</summary>
    public static string Quote(string value) =>
        "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\r", string.Empty, StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal) + "\"";
}
