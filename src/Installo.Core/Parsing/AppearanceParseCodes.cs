namespace Installo.Core.Parsing;

/// <summary>Diagnostic codes of the new blocks (button, divider, callout, list, multiline) and the <c>appearance</c> map (INS1207 to INS1212). See <c>docs/ui-blocks.md</c>, "Appearance".</summary>
public static class AppearanceParseCodes
{
    /// <summary>An <c>appearance</c> key does not apply to the kind of block it is on (the table in <c>docs/ui-blocks.md</c> lists what applies), or is not an appearance key at all.</summary>
    public const string InapplicableKey = "INS1207";

    /// <summary>An <c>appearance</c> value is out of range or not valid: a number outside its range, an unknown <c>weight</c> or <c>align</c>, or a color that is neither <c>#RRGGBB</c> nor a theme name.</summary>
    public const string InvalidValue = "INS1208";

    /// <summary>A <c>button</c> block has no <c>id</c> (a click rule needs it as its <c>target</c>).</summary>
    public const string ButtonNeedsId = "INS1209";

    /// <summary>Warning: a <c>button</c> block has no rule with <c>on: click</c> and its id as the <c>target</c>, so clicking it does nothing.</summary>
    public const string ButtonWithoutRule = "INS1210";

    /// <summary><c>rows</c> of a multiline field is not a whole number from 2 to 8.</summary>
    public const string InvalidRows = "INS1211";

    /// <summary>A <c>list</c> has no items or an empty item, <c>divider</c> is not <c>true</c>, or a <c>callout</c> has an empty text.</summary>
    public const string InvalidBlockContent = "INS1212";
}
