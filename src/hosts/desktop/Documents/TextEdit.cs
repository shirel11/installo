namespace Installo.Studio.Documents;

/// <summary>One edit of an <c>applyEdits</c> message: UTF-16 offsets into the text of the stated version.</summary>
/// <param name="Offset">Start offset in UTF-16 code units.</param>
/// <param name="Length">Number of UTF-16 code units to replace.</param>
/// <param name="Text">Replacement text.</param>
internal readonly record struct TextEdit(int Offset, int Length, string Text);
