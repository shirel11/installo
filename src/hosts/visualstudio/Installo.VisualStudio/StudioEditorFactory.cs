using System;
using System.Runtime.InteropServices;
using Installo.VisualStudio.Core;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.ComponentModelHost;
using Microsoft.VisualStudio.Editor;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Text;
using Microsoft.VisualStudio.Text.Operations;
using Microsoft.VisualStudio.TextManager.Interop;
using Microsoft.VisualStudio.Utilities;
using IOleServiceProvider = Microsoft.VisualStudio.OLE.Interop.IServiceProvider;

namespace Installo.VisualStudio
{
    /// <summary>
    /// "Open With... &gt; Installo Studio". The factory reuses the RDT document data of the text editor
    /// (<c>punkDocDataExisting</c>, an <c>IVsTextBuffer</c>), or creates one when the visual editor is opened first,
    /// so both editors always show one and the same <c>ITextBuffer</c>.
    /// </summary>
    [Guid(PackageGuids.EditorFactory)]
    internal sealed class StudioEditorFactory : IVsEditorFactory, IDisposable
    {
        private readonly InstalloPackage _package;
        private IOleServiceProvider? _site;
        private ServiceProvider? _serviceProvider;

        public StudioEditorFactory(InstalloPackage package)
        {
            _package = package;
        }

        public int SetSite(IOleServiceProvider psp)
        {
            _site = psp;
            _serviceProvider = new ServiceProvider(psp);
            return VSConstants.S_OK;
        }

        public int Close()
        {
            Dispose();
            return VSConstants.S_OK;
        }

        public int MapLogicalView(ref Guid rguidLogicalView, out string? pbstrPhysicalView)
        {
            pbstrPhysicalView = null;
            if (rguidLogicalView == VSConstants.LOGVIEWID_Primary || rguidLogicalView == VSConstants.LOGVIEWID_Designer)
            {
                return VSConstants.S_OK;
            }

            return VSConstants.E_NOTIMPL;
        }

        public int CreateEditorInstance(
            uint grfCreateDoc,
            string pszMkDocument,
            string pszPhysicalView,
            IVsHierarchy pvHier,
            uint itemid,
            IntPtr punkDocDataExisting,
            out IntPtr ppunkDocView,
            out IntPtr ppunkDocData,
            out string pbstrEditorCaption,
            out Guid pguidCmdUI,
            out int pgrfCDW)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            ppunkDocView = IntPtr.Zero;
            ppunkDocData = IntPtr.Zero;
            pbstrEditorCaption = string.Empty;
            pguidCmdUI = PackageGuids.EditorFactoryGuid;
            pgrfCDW = 0;

            try
            {
                var hr = Create(grfCreateDoc, pszMkDocument, punkDocDataExisting, out ppunkDocView, out ppunkDocData, out pbstrEditorCaption);
                if (ErrorHandler.Failed(hr))
                {
                    InstalloLog.Write("Studio editor refused " + pszMkDocument + ": 0x" + hr.ToString("X8") + " (flags 0x" + grfCreateDoc.ToString("X") + ", existing doc data " + (punkDocDataExisting != IntPtr.Zero) + ")");
                }

                return hr;
            }
            catch (Exception ex)
            {
                InstalloLog.Write("Studio editor failed for " + pszMkDocument + ": " + ex);
                return VSConstants.E_FAIL;
            }
        }

        private int Create(uint grfCreateDoc, string pszMkDocument, IntPtr punkDocDataExisting, out IntPtr ppunkDocView, out IntPtr ppunkDocData, out string pbstrEditorCaption)
        {
            ThreadHelper.ThrowIfNotOnUIThread();
            ppunkDocView = IntPtr.Zero;
            ppunkDocData = IntPtr.Zero;
            pbstrEditorCaption = string.Empty;

            if ((grfCreateDoc & (VSConstants.CEF_OPENFILE | VSConstants.CEF_SILENT)) == 0)
            {
                return VSConstants.E_INVALIDARG;
            }

            if (!InstalloFiles.IsInstalloYaml(pszMkDocument))
            {
                // Offered through ".yaml", but only installo files make sense here.
                return VSConstants.VS_E_UNSUPPORTEDFORMAT;
            }

            var model = ServiceProvider.GlobalProvider.GetService(typeof(SComponentModel)) as IComponentModel;
            if (model == null || _site == null)
            {
                InstalloLog.Write("Studio editor: " + (model == null ? "no component model" : "the editor factory has no site"));
                return VSConstants.E_UNEXPECTED;
            }

            var adapters = model.GetService<IVsEditorAdaptersFactoryService>();
            var registry = model.GetService<IContentTypeRegistryService>();
            var documents = model.GetService<ITextDocumentFactoryService>();
            var undo = model.GetService<ITextBufferUndoManagerProvider>();

            IVsTextBuffer? textBuffer;
            if (punkDocDataExisting != IntPtr.Zero)
            {
                // The text editor already has the file open: share its document data.
                textBuffer = Marshal.GetObjectForIUnknown(punkDocDataExisting) as IVsTextBuffer;
                if (textBuffer == null)
                {
                    return VSConstants.VS_E_INCOMPATIBLEDOCDATA;
                }
            }
            else
            {
                // The visual editor is opened first: create the standard text buffer (the shell loads the file into it).
                // It gets the installo content type, so the language client attaches to it as well.
                var contentType = registry.GetContentType(InstalloContentType.Name);
                if (contentType == null)
                {
                    InstalloLog.Write("Studio editor: the " + InstalloContentType.Name + " content type is not registered (stale MEF cache? run devenv /updateconfiguration).");
                    return VSConstants.E_UNEXPECTED;
                }

                textBuffer = adapters.CreateVsTextBufferAdapter(_site, contentType);

            }

            // A new buffer has no ITextBuffer until the shell has loaded the file into it, so the pane wraps it once it is there.
            var docData = textBuffer;
            var pane = new StudioEditorPane(docData, () =>
            {
                var itextBuffer = adapters.GetDocumentBuffer(docData);
                return itextBuffer == null ? null : new VsDocumentBuffer(itextBuffer, documents, undo);
            });
            ppunkDocView = Marshal.GetIUnknownForObject(pane);
            ppunkDocData = Marshal.GetIUnknownForObject(textBuffer);
            pbstrEditorCaption = " [Studio]";
            return VSConstants.S_OK;
        }

        public void Dispose()
        {
            _serviceProvider?.Dispose();
            _serviceProvider = null;
        }
    }
}

