using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Web.Services;
using Xunit;

namespace RuntimeKnowledge.Tests;

public sealed class GraphExplorationTests
{
    private static readonly PublishedKey Ecommerce = new("fixture/ecommerce", "concept", "https://example.test/ecommerce#Order");
    private static readonly PublishedKey Warehouse = new("fixture/warehouse", "concept", "https://example.test/warehouse#Order");
    private static readonly PublishedKey Billing = new("fixture/billing", "concept", "https://example.test/billing#Invoice");
    private static readonly PublishedKey Published = new("fixture/ecommerce", "assertion", "https://example.test/ecommerce#handoff");
    private static readonly Guid RuntimeId = Guid.Parse("373ca2ef-d6aa-4192-8034-47532bcdfd18");

    [Fact]
    public void RequestsCarryTheDirectionAndExactCursor()
    {
        var query = new GraphQuery(Ecommerce, "incoming");
        Assert.Equal(new TraversalRequest(Ecommerce, "incoming", 1, false), query.ToRequest());
        Assert.Equal(new TraversalRequest(Ecommerce, "incoming", 1, false, "opaque"), query.ToRequest("opaque"));
    }

    [Fact]
    public void AContinuationBelongsToItsNodeAndSnapshot()
    {
        var a = new PublishedKey("fixture/x", "node", "urn:a");
        var b = a with { Identifier = "urn:b" };
        var edge = new TraversalStep(a with { Kind = "assertion", Identifier = "urn:e" },
            null, a, b, "contains", "outgoing", "published", null);
        var page = new TraversalResult("s1", [new TraversalPath([edge])], [],
            true, [Entity(a), Entity(b)], "opaque");
        var graph = new GraphExploration(a, "both", 17);
        graph.MarkExpanding(a);
        Assert.Equal(MergeResult.Merged, graph.Merge(a, page));
        Assert.Equal("opaque", graph.BusyCursors[a]);
        Assert.Equal(NodeExpansion.Busy, graph.Expansion[a]);
        Assert.Equal(NodeExpansion.Unexpanded, graph.Expansion[b]);
        Assert.Equal(1, graph.HopDistances(b)[a]);
        Assert.Single(graph.DirectEdges(b));
        graph.MarkExpanding(b);
        Assert.Equal(MergeResult.SnapshotChanged, graph.Merge(b, page with { SnapshotId = "s2" }));
        Assert.Equal("s1", graph.SnapshotId);
        Assert.Equal(2, graph.Nodes.Count);
        Assert.Equal("opaque", graph.BusyCursors[a]);
    }

    [Fact]
    public void ParallelOriginsAndSameLabelNodesRemainDistinctAcrossPages()
    {
        var published = new TraversalStep(Published, null, Warehouse, Ecommerce, "hands off",
            "incoming", "published", null);
        var runtime = published with { Key = null, RuntimeId = RuntimeId, Origin = "runtime" };
        var graph = new GraphExploration(Ecommerce, "both", 1);
        graph.Merge(Ecommerce, Page("next", published));
        graph.Merge(Ecommerce, Page(null, published, runtime));
        Assert.Equal(2, graph.Nodes.Count);
        Assert.Equal(new[] { "p:" + WorkspaceLinks.Encode(Published), $"r:{RuntimeId:D}" }, graph.Edges.Select(edge => edge.Id));
        Assert.All(graph.Edges, edge => Assert.Equal((Warehouse, Ecommerce), (edge.Step.From, edge.Step.To)));
    }

    [Fact]
    public void ANodeReachedFromTwoPagesAppearsOnce()
    {
        var toWarehouse = Step(Ecommerce, Warehouse, "hands off", "https://example.test/ecommerce#one");
        var toBilling = Step(Warehouse, Billing, "invoices", "https://example.test/ecommerce#two");
        var toWarehouseAgain = Step(Billing, Warehouse, "settles", "https://example.test/ecommerce#three");
        var graph = new GraphExploration(Ecommerce, "both", 1);
        graph.Merge(Ecommerce, Page(null, toWarehouse));
        graph.Merge(Warehouse, Page(null, toWarehouse, toBilling));
        graph.Merge(Billing, Page(null, toBilling, toWarehouseAgain));
        Assert.Equal(new[] { Ecommerce, Warehouse, Billing }, graph.Arrival);
        Assert.Equal(3, graph.Edges.Count);
    }

    [Fact]
    public void AnEntryPageSetsTheExpansionStates()
    {
        var edge = Step(Ecommerce, Warehouse, "hands off", "https://example.test/ecommerce#one");
        var graph = new GraphExploration(Ecommerce, "both", 1);
        Assert.Equal(NodeExpansion.Unexpanded, graph.Expansion[Ecommerce]);
        graph.Merge(Ecommerce, Page("c1", edge));
        Assert.Equal(NodeExpansion.Busy, graph.Expansion[Ecommerce]);
        Assert.Equal("c1", graph.BusyCursors[Ecommerce]);
        Assert.Equal(NodeExpansion.Unexpanded, graph.Expansion[Warehouse]);
        graph.Merge(Ecommerce, Page(null, edge));
        Assert.Equal(NodeExpansion.Expanded, graph.Expansion[Ecommerce]);
        Assert.Empty(graph.BusyCursors);
    }

    [Fact]
    public void MergesAndMarksAdvanceTheRevisionEvenForEmptyPages()
    {
        var graph = new GraphExploration(Ecommerce, "both", 1);
        var before = graph.Revision;
        graph.MarkExpanding(Ecommerce);
        Assert.True(graph.Revision > before);
        before = graph.Revision;
        graph.Merge(Ecommerce, Page("c"));
        Assert.True(graph.Revision > before);
    }

    [Fact]
    public void APageForAnUnknownNodeIsIgnored()
    {
        var graph = new GraphExploration(Ecommerce, "both", 1);
        Assert.Equal(MergeResult.Ignored, graph.Merge(Warehouse, Page(null)));
        Assert.Empty(graph.Nodes);
    }

    [Fact]
    public void HopDistancesFollowLoadedEdgesInEitherDirection()
    {
        var a = Step(Ecommerce, Warehouse, "one", "https://example.test/ecommerce#one");
        var b = Step(Billing, Warehouse, "two", "https://example.test/ecommerce#two");
        var graph = new GraphExploration(Ecommerce, "both", 1);
        graph.Merge(Ecommerce, Page(null, a));
        graph.Merge(Warehouse, Page(null, a, b));
        var distances = graph.HopDistances(Billing);
        Assert.Equal(1, distances[Warehouse]);
        Assert.Equal(2, distances[Ecommerce]);
    }

    [Fact]
    public void DirectEdgesReturnOnlyTheFocusEdgesAndASelfLoopOnce()
    {
        var a = Step(Ecommerce, Warehouse, "one", "https://example.test/ecommerce#one");
        var b = Step(Warehouse, Billing, "two", "https://example.test/ecommerce#two");
        var loop = Step(Warehouse, Warehouse, "self", "https://example.test/ecommerce#loop");
        var graph = new GraphExploration(Ecommerce, "both", 1);
        graph.Merge(Ecommerce, Page(null, a));
        graph.Merge(Warehouse, Page(null, a, b, loop));
        Assert.Equal(3, graph.DirectEdges(Warehouse).Count());
        Assert.Single(graph.DirectEdges(Billing));
        Assert.Single(graph.DirectEdges(Ecommerce));
    }

    [Fact]
    public void EmptyContinuationAdvancesAndAnEmptyFinalPageRetainsTheFocus()
    {
        var graph = new GraphExploration(Ecommerce, "both", 1);
        graph.Merge(Ecommerce, Page("first"));
        graph.Merge(Ecommerce, Page("second"));
        Assert.Equal("second", graph.BusyCursors[Ecommerce]);
        Assert.Contains(Ecommerce, graph.TruncatedNodes);
        graph.Merge(Ecommerce, Page(null));
        Assert.Empty(graph.Edges);
        Assert.True(graph.Nodes.ContainsKey(Ecommerce));
        Assert.Empty(graph.BusyCursors);
        Assert.Empty(graph.TruncatedNodes);
    }

    [Fact]
    public void APageFromAnotherSnapshotCannotBeMerged()
    {
        var graph = new GraphExploration(Ecommerce, "both", 1);
        graph.Merge(Ecommerce, Page("next"));
        Assert.Equal(MergeResult.SnapshotChanged, graph.Merge(Ecommerce, Page(null) with { SnapshotId = "replacement" }));
        Assert.Equal("next", graph.BusyCursors[Ecommerce]);
    }

    [Fact]
    public void CoverageGapsAreScopedToTheLoadedSourcesAndNodes()
    {
        var sourceGap = new CoverageGap("coverage-missing", "fixture/ecommerce", null, "Code coverage missing");
        var otherNode = new CoverageGap("denotation-unresolved", "fixture/ecommerce", "https://example.test/ecommerce#Other", "Unresolved");
        var focusNode = otherNode with { NodeIri = Ecommerce.Identifier };
        var elsewhere = new CoverageGap("graph-unavailable", "fixture/billing", null, "Graph unavailable");
        var graph = new GraphExploration(Ecommerce, "both", 1);
        graph.Merge(Ecommerce, Page(null) with { Gaps = [sourceGap, otherNode, focusNode, elsewhere] });
        Assert.Equal(new[] { sourceGap, focusNode }, graph.RelevantGaps);
        Assert.Equal(new[] { otherNode, elsewhere }, graph.OtherGaps);
        Assert.Equal(4, graph.Gaps.Count);
    }

    [Fact]
    public void EmptyFinalPageRetainsLoadedEdgesAndCoverage()
    {
        var edge = new TraversalStep(Published, null, Ecommerce, Warehouse, "hands off",
            "outgoing", "published", null);
        var gap = new CoverageGap("coverage-missing", Warehouse.SourceId, Warehouse.Identifier, "Missing evidence");
        var graph = new GraphExploration(Ecommerce, "both", 1);
        graph.Merge(Ecommerce, Page("next", edge) with { Gaps = [gap] });
        graph.Merge(Ecommerce, Page(null));
        Assert.Equal(edge, Assert.Single(graph.Edges).Step);
        Assert.True(graph.Nodes.ContainsKey(Warehouse));
        Assert.Equal(gap, Assert.Single(graph.RelevantGaps));
        Assert.Empty(graph.BusyCursors);
    }

    [Fact]
    public void TruncationWithoutContinuationIsReported()
    {
        var graph = new GraphExploration(Ecommerce, "both", 1);
        graph.Merge(Ecommerce, Page(null) with { Truncated = true });
        Assert.Contains(Ecommerce, graph.TruncatedNodes);
        Assert.Empty(graph.BusyCursors);
    }

    [Fact]
    public void ASavedPageRegistersEntitiesAndEdgesAsATraversalDoes()
    {
        var published = new TraversalStep(Published, null, Ecommerce, Warehouse, "hands off", "outgoing", "published", null);
        var runtime = published with { Key = null, RuntimeId = RuntimeId, From = Warehouse, To = Billing, Origin = "runtime" };
        var graph = new GraphExploration(Ecommerce, "outgoing", 4);
        var first = new ArrangementOpenPage("s1", null, [Entity(Ecommerce), Entity(Warehouse)], [published], [], "next");

        Assert.Equal(MergeResult.Merged, graph.MergeSaved(first));
        Assert.Equal("s1", graph.SnapshotId);
        Assert.Equal(1, graph.Revision);
        Assert.Equal(new[] { Ecommerce, Warehouse }, graph.Arrival);
        Assert.All(graph.Expansion.Values, state => Assert.Equal(NodeExpansion.Unexpanded, state));
        Assert.Equal(new[] { Ecommerce, Warehouse }, graph.Changes);

        var second = new ArrangementOpenPage("s1", null, [Entity(Billing)], [runtime, published], [], null);
        Assert.Equal(MergeResult.Merged, graph.MergeSaved(second));
        Assert.Equal(new[] { Ecommerce, Warehouse, Billing }, graph.Arrival);
        Assert.Equal(NodeExpansion.Unexpanded, graph.Expansion[Billing]);
        Assert.Equal(new[] { "p:" + WorkspaceLinks.Encode(Published), $"r:{RuntimeId:D}" }, graph.Edges.Select(edge => edge.Id));
        Assert.Equal(2, graph.Revision);
        Assert.Empty(graph.BusyCursors);

        Assert.Equal(MergeResult.SnapshotChanged, graph.MergeSaved(second with { SnapshotId = "s2", Entities = [Entity(Billing with { Identifier = "x" })] }));
        Assert.Equal(3, graph.Nodes.Count);
        Assert.Equal(2, graph.Revision);
    }

    private static TraversalStep Step(PublishedKey from, PublishedKey to, string label, string identifier) =>
        new(new PublishedKey(from.SourceId, "assertion", identifier), null, from, to, label,
            "outgoing", "published", null);

    private static TraversalResult Page(string? cursor, params TraversalStep[] edges)
    {
        var keys = edges.SelectMany(edge => new[] { edge.From, edge.To }).Append(Ecommerce).Distinct().ToArray();
        if (edges.Length == 0) keys = [Ecommerce];
        return new("snapshot", edges.Select(step => new TraversalPath([step])).ToArray(), [], cursor is not null,
            keys.Select(Entity).ToArray(), cursor);
    }

    private static TraversalEntity Entity(PublishedKey key) =>
        new(key, "Order", new Provenance(key, "commit", "snapshot", null, []), true, ContributionPage.Empty);
}
