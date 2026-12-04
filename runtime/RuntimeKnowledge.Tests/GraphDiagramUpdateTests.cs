using System.Text.Json;
using Bunit;
using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Web.Components;
using RuntimeKnowledge.Web.Services;
using Xunit;

namespace RuntimeKnowledge.Tests;

public sealed class GraphDiagramUpdateTests
{
    private static readonly PublishedKey A = Key("a");
    private static readonly PublishedKey B = Key("b");
    private static readonly PublishedKey C = Key("c");
    private static readonly PublishedKey D = Key("d");

    [Fact]
    public void AfterTheFirstRenderOnlyNewAndChangedNodesAndEdgesAreSent()
    {
        using var context = GraphTestContext.Create(new HttpClientHandler());
        var canvas = GraphTestContext.SetupDiagram(context);
        var graph = new GraphExploration(A, "outgoing", 1);
        graph.Merge(A, Page(A, B, C));
        var diagram = Render(context, graph);
        diagram.WaitForAssertion(() => Assert.Single(GraphTestContext.Invocations(context, canvas, "render")));
        var first = Sent(context, canvas);
        Assert.Equal(Ids(A, B, C), NodeIds(first));
        Assert.Equal(2, first.GetProperty("edges").GetArrayLength());

        graph.MarkExpanding(B);
        graph.Merge(B, Page(B, D));
        diagram.Render();
        diagram.WaitForAssertion(() => Assert.Equal(Ids(B, D).ToHashSet(), NodeIds(Sent(context, canvas)).ToHashSet()));
        var update = Sent(context, canvas);
        Assert.Equal("Expanded", Node(update, B).GetProperty("expansion").GetString());
        var edge = Assert.Single(update.GetProperty("edges").EnumerateArray());
        Assert.Equal(WorkspaceLinks.GraphNodeId(D), edge.GetProperty("target").GetString());
        Assert.Equal(WorkspaceLinks.GraphNodeId(A), update.GetProperty("focus").GetString());
    }

    [Fact]
    public void ASecondEdgeBetweenTheSameNodesResendsTheFirstAsParallel()
    {
        using var context = GraphTestContext.Create(new HttpClientHandler());
        var canvas = GraphTestContext.SetupDiagram(context);
        var graph = new GraphExploration(A, "both", 1);
        graph.Merge(A, Page(A, B));
        var diagram = Render(context, graph);
        diagram.WaitForAssertion(() => Assert.Single(GraphTestContext.Invocations(context, canvas, "render")));
        Assert.False(Assert.Single(Sent(context, canvas).GetProperty("edges").EnumerateArray()).GetProperty("parallel").GetBoolean());

        graph.Merge(B, Page(B, A));
        diagram.Render();
        diagram.WaitForAssertion(() => Assert.Equal(2, GraphTestContext.Invocations(context, canvas, "render").Length));
        var edges = Sent(context, canvas).GetProperty("edges").EnumerateArray().ToList();
        Assert.Equal(2, edges.Count);
        Assert.All(edges, edge => Assert.True(edge.GetProperty("parallel").GetBoolean()));
    }

    [Theory]
    [InlineData("https://example.test/ontology#dependsOn", "dependsOn")]
    [InlineData("contains", "contains")]
    [InlineData("https://example.test/ontology#", "https://example.test/ontology#")]
    public void DiagramEdgeLabelsKeepOnlyTheNameAfterTheHash(string label, string expected) =>
        Assert.Equal(expected, GraphDiagram.ShortLabel(label));

    [Fact]
    public void EdgeLabelsSentToTheDiagramAreShortNames()
    {
        using var context = GraphTestContext.Create(new HttpClientHandler());
        var canvas = GraphTestContext.SetupDiagram(context);
        var graph = new GraphExploration(A, "outgoing", 1);
        var step = new TraversalStep(new PublishedKey("fixture/x", "assertion", "a>b"), null, A, B,
            "https://example.test/x/ontology#dependsOn", "outgoing", "published", null);
        graph.Merge(A, new TraversalResult("s1", [new TraversalPath([step])], [], false,
            new[] { A, B }.Select(key => new TraversalEntity(key, key.Identifier, new Provenance(key, "commit", "s1", null, []), true, ContributionPage.Empty)).ToArray(), null));
        var diagram = Render(context, graph);
        diagram.WaitForAssertion(() => Assert.Single(GraphTestContext.Invocations(context, canvas, "render")));
        Assert.Equal("dependsOn", Assert.Single(Sent(context, canvas).GetProperty("edges").EnumerateArray()).GetProperty("label").GetString());
    }

    [Fact]
    public async Task CandidateIdsAreMappedBackToKeys()
    {
        using var context = GraphTestContext.Create(new HttpClientHandler());
        GraphTestContext.SetupDiagram(context);
        var graph = new GraphExploration(A, "outgoing", 1);
        graph.Merge(A, Page(A, B, C));
        GraphDiagram.GraphCandidates? offered = null;
        var diagram = context.Render<GraphDiagram>(parameters => parameters
            .Add(p => p.Exploration, graph).Add(p => p.Focus, A).Add(p => p.ModulePath, GraphDiagramModule.Path(0))
            .Add(p => p.OnCandidates, (GraphDiagram.GraphCandidates candidates) => offered = candidates));
        await diagram.InvokeAsync(() => diagram.Instance.ExpansionCandidates(1, graph.Revision,
            [WorkspaceLinks.GraphNodeId(C), WorkspaceLinks.GraphNodeId(B), "n:unknown"], true));
        Assert.Equal(new HashSet<PublishedKey> { B, C }, offered!.Nodes.ToHashSet());
    }

    [Fact]
    public void EntitiesNewToAnArrangementAreSentOnlyWhenTheListChanges()                       // B22
    {
        using var context = GraphTestContext.Create(new HttpClientHandler());
        var canvas = GraphTestContext.SetupDiagram(context);
        var graph = new GraphExploration(A, "outgoing", 1);
        graph.Merge(A, Page(A, B, C));
        var diagram = context.Render<GraphDiagram>(parameters => parameters
            .Add(p => p.Exploration, graph).Add(p => p.Focus, A).Add(p => p.ModulePath, GraphDiagramModule.Path(0))
            .Add(p => p.NewToArrangement, new HashSet<PublishedKey> { C }));
        diagram.WaitForAssertion(() => Assert.Single(GraphTestContext.Invocations(context, canvas, "render")));
        Assert.Equal(Ids(C), Marks(Sent(context, canvas)));

        // More of the exploration, with the same marks: the list is not sent again.
        graph.MarkExpanding(B);
        graph.Merge(B, Page(B, D));
        diagram.Render(parameters => parameters.Add(p => p.NewToArrangement, new HashSet<PublishedKey> { C }));
        diagram.WaitForAssertion(() => Assert.Equal(2, GraphTestContext.Invocations(context, canvas, "render").Length));
        Assert.Equal(JsonValueKind.Null, Sent(context, canvas).GetProperty("newToArrangement").ValueKind);

        // Only the marks change: the diagram renders again to send the new list, here an empty one.
        diagram.Render(parameters => parameters.Add(p => p.NewToArrangement, new HashSet<PublishedKey>()));
        diagram.WaitForAssertion(() => Assert.Equal(3, GraphTestContext.Invocations(context, canvas, "render").Length));
        Assert.Empty(Marks(Sent(context, canvas)));
    }

    private static string[] Marks(JsonElement model) =>
        model.GetProperty("newToArrangement").EnumerateArray().Select(id => id.GetString()!).ToArray();

    private static IRenderedComponent<GraphDiagram> Render(BunitContext context, GraphExploration graph) =>
        context.Render<GraphDiagram>(parameters => parameters
            .Add(p => p.Exploration, graph).Add(p => p.Focus, A).Add(p => p.ModulePath, GraphDiagramModule.Path(0)));

    private static JsonElement Sent(BunitContext context, BunitJSModuleInterop canvas) =>
        JsonSerializer.SerializeToElement(GraphTestContext.Invocations(context, canvas, "render")[^1].Arguments[0], new JsonSerializerOptions(JsonSerializerDefaults.Web));

    private static string[] NodeIds(JsonElement model) =>
        model.GetProperty("nodes").EnumerateArray().Select(node => node.GetProperty("id").GetString()!).ToArray();

    private static JsonElement Node(JsonElement model, PublishedKey key) =>
        model.GetProperty("nodes").EnumerateArray().Single(node => node.GetProperty("id").GetString() == WorkspaceLinks.GraphNodeId(key));

    private static string[] Ids(params PublishedKey[] keys) => keys.Select(WorkspaceLinks.GraphNodeId).ToArray();

    private static PublishedKey Key(string name) => new("fixture/x", "node", "https://example.test/x#" + name);

    private static TraversalResult Page(PublishedKey expanded, params PublishedKey[] neighbours)
    {
        var steps = neighbours.Select(key => new TraversalStep(
            new PublishedKey("fixture/x", "assertion", $"{expanded.Identifier}>{key.Identifier}"),
            null, expanded, key, "contains", "outgoing", "published", null)).ToArray();
        var entities = steps.Select(step => step.To).Prepend(expanded).Distinct()
            .Select(key => new TraversalEntity(key, key.Identifier, new Provenance(key, "commit", "s1", null, []), true, ContributionPage.Empty)).ToArray();
        return new("s1", steps.Select(step => new TraversalPath([step])).ToArray(), [], false, entities, null);
    }
}
