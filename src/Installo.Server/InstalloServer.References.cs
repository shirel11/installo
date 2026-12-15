using System.Text.Json;
using Installo.Server.Operations;
using Installo.Server.Protocol;

namespace Installo.Server;

public sealed partial class InstalloServer
{
    /// <summary><c>installo/references</c>: everything a field can refer to, for the Studio's insert menus. Params: <c>uri</c> (or <c>path</c>) and optional <c>text</c>, or <c>text</c> alone.</summary>
    private ReferenceCatalogResult References(JsonElement p) =>
        p.GetString("uri") is null && p.GetString("path") is null && p.GetString("text") is { } text
            ? ReferenceCatalog.Build(text)
            : ReferenceCatalog.Build(ResolveProject(p).Text);
}
