namespace Installo.Core.Build;

/// <summary>Diagnostic codes of the installer language support in the builder (INS3103 to INS3105).</summary>
public static class LanguageBuildCodes
{
    /// <summary>Warning: a <c>ui.strings</c> text lacks or adds a placeholder (<c>[ProductName]</c>, <c>%PRODUCT%</c>, <c>[1]</c> ...) compared with the built-in text.</summary>
    public const string PlaceholderMismatch = "INS3103";

    /// <summary>Warning: <c>ui.languages</c> lists several languages, but the classic dialogs (<c>ui.style: classic</c>, or a modern UI that could not be used) show the default language only.</summary>
    public const string ClassicUsesDefaultLanguage = "INS3104";

    /// <summary>Warning: the product language has no installer texts of its own (no language file), so English text is used. The database codepage still follows the language.</summary>
    public const string NoUiTexts = "INS3105";
}
