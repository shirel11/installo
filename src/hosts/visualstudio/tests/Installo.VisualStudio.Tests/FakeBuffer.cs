using System;
using System.Collections.Generic;
using System.Linq;
using Installo.VisualStudio.Core;

namespace Installo.VisualStudio.Tests
{
    /// <summary>An in-memory <see cref="IDocumentBuffer"/> that behaves like a text buffer: one change event and one version bump per applied edit batch.</summary>
    internal sealed class FakeBuffer : IDocumentBuffer
    {
        public FakeBuffer(string text, string path = @"C:\proj\installo.yaml")
        {
            Text = text;
            FilePath = path;
        }

        public string Text { get; private set; }

        public int Version { get; private set; } = 1;

        public string Uri => new System.Uri(FilePath).AbsoluteUri;

        public string FilePath { get; }

        public bool IsReadOnly { get; set; }

        public bool Refuse { get; set; }

        /// <summary>Number of undo transactions created (one per applied batch).</summary>
        public int Transactions { get; private set; }

        public event EventHandler? Changed;

        public bool ApplyEdits(IReadOnlyList<TextEditSpec> edits)
        {
            if (Refuse)
            {
                return false;
            }

            Transactions++;
            Text = EditApplier.ApplyToString(Text, edits.OrderBy(e => e.Offset).ToList());
            Version++;
            Changed?.Invoke(this, EventArgs.Empty);
            return true;
        }

        /// <summary>Simulates typing in the text editor.</summary>
        public void Type(int offset, string text)
        {
            Text = Text.Insert(offset, text);
            Version++;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
