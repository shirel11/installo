namespace Installo.Studio.Shell;

/// <summary>Builds the <c>Filter</c> string of a Win32 open file dialog from the extensions the web UI asked for.</summary>
internal static class FileDialogFilter
{
    /// <summary>
    /// "Images (*.png;*.ico)|*.png;*.ico|All files|*.*" for <c>["png","ico"]</c>, or null when no extension is given (the dialog then offers all files).
    /// The extensions come from untrusted JSON: only letters and digits are kept.
    /// </summary>
    public static string? FromExtensions(IReadOnlyList<string>? extensions)
    {
        string[] clean = (extensions ?? []).Where(e => e.Length > 0 && e.All(char.IsAsciiLetterOrDigit)).Select(e => e.ToLowerInvariant()).Distinct().ToArray();
        if (clean.Length == 0)
        {
            return null;
        }

        string patterns = string.Join(";", clean.Select(e => "*." + e));
        return $"{Loc.T("filterAccepted")} ({patterns})|{patterns}|{Loc.T("filterAll")}|*.*";
    }
}
