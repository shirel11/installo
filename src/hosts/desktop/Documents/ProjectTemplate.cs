namespace Installo.Studio.Documents;

/// <summary>The starter file for File, New.</summary>
internal static class ProjectTemplate
{
    /// <summary>
    /// Text of a new project file: only the schema comment. With no project in it, Studio opens the setup wizard,
    /// which imports a Visual Studio solution or project, or starts from a template, and writes the YAML.
    /// </summary>
    public const string Empty =
        "# yaml-language-server: $schema=https://raw.githubusercontent.com/installo/installo/main/schema/installo.schema.json\n" +
        "# Installo project file. Build with: installo build\n";
}
