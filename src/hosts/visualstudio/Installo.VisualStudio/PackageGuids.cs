using System;

namespace Installo.VisualStudio
{
    /// <summary>GUIDs of the package, its command set, the editor and the UI context. They also appear in Installo.vsct and the vsixmanifest.</summary>
    internal static class PackageGuids
    {
        public const string Package = "b80e1710-ee35-4fb7-9d6f-3d0dd6923fb3";
        public const string CommandSet = "c980280c-03c6-4b31-9558-a3771e7c54c1";
        public const string EditorFactory = "aca7aa7c-68eb-4690-b391-95749c1a000f";
        public const string UiContext = "a16e8d1a-e485-434b-8006-30e0aade73a9";
        public const string OptionsPage = "40f9bc5d-d4df-455f-820d-883726f91ba3";
        public const string OutputPane = "49562304-2372-4e0b-a120-bd0d4c310840";

        public static readonly Guid CommandSetGuid = new Guid(CommandSet);
        public static readonly Guid EditorFactoryGuid = new Guid(EditorFactory);
        public static readonly Guid OutputPaneGuid = new Guid(OutputPane);
    }

    /// <summary>Command ids of the command set (see Installo.vsct).</summary>
    internal static class PackageIds
    {
        public const int Build = 0x0100;
        public const int Validate = 0x0101;
        public const int Diff = 0x0102;
        public const int Test = 0x0103;
        public const int Preview = 0x0104;
        public const int OpenStudio = 0x0105;
        public const int NewItem = 0x0106;
        public const int ShowOutput = 0x0107;
        public const int RestartServer = 0x0108;
        public const int BuildContext = 0x0109;
        public const int OpenStudioContext = 0x010A;
        public const int CreateInstaller = 0x010B;
        public const int OpenStudioFromSolution = 0x010C;
    }

    /// <summary>The content type of installo YAML files (a child of the LSP "code remote" type, so the language client attaches).</summary>
    internal static class InstalloContentType
    {
        public const string Name = "installo-yaml";
    }
}
