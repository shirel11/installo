namespace Installo.Core.Parsing;

/// <summary>
/// The one entry point for loading a project: callers (build pipeline, CLI, server, importers) go through here
/// instead of calling <see cref="ProjectParser"/> directly.
/// </summary>
public static class ProjectLoader
{
    /// <summary>Reads and parses the YAML file at <paramref name="path"/>.</summary>
    /// <param name="path">Path of the YAML file.</param>
    /// <param name="options">Profile, variable overrides and editor mode; null for the defaults.</param>
    /// <returns>The project (null on errors) and the diagnostics.</returns>
    public static ParseResult LoadFile(string path, ParseOptions? options = null) => ProjectParser.ParseFile(path, options);

    /// <summary>Parses YAML <paramref name="yamlText"/> that belongs to the file <paramref name="filePath"/> (used for relative paths and diagnostics).</summary>
    /// <param name="yamlText">The YAML text.</param>
    /// <param name="filePath">Path the text is attributed to; it need not exist on disk.</param>
    /// <param name="options">Profile, variable overrides and editor mode; null for the defaults.</param>
    /// <returns>The project (null on errors) and the diagnostics.</returns>
    public static ParseResult LoadText(string yamlText, string filePath, ParseOptions? options = null) => ProjectParser.Parse(yamlText, filePath, options);
}
