using System;
using System.Collections.Generic;
using System.Linq;
using Installo.VisualStudio.Core;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Operations;

namespace Installo.VisualStudio
{
    /// <summary>
    /// The shared document: the same <see cref="ITextBuffer"/> that the text editor shows (it comes from the RDT document
    /// data, <c>IVsTextBuffer</c>). The visual editor reads and edits it directly, so there is no second copy, no
    /// sync step, and dirty state, save and undo are Visual Studio's own.
    /// </summary>
    internal sealed class VsDocumentBuffer : IDocumentBuffer, IDisposable
    {
        private readonly ITextBuffer _buffer;
        private readonly ITextDocumentFactoryService _documents;
        private readonly ITextUndoHistory _history;
        private string _path = string.Empty;

        public VsDocumentBuffer(ITextBuffer buffer, ITextDocumentFactoryService documents, ITextBufferUndoManagerProvider undoProvider)
        {
            _buffer = buffer;
            _documents = documents;
            _history = undoProvider.GetTextBufferUndoManager(buffer).TextBufferUndoHistory;
            _buffer.PostChanged += OnPostChanged;
        }

        /// <summary>The undo history of the document (shared with the text editor).</summary>
        public ITextUndoHistory UndoHistory => _history;

        /// <inheritdoc />
        public string Text => _buffer.CurrentSnapshot.GetText();

        /// <inheritdoc />
        public int Version => _buffer.CurrentSnapshot.Version.VersionNumber;

        /// <inheritdoc />
        public string FilePath
        {
            get
            {
                if (_path.Length == 0 && _documents.TryGetTextDocument(_buffer, out var doc) && !string.IsNullOrEmpty(doc.FilePath))
                {
                    _path = doc.FilePath;
                }

                return _path;
            }
        }

        /// <inheritdoc />
        public string Uri
        {
            get
            {
                var p = FilePath;
                return p.Length == 0 ? string.Empty : new System.Uri(p).AbsoluteUri;
            }
        }

        /// <inheritdoc />
        public bool IsReadOnly => _buffer.IsReadOnly(new Span(0, _buffer.CurrentSnapshot.Length)) || _buffer.IsReadOnly(0);

        /// <inheritdoc />
        public event EventHandler? Changed;

        /// <summary>
        /// Applies all edits in one <see cref="ITextEdit"/> (every offset refers to the snapshot the web UI saw, because
        /// the version was checked) inside one undo transaction, so a single Ctrl+Z reverts the whole <c>applyEdits</c>.
        /// </summary>
        public bool ApplyEdits(IReadOnlyList<TextEditSpec> edits)
        {
            using (var transaction = _history.CreateTransaction("Installo Studio edit"))
            using (var edit = _buffer.CreateEdit())
            {
                foreach (var e in edits)
                {
                    if (!edit.Replace(e.Offset, e.Length, e.Text))
                    {
                        edit.Cancel();
                        transaction.Cancel();
                        return false;
                    }
                }

                var snapshot = edit.Apply();
                if (edit.Canceled || snapshot == null)
                {
                    transaction.Cancel();
                    return false;
                }

                transaction.Complete();
                return true;
            }
        }

        /// <summary>Undoes one step of the shared history. Returns false when there is nothing to undo.</summary>
        public bool Undo()
        {
            if (!_history.CanUndo)
            {
                return false;
            }

            _history.Undo(1);
            return true;
        }

        /// <summary>Redoes one step of the shared history. Returns false when there is nothing to redo.</summary>
        public bool Redo()
        {
            if (!_history.CanRedo)
            {
                return false;
            }

            _history.Redo(1);
            return true;
        }

        private void OnPostChanged(object sender, EventArgs e)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public void Dispose()
        {
            _buffer.PostChanged -= OnPostChanged;
        }
    }
}
