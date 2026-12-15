namespace Installo.Core.Parsing;

/// <summary>Diagnostic codes of <c>assets</c> and <c>texts</c> (INS1137 to INS1139, INS1149, INS3128 and INS3129).</summary>
public static class NamedValueCodes
{
    /// <summary>An <c>${asset:name}</c> reference names an asset that is not declared under <c>assets</c>.</summary>
    public const string UnknownAsset = "INS1137";

    /// <summary>A <c>${text:key}</c> reference names a text that is not declared under <c>texts</c>.</summary>
    public const string UnknownText = "INS1138";

    /// <summary>An <c>assets</c> or <c>texts</c> section is malformed (bad name, wrong shape, unknown language, a reference inside a definition).</summary>
    public const string InvalidDefinition = "INS1139";

    /// <summary>The file of an asset does not exist.</summary>
    public const string AssetFileNotFound = "INS1149";

    /// <summary>Warning: a text has no translation for a language of <c>ui.languages</c> (the default language is shown instead).</summary>
    public const string TextMissingTranslation = "INS3128";

    /// <summary>Info: a text is declared under <c>texts</c> but never referenced.</summary>
    public const string UnusedText = "INS3129";
}
