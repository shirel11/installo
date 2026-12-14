using System;
using System.Collections.Generic;
using System.Linq;

namespace Installo.VisualStudio.Core
{
    /// <summary>The text document the Studio edits. The Visual Studio implementation wraps the shared <c>ITextBuffer</c>.</summary>
    public interface IDocumentBuffer
    {
        /// <summary>The current text.</summary>
        string Text { get; }

        /// <summary>The current version. Increases with every change (the buffer's snapshot version number).</summary>
        int Version { get; }

        /// <summary>The document URI (<c>file:///...</c>), or an empty string for an unsaved document.</summary>
        string Uri { get; }

        /// <summary>The full path of the file, or an empty string for an unsaved document.</summary>
        string FilePath { get; }

        /// <summary>True when the document cannot be edited.</summary>
        bool IsReadOnly { get; }

        /// <summary>
        /// Applies the edits (all offsets refer to the current text) as ONE undo step.
        /// Returns false when the buffer refused them.
        /// </summary>
        bool ApplyEdits(IReadOnlyList<TextEditSpec> edits);

        /// <summary>Raised after any change of the text, whoever made it.</summary>
        event EventHandler? Changed;
    }

    /// <summary>The outcome of <see cref="EditApplier.Apply"/>.</summary>
    public enum EditResult
    {
        /// <summary>The edits were applied; the buffer's change event answers the web UI.</summary>
        Applied,

        /// <summary>The version is older than the buffer: nothing applied, the web UI needs the current text.</summary>
        Stale,

        /// <summary>An offset is outside the text, or two edits overlap: nothing applied.</summary>
        InvalidRange,

        /// <summary>The buffer is read only or refused the edit.</summary>
        Rejected,
    }

    /// <summary>Validates and applies <c>applyEdits</c> messages against a buffer.</summary>
    public static class EditApplier
    {
        /// <summary>
        /// Applies <paramref name="edits"/> if <paramref name="version"/> is the buffer's current version and the ranges are valid.
        /// The edits are passed to the buffer sorted by offset so it can apply them as one transaction.
        /// </summary>
        public static EditResult Apply(IDocumentBuffer buffer, double version, IReadOnlyList<TextEditSpec> edits)
        {
            if (version != buffer.Version)
            {
                return EditResult.Stale;
            }

            if (buffer.IsReadOnly)
            {
                return EditResult.Rejected;
            }

            var length = buffer.Text.Length;
            foreach (var e in edits)
            {
                if (e.Offset < 0 || e.Length < 0 || (long)e.Offset + e.Length > length)
                {
                    return EditResult.InvalidRange;
                }
            }

            var sorted = edits.OrderBy(e => e.Offset).ThenBy(e => e.Length).ToList();
            for (var i = 1; i < sorted.Count; i++)
            {
                if (sorted[i].Offset < sorted[i - 1].Offset + sorted[i - 1].Length)
                {
                    return EditResult.InvalidRange;
                }
            }

            if (sorted.Count == 0)
            {
                return EditResult.Applied;
            }

            try
            {
                return buffer.ApplyEdits(sorted) ? EditResult.Applied : EditResult.Rejected;
            }
            catch (InvalidOperationException)
            {
                return EditResult.Rejected;
            }
        }

        /// <summary>Applies sorted, non overlapping edits to a string. Used by fake buffers and tests.</summary>
        public static string ApplyToString(string text, IReadOnlyList<TextEditSpec> sortedEdits)
        {
            var sb = new System.Text.StringBuilder();
            var pos = 0;
            foreach (var e in sortedEdits)
            {
                sb.Append(text, pos, e.Offset - pos).Append(e.Text);
                pos = e.Offset + e.Length;
            }

            return sb.Append(text, pos, text.Length - pos).ToString();
        }
    }
}
