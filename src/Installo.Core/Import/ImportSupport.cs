using System.Text.RegularExpressions;
using Installo.Core.Ids;

namespace Installo.Core.Import;

/// <summary>Small helpers shared by the text-based importers (Inno Setup and Visual Studio setup projects).</summary>
internal static class ImportSupport
{
    private static readonly Guid GeneratedCodeNamespace = Guid.Parse("6f1d0c2e-3d7a-4b6b-9a3e-1d5c7f0a4b21");

    /// <summary>Deterministic UpgradeCode for sources that carry none.</summary>
    public static Guid DeriveCode(string name) => DeterministicGuid.Create(GeneratedCodeNamespace, name);

    /// <summary>Parses a GUID in any of the usual spellings (with or without braces). Empty GUIDs do not count.</summary>
    public static bool TryGuid(string? text, out Guid guid)
    {
        guid = Guid.Empty;
        return text is not null && Guid.TryParse(text.Trim().Trim('{', '}'), out guid) && guid != Guid.Empty;
    }

    /// <summary>
    /// Turns a path written relative to the source file into a path relative to the output folder, with forward slashes.
    /// A trailing slash is kept. Rooted paths are returned with forward slashes only.
    /// </summary>
    public static string Rebase(string path, string sourceDirectory, string? outputDirectory)
    {
        var slashed = path.Replace('\\', '/');
        if (Path.IsPathRooted(path) || outputDirectory is null)
        {
            return slashed;
        }

        var trailing = slashed.EndsWith('/');
        var full = Path.GetFullPath(Path.Combine(sourceDirectory, slashed));
        var relative = Path.GetRelativePath(Path.GetFullPath(outputDirectory), full).Replace('\\', '/');
        if (relative.Length == 0 || relative == ".")
        {
            return "./";
        }

        return trailing && !relative.EndsWith('/') ? relative + "/" : relative;
    }

    /// <summary>Parses a version; a short one such as <c>1.0</c> is padded with zeros to three fields. Returns the padded text when padding was needed.</summary>
    public static bool TryVersion(string? text, out MsiVersion version, out string? padded)
    {
        padded = null;
        if (MsiVersion.TryParse(text, out version, out _))
        {
            return true;
        }

        if (text is not null && Regex.IsMatch(text.Trim(), @"^\d+(\.\d+){0,1}$"))
        {
            var candidate = text.Trim() + (text.Trim().Contains('.') ? ".0" : ".0.0");
            if (MsiVersion.TryParse(candidate, out version, out _))
            {
                padded = candidate;
                return true;
            }
        }

        return false;
    }

    /// <summary>Makes a valid MSI identifier out of a name (feature ids).</summary>
    public static string ToId(string name)
    {
        var id = Regex.Replace(name.Trim(), "[^A-Za-z0-9_]+", "_").Trim('_');
        if (id.Length == 0)
        {
            id = "item";
        }

        if (char.IsDigit(id[0]))
        {
            id = "_" + id;
        }

        return id.Length > MsiIdentifier.MaxLength ? id[..MsiIdentifier.MaxLength] : id;
    }
}
