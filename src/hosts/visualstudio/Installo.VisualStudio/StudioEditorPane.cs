using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Installo.VisualStudio.Core;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.OLE.Interop;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.TextManager.Interop;

namespace Installo.VisualStudio
{
    /// <summary>
    /// The document view of the visual editor. It owns the <see cref="StudioControl"/> and routes keys and the
    /// Undo / Redo commands to the shared document.
    /// </summary>
    internal sealed class StudioEditorPane : WindowPane, IOleCommandTarget, IVsTextBufferDataEvents
    {
        private const uint WmKeyDown = 0x0100;
        private const uint WmKeyUp = 0x0101;
        private const uint WmSysKeyDown = 0x0104;

        private readonly IVsTextBuffer _docData;
        private readonly Func<VsDocumentBuffer?> _wrap;
        private VsDocumentBuffer? _buffer;
        private StudioControl? _control;
        private IConnectionPoint? _loadEvents;
        private uint _loadCookie;

        /// <param name="docData">The document data (text buffer) of the file.</param>
        /// <param name="wrap">Wraps the loaded buffer; returns null while the file is not loaded yet.</param>
        public StudioEditorPane(IVsTextBuffer docData, Func<VsDocumentBuffer?> wrap)
            : base(null)
        {
            _docData = docData;
            _wrap = wrap;
        }

        protected override void Initialize()
        {
            base.Initialize();
            if (!TryShow())
            {
                // Opened before the text editor: the shell loads the file after the pane exists. Show Studio when it is in.
                InstalloLog.Write("Studio editor: waiting for the file to load.");
                var guid = typeof(IVsTextBufferDataEvents).GUID;
                ((IConnectionPointContainer)_docData).FindConnectionPoint(ref guid, out _loadEvents);
                _loadEvents.Advise(this, out _loadCookie);
            }
        }

        private bool TryShow()
        {
            _buffer = _wrap();
            if (_buffer == null)
            {
                return false;
            }

            _control = new StudioControl(_buffer);
            Content = _control;
            return true;
        }

        void IVsTextBufferDataEvents.OnFileChanged(uint grfChange, uint dwFileAttrs)
        {
        }

        int IVsTextBufferDataEvents.OnLoadCompleted(int fReload)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            InstalloLog.Write("Studio editor: file loaded (reload " + fReload + ").");
            if (_control == null && TryShow())
            {
                StopListening();
            }

            return VSConstants.S_OK;
        }

        private void StopListening()
        {
            if (_loadEvents != null)
            {
                _loadEvents.Unadvise(_loadCookie);
                _loadEvents = null;
            }
        }

        /// <summary>
        /// Visual Studio translates accelerators (Tab, arrows, Ctrl+Z, ...) before the focused window sees them.
        /// While the WebView2 has focus, the keys the web UI needs are posted straight to the focused window and
        /// reported as handled; Ctrl+S, F-keys, Alt and Ctrl+Tab chords stay with Visual Studio.
        /// </summary>
        protected override bool PreProcessMessage(ref Message m)
        {
            if (_control == null || (m.Msg != WmKeyDown && m.Msg != WmKeyUp && m.Msg != WmSysKeyDown))
            {
                return base.PreProcessMessage(ref m);
            }

            var host = _control.WebViewHandle;
            var focus = NativeMethods.GetFocus();
            if (host == IntPtr.Zero || focus == IntPtr.Zero || (focus != host && !NativeMethods.IsChild(host, focus)))
            {
                return base.PreProcessMessage(ref m);
            }

            var vk = (int)(m.WParam.ToInt64() & 0xFF);
            var ctrl = (NativeMethods.GetKeyState(0x11) & 0x8000) != 0;
            var shift = (NativeMethods.GetKeyState(0x10) & 0x8000) != 0;
            var alt = (NativeMethods.GetKeyState(0x12) & 0x8000) != 0;
            if (KeyRouting.Classify(vk, ctrl, shift, alt) != KeyAction.SendToWebView)
            {
                return base.PreProcessMessage(ref m);
            }

            NativeMethods.PostMessage(focus, (uint)m.Msg, m.WParam, m.LParam);
            return true;
        }

        int IOleCommandTarget.QueryStatus(ref Guid pguidCmdGroup, uint cCmds, OLECMD[] prgCmds, IntPtr pCmdText)
        {
            if (pguidCmdGroup == VSConstants.GUID_VSStandardCommandSet97 && cCmds == 1)
            {
                switch ((VSConstants.VSStd97CmdID)prgCmds[0].cmdID)
                {
                    case VSConstants.VSStd97CmdID.Undo:
                        prgCmds[0].cmdf = (uint)(OLECMDF.OLECMDF_SUPPORTED | (_buffer?.UndoHistory.CanUndo == true ? OLECMDF.OLECMDF_ENABLED : 0));
                        return VSConstants.S_OK;
                    case VSConstants.VSStd97CmdID.Redo:
                        prgCmds[0].cmdf = (uint)(OLECMDF.OLECMDF_SUPPORTED | (_buffer?.UndoHistory.CanRedo == true ? OLECMDF.OLECMDF_ENABLED : 0));
                        return VSConstants.S_OK;
                }
            }

            return (int)Constants.OLECMDERR_E_NOTSUPPORTED;
        }

        int IOleCommandTarget.Exec(ref Guid pguidCmdGroup, uint nCmdID, uint nCmdexecopt, IntPtr pvaIn, IntPtr pvaOut)
        {
            if (pguidCmdGroup == VSConstants.GUID_VSStandardCommandSet97)
            {
                switch ((VSConstants.VSStd97CmdID)nCmdID)
                {
                    case VSConstants.VSStd97CmdID.Undo:
                        _buffer?.Undo();
                        return VSConstants.S_OK;
                    case VSConstants.VSStd97CmdID.Redo:
                        _buffer?.Redo();
                        return VSConstants.S_OK;
                    case VSConstants.VSStd97CmdID.Save:
                    case VSConstants.VSStd97CmdID.SaveProjectItem:
                        // The page writes the last keystrokes first, then the same command runs again and Visual Studio saves.
                        if (_control?.SaveAfterFlush("File.SaveSelectedItems") == true)
                        {
                            return VSConstants.S_OK;
                        }

                        break;
                    case VSConstants.VSStd97CmdID.SaveSolution:
                        if (_control?.SaveAfterFlush("File.SaveAll") == true)
                        {
                            return VSConstants.S_OK;
                        }

                        break;
                }
            }

            return (int)Constants.OLECMDERR_E_NOTSUPPORTED;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                StopListening();
                _control?.Dispose();
                _control = null;
            }

            base.Dispose(disposing);
        }

        private static class NativeMethods
        {
            [DllImport("user32.dll")]
            internal static extern IntPtr GetFocus();

            [DllImport("user32.dll")]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool IsChild(IntPtr hWndParent, IntPtr hWnd);

            [DllImport("user32.dll")]
            internal static extern short GetKeyState(int nVirtKey);

            [DllImport("user32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            internal static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
        }
    }
}

