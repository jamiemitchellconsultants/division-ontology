using System.Security.Cryptography;
using RuntimeKnowledge.Tests.OpenApi;
using RuntimeKnowledge.Web.Services;
using Xunit;

namespace RuntimeKnowledge.Tests;

// The Blazor assemblies are integrity-checked on every load, but graph-diagram.mjs is a plain static file that a
// browser may cache heuristically. A cached module older than the assemblies breaks the render protocol between
// them, so the module URL carries the content of the module it expects.
public sealed class GraphDiagramModuleTests
{
    private static string Version()
    {
        var source = File.ReadAllBytes(Path.Combine(RepositoryPaths.Root, "runtime", "RuntimeKnowledge.Web", "wwwroot", "graph-diagram.mjs"));
        return Convert.ToHexStringLower(SHA256.HashData(source))[..16];
    }

    [Fact]
    public void TheModuleUrlNamesTheModuleContentItWasBuiltWith() =>
        Assert.Equal($"./graph-diagram.mjs?v={Version()}", GraphDiagramModule.Path(0));

    [Fact]
    public void ARetryKeepsTheContentVersionAndAsksAgain() =>
        Assert.Equal($"./graph-diagram.mjs?v={Version()}&retry=2", GraphDiagramModule.Path(2));
}
