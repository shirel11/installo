using System.Xml;
using System.Xml.Linq;

namespace Installo.Core.Import.Wix;

/// <summary>Namespace aware helpers for reading WiX v3 and v4+ source.</summary>
internal static class WixXml
{
    public const string V3 = "http://schemas.microsoft.com/wix/2006/wi";
    public const string V4 = "http://wixtoolset.org/schemas/v4/wxs";

    /// <summary>True for the core WiX namespace of any version.</summary>
    public static bool IsCore(XName name) => name.NamespaceName is V3 or V4;

    /// <summary>True when the element is a core WiX element with this local name.</summary>
    public static bool Is(this XElement e, string local) => IsCore(e.Name) && e.Name.LocalName == local;

    /// <summary>True when the element is a core WiX element with one of these local names.</summary>
    public static bool IsAny(this XElement e, params string[] locals) => IsCore(e.Name) && locals.Contains(e.Name.LocalName);

    /// <summary>
    /// The extension a namespace belongs to in lower case (<c>util</c>, <c>fw</c> as <c>firewall</c>, <c>http</c>, <c>ui</c>, <c>bal</c>, <c>netfx</c>, <c>iis</c>, <c>sql</c>),
    /// or an empty text for the core namespace and for unknown namespaces.
    /// </summary>
    public static string Extension(XName name)
    {
        var ns = name.NamespaceName;
        if (ns.Length == 0 || IsCore(name))
        {
            return "";
        }

        var last = ns[(ns.LastIndexOf('/') + 1)..].ToLowerInvariant();
        return last.EndsWith("extension", StringComparison.Ordinal) ? last[..^"extension".Length] : last;
    }

    /// <summary>True when the element belongs to the extension and has this local name.</summary>
    public static bool IsExt(this XElement e, string extension, string local) =>
        e.Name.LocalName == local && Extension(e.Name) == extension;

    /// <summary>Attribute value without a namespace, or null.</summary>
    public static string? A(this XElement e, string name)
    {
        var value = e.Attribute(name)?.Value;
        return value is null ? null : value.Trim();
    }

    /// <summary>True for the WiX yes values.</summary>
    public static bool Yes(string? value) => value is not null && value.Trim().ToLowerInvariant() is "yes" or "true" or "1";

    /// <summary>Child elements of the core namespace with this local name.</summary>
    public static IEnumerable<XElement> Kids(this XElement e, string local) => e.Elements().Where(c => c.Is(local));

    /// <summary>Line number of the element in the preprocessed source (the same as in the file for the main file).</summary>
    public static int Line(this XElement e) => e is IXmlLineInfo info && info.HasLineInfo() ? info.LineNumber : 0;

    /// <summary>Column number of the element.</summary>
    public static int Column(this XElement e) => e is IXmlLineInfo info && info.HasLineInfo() ? info.LinePosition : 0;

    /// <summary>Takes the long name of a WiX <c>short|long</c> name pair.</summary>
    public static string LongName(string name)
    {
        var bar = name.IndexOf('|');
        return bar >= 0 ? name[(bar + 1)..] : name;
    }
}
