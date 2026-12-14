namespace Installo.VisualStudio.Core
{
    /// <summary>What the host does with a key pressed while the WebView2 has focus.</summary>
    public enum KeyAction
    {
        /// <summary>Visual Studio may handle it (menus, window switching, command shortcuts).</summary>
        LetVisualStudioHandle,

        /// <summary>Deliver it straight to the WebView2 window: VS would otherwise swallow it before Chromium sees it.</summary>
        SendToWebView,

        /// <summary>Ctrl+S: save the document through Visual Studio.</summary>
        Save,
    }

    /// <summary>
    /// Decides which keys must reach the WebView2 unchanged. Visual Studio translates accelerators before a child
    /// window sees the message, which breaks Tab, arrows and the edit shortcuts inside a WebView2 (known VS + WebView2 issue).
    /// </summary>
    public static class KeyRouting
    {
        private const int VkBack = 0x08;
        private const int VkTab = 0x09;
        private const int VkReturn = 0x0D;
        private const int VkEscape = 0x1B;
        private const int VkSpace = 0x20;
        private const int VkPrior = 0x21;
        private const int VkNext = 0x22;
        private const int VkEnd = 0x23;
        private const int VkHome = 0x24;
        private const int VkLeft = 0x25;
        private const int VkUp = 0x26;
        private const int VkRight = 0x27;
        private const int VkDown = 0x28;
        private const int VkDelete = 0x2E;

        /// <summary>Classifies a key press (virtual key code and modifier state).</summary>
        public static KeyAction Classify(int virtualKey, bool ctrl, bool shift, bool alt)
        {
            if (alt)
            {
                // Alt combinations open menus or switch windows: Visual Studio owns them.
                return KeyAction.LetVisualStudioHandle;
            }

            if (ctrl)
            {
                switch (virtualKey)
                {
                    case 'S':
                        return shift ? KeyAction.LetVisualStudioHandle : KeyAction.Save;
                    case 'A':
                    case 'C':
                    case 'V':
                    case 'X':
                    case 'Z':
                    case 'Y':
                    case VkBack:
                    case VkDelete:
                    case VkLeft:
                    case VkRight:
                    case VkHome:
                    case VkEnd:
                        return KeyAction.SendToWebView;
                    default:
                        // Ctrl+Tab, Ctrl+F4, Ctrl+Shift+B and the rest stay with Visual Studio.
                        return KeyAction.LetVisualStudioHandle;
                }
            }

            switch (virtualKey)
            {
                case VkTab:
                case VkReturn:
                case VkEscape:
                case VkSpace:
                case VkBack:
                case VkDelete:
                case VkLeft:
                case VkUp:
                case VkRight:
                case VkDown:
                case VkHome:
                case VkEnd:
                case VkPrior:
                case VkNext:
                    return KeyAction.SendToWebView;
                default:
                    // Printable characters reach the WebView2 through the normal WM_CHAR path; F-keys belong to Visual Studio.
                    return KeyAction.LetVisualStudioHandle;
            }
        }

        /// <summary>
        /// The script injected into every page. It reports Ctrl+S, and Ctrl+Z / Ctrl+Y / Ctrl+Shift+Z pressed outside an editable
        /// element, so the host can save or run the document undo (inside inputs the browser keeps its own undo).
        /// This is a private host to host message, not part of the web contract.
        /// </summary>
        public const string UndoRedoScript = @"
(function () {
  const wv = window.chrome && window.chrome.webview;
  if (!wv) { return; }
  window.addEventListener('keydown', function (e) {
    if (!(e.ctrlKey || e.metaKey) || e.altKey) { return; }
    const k = (e.key || '').toLowerCase();
    if (k === 's' && !e.shiftKey) {
      e.preventDefault();
      wv.postMessage({ type: 'hostKey', key: 'save' });
      return;
    }
    if (k !== 'z' && k !== 'y') { return; }
    const t = e.target;
    const editable = t && (t.isContentEditable || /^(input|textarea|select)$/i.test(t.tagName || ''));
    if (editable) { return; }
    e.preventDefault();
    wv.postMessage({ type: 'hostKey', key: (k === 'y' || e.shiftKey) ? 'redo' : 'undo' });
  }, true);
})();";

        /// <summary>Parses the private <c>hostKey</c> message. Returns <c>undo</c>, <c>redo</c>, <c>save</c> or null.</summary>
        public static string? ParseHostKey(string? json)
        {
            if (string.IsNullOrEmpty(json) || json!.Length > 256)
            {
                return null;
            }

            try
            {
                var o = Newtonsoft.Json.Linq.JObject.Parse(json);
                if ((string?)o["type"] != "hostKey")
                {
                    return null;
                }

                var key = (string?)o["key"];
                return key == "undo" || key == "redo" || key == "save" ? key : null;
            }
            catch (Newtonsoft.Json.JsonException)
            {
                return null;
            }
        }
    }
}

