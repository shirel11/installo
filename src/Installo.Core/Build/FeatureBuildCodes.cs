namespace Installo.Core.Build;

/// <summary>Diagnostic codes of the feature selection screen (INS3090 to INS3098).</summary>
public static class FeatureBuildCodes
{
    /// <summary><c>ui.screens.features</c> is set but no feature is both optional and visible, so the screen is never shown (info).</summary>
    public const string FeaturesScreenNotShown = "INS3090";
}
