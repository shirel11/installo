using System.Globalization;
using System.Text;
using System.Xml;
using Installo.Core.Diagnostics;
using Installo.Core.Model;

namespace Installo.Core.Outputs;

/// <summary>
/// Writes Group Policy templates for the settings of the application: <c>&lt;Product&gt;.admx</c> and <c>en-US\&lt;Product&gt;.adml</c>.
/// Policies write under <c>Software\Policies\&lt;Manufacturer&gt;\&lt;Product&gt;</c> unless a key is given. The templates describe the
/// application's own registry settings; they do not set MSI properties (Group Policy cannot do that).
/// </summary>
public static class AdmxWriter
{
    /// <summary>XML namespace of ADMX and ADML files.</summary>
    public const string Namespace = "http://schemas.microsoft.com/GroupPolicy/2006/07/PolicyDefinitions";

    /// <summary>Name of the ADMX file that defines the Windows 10 "supported on" entry.</summary>
    public const string SupportedOnReference = "windows:SUPPORTED_Windows_10_0";

    /// <summary>Folder of the English resources below the ADMX file.</summary>
    public const string LanguageFolder = "en-US";

    private const string Revision = "1.0";

    /// <summary>Writes the ADMX and ADML files into <paramref name="folder"/>.</summary>
    /// <returns>The two files, and a warning for each policy whose key is outside the Group Policy keys.</returns>
    public static OutputsResult Write(InstalloProject project, AdmxSpec spec, string folder)
    {
        var baseName = Identifier(project.Product.Name, "Product");
        var admx = Path.Combine(folder, baseName + ".admx");
        var adml = Path.Combine(folder, LanguageFolder, baseName + ".adml");
        Directory.CreateDirectory(Path.Combine(folder, LanguageFolder));
        File.WriteAllBytes(admx, Bytes(RenderAdmx(project, spec)));
        File.WriteAllBytes(adml, Bytes(RenderAdml(project, spec)));

        var diagnostics = new List<Diagnostic>();
        foreach (var policy in spec.Policies)
        {
            var key = KeyOf(project, spec, policy);
            if (!key.StartsWith(@"Software\Policies\", StringComparison.OrdinalIgnoreCase)
                && !key.StartsWith(@"Software\Microsoft\Windows\CurrentVersion\Policies\", StringComparison.OrdinalIgnoreCase))
            {
                diagnostics.Add(new Diagnostic(ExtraOutputCodes.AdmxKeyOutsidePolicies, Severity.Warning,
                    $"Policy {policy.Name} writes to '{key}', which is not a Group Policy key. Windows does not remove such a value when the policy is removed, and the settings are not shown as managed. Use a key below Software\\Policies."));
            }
        }

        return new OutputsResult([admx, adml], diagnostics);
    }

    /// <summary>The registry key (below the hive) a policy writes to.</summary>
    public static string KeyOf(InstalloProject project, AdmxSpec spec, AdmxPolicy policy) =>
        policy.Key ?? spec.Key ?? DefaultKey(project);

    /// <summary>The default key <c>Software\Policies\&lt;Manufacturer&gt;\&lt;Product&gt;</c>.</summary>
    public static string DefaultKey(InstalloProject project) =>
        @"Software\Policies\" + KeyPart(project.Product.Manufacturer) + "\\" + KeyPart(project.Product.Name);

    /// <summary>Builds the text of the ADMX file.</summary>
    public static string RenderAdmx(InstalloProject project, AdmxSpec spec)
    {
        var product = Identifier(project.Product.Name, "Product");
        var category = CategoryId(project);
        return Xml(w =>
        {
            w.WriteStartElement("policyDefinitions", Namespace);
            w.WriteAttributeString("revision", Revision);
            w.WriteAttributeString("schemaVersion", "1.0");

            w.WriteStartElement("policyNamespaces");
            w.WriteStartElement("target");
            w.WriteAttributeString("prefix", product);
            w.WriteAttributeString("namespace", Identifier(project.Product.Manufacturer, "Vendor") + ".Policies." + product);
            w.WriteEndElement();
            w.WriteStartElement("using");
            w.WriteAttributeString("prefix", "windows");
            w.WriteAttributeString("namespace", "Microsoft.Policies.Windows");
            w.WriteEndElement();
            w.WriteEndElement();

            w.WriteStartElement("resources");
            w.WriteAttributeString("minRequiredRevision", Revision);
            w.WriteEndElement();

            w.WriteStartElement("categories");
            w.WriteStartElement("category");
            w.WriteAttributeString("name", category);
            w.WriteAttributeString("displayName", "$(string." + CategoryString(category) + ")");
            w.WriteEndElement();
            w.WriteEndElement();

            w.WriteStartElement("policies");
            foreach (var policy in spec.Policies)
                WritePolicy(w, project, spec, policy, category);
            w.WriteEndElement();

            w.WriteEndElement();
        });
    }

    /// <summary>Builds the text of the English ADML file.</summary>
    public static string RenderAdml(InstalloProject project, AdmxSpec spec) => Xml(w =>
    {
        w.WriteStartElement("policyDefinitionResources", Namespace);
        w.WriteAttributeString("revision", Revision);
        w.WriteAttributeString("schemaVersion", "1.0");
        w.WriteElementString("displayName", project.Product.Name);
        w.WriteElementString("description", $"Group Policy settings of {project.Product.Name} ({project.Product.Manufacturer}).");

        w.WriteStartElement("resources");
        w.WriteStartElement("stringTable");
        String(w, CategoryString(CategoryId(project)), spec.Category ?? project.Product.Name);
        foreach (var policy in spec.Policies)
        {
            String(w, policy.Name, policy.DisplayName);
            if (!string.IsNullOrWhiteSpace(policy.Explain))
                String(w, policy.Name + "__Explain", policy.Explain!);
            for (var i = 0; i < policy.Items.Count; i++)
                String(w, ItemString(policy, i), policy.Items[i].DisplayName);
        }

        w.WriteEndElement();

        w.WriteStartElement("presentationTable");
        foreach (var policy in spec.Policies.Where(HasElement))
        {
            w.WriteStartElement("presentation");
            w.WriteAttributeString("id", policy.Name);
            switch (policy.Type)
            {
                case AdmxPolicyType.Text:
                    w.WriteStartElement("textBox");
                    w.WriteAttributeString("refId", ElementId(policy));
                    w.WriteElementString("label", policy.DisplayName);
                    if (policy.Default is not null)
                        w.WriteElementString("defaultValue", policy.Default);
                    w.WriteEndElement();
                    break;
                case AdmxPolicyType.Number:
                    w.WriteStartElement("decimalTextBox");
                    w.WriteAttributeString("refId", ElementId(policy));
                    if (long.TryParse(policy.Default, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
                        w.WriteAttributeString("defaultValue", number.ToString(CultureInfo.InvariantCulture));
                    w.WriteString(policy.DisplayName);
                    w.WriteEndElement();
                    break;
                default:
                    w.WriteStartElement("dropdownList");
                    w.WriteAttributeString("refId", ElementId(policy));
                    w.WriteAttributeString("defaultItem", "0");
                    w.WriteString(policy.DisplayName);
                    w.WriteEndElement();
                    break;
            }

            w.WriteEndElement();
        }

        w.WriteEndElement();
        w.WriteEndElement();
        w.WriteEndElement();
    });

    /// <summary>Id of the category: <c>&lt;Product&gt;_Category</c> (letters and digits of the product name).</summary>
    public static string CategoryId(InstalloProject project) => Identifier(project.Product.Name, "Product") + "_Category";

    /// <summary>Turns a name into an id of ASCII letters and digits that starts with a letter; <paramref name="fallback"/> when nothing is left.</summary>
    public static string Identifier(string name, string fallback)
    {
        var sb = new StringBuilder();
        foreach (var c in name)
        {
            if (char.IsAsciiLetterOrDigit(c))
                sb.Append(c);
        }

        if (sb.Length == 0)
            return fallback;
        return char.IsAsciiLetter(sb[0]) ? sb.ToString() : fallback + sb;
    }

    private static string CategoryString(string categoryId) => "Category__" + categoryId;

    private static string ElementId(AdmxPolicy policy) => policy.Name + "_Value";

    private static string ItemString(AdmxPolicy policy, int index) => policy.Name + "__Item" + index.ToString(CultureInfo.InvariantCulture);

    private static bool HasElement(AdmxPolicy policy) => policy.Type != AdmxPolicyType.Boolean;

    private static string KeyPart(string text) => text.Replace('\\', ' ').Trim();

    private static void String(XmlWriter w, string id, string text)
    {
        w.WriteStartElement("string");
        w.WriteAttributeString("id", id);
        w.WriteString(text);
        w.WriteEndElement();
    }

    private static void WritePolicy(XmlWriter w, InstalloProject project, AdmxSpec spec, AdmxPolicy policy, string category)
    {
        w.WriteStartElement("policy");
        w.WriteAttributeString("name", policy.Name);
        w.WriteAttributeString("class", policy.Scope.ToString());
        w.WriteAttributeString("displayName", "$(string." + policy.Name + ")");
        if (!string.IsNullOrWhiteSpace(policy.Explain))
            w.WriteAttributeString("explainText", "$(string." + policy.Name + "__Explain)");
        if (HasElement(policy))
            w.WriteAttributeString("presentation", "$(presentation." + policy.Name + ")");
        w.WriteAttributeString("key", KeyOf(project, spec, policy));
        if (policy.Type == AdmxPolicyType.Boolean)
            w.WriteAttributeString("valueName", policy.ValueName);

        w.WriteStartElement("parentCategory");
        w.WriteAttributeString("ref", category);
        w.WriteEndElement();
        w.WriteStartElement("supportedOn");
        w.WriteAttributeString("ref", SupportedOnReference);
        w.WriteEndElement();

        if (policy.Type == AdmxPolicyType.Boolean)
        {
            w.WriteStartElement("enabledValue");
            WriteDecimal(w, 1);
            w.WriteEndElement();
            w.WriteStartElement("disabledValue");
            WriteDecimal(w, 0);
            w.WriteEndElement();
        }
        else
        {
            w.WriteStartElement("elements");
            switch (policy.Type)
            {
                case AdmxPolicyType.Text:
                    w.WriteStartElement("text");
                    w.WriteAttributeString("id", ElementId(policy));
                    w.WriteAttributeString("valueName", policy.ValueName);
                    w.WriteEndElement();
                    break;
                case AdmxPolicyType.Number:
                    w.WriteStartElement("decimal");
                    w.WriteAttributeString("id", ElementId(policy));
                    w.WriteAttributeString("valueName", policy.ValueName);
                    if (policy.Min is { } min)
                        w.WriteAttributeString("minValue", min.ToString(CultureInfo.InvariantCulture));
                    if (policy.Max is { } max)
                        w.WriteAttributeString("maxValue", max.ToString(CultureInfo.InvariantCulture));
                    w.WriteEndElement();
                    break;
                default:
                    w.WriteStartElement("enum");
                    w.WriteAttributeString("id", ElementId(policy));
                    w.WriteAttributeString("valueName", policy.ValueName);
                    for (var i = 0; i < policy.Items.Count; i++)
                    {
                        w.WriteStartElement("item");
                        w.WriteAttributeString("displayName", "$(string." + ItemString(policy, i) + ")");
                        w.WriteStartElement("value");
                        if (long.TryParse(policy.Items[i].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) && number >= 0)
                            WriteDecimal(w, number);
                        else
                            w.WriteElementString("string", policy.Items[i].Value);
                        w.WriteEndElement();
                        w.WriteEndElement();
                    }

                    w.WriteEndElement();
                    break;
            }

            w.WriteEndElement();
        }

        w.WriteEndElement();
    }

    private static void WriteDecimal(XmlWriter w, long value)
    {
        w.WriteStartElement("decimal");
        w.WriteAttributeString("value", value.ToString(CultureInfo.InvariantCulture));
        w.WriteEndElement();
    }

    private static string Xml(Action<XmlWriter> write)
    {
        var sb = new StringBuilder();
        var settings = new XmlWriterSettings { Indent = true, IndentChars = "  ", NewLineChars = "\r\n", OmitXmlDeclaration = true };
        using (var w = XmlWriter.Create(sb, settings))
        {
            write(w);
        }

        return "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n" + sb + "\r\n";
    }

    private static byte[] Bytes(string text) => new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(text)).ToArray();
}
