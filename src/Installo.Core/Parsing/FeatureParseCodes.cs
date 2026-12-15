namespace Installo.Core.Parsing;

/// <summary>Diagnostic codes of nested and hidden features (INS1096 to INS1099).</summary>
public static class FeatureParseCodes
{
    /// <summary>Features are nested deeper than the supported number of levels.</summary>
    public const string FeatureNestingTooDeep = "INS1096";

    /// <summary>A required feature sits inside a feature that is not required: the parent was made required (info).</summary>
    public const string RequiredChildPromotesParent = "INS1097";
}
