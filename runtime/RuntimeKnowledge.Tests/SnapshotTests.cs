using RuntimeKnowledge.Contracts;
using RuntimeKnowledge.Store;
using Xunit;

namespace RuntimeKnowledge.Tests;

public sealed class SnapshotTests
{
    [Fact]
    public async Task InvalidReplacementKeepsOneCoherentBaseline()
    {
        await using var s = await Scenario.OpenAsync();
        var initial = await s.ActivateAsync("initial");
        var error = await Assert.ThrowsAsync<WorkspaceException>(() => s.StageCorruptBundleAsync());
        Assert.Equal("invalidBundle", error.Code);
        var page = await s.InventoryAsync();
        Assert.Equal(initial, page.SnapshotId);
        Assert.Contains(page.Entities, entity => entity.Key == s.Isolated);
        Assert.Equal(2, page.Entities.Count(entity => entity.Label == "Order"));
        Assert.All(page.Entities, entity => Assert.Equal(initial, entity.Provenance.SnapshotId));
        Assert.Contains(await s.TraverseAsync(s.A), edge => edge.Key == s.PublishedEdge);
    }

    [Fact]
    public async Task StagedSnapshotStaysHiddenAndActivationInvalidatesOldCursor()
    {
        await using var s = await Scenario.OpenAsync();
        var initial = await s.ActivateAsync("initial");
        var firstPage = await s.InventoryAsync(new PageRequest(null, 1));
        Assert.NotNull(firstPage.NextCursor);
        var next = s.Bundles.AddSnapshot("missing");
        await s.Store.StageAsync(next, CancellationToken.None);
        Assert.Equal(initial, (await s.InventoryAsync()).SnapshotId);
        var position = await s.Store.ActivateAsync(next, CancellationToken.None);
        Assert.Equal(position, await s.Store.ActivateAsync(next, CancellationToken.None));
        var stale = await Assert.ThrowsAsync<WorkspaceException>(
            () => s.InventoryAsync(new PageRequest(firstPage.NextCursor, 1)));
        Assert.Equal("staleCursor", stale.Code);
        var after = await s.InventoryAsync();
        Assert.Equal(next, after.SnapshotId);
        Assert.DoesNotContain(after.Entities, entity => entity.Key == s.B);
        Assert.Contains(after.Gaps, gap => gap.Code == "graph-unavailable");
        Assert.Empty(await s.TraverseAsync(s.A));
    }

    [Fact]
    public async Task InventoryListsOnlyTheRequestedKinds()
    {
        await using var s = await Scenario.OpenAsync();
        await s.ActivateAsync("initial");
        var all = await s.InventoryAsync();
        Assert.Null(all.NextCursor);

        var nodes = await s.Graph.InventoryAsync(new PageRequest(), CancellationToken.None, ["node"]);
        Assert.NotEmpty(nodes.Entities);
        Assert.Equal(all.Entities.Where(entity => entity.Key.Kind == "node").Select(entity => entity.Key),
            nodes.Entities.Select(entity => entity.Key));
        Assert.Empty(nodes.RelationshipTypes);
        Assert.Empty(nodes.Relationships);

        var links = await s.Graph.InventoryAsync(new PageRequest(), CancellationToken.None, ["relationship", "relationshipType"]);
        Assert.Empty(links.Entities);
        Assert.Equal(all.Relationships.Select(edge => edge.Key), links.Relationships.Select(edge => edge.Key));
        Assert.Equal(all.RelationshipTypes.Select(type => type.Key), links.RelationshipTypes.Select(type => type.Key));
    }

    [Fact]
    public async Task AKindFilteredCursorKeepsItsKindsAndRefusesOthers()
    {
        await using var s = await Scenario.OpenAsync();
        await s.ActivateAsync("initial");
        string[] kinds = ["node", "concept"];
        var expected = (await s.Graph.InventoryAsync(new PageRequest(), CancellationToken.None, kinds)).Entities.Select(entity => entity.Key);
        var keys = new List<PublishedKey>();
        string? cursor = null;
        do
        {
            var page = await s.Graph.InventoryAsync(new PageRequest(cursor, 1), CancellationToken.None, ["concept", "node", "node"]);
            Assert.Empty(page.Relationships);
            keys.AddRange(page.Entities.Select(entity => entity.Key));
            cursor = page.NextCursor;
        } while (cursor is not null);
        Assert.Equal(expected, keys);

        var first = await s.Graph.InventoryAsync(new PageRequest(null, 1), CancellationToken.None, kinds);
        var other = await Assert.ThrowsAsync<WorkspaceException>(() =>
            s.Graph.InventoryAsync(new PageRequest(first.NextCursor, 1), CancellationToken.None, ["node"]));
        Assert.Equal("invalidCursor", other.Code);
        var unfiltered = await Assert.ThrowsAsync<WorkspaceException>(() => s.InventoryAsync(new PageRequest(first.NextCursor, 1)));
        Assert.Equal("invalidCursor", unfiltered.Code);
        var unknown = await Assert.ThrowsAsync<WorkspaceException>(() =>
            s.Graph.InventoryAsync(new PageRequest(), CancellationToken.None, ["assertion"]));
        Assert.Equal("invalidKind", unknown.Code);
    }

    [Fact]
    public async Task InventoryPagesFindRelationshipsBeyondTheTraversalLimit()
    {
        await using var s = await Scenario.OpenAsync();
        var snapshot = s.Bundles.AddSnapshot("initial", publishedEdgeCount: 101);
        await s.Store.StageAsync(snapshot, CancellationToken.None);
        await s.Store.ActivateAsync(snapshot, CancellationToken.None);
        var edges = new List<PublishedEdge>();
        string? cursor = null;
        do
        {
            var page = await s.InventoryAsync(new PageRequest(cursor, 32));
            edges.AddRange(page.Relationships);
            cursor = page.NextCursor;
        } while (cursor is not null);

        Assert.Equal(101, edges.Select(edge => edge.Key).Distinct().Count());
        Assert.All(edges, edge =>
        {
            Assert.Equal(s.A.SourceId, edge.Key.SourceId);
            Assert.Equal(snapshot, edge.Provenance.SnapshotId);
            Assert.Equal(new string('a', 40), edge.Provenance.SourceCommit);
        });
        var last = edges[^1];
        var detail = await s.Graph.RelationshipDetailAsync(new RelationshipDetailRequest(last.Key), CancellationToken.None);
        Assert.Equal(last.Key, detail.Relationship.Key);
    }

    [Fact]
    public async Task TraversalUsesDirectionAndPublishedAssertionIdentity()
    {
        await using var s = await Scenario.OpenAsync();
        await s.ActivateAsync("initial");
        Assert.Empty(await s.TraverseAsync(s.B));
        var assertion = Assert.Single(await s.TraverseAsync(s.B, direction: "incoming"));
        Assert.Equal(s.PublishedEdge, assertion.Key);
        Assert.Equal(s.A, assertion.From);
        Assert.Equal(s.B, assertion.To);
        Assert.Equal("direct", assertion.Provenance!.Basis);
        Assert.Equal("docs/source.md", Assert.Single(assertion.Provenance.Evidence).Path);
    }
}
