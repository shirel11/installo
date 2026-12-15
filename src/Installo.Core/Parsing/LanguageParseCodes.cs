namespace Installo.Core.Parsing;

/// <summary>Diagnostic codes of the installer language settings: <c>product.language</c>, <c>ui.languages</c> and <c>ui.strings</c> (INS1106 to INS1109).</summary>
public static class LanguageParseCodes
{
    /// <summary>A language (<c>product.language</c>, an entry of <c>ui.languages</c> or a key of <c>ui.strings</c>) is not a known culture name.</summary>
    public const string UnknownLanguage = "INS1106";

    /// <summary><c>ui.languages</c> is empty or lists a language twice.</summary>
    public const string InvalidLanguageList = "INS1107";

    /// <summary><c>product.language</c> differs from the first <c>ui.languages</c> entry, or <c>ui.strings</c> names a language that is not selected.</summary>
    public const string LanguageMismatch = "INS1108";

    /// <summary><c>ui.strings</c> uses a key the installer UI does not have. The message suggests the closest key.</summary>
    public const string UnknownStringKey = "INS1109";
}
