namespace Installo.Cli;

/// <summary>The commented starter file written by <c>installo init</c>.</summary>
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
