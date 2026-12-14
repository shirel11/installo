namespace Installo.Core.Build.Ui;

/// <summary>One row of the <c>Control</c> table. <paramref name="Tab"/> puts it in the tab order (Control_Next chain).</summary>
internal sealed record ControlSpec(
    string Id, string Type, int X, int Y, int Width, int Height, int Attributes, string? Property, string? Text, bool Tab);

internal sealed record EventSpec(string Control, string Event, string Argument, string? Condition, int? Ordering);

internal sealed record ConditionSpec(string Control, string Action, string Condition);

internal sealed record MappingSpec(string Control, string Event, string Attribute);

/// <summary>A radio button of a <c>RadioButtonGroup</c>; coordinates are relative to the group.</summary>
internal sealed record RadioSpec(string Property, int Order, string Value, int X, int Y, int Width, int Height, string Text, int GroupWidth);

/// <summary>A dialog with its controls and behaviour, before it is written to the tables.</summary>
internal sealed class DialogSpec
{
    public const int Width = 370;
    public const int Height = 270;

    public DialogSpec(string name, int width, int height, int attributes, string title)
    {
        Name = name;
        DialogWidth = width;
        DialogHeight = height;
        Attributes = attributes;
        Title = title;
    }

    public string Name { get; }

    public int DialogWidth { get; }

    public int DialogHeight { get; }

    public int Attributes { get; }

    public string Title { get; }

    public string? DefaultControl { get; set; }

    public string? CancelControl { get; set; }

    /// <summary>Forces Control_First (ICE20 requires ErrorDlg to start at its ErrorText control).</summary>
    public string? FirstControlOverride { get; set; }

    public List<ControlSpec> Controls { get; } = [];

    public List<EventSpec> Events { get; } = [];

    public List<ConditionSpec> Conditions { get; } = [];

    public List<MappingSpec> Mappings { get; } = [];

    public List<RadioSpec> Radios { get; } = [];

    /// <summary>Items of ComboBox controls: property, order, value and text.</summary>
    public List<(string Property, int Order, string Value, string Text)> ComboItems { get; } = [];

    /// <summary>Checkbox properties with the value they set when checked.</summary>
    public List<(string Property, string Value)> CheckBoxes { get; } = [];

    /// <summary>The control that gets focus first: the first non-button control, else the default button.</summary>
    public string? FirstControl => FirstControlOverride ??
        (Controls.FirstOrDefault(c => c.Tab && c.Type != "PushButton")
         ?? Controls.FirstOrDefault(c => c.Tab && c.Id == DefaultControl)
         ?? Controls.FirstOrDefault(c => c.Tab))?.Id;

    public ControlSpec Add(ControlSpec control)
    {
        Controls.Add(control);
        return control;
    }

    public void Event(string control, string ev, string argument, string? condition = null, int? ordering = null) =>
        Events.Add(new EventSpec(control, ev, argument, condition, ordering));

    public void Condition(string control, string action, string condition) =>
        Conditions.Add(new ConditionSpec(control, action, condition));

    public void Map(string control, string ev, string attribute) =>
        Mappings.Add(new MappingSpec(control, ev, attribute));

    /// <summary>Static text. A style makes the text start with <c>{\Style}</c>.</summary>
    public ControlSpec Label(string id, int x, int y, int w, int h, string style, string text, int extra = 0, bool visible = true) =>
        Add(new ControlSpec(id, "Text", x, y, w, h, (visible ? UiAttributes.On : UiAttributes.Enabled) | extra, null, "{\\" + style + "}" + text, false));

    /// <summary>A push button in the tab order.</summary>
    public ControlSpec Button(string id, int x, int y, int w, int h, string text, int attributes = UiAttributes.On) =>
        Add(new ControlSpec(id, "PushButton", x, y, w, h, attributes, null, text, true));

    public ControlSpec Bitmap(string id, int x, int y, int w, int h, string binary) =>
        Add(new ControlSpec(id, "Bitmap", x, y, w, h, UiAttributes.Visible, null, binary, false));

    public ControlSpec Line(string id, int x, int y, int w) =>
        Add(new ControlSpec(id, "Line", x, y, w, 0, UiAttributes.Visible, null, null, false));
}
