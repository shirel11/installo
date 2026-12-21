namespace Installo.Core.Parsing;

/// <summary>Diagnostic codes of the custom wizard pages reader (INS1050 to INS1069).</summary>
public static class PageParseCodes
{
    /// <summary>A page id is not a valid identifier.</summary>
    public const string InvalidPageId = "INS1050";

    /// <summary>Two pages share the same id.</summary>
    public const string DuplicatePageId = "INS1051";

    /// <summary>A field id is not a public property name (upper case letters, digits and underscore).</summary>
    public const string InvalidFieldId = "INS1052";

    /// <summary>Two fields share the same id (field ids are property names and must be unique across all pages).</summary>
    public const string DuplicateFieldId = "INS1053";

    /// <summary>A choice field has no options, duplicate options, or a default that is not one of the options.</summary>
    public const string InvalidChoice = "INS1054";

    /// <summary>A number field has min greater than max.</summary>
    public const string InvalidRange = "INS1055";

    /// <summary>A pattern is not a valid .NET regular expression.</summary>
    public const string InvalidPattern = "INS1056";

    /// <summary>An action's <c>run</c> is not one of the built-in checks.</summary>
    public const string UnknownAction = "INS1057";

    /// <summary>Warning: a password field has a default value; it is ignored.</summary>
    public const string PasswordDefault = "INS1058";

    /// <summary>A <c>when</c> condition is not well formed.</summary>
    public const string InvalidCondition = "INS1059";

    /// <summary>A page has no fields.</summary>
    public const string EmptyPage = "INS1060";

    /// <summary>A default value does not fit the field type (for example a port outside 1 to 65535).</summary>
    public const string InvalidDefault = "INS1061";

    /// <summary>Warning: a field option (min, max, pattern, options) does not apply to the field type and is ignored.</summary>
    public const string OptionIgnored = "INS1062";

    /// <summary>A custom page gives both <c>fields</c> or <c>actions</c> and <c>blocks</c>.</summary>
    public const string FieldsAndBlocks = "INS1063";

    /// <summary><c>columns</c> inside <c>columns</c>, the wrong number of columns, or blocks nested deeper than 4 levels.</summary>
    public const string InvalidBlockNesting = "INS1064";

    /// <summary>A <c>part</c> is unknown, belongs to another screen, is used twice, or is used on a custom page.</summary>
    public const string InvalidPart = "INS1065";

    /// <summary>A required part of a standard screen is missing from its <c>blocks</c>, or has a <c>when</c>.</summary>
    public const string RequiredPartMissing = "INS1066";

    /// <summary><c>hidden</c> on a screen that cannot be hidden.</summary>
    public const string CannotHideScreen = "INS1067";

    /// <summary>A <c>field</c> or <c>action</c> block on a screen that does not take inputs.</summary>
    public const string FieldNotAllowedHere = "INS1068";

    /// <summary>An <c>image</c> is not an existing image file (.png, .ico, .jpg, .jpeg or .bmp), or a <c>link</c> url is not an https address.</summary>
    public const string InvalidBlockResource = "INS1069";
}
