using Installo.Core.Build;
using Installo.Core.Model;
using YamlDotNet.RepresentationModel;

namespace Installo.Core.Parsing;

// Reader for the optional 'fonts' section.
public static partial class ProjectParser
{
    private static FontSpec? ReadFont(ParseContext ctx, YamlNode item, ISet<string> featureIds)
    {
        if (!AsMap(ctx, item, "fonts", out var node))
        {
            return null;
        }

        var map = new MapReader(ctx, node, "fonts[]", "file", "title", "feature");
        var file = map.String("file", required: true);
        var title = map.String("title");
        var feature = CheckFeature(ctx, map, featureIds);
        if (file is null)
        {
            return null;
        }

        var extension = Path.GetExtension(file).ToLowerInvariant();
        if (extension is not (".ttf" or ".otf" or ".ttc"))
        {
            ctx.Error(FontCertificateCodes.FontExtension,
                $"Invalid font file '{file}'. Fonts must be .ttf, .otf or .ttc files (the extension itself cannot contain a wildcard).", map.Get("file")!);
        }

        if (title is not null && file.IndexOfAny(['*', '?']) >= 0)
        {
            ctx.Error(ParseCodes.InvalidValue, "'fonts[].title' cannot be used when 'file' contains a wildcard. List the font on its own to give it a title.", map.Get("title")!);
        }

        return new FontSpec(file, title, feature);
    }
}
