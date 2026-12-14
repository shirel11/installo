namespace Installo.Core.Parsing;

/// <summary>Diagnostic codes of the shell integration sections (fileAssociations, protocols, contextMenu).</summary>
public static class ShellParseCodes
{
    /// <summary>A file extension does not start with '.' or contains characters Windows does not allow.</summary>
    public const string InvalidExtension = "INS1070";
    /// <summary>A ProgId has characters or a length Windows does not allow.</summary>
    public const string InvalidProgId = "INS1071";
    /// <summary>A URL scheme is not letters, digits, '+', '-' or '.', starting with a letter.</summary>
    public const string InvalidScheme = "INS1072";
    /// <summary>A URL scheme belongs to Windows or a browser (http, https, file, ftp, mailto, ...) and must not be taken over.</summary>
    public const string ReservedScheme = "INS1073";
    /// <summary>A file association has no extension, or a context menu entry has neither 'on' nor 'extensions'.</summary>
    public const string ShellNeedsTarget = "INS1074";
    /// <summary>An extension, ProgId, scheme, verb or menu id is defined twice.</summary>
    public const string DuplicateShellEntry = "INS1075";
    /// <summary>A verb or menu id is not a valid key name, or a file association verb is called 'open'.</summary>
    public const string InvalidVerb = "INS1076";
}
