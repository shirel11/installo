using System;
using System.ComponentModel.Design;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.VisualStudio;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Task = System.Threading.Tasks.Task;

namespace Installo.VisualStudio
{
    /// <summary>
    /// The Installo package. It loads in the background, only when an installo YAML file is active or selected
    /// (UI context rule), or when the visual editor is opened. There is no synchronous auto-load.
    /// </summary>
    [PackageRegistration(UseManagedResourcesOnly = true, AllowsBackgroundLoading = true)]
    [Guid(PackageGuids.Package)]
    [ProvideMenuResource("Menus.ctmenu", 1)]
    [ProvideOptionPage(typeof(OptionsPage), "Installo", "General", 111, 112, true)]
    [ProvideEditorFactory(typeof(StudioEditorFactory), 110, CommonPhysicalViewAttributes = (int)__VSPHYSICALVIEWATTRIBUTES.PVA_SupportsPreview, TrustLevel = __VSEDITORTRUSTLEVEL.ETL_AlwaysTrusted)]
    [ProvideEditorLogicalView(typeof(StudioEditorFactory), VSConstants.LOGVIEWID.Designer_string)]
    [ProvideEditorExtension(typeof(StudioEditorFactory), ".yaml", 1)]
    [ProvideUIContextRule(
        PackageGuids.UiContext,
        name: "Installo YAML file",
        expression: "(InstalloContentType | InstalloSelection)",
        termNames: new[] { "InstalloContentType", "InstalloSelection" },
        termValues: new[] { "ActiveEditorContentType:" + InstalloContentType.Name, "HierSingleSelectionName:(^|\\.)installo\\.yaml$" })]
    [ProvideAutoLoad(PackageGuids.UiContext, PackageAutoLoadFlags.BackgroundLoad)]
    public sealed class InstalloPackage : AsyncPackage
    {
        /// <summary>The loaded package, or null before it loaded.</summary>
        internal static InstalloPackage? Instance { get; private set; }

        /// <summary>Loads the package without blocking the UI thread.</summary>
        protected override async Task InitializeAsync(CancellationToken cancellationToken, IProgress<ServiceProgressData> progress)
        {
            await JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
            Instance = this;
            RegisterEditorFactory(new StudioEditorFactory(this));
            await InstalloCommands.InitializeAsync(this);
        }
    }

    /// <summary>The <c>Installo &gt; General</c> options page.</summary>
    [Guid(PackageGuids.OptionsPage)]
    public sealed class OptionsPage : DialogPage
    {
        /// <summary>Path to <c>installo.exe</c> (or <c>installo.dll</c>, run through dotnet). Empty means PATH, then the repository build.</summary>
        [System.ComponentModel.Category("Server")]
        [System.ComponentModel.DisplayName("Server path")]
        [System.ComponentModel.Description("Path to installo.exe (or to installo.dll, which is run with dotnet). When empty, installo is looked up on PATH, then the repository build output (src\\Installo.Cli\\bin\\Debug\\net10.0-windows\\installo.dll) is used. Restart the language server after changing it.")]
        public string ServerPath { get; set; } = string.Empty;
    }
}


