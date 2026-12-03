namespace RuntimeKnowledge.Web.Services;

// The Blazor assemblies are integrity-checked on every load, but graph-diagram.mjs is a plain static file. The
// servers ask browsers to revalidate it, but a copy cached before that (or by a server that does not) can still be
// older than the assemblies and break the render protocol between them, so the URL names the module content these
// assemblies were built with.
// The version is a hash of wwwroot/graph-diagram.mjs, generated at build time (see the .csproj).
public static partial class GraphDiagramModule
{
    public static string Path(int attempt) => attempt == 0
        ? $"./graph-diagram.mjs?v={Version}"
        : $"./graph-diagram.mjs?v={Version}&retry={attempt}";
}
